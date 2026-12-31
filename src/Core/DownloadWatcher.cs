namespace ATF;

/// <summary>Coalesce writes per file, not per folder. Never open a file for writing or scan a sibling root.</summary>
public sealed class DownloadWatcher : IDisposable
{
    readonly object gate=new();
    readonly Dictionary<string,long> pending=new(StringComparer.OrdinalIgnoreCase);
    readonly FileSystemWatcher watcher,folders;
    public string DirectoryPath=>watcher.Path;
    readonly Timer timer;
    readonly int quiet;
    readonly Action changed;
    bool disposed;
    public DownloadWatcher(string directory,Action changed,Action failed,int quietMs=12000)
    {
        quiet=Math.Max(150,quietMs);
        this.changed=changed;
        watcher=new FileSystemWatcher(directory){
            IncludeSubdirectories=true,
            NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.Size|NotifyFilters.FileName,
            InternalBufferSize=32768
        };
        // A move out of the tree can emit just one directory deletion. Once the
        // path has gone, FileSystemEventArgs alone cannot tell it from a file.
        folders=new FileSystemWatcher{Path=watcher.Path,IncludeSubdirectories=true,NotifyFilter=NotifyFilters.DirectoryName};
        timer=new Timer(Check);
        void DirectoryChanged(object sender,FileSystemEventArgs e)=>Queue(directory);
        folders.Created+=DirectoryChanged;
        folders.Deleted+=DirectoryChanged;
        folders.Renamed+=DirectoryChanged;
        folders.Error+=(_,_)=>failed();
        watcher.Created+=Notice;
        watcher.Changed+=Notice;
        watcher.Renamed+=Notice;
        watcher.Deleted+=Removed;
        watcher.Error+=(_,_)=>failed();
        try{watcher.EnableRaisingEvents=true;folders.EnableRaisingEvents=true;}catch{Dispose();throw;}
    }
    static bool MediaPath(string path)=>MediaNames.Videos.Contains(Path.GetExtension(path))||
        MediaNames.Subtitles.Contains(Path.GetExtension(path));
    static readonly string[] Markers={".aria2",".part",".!qB",".bc!",".crdownload",".download"};
    internal static string? MarkedFile(string path)
    {
        var suffix=Path.GetExtension(path);
        if(!Markers.Contains(suffix,StringComparer.OrdinalIgnoreCase))return null;
        var file=path[..^suffix.Length];
        return MediaPath(file)?file:null;
    }
    void RemovedPath(string path)
    {
        if(MediaPath(path))Queue(path);
        else if(MarkedFile(path) is {} file)Queue(file);
    }
    void Removed(object sender,FileSystemEventArgs e)
    {
        RemovedPath(e.FullPath);
    }
    void Notice(object sender,FileSystemEventArgs e)
    {
        if(e is RenamedEventArgs moved)RemovedPath(moved.OldFullPath);
        if(MediaPath(e.FullPath))Queue(e.FullPath);
    }
    void Queue(string path)
    {
        lock(gate){
            if(disposed)return;
            var first=pending.Count==0;
            pending[path]=Environment.TickCount64;
            if(first)timer.Change(quiet,Timeout.Infinite);
        }
    }
    public static bool Ready(string path)
    {
        try{
            if(Markers.Any(marker=>File.Exists(path+marker)))return false;
            var f=new FileInfo(path);
            if(!f.Exists||f.Length<=0||(f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System))!=0)return false;
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,1);
            return stream.Length>0;
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException){return false;}
    }
    void Check(object? unused)
    {
        KeyValuePair<string,long>[] due;
        lock(gate){
            if(disposed)return;
            due=pending.Where(p=>Environment.TickCount64-p.Value>=quiet).ToArray();
        }
        bool ready=false;
        foreach(var pair in due){
            var dir=Directory.Exists(pair.Key);
            var exists=dir||File.Exists(pair.Key);
            var stable=dir||exists&&Ready(pair.Key);
            lock(gate){
                if(disposed)return;
                if(!pending.TryGetValue(pair.Key,out var stamp)||stamp!=pair.Value)continue;
                if(!exists||stable)pending.Remove(pair.Key);
                else pending[pair.Key]=Environment.TickCount64;
                // A disappeared video or subtitle also changes the available local resources.
                ready|=stable||!exists&&MediaPath(pair.Key);
            }
        }
        lock(gate){
            if(disposed)return;
            if(pending.Count!=0)timer.Change(Math.Min(quiet,3000),Timeout.Infinite);
        }
        if(ready)changed();
    }
    public void Dispose()
    {
        lock(gate){if(disposed)return;disposed=true;pending.Clear();}
        watcher.Dispose();folders.Dispose();timer.Dispose();
    }
}
