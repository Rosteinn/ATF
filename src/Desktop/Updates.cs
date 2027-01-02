using Microsoft.Win32;
using System.Diagnostics;
using System.Text.Json;

namespace ATF.Desktop;

internal sealed partial class MainForm
{
    readonly AppUpdates updates;
    readonly System.Windows.Forms.Timer updateClock=new(){Interval=8000};
    bool restartForUpdate,updateStarted;

    static bool InstalledCopy()
    {
        const string product="ATF.AnimeTvFilmManager";
        try{
            string folder=Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            if(File.Exists(Path.Combine(folder,"portable.flag"))||Directory.Exists(Path.Combine(folder,"LibraryData"))||
               !string.Equals(Environment.ProcessPath,Path.Combine(folder,"ATF.exe"),StringComparison.OrdinalIgnoreCase))return false;
            using var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\"+product);
            if(key?.GetValue("InstallLocation") is not string registered||
               !string.Equals(Path.TrimEndingDirectorySeparator(registered),folder,StringComparison.OrdinalIgnoreCase)||
               key.GetValue("DisplayVersion") as string!=AppUpdates.LocalVersion)return false;
            var marker=new FileInfo(Path.Combine(folder,"ATF-install.ini"));
            if(!marker.Exists||marker.Length>4096||marker.Attributes.HasFlag(FileAttributes.ReparsePoint))return false;
            var lines=File.ReadAllLines(marker.FullName);
            return lines.Contains("[ATF]")&&lines.Contains("Product="+product)&&lines.Contains("Version="+AppUpdates.LocalVersion);
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Security.SecurityException){
            return false;
        }
    }

    AppUpdates CreateUpdates()
    {
#if DEBUG
        if(test&&File.Exists(Path.Combine(data,"update.flag"))){
            var v=Version.Parse(AppUpdates.LocalVersion);
            return new AppUpdates(data,true,new UpdateTestHttp{
                Version=$"{v.Major}.{v.Minor+1}",Length=12*1024*1024,Delay=55
            });
        }
#endif
        return new AppUpdates(data,!test&&InstalledCopy());
    }

    UpdateStatus UpdateCommand(JsonElement args)
    {
        switch(args.S("action")){
            case "status":
                if(!test&&updates.Status.Installed&&!updateStarted){
                    updateStarted=true;
                    updateClock.Tick+=(_,_)=>{
                        if(closing)return;
                        if(updateClock.Interval==8000){
                            // An installer may still have held the package open at first launch.
                            updates.CleanUp();
                            updateClock.Interval=60*60*1000;
                        }
                        if(updates.Due&&!restoring)_=CheckUpdates(true,true);
                    };
                    updateClock.Start();
                }
                break;
            case "automatic":
                updates.SetAutomatic(args.B("enabled"));
                if(updates.Due)_=CheckUpdates(true,true);
                break;
            case "check":_=CheckUpdates(false,false);break;
            case "download":_=CheckUpdates(true,false);break;
            case "cancel":updates.Cancel();break;
            case "release":
                if(!test)OpenBrowser("https://github.com/Rosteinn/ATF/releases/latest");
                break;
            case "restart":
                if(!updates.Ready||updates.Busy)throw new InvalidOperationException("请先完成更新下载。");
                if(startingPlayer||tracking!=null)throw new InvalidOperationException("正在记录播放进度，请在播放结束后重启更新。");
                if(pending.Count>1)throw new InvalidOperationException("正在处理其他操作，请稍后再试。");
                if(!test){
                    if(!InstalledCopy())throw new InvalidOperationException("未能确认安装目录，请手动更新。");
                    restartForUpdate=true;
                    BeginInvoke(Close);
                }
                break;
            default:throw new ArgumentException("无法识别的更新操作。");
        }
        return updates.Status;
    }

    async Task CheckUpdates(bool download,bool automatic)
    {
        if(closing)return;
        try{await updates.RunAsync(download,automatic);}
        catch(Exception){
            if(!closing)Send(new{notice="更新检查未完成，当前版本仍然可用。"});
        }finally{
            if(closing&&!updates.Busy&&pending.Count==0&&!IsDisposed)BeginInvoke(Close);
        }
    }

    void StartInstaller()
    {
        try{
            if(!InstalledCopy())throw new InvalidOperationException();
            updates.Install(path=>{
                var info=FileVersionInfo.GetVersionInfo(path);
                if(info.ProductVersion!=updates.Status.Latest||info.OriginalFilename!=Path.GetFileName(path)||
                   info.ProductName!="ATF · AnimeTvFilm Manager")throw new InvalidDataException("安装包版本不匹配。");
                var start=new ProcessStartInfo(path){
                    UseShellExecute=false,WorkingDirectory=Environment.SystemDirectory,
                    CreateNoWindow=true
                };
                start.ArgumentList.Add("/S");
                start.ArgumentList.Add("/ATFUPDATE");
                if(restartForUpdate)start.ArgumentList.Add("/ATFRESTART");
                using var process=Process.Start(start)??throw new InvalidOperationException();
            });
        }catch(Exception){
            MessageBox.Show("未能安全启动更新，已保留当前版本。请重新打开 ATF，在「设置 → 软件更新」中重试。",
                "ATF 更新",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
}
