using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace ATF;

public sealed record UpdateStatus(bool Installed,bool Enabled,string Current,string Phase,
    DateTimeOffset? Checked=null,string? Latest=null,long Received=0,long Size=0,string? Message=null);

// The desktop owns a single instance on its UI thread. Only the download and verification
// use background I/O. No local file can authorize an installation after a process restart.
public sealed class AppUpdates : IDisposable
{
    // No scheduled GitHub request until opted in. Preserve an existing installation's choice.
    sealed record Preferences(bool Automatic=false,DateTimeOffset? Checked=null,string? Attempt=null);
    readonly string folder,settings,partial;
    readonly UpdateFeed feed;
    Preferences prefs=new();
    CancellationTokenSource? running;
    UpdateFeed.Release? ready;
    bool automaticJob,deferCancelledJob;
    public UpdateStatus Status {get;private set;}
    public static string LocalVersion=>BuildInfo.Version;
    public event Action<UpdateStatus>? Changed;
    public bool Busy=>running!=null;
    public bool Ready=>ready!=null;
    public bool Due=>Status.Enabled&&!Busy&&!Ready&&
        (prefs.Checked==null||prefs.Checked<=DateTimeOffset.UtcNow.AddDays(-1)||prefs.Checked>DateTimeOffset.UtcNow.AddMinutes(5));

