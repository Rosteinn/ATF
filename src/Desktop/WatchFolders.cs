namespace ATF.Desktop;
internal sealed partial class MainForm
{
    bool connectedFolders;
    int folderRevision;
    readonly Dictionary<string,DownloadWatcher> monitors=new();
    void DisconnectFolders()
    {
        foreach(var watch in monitors.Values)watch.Dispose();
        monitors.Clear();
    }
    async Task ConnectFolders()
    {
        connectedFolders=true;
        if(closing)return;
#if DEBUG
        if(test&&!File.Exists(Path.Combine(data,"watch.flag")))return;
#else
        if(test)return;
#endif
        int revision=++folderRevision;
        var roots=await Task.Run(catalog.Store.WatchedRoots);
        if(closing||revision!=folderRevision)return;
        var desired=roots.ToDictionary(r=>r.Id);
#if DEBUG
        if(test&&desired.Values.Any(x=>x.Path!=Path.Combine(data,"downloads")))throw new InvalidOperationException("Watch test must use its own directory");
#endif
        foreach(string key in monitors.Keys.Where(key=>!desired.TryGetValue(key,out var root)||
            !StringComparer.OrdinalIgnoreCase.Equals(root.Path,monitors[key].DirectoryPath)).ToArray()){
            monitors[key].Dispose();monitors.Remove(key);
        }
        var ui=SynchronizationContext.Current!;
        foreach(var row in desired.Values.Where(r=>!monitors.ContainsKey(r.Id))){
            DownloadWatcher? watcher=null;
            void Report(bool success)=>ui.Post(_=>{
                // Ignore late events from a watcher replaced by a restore or a settings change.
                if(closing||monitors.GetValueOrDefault(row.Id)!=watcher)return;
                if(!success&&monitors.Remove(row.Id,out var broken))broken.Dispose();
                Send(new{folderUpdated=row.Id,available=success});
            },null);
            try{
                // Resolving the path and opening a removable or network volume can block.
                watcher=await Task.Run(()=>new DownloadWatcher(row.Path,()=>Report(true),()=>Report(false)));
                if(closing||revision!=folderRevision){watcher.Dispose();return;}
                monitors.Add(row.Id,watcher);
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception){
                if(closing||revision!=folderRevision)return;
                Report(false);
            }
        }
    }
}
