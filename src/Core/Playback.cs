using System.Diagnostics;
using System.Text.Json;

namespace ATF;

public static class Playback
{
    public static bool IsPlayer(string path) => Path.IsPathFullyQualified(path)&&File.Exists(path)&&
        new[]{"PotPlayerMini64.exe","PotPlayerMini.exe","PotPlayer.exe","PotPlayer64.exe"}.Contains(Path.GetFileName(path),StringComparer.OrdinalIgnoreCase);
    public static string FindPlayer()
    {
        var locations=new List<string>();
        if(OperatingSystem.IsWindows()){
            foreach(var root in new[]{Microsoft.Win32.Registry.CurrentUser,Microsoft.Win32.Registry.LocalMachine}){
                foreach(string name in new[]{"PotPlayerMini64.exe","PotPlayerMini.exe"}){
                    try{
                        using var key=root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\"+name);
                        if(key?.GetValue(null) is string value)locations.Add(value.Trim('"'));
                    }catch(UnauthorizedAccessException){}
                }
            }
        }
        foreach(var root in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}){
            foreach(var f in new[]{"PotPlayerMini64.exe","PotPlayerMini.exe"}){
                locations.Add(Path.Combine(Environment.GetFolderPath(root),"DAUM","PotPlayer",f));
                locations.Add(Path.Combine(Environment.GetFolderPath(root),"PotPlayer",f));
            }
        }
        return locations.FirstOrDefault(IsPlayer)??"";
    }
    public static string? ChooseSubtitle(Video video,string lang)
    {
        if(video.SelectedSub=="off")return null;
        if(video.SelectedSub.Length>0)return video.Subs.FirstOrDefault(s=>s.Path==video.SelectedSub&&File.Exists(s.Path))?.Path;
        if(lang=="off")return null;
        var prefix=lang switch{"sc"=>"简","tc"=>"繁","ja"=>"日","en"=>"英",_=>""};
        return video.Subs.Where(s=>File.Exists(s.Path)).OrderByDescending(s=>s.Language.Contains(prefix))
            .ThenByDescending(s=>s.Match is "同名" or "同名语言后缀").FirstOrDefault()?.Path;
    }
    public static ProcessStartInfo Command(string exe, Video video, string preference, bool resume=true)
    {
        if(!IsPlayer(exe))throw new InvalidOperationException("未找到 PotPlayer，请在设置中选择 PotPlayerMini64.exe。");
        if(!Path.IsPathFullyQualified(video.Path)||!MediaNames.Videos.Contains(Path.GetExtension(video.Path))||!File.Exists(video.Path))throw new FileNotFoundException("视频已移动或磁盘未连接，请重新扫描。");
        var info=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)!};
        var sub=ChooseSubtitle(video,preference);
        // PotPlayer's documented syntax requires quotes after /sub=, not around the whole switch.
        info.Arguments="\""+video.Path+"\" /new";
        long seek=resume&&Viewing.CanResume(video)?video.PositionMs:0;
        // 0 alone lets some builds restore their own (possibly stale) history.
        var t=TimeSpan.FromMilliseconds(Math.Max(1,seek));
        info.Arguments+=FormattableString.Invariant($" /seek={(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds:000}");
        if(sub!=null&&MediaNames.Subtitles.Contains(Path.GetExtension(sub))&&Path.IsPathFullyQualified(sub))
            info.Arguments+=" /sub=\""+sub+"\"";
        return info;
    }
    public static string? FindProbe() => (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator)
        .Select(p=>p.Trim().Trim('"')).Where(Path.IsPathFullyQualified)
        .Select(p=>Path.Combine(p,"ffprobe.exe")).FirstOrDefault(File.Exists);
    public static async Task<(string Duration,string Tracks)> Inspect(Video file, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string exe=FindProbe()??throw new InvalidOperationException("未检测到 FFprobe，可在安装 FFmpeg 后使用此功能。");
        if(!File.Exists(file.Path)||!MediaNames.Videos.Contains(Path.GetExtension(file.Path)))throw new IOException("媒体文件不存在。");
        var start=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-v","error","-protocol_whitelist","file","-show_entries","format=duration:stream=codec_type,codec_name,width,height:stream_tags=language","-of","json","-i",file.Path})start.ArgumentList.Add(arg);
        using var p=Process.Start(start)??throw new IOException("无法启动 FFprobe。");
        using var cts=CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromSeconds(12));
        using var stop=cts.Token.Register(()=>{
            try{if(!p.HasExited)p.Kill(true);}
            catch(Exception e)when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
        });
        var output=p.StandardOutput.ReadToEndAsync(cts.Token);
        var err=p.StandardError.ReadToEndAsync(cts.Token);
        try{
            await Task.WhenAll(p.WaitForExitAsync(cts.Token),output,err);
            cts.Token.ThrowIfCancellationRequested();
        }catch(OperationCanceledException)when(!token.IsCancellationRequested){
            throw new IOException("读取媒体信息超时，请检查磁盘或文件是否可用。");
        }
        if(p.ExitCode!=0)throw new InvalidDataException("无法读取媒体头，文件可能未下载完成。");
        using var doc=JsonDocument.Parse(await output);
        var result=new List<string>();var duration="";
        if(doc.RootElement.TryGetProperty("format",out var f)&&f.TryGetProperty("duration",out var d)&&
           double.TryParse(d.GetString(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var seconds)&&seconds is >0 and <3600000){
            var span=TimeSpan.FromSeconds(seconds);
            duration=$"{(int)span.TotalHours:D2}:{span.Minutes:D2}:{span.Seconds:D2}";
        }
        foreach(var s in doc.RootElement.GetProperty("streams").EnumerateArray()){
            var codec=s.TryGetProperty("codec_name",out var code)?code.GetString()?.ToUpperInvariant():"";
            var language=s.TryGetProperty("tags",out var tags)&&tags.TryGetProperty("language",out var lang)?lang.GetString():"";
            switch(s.GetProperty("codec_type").GetString()){
                case "video": result.Add(s.TryGetProperty("width",out var width)&&s.TryGetProperty("height",out var height)?$"{width}×{height} {codec}":codec??"视频");break;
                case "audio": result.Add($"音频 {codec} {language}".Trim()); break;
                case "subtitle": result.Add($"内封 {codec} {language}".Trim()); break;
            }
        }
        if(result.Count==0)throw new InvalidDataException("没有找到有效的音视频轨道。");
        return (duration,string.Join(" · ",result));
    }
}