    public AppUpdates(string profile,bool installed,HttpMessageHandler? transport=null,string? current=null)
    {
        folder=Path.Combine(profile,"updates");
        settings=Path.Combine(folder,"preferences.json");
        partial=Path.Combine(folder,"ATF-Setup.part");
        feed=new UpdateFeed(transport);
        var local=current??BuildInfo.Version;
        Status=new(installed,false,local,"idle");
        if(!installed)return;
        try{
            EnsureFolder();
            CleanUp();
            var file=new FileInfo(settings);
            if(file.Exists){
                if(file.Length>4096||file.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException();
                prefs=Json.Read<Preferences>(File.ReadAllText(settings));
            }
            Status=Status with{Enabled=prefs.Automatic,Checked=prefs.Checked};
            if(prefs.Attempt is {} version){
                bool success=UpdateFeed.ParseVersion(local)>=UpdateFeed.ParseVersion(version);
                Save(prefs with{Attempt=null,Checked=DateTimeOffset.UtcNow});
                Status=Status with{Phase=success?"updated":"error",Checked=prefs.Checked,
                    Message=success?$"已更新到 {local}，继续使用原来的片库和设置。":"上次更新未完成，仍在使用原版本。请关闭其他 ATF 窗口后重试。"};
            }
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException){
            prefs=new(false);
            Status=Status with{Enabled=false,Phase="error",Message="无法读取更新设置，已暂停自动更新。请检查数据目录的写入权限。"};
        }
    }

    void EnsureFolder()
    {
        Directory.CreateDirectory(folder);
        if(File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("更新目录不可使用链接。");
    }

    void Save(Preferences next)
    {
        EnsureFolder();
        string temp=settings+".tmp";
        File.Delete(temp);
        using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            JsonSerializer.Serialize(file,next,Json.Options);
        File.Move(temp,settings,true);
        prefs=next;
    }

    // Never recurse through the profile, artwork, backups or user downloads.
    public void CleanUp()
    {
        if(!Status.Installed||Busy||Ready)return;
        try{
            EnsureFolder();
            Remove(partial);
            Remove(settings+".tmp");
            foreach(string path in Directory.EnumerateFiles(folder,"ATF-v*-Setup-x64.exe")){
                string name=Path.GetFileName(path);
                if(System.Text.RegularExpressions.Regex.IsMatch(name,@"\AATF-v[0-9]{1,4}(?:\.[0-9]{1,4}){1,2}-Setup-x64\.exe\z"))
                    Remove(path);
            }
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }

    static void Remove(string path)
    {
        try{File.Delete(path);}catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }

    void Show(string phase,UpdateFeed.Release? release=null,long bytes=0,string? message=null)
    {
        Status=new(Status.Installed,Status.Installed&&prefs.Automatic,Status.Current,phase,prefs.Checked,
            release?.Version,bytes,release?.Setup.Size??0,message);
        Changed?.Invoke(Status);
    }

    public void SetAutomatic(bool value)
    {
        if(!Status.Installed||prefs.Automatic==value)return;
        Save(prefs with{Automatic=value,Checked=value?null:prefs.Checked});
        Status=Status with{Enabled=value,Checked=prefs.Checked};
        if(!value&&automaticJob&&(Busy||Ready))Cancel();
        else Changed?.Invoke(Status);
    }

    public void Cancel(bool exiting=false)
    {
        if(running!=null){
            // A deliberate cancel must survive a restart. Closing in the middle of a
            // background transfer should instead let the next launch try again.
            deferCancelledJob|=!exiting&&Status.Installed&&prefs.Automatic;
            running.Cancel();
            return;
        }
        if(ready==null)return;
        var release=ready;
        ready=null;
        CleanUp();
        Show("available",release,message:"已取消安装，下次检查时再提醒。");
    }

    static void Verify(Stream file,UpdateFeed.Release release,CancellationToken ct)
    {
        if(file.Length!=release.Setup.Size)throw new InvalidDataException("安装包大小不正确。");
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer=new byte[128*1024];
        int n;
        while((n=file.Read(buffer))>0){
            ct.ThrowIfCancellationRequested();
            hash.AppendData(buffer,0,n);
        }
        if(Convert.ToHexString(hash.GetHashAndReset())!=release.Setup.Sha256)
            throw new InvalidDataException("安装包 SHA-256 校验失败，已停止安装。");
    }

    public async Task RunAsync(bool download,bool automatic=false)
    {
        if(Busy||Ready||automatic&&!Due)return;
        automaticJob=automatic;
        deferCancelledJob=false;
        using var job=new CancellationTokenSource();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(job.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(20));
        var ct=timeout.Token;
        running=job;
        UpdateFeed.Release? release=null;
        try{
            Show("checking");
            release=await feed.CheckAsync(Status.Current,ct);
            ct.ThrowIfCancellationRequested();
            if(Status.Installed&&(release==null||!download))Save(prefs with{Checked=DateTimeOffset.UtcNow});
            if(release==null){Show("current");return;}
            if(!download||!Status.Installed){Show("available",release);return;}
            EnsureFolder();
            Remove(partial);
            Show("downloading",release);
            long stamp=0;
            await feed.DownloadAsync(release,partial,n=>{
                long now=Environment.TickCount64;
                if(now-stamp>=125||n==release.Setup.Size){
                    stamp=now;
                    Show("downloading",release,n);
                }
            },ct);
            ct.ThrowIfCancellationRequested();
            Show("verifying",release,release.Setup.Size);
            await Task.Run(()=>{
                using var file=File.OpenRead(partial);
                Verify(file,release,ct);
            },ct);
            ct.ThrowIfCancellationRequested();
            EnsureFolder();
            File.Move(partial,Path.Combine(folder,release.FileName),true);
            Save(prefs with{Checked=DateTimeOffset.UtcNow});
            ready=release;
            Show("ready",release,release.Setup.Size);
        }catch(OperationCanceledException) when(job.IsCancellationRequested){
            if(deferCancelledJob){
                try{Save(prefs with{Checked=DateTimeOffset.UtcNow});}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
                    Show("error",message:"下载已取消，但未能保存检查时间。请检查数据目录的写入权限。");
                    return;
                }
            }
            Show(release==null?"idle":"available",release,message:release==null?"已取消检查。":"已取消下载。");
        }catch(Exception ex) when(ex is HttpRequestException or OperationCanceledException or IOException or
            UnauthorizedAccessException or JsonException or InvalidDataException or CryptographicException){
            string message=ex switch{
                InvalidDataException=>ex.Message,
                HttpRequestException {StatusCode:HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests}=>"GitHub 暂时限制访问，请稍后重试。",
                OperationCanceledException=>"连接超时，请检查网络后重试。",
                IOException or UnauthorizedAccessException=>"下载中断或无法保存安装包，请检查网络、可用空间和目录权限。",
                JsonException=>"无法识别更新信息，请稍后重试。",
                _=>"暂时无法获取更新，请检查网络后重试。"
            };
            Show("error",release,message:message);
        }finally{
            running=null;
            if(Status.Installed&&!Ready)CleanUp();
        }
    }

    // Hold an exclusive writer/deleter lock between the second hash and CreateProcess.
    // The caller only ever gets the in-memory release selected by this process.
    public void Install(Action<string> start)
    {
        var release=ready??throw new InvalidOperationException("尚未准备好更新。");
        EnsureFolder();
        string target=Path.Combine(folder,release.FileName);
        try{
            if(File.GetAttributes(target).HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("安装包不可使用链接。");
            using var file=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.Read);
            Verify(file,release,CancellationToken.None);
            Save(prefs with{Attempt=release.Version});
            start(target);
            ready=null;
        }catch{
            ready=null;
            CleanUp();
            throw;
        }
    }

    public void Dispose(){running?.Cancel();feed.Dispose();}
}
