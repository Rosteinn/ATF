namespace ATF;

public sealed record Found(string Path, long Size, long Ticks, ParsedName Name, List<Sub> Subs);
public sealed class FolderScan
{
    public List<Found> Videos { get; } = new();
    public int Skipped { get; set; }
    public int SubCount { get; set; }
    public List<string> Warnings { get; } = new();
    public bool Complete { get; set; } = true;
    internal bool Unavailable { get; set; }
    internal HashSet<string> Deferred { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal HashSet<string> Artwork { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Read-only directory discovery. No writes, deletes, launches, or network lookups.</summary>
public sealed class Scanner
{
    static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
    internal static readonly string[] ArtExtensions={".jpg",".jpeg",".png",".webp",".avif"};
    sealed record SubtitleFile(string Path,string Stem,ParsedName Info);
    static string Parent(string path) => Path.GetDirectoryName(path)??"";
    static string Stem(string file) => Path.GetFileNameWithoutExtension(file);
    static string SubBase(string file)
    {
        var d=Parent(file);
        for(int i=0;i<2 && MediaNames.IsSubtitleFolder(Path.GetFileName(d));i++) d=Parent(d);
        return d;
    }
    static bool CloseTitle(string a,string b)
    {
        if(a==b) return a.Length>0;
        if(Math.Min(a.Length,b.Length)<7 || Math.Abs(a.Length-b.Length)>1)return false;
        if(a.Length>b.Length) (a,b)=(b,a);
        int i=0,j=0,errors=0;
        while(i<a.Length&&j<b.Length){
            if(a[i]==b[j]){i++;j++;continue;}
            if(++errors>1)return false;
            if(a.Length==b.Length)i++;
            j++;
        }
        return errors+(b.Length-j)+(a.Length-i)<=1;
    }
    static int Rank(Found v, SubtitleFile s, int titles)
    {
        var stem=Stem(v.Path);
        if(Paths.Equals(stem,Stem(s.Path)))return 5;
        if(Paths.Equals(stem,s.Stem))return 4;
        if(v.Name.Season!=s.Info.Season||v.Name.Number!=s.Info.Number)return 0;
        if(v.Name.Year!=null&&s.Info.Year!=null&&v.Name.Year!=s.Info.Year)return 0;
        var a=v.Name.MatchKey;
        var b=s.Info.MatchKey;
        if(a.Length>0 && a==b) return 3;
        if(v.Name.Number==null||titles>1)return 0;
        if(CloseTitle(a,b))return 2;
        if(s.Stem.Length<=6&&s.Stem.All(char.IsDigit))return 1;
        return 0;
    }
    static void Attach(FolderScan result,List<SubtitleFile> subtitles,CancellationToken cancel)
    {
        var byDir=subtitles.ToLookup(s=>SubBase(s.Path),Paths);
        var literalDir=subtitles.ToLookup(s=>Parent(s.Path),Paths);
        string[] descriptions={"","同目录集号","近似片名和集号","片名和集号","同名语言后缀","同名"};
        foreach(var group in result.Videos.GroupBy(x=>Parent(x.Path),Paths)){
            cancel.ThrowIfCancellationRequested();
            var all=group.ToList();
            var sameNumber=all.GroupBy(v=>(v.Name.Season,v.Name.Number))
                .ToDictionary(g=>g.Key,g=>g.Select(v=>v.Name.MatchKey).Distinct().Count());
            var candidates=byDir[group.Key].Concat(literalDir[group.Key]).DistinctBy(s=>s.Path,Paths).ToList();
            if(candidates.Count==0)continue;
            var bases=candidates.Where(s=>s.Path.EndsWith(".idx",StringComparison.OrdinalIgnoreCase))
                .Select(s=>Path.ChangeExtension(s.Path,".sub")).ToHashSet(Paths);
            var sorted=candidates.Where(s=>!bases.Contains(s.Path)).OrderBy(s=>s.Path,Paths).ToList();
            var literal=sorted.ToLookup(s=>s.Stem,Paths);
            var byNo=sorted.ToLookup(s=>(s.Info.Season,s.Info.Number));
            foreach(var v in all){
                cancel.ThrowIfCancellationRequested();
                var key=(v.Name.Season,v.Name.Number);
                var matches=literal[Stem(v.Path)].Concat(byNo[key]).DistinctBy(s=>s.Path,Paths)
                    .Select(s=>(Sub:s,Score:Rank(v,s,sameNumber[key])))
                    .Where(m=>m.Score>0).OrderByDescending(m=>m.Score).ThenBy(m=>m.Sub.Path,Paths);
                var ranked=matches.ToList();
                if(ranked.Any(m=>m.Score>=3))ranked.RemoveAll(m=>m.Score<3);
                foreach(var m in ranked){
                    var lang=m.Sub.Info.Language;
                    if(lang=="外挂")lang=MediaNames.Language(Path.GetFileName(Parent(m.Sub.Path)));
                    v.Subs.Add(new(m.Sub.Path,lang,descriptions[m.Score]));
                }
            }
        }
    }
    public FolderScan Scan(MediaRoot root,bool hideExtras=true,CancellationToken cancel=default,bool quiet=false)
    {
        var result=new FolderScan();
        var subs=new List<SubtitleFile>();
        var stack=new Stack<string>();
        var path=Path.GetFullPath(root.Path);
        var visited=new HashSet<string>(Paths);
        if(root.SingleFile && !File.Exists(path) || !root.SingleFile && !Directory.Exists(path)){
            result.Unavailable=true;
            result.Complete=false;
            result.Warnings.Add("位置不可用，保留上次扫描结果。");
            return result;
        }
        stack.Push(root.SingleFile?Parent(path):path);
        while(stack.Count>0){
            cancel.ThrowIfCancellationRequested();
            var folder=stack.Pop();
            if(!visited.Add(folder))continue;
            try{
                foreach(var item in new DirectoryInfo(folder).EnumerateFileSystemInfos()){
                    cancel.ThrowIfCancellationRequested();
                    if((item.Attributes&(FileAttributes.ReparsePoint|FileAttributes.System|FileAttributes.Offline))!=0)continue;
                    if(item is DirectoryInfo d){
                        if(root.SingleFile && !MediaNames.IsSubtitleFolder(d.Name)) continue;
                        if(d.Name.StartsWith('.')||d.Name is "$RECYCLE.BIN" or "System Volume Information")continue;
                        if(hideExtras&&MediaNames.IsExtras(d.Name)){result.Skipped++;continue;}
                        if(root.SingleFile && !Paths.Equals(folder,Parent(path)))continue;
                        stack.Push(d.FullName);continue;
                    }
                    var f=(FileInfo)item;
                    var sub=MediaNames.Subtitles.Contains(f.Extension);
                    if(!sub&&!MediaNames.Videos.Contains(f.Extension)){
                        if(ArtExtensions.Contains(f.Extension,Paths))result.Artwork.Add(f.FullName);
                        // Manual imports see the same download markers without probing every file six times.
                        if(!quiet&&DownloadWatcher.MarkedFile(f.FullName) is {} file)result.Deferred.Add(file);
                        continue;
                    }
                    if(!sub&&root.SingleFile&&!Paths.Equals(path,f.FullName))continue;
                    if(f.Length==0){result.Skipped++;continue;}
                    if(quiet&&!DownloadWatcher.Ready(f.FullName)){
                        // A download only defers this path. Other files can still go offline.
                        result.Skipped++;result.Deferred.Add(f.FullName);continue;
                    }
                    try{
                        var n=MediaNames.Parse(f.FullName,root.Kind);
                    if(hideExtras&&n.Extra&&!root.SingleFile){result.Skipped++;continue;}
                        if(sub)subs.Add(new(f.FullName,MediaNames.WithoutLanguage(Stem(f.FullName)),n));
                        else result.Videos.Add(new(f.FullName,f.Length,f.LastWriteTimeUtc.Ticks,n,new()));
                    }catch(System.Text.RegularExpressions.RegexMatchTimeoutException){result.Skipped++;result.Complete=false;result.Warnings.Add("文件名过长，已跳过。");}
                }
            }catch(Exception ex)when(ex is UnauthorizedAccessException or IOException or System.Security.SecurityException){
                result.Complete=false; result.Warnings.Add("部分目录暂不可读，保留已有文件记录。");
            }
        }
        if(!quiet&&result.Deferred.Count>0){
            result.Skipped+=result.Videos.RemoveAll(v=>result.Deferred.Contains(v.Path));
            result.Skipped+=subs.RemoveAll(s=>result.Deferred.Contains(s.Path));
        }
        result.SubCount=subs.Count;
        result.Videos.Sort((a,b)=>Paths.Compare(a.Path,b.Path));
        Attach(result,subs,cancel);
        return result;
    }
    public static string WorkKey(string kind, string title,int season,int? year)
        => $"{kind}:{MediaNames.Key(title)}:{(kind==Media.Movie?0:season)}:{year}";
    public static void EnsureRoot(Library db,MediaRoot root)
    {
        Media.CheckKind(root.Kind);
        root.Path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root.Path));
        if(root.SingleFile){
            if(!File.Exists(root.Path)||!MediaNames.Videos.Contains(Path.GetExtension(root.Path)))throw new ArgumentException("请选择现有的视频文件。");
        } else if(!Directory.Exists(root.Path))throw new ArgumentException("目录不存在或暂时离线。");
        static bool Covers(MediaRoot x, MediaRoot y) => Paths.Equals(x.Path,y.Path)||(!x.SingleFile && y.Path.StartsWith(Path.EndsInDirectorySeparator(x.Path)?x.Path:x.Path+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase));
        foreach(var existing in db.Roots)
            if(Covers(existing,root)||Covers(root,existing))throw new ArgumentException("此位置与已有媒体目录重叠。请先移除重复目录。");
        db.Roots.Add(root);
    }
    public CheckResult Refresh(Library db, IEnumerable<string>? only=null,CancellationToken cancel=default,bool quiet=false)
        =>Merge(db,only,root=>Scan(root,db.Settings.HideExtras,cancel,quiet),cancel);
    internal static CheckResult Merge(Library db,IEnumerable<string>? only,Func<MediaRoot,FolderScan> scanned,CancellationToken cancel)
    {
        int created=0,videos=0,subs=0,skipped=0,missing=0;
        var warnings=new List<string>();
        if(db.Settings.FetchMetadata)foreach(var work in db.Works)AbsoluteEpisodes.Repair(work);
        var existing=db.Works.SelectMany(w=>w.Files).ToDictionary(v=>v.Path,Paths);
        var owners=db.Works.SelectMany(w=>w.Files.Select(v=>(v,w))).ToDictionary(t=>t.v,t=>t.w);
        var works=db.Works.Where(w=>w.Key.Length>0).GroupBy(x=>x.Key).ToDictionary(g=>g.Key,g=>g.First());
        foreach(var work in db.Works)foreach(var key in work.MatchKeys)works.TryAdd(key,work);
        // Exact title matches take precedence. Use a unique, season-specific provider alias only
        // as a fallback. Never fold a movie, a different year, or multiple possible shows together.
        var aliases=db.Works.Where(w=>w.Kind==Media.Anime&&w.BangumiId>0&&w.Source=="bgm")
            .SelectMany(w=>w.SearchNames.Select(n=>MediaNames.SeasonTitleKey(n.Text,w.Season))
                .Where(k=>k.Length>=3).Distinct().Select(k=>(w,k)))
            .ToLookup(x=>(x.w.Season,x.k),x=>x.w);
        var excluded=new HashSet<string>(db.Excluded,Paths);
        var selected=only?.ToHashSet();
        foreach(var root in db.Roots.Where(r=>selected==null||selected.Contains(r.Id))){
            cancel.ThrowIfCancellationRequested();
            var r=scanned(root);
            root.Unavailable=r.Unavailable;
            root.Error=string.Join(" ",r.Warnings.Distinct().Take(3));
            if(root.Error!="")warnings.Add(root.Error);
            var seen=new HashSet<string>(Paths);
            int used=0;
            foreach(var found in r.Videos){
                if(!seen.Add(found.Path)||excluded.Contains(found.Path))continue;
                existing.TryGetValue(found.Path,out var v);
                var n=root.Kind==Media.Anime&&(db.Settings.FetchMetadata||v?.AbsoluteNumber!=null)
                    ?AbsoluteEpisodes.Relative(found.Name):found.Name;
                if(v!=null&&n.SubjectId!=null&&owners[v].BangumiId!=n.SubjectId&&owners[v].Query!=n.Title)n=found.Name;
                if(v==null){
                    var key=WorkKey(root.Kind,n.Title,n.Season,n.Year);
                    // Older libraries may still carry a pre-edit key from another category or season.
                    if(!works.TryGetValue(key,out var w)||w.Kind!=root.Kind||root.Kind!=Media.Movie&&w.Season!=n.Season){
                        var candidates=db.Works.Where(x=>x.Kind==root.Kind&&x.Season==n.Season&&
                            (!x.Year.HasValue||!n.Year.HasValue||x.Year==n.Year)&&
                            (MediaNames.Key(x.Query)==n.MatchKey||MediaNames.Key(x.Original)==n.MatchKey||
                             MediaNames.Key(x.Title)==n.MatchKey)).Take(2).ToList();
                        if(candidates.Count==0&&root.Kind==Media.Anime)
                            candidates=aliases[(n.Season,n.MatchKey)].Where(x=>!x.Year.HasValue||!n.Year.HasValue||x.Year==n.Year)
                                .Take(2).ToList();
                        if(candidates.Count==1)w=candidates[0];
                        else{
                            w=new Work {Kind=root.Kind,Query=n.Title,Title=n.Title,Year=n.Year,Season=n.Season,Key=key};
                            db.Works.Add(w);
                            created++;
                        }
                        works[key]=w;
                    }
                    v=new Video{Root=root.Id,Path=found.Path,Number=n.Number,Caption=MediaNames.ExtraCaption(found.Path)};
                    w.Files.Add(v);
                    existing[found.Path]=v;owners[v]=w;
                }
                if(v.Size!=found.Size||v.Modified!=found.Ticks){v.Duration="";v.Tracks="";}
                if(v.Size!=0&&v.Size!=found.Size){
                    v.PositionMs=v.DurationMs=0;v.Coverage.Clear();
                    v.Duration="";v.Tracks="";
                }
                v.Missing=false;v.Size=found.Size;v.Modified=found.Ticks;
                AbsoluteEpisodes.SetNumber(v,n);
                v.Quality=n.Quality;
                var retained=v.Subs.Where(s=>r.Deferred.Contains(s.Path)||s.Match=="手动"&&File.Exists(s.Path));
                v.Subs=retained.Concat(found.Subs).DistinctBy(s=>s.Path,Paths).ToList();
                if(v.SelectedSub!=""&&v.SelectedSub!="off"&&!v.Subs.Any(s=>Paths.Equals(s.Path,v.SelectedSub)))v.SelectedSub="";
                videos++;used++;subs+=v.Subs.Count;
            }
            if(r.Complete){
                foreach(var file in existing.Values.Where(v=>v.Root==root.Id&&!seen.Contains(v.Path)&&!r.Deferred.Contains(v.Path))){
                    file.Missing=true;missing++;
                }
                root.LastScan=DateTimeOffset.UtcNow;root.VideoCount=used;root.SubCount=r.SubCount;root.Skipped=r.Skipped;
            }
            skipped+=r.Skipped;
        }
        foreach(var w in db.Works) w.Files=w.Files.OrderBy(v=>v.Number??decimal.MaxValue).ThenBy(v=>v.Path,Paths).ToList();
        return new(created,videos,subs,missing,skipped,warnings.Distinct().ToList());
    }
}
