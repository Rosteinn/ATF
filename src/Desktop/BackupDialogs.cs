using System.Diagnostics;
using System.Text.Json;

namespace ATF.Desktop;

internal sealed partial class MainForm
{
    bool restoring;
    (string Ticket,string File,string Fingerprint)? restoreChoice;
    string? oneDrivePreview;
    string OneDriveDirectory()
    {
        var root=new[]{"OneDriveConsumer","OneDrive","OneDriveCommercial"}
            .Select(key=>test?Path.Combine(data,"OneDrive-test"):Environment.GetEnvironmentVariable(key))
            .FirstOrDefault(x=>!string.IsNullOrWhiteSpace(x)&&Path.IsPathFullyQualified(x)&&Directory.Exists(x));
        if(root==null)throw new InvalidOperationException("未找到本机 OneDrive 同步目录。请在 Windows 登录 OneDrive，或手动选择同步文件夹。");
        return Path.Combine(root,"ATF","Backups");
    }
    async Task<object?> NativeBackup(string command,JsonElement args,CancellationToken ct)
    {
        if(command=="oneDriveTarget")return oneDrivePreview=OneDriveDirectory();
        string? samplePath=null;
#if DEBUG
        if(test&&command is "chooseRestore" or "restoreBackup")samplePath=restoreFixture;
#endif
        if(test&&samplePath==null&&!(command=="backupFolder"&&args.S("target")=="oneDrive"))
            throw new InvalidOperationException("测试模式已禁用本机文件选择。");
        var backups=catalog.Backups;
        switch(command){
            case "backupFolder":{
                string folder;
                switch(args.S("target")){
                    case "pick":
                        using(var dialog=new FolderBrowserDialog{Description="选择保存 ATF 备份的文件夹",UseDescriptionForTitle=true}){
                            if(dialog.ShowDialog(this)!=DialogResult.OK)return null;
                            folder=dialog.SelectedPath;
                        }
                        break;
                    case "oneDrive":
                        folder=OneDriveDirectory();
                        if(folder!=oneDrivePreview)throw new InvalidOperationException("OneDrive 位置已变化，请重新确认。");
                        oneDrivePreview=null;
                        break;
                    case "local":folder="";break;
                    default:throw new ArgumentException("无法识别的备份位置。");
                }
                await Task.Run(()=>catalog.Store.Update(db=>{
                    var p=db.Settings;
                    if(p.BackupFolder!=folder){
                        p.BackupFolder=folder;p.LastAutoBackup=p.LastBackup=null;
                    }
                }),ct);
                return true;
            }
            case "backupOpen":{
                var folder=await Task.Run(()=>{
                    var path=args.B("safety")?backups.LocalDirectory:backups.Target(catalog.Store.ReadSettings());
                    if(!Directory.Exists(path))throw new DirectoryNotFoundException("请先创建备份，或检查备份目录是否可用。");
                    return path;
                },ct);
                ct.ThrowIfCancellationRequested();
                Process.Start(new ProcessStartInfo(folder){UseShellExecute=true})?.Dispose();
                return true;
            }
            case "chooseRestore":{
                restoreChoice=null;
                var path=samplePath??OpenFiles("选择可信的 ATF 片库备份","ATF 片库备份|*.zip").FirstOrDefault();
                if(path==null)return null;
                var info=await Task.Run(()=>backups.Inspect(path),ct);
                var ticket=Media.Id();restoreChoice=(ticket,path,info.Fingerprint);
                return new{info,ticket};
            }
            case "restoreBackup":{
                if(restoreChoice is not {} choice||choice.Ticket!=args.S("ticket"))
                    throw new InvalidOperationException("请重新选择备份文件。");
                if(tracking!=null)throw new InvalidOperationException("请在这次 PotPlayer 播放结束后恢复。");
                if(pending.Count>1)throw new InvalidOperationException("还有操作正在进行，完成后可继续恢复。");
                restoring=true;
                try{
                    var saved=await Task.Run(()=>backups.Restore(choice.File,choice.Fingerprint,ct),ct);
                    restoreChoice=null;
                    return saved;
                }finally{restoring=false;}
            }
            default:throw new ArgumentException("未知的备份操作。");
        }
    }
}
