namespace ATF;

public sealed record ProgressEvent(string Step,int Current,int Total,string Title)
{
    public PremiereMonth? Preview { get; init; }
}
public sealed record RefreshReport(int Updated,int Synced,int Pending,string[] Messages);
public sealed partial class Catalog
{
    public readonly LibraryStore Store;
    public readonly Providers Online;
    public readonly ImageCache Art;
    public readonly ISecrets Secrets;
    public readonly LibraryBackups Backups;
    public Catalog(LibraryStore store,Providers online,ImageCache art,ISecrets secrets)
    {
        Store=store;Online=online;Art=art;Secrets=secrets;Backups=new(store,art);
        Online.Network.Select(store.ReadSettings().BangumiMirror);
        Art.Network=Online.Network;
    }
    readonly object scanGate=new();
    public CheckResult Scan(IEnumerable<MediaRoot>? roots,CancellationToken ct,bool? autoMatch=null,string? watchRoot=null,
        bool quiet=false,IProgress<ProgressEvent>? progress=null)
    {
        bool Watching(Library lib)=>watchRoot==null||lib.Settings.WatchFolders&&lib.Roots.Any(r=>r.Id==watchRoot&&!r.SingleFile);
        static (string,string,string,bool) Identity(MediaRoot r)=>(r.Id,r.Path,r.Kind,r.SingleFile);
        // Serialize only scans. Playback and edits remain available while a slow disk is enumerated.
        lock(scanGate){
            ct.ThrowIfCancellationRequested();
            var plan=Store.ScanPlan();
            if(!Watching(plan))return new(0,0,0,0,0,new());
            var original=plan.Roots.Select(Identity).ToArray();
            var add=roots?.ToList();
            if(add!=null)foreach(var r in add)Scanner.EnsureRoot(plan,r);
            var selected=watchRoot==null?add??plan.Roots:plan.Roots.Where(r=>r.Id==watchRoot).ToList();
            var scanner=new Scanner();
            var scans=new Dictionary<string,FolderScan>();
            var pictures=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var root in selected){
                ct.ThrowIfCancellationRequested();
                progress?.Report(new("scan",scans.Count+1,selected.Count,Path.GetFileName(root.Path)));
                var result=scanner.Scan(root,plan.Settings.HideExtras,ct,quiet);
                scans.Add(root.Id,result);pictures.UnionWith(result.Artwork);
            }
            ct.ThrowIfCancellationRequested();
            return Store.Change(db=>{
                if(!Watching(db))return new CheckResult(0,0,0,0,0,new());
                if(!db.Roots.Select(Identity).SequenceEqual(original)||db.Settings.HideExtras!=plan.Settings.HideExtras)
                    throw new InvalidOperationException("扫描期间媒体位置或过滤设置已变化，请重新扫描。");
                if(autoMatch.HasValue&&db.Settings.FetchMetadata==plan.Settings.FetchMetadata)db.Settings.FetchMetadata=autoMatch.Value;
                if(add!=null)db.Roots.AddRange(add);
                var idsBefore=db.Works.Select(w=>w.Id).ToHashSet();
                var withFiles=db.Works.Where(w=>w.Files.Count>0).Select(w=>w.Id).ToHashSet();
                var result=Scanner.Merge(db,scans.Keys,r=>scans[r.Id],ct);
                if(db.Settings.FetchMetadata)AnimeIndex.Link(db);
                foreach(var w in db.Works.Where(w=>!withFiles.Contains(w.Id)&&w.Files.Count>0))
                    QueueNewAnime(db,w);
                if(pictures.Count>0)LocalCovers(db,pictures,ct);
                ct.ThrowIfCancellationRequested();
                return result with{Created=db.Works.Count(w=>!idsBefore.Contains(w.Id))};
            });
        }
    }
    void LocalCovers(Library db,HashSet<string> pictures,CancellationToken token)
    {
        var unique=db.Works.SelectMany(w=>w.Files.Select(v=>(Dir:Path.GetDirectoryName(v.Path)!,w.Id))).Distinct()
            .GroupBy(x=>x.Dir,StringComparer.OrdinalIgnoreCase).Where(g=>g.Select(x=>x.Id).Distinct().Count()==1)
            .Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var w in db.Works.Where(w=>w.Files.Count!=0)){
            token.ThrowIfCancellationRequested();
            var v=w.Files.FirstOrDefault(f=>!f.Missing);if(v==null)continue;
            var dir=Path.GetDirectoryName(v.Path)!;
            foreach(var role in new[]{"poster","backdrop","logo"}){
                if(!w.CanUpdate(role))continue;
                if((role switch{"poster"=>w.Poster,"backdrop"=>w.Backdrop,_=>w.Logo}).Length>0)continue;
                string stem=role=="backdrop"?"fanart":role;
                var bases=new List<string>{Path.GetFileNameWithoutExtension(v.Path)+"-"+stem};
                if(unique.Contains(dir))bases.Add(stem);
                var file=bases.SelectMany(b=>Scanner.ArtExtensions.Select(ext=>Path.Combine(dir,b+ext))).FirstOrDefault(pictures.Contains);
                if(file!=null&&pictures.TryGetValue(file,out var actualPath))try{
                    LibraryActions.SetImage(w,role,Art.Import(actualPath),true);
                    if(role=="backdrop")w.ApprovedBackdrop="hidden";
                }
                    catch(Exception ex)when(ex is UnauthorizedAccessException or IOException or InvalidDataException){}
            }
        }
    }
    public static void Apply(Work w,Meta m,bool confirmed,bool imagesOnly=false)
    {
        if(m.Id<=0)throw new InvalidDataException("无效的作品编号。");
        if(!imagesOnly){
            bool changed=w.Source!=m.Source||w.SourceId!=m.Id;
            w.UsesTvFallback=false;w.AlternateTvId=null;
            if(!confirmed&&changed&&w.SourceId!=0)throw new InvalidOperationException("作品关联已经改变，请重新确认。");
            if(changed){
                w.PendingFinish="";w.Premiere=null;w.ProvisionalTotal=false;
                if(m.Source!="bgm"||w.BangumiId!=null&&w.BangumiId!=m.Id||
                   w.PendingBangumi is {Subject:>0} pending&&pending.Subject!=m.Id)
                    w.PendingBangumi=null;
                w.BangumiMatched=false;w.LastDetailCheck=null;
                w.Confirmed=false;w.Episodes.Clear();w.Pictures.Clear();w.SearchNames.Clear();
                w.ArtLinks.Clear();w.IgnoredArtSources.Clear();w.Platform="";
                w.Account="";w.LastSync=null;w.CloudProgress=0;w.Fetched=null;
                foreach(var v in w.Files)v.ProgressDirty=false;
                if(w.CanUpdate("poster"))w.Poster="";
                if(w.CanUpdate("backdrop"))w.Backdrop="";
                if(w.CanUpdate("logo"))w.Logo="";
                if(w.CanUpdate("summary"))w.Summary="";
                if(w.CanUpdate("credits"))w.Credits="";
                if(w.CanUpdate("tags"))w.Tags="";
                if(w.CanUpdate("total"))w.Total=0;
            }
            if(w.CanUpdate("title")&&m.Title!="")w.Title=m.Title;
            if(m.Type!="")w.Platform=m.Type;
            if(m.SearchNames.Count>0)w.SearchNames=m.SearchNames.Concat(w.SearchNames)
                .DistinctBy(x=>x.Text,StringComparer.OrdinalIgnoreCase).Take(32).ToList();
            if(w.CanUpdate("original")&&(m.Original!=""||changed))w.Original=m.Original;
            if(w.CanUpdate("summary")&&m.Summary!="")w.Summary=m.Summary;
            if(w.CanUpdate("tags")&&m.Tags!="")w.Tags=m.Tags;
            if(w.CanUpdate("credits")&&m.Credits!="")w.Credits=m.Credits;
            if(w.CanUpdate("year")&&m.Year.HasValue)w.Year=m.Year;
            if(w.CanUpdate("total")&&(!m.ProvisionalTotal||!m.EpisodesIncomplete||w.Total==0)){
                if(m.Total>0){w.Total=m.Total;w.ProvisionalTotal=m.ProvisionalTotal;}
                else if(m.ProvisionalTotal)w.ProvisionalTotal=true;
            }
            if(m.Premiere!=null)w.Premiere=m.Premiere;
            if(m.Episodes.Count>0&&(!m.EpisodesIncomplete||w.Episodes.Count==0))w.Episodes=m.Episodes;
            if(w.PendingFinish!=""&&!w.Files.Any(f=>f.Id==w.PendingFinish&&Viewing.IsFinal(w,f)))w.PendingFinish="";
            w.Source=m.Source;w.SourceId=m.Id;w.BangumiId=m.Source=="bgm"?m.Id:null;
            if(changed||m.Rating.HasValue)w.Rating=m.Rating;
            w.Confirmed|=confirmed;w.MatchNote="";w.LastAttempt=w.Fetched=DateTimeOffset.UtcNow;
            // A reachable subject and a failed episodes page are separate outcomes.
            // Keep known dates and allow a new attempt after the usual retry interval.
            if(m.EpisodesIncomplete)w.Fetched=null;
        }
        w.Pictures=m.Pictures.Concat(w.Pictures).DistinctBy(p=>(p.Role,p.Url)).Take(80).ToList();
        foreach(var role in new[]{"poster","backdrop","logo"}){
            var p=m.Pictures.FirstOrDefault(pic=>pic.Role==role);
            // A wide subject cover can fill a gap, but must not replace an existing backdrop.
            if(role=="backdrop"&&p?.Source=="bgm"&&w.Backdrop!="")continue;
            if(!imagesOnly&&role=="backdrop"&&p?.Source is "tmdbTv" or "maze"&&
               w.Pictures.Any(x=>x.Role==role&&x.Url==w.Backdrop&&x.Source=="kitsu"))continue;
            if(p!=null&&w.CanUpdate(role)){
                if(ActiveImage(w,role).StartsWith(ImageCache.LocalUrl,StringComparison.Ordinal)&&ImageCache.Trusted(p.Url))continue;
                LibraryActions.SetImage(w,role,p.Url,false);
            }
        }
    }
    // Keep network and decode work out of Store.Change. Filter the same
    // original that would be installed, with a bounded number of fallbacks.
    async Task<Picture?> AutomaticBackdrop(IEnumerable<Picture> pictures,bool filter,CancellationToken ct)
    {
        Picture? fallback=null;
        filter&=Art.Inspector!=null;
        int failures=0,attempts=0;
        foreach(var p in pictures.DistinctBy(x=>ImageCache.CheckKey(ImageCache.FullBackdrop(x.Url)))){
            ct.ThrowIfCancellationRequested();
            var source=ImageCache.FullBackdrop(p.Url);
            bool remote=ImageCache.Trusted(source);
            int width=remote?p.Width:0,height=remote?p.Height:0;
            if(filter&&Art.CachedQuality(source,width,height) is {State:not "normal"})continue;
            if(++attempts>5)break;
            var url=remote?await Art.PreferLocal(source,ct):source;
            ct.ThrowIfCancellationRequested();
            if(!Art.IsStored(url)){
                if(remote&&!filter)fallback??=p with {Url=source};
                if(remote&&++failures>=2)break;
                continue;
            }
            var actual=Art.Dimensions(url);
            if(p.Source=="kitsu"&&!SuitableBackdrop("kitsu",actual.Width,actual.Height))continue;
            if(filter&&(await Art.CheckBackdrop(url,width,height,ct)).State!="normal")continue;
            return actual.Width>0?p with {Url=url,Width=actual.Width,Height=actual.Height}:p with {Url=url};
        }
        return fallback;
    }
    async Task<Meta> Cache(Meta original,bool filter,CancellationToken ct)
    {
        var m=Json.Clone(original);
        var wide=m.Pictures.Where(p=>p.Role=="backdrop").ToList();
        var backdrop=AutomaticBackdrop(wide,filter,ct);
        var top=m.Pictures.Where(p=>p.Role!="backdrop").GroupBy(p=>p.Role).Select(g=>g.First()).ToList();
        async Task<Picture> Prioritize(Picture p)
        {
            var url=await Art.PreferLocal(p.Url,ct);
            if(p.Role=="poster"&&m.Source=="bgm"&&OriginLabel(p.Url)=="bgm"&&Art.IsStored(url)){
                var (width,height)=Art.Dimensions(url);
                return p with {Url=url,Source="bgm",Width=width,Height=height};
            }
            if(!url.StartsWith(ImageCache.LocalUrl,StringComparison.Ordinal)&&p.Language==""&&p.Role!="logo"){
                var next=m.Pictures.FirstOrDefault(x=>x.Role==p.Role&&x.Url!=p.Url);
                if(next!=null){
                    var alternative=await Art.PreferLocal(next.Url,ct);
                    if(alternative.StartsWith(ImageCache.LocalUrl,StringComparison.Ordinal))return next with {Url=alternative};
                }
            }
            return p with {Url=url};
        }
        var other=Task.WhenAll(top.Select(Prioritize));
        await Task.WhenAll(other,backdrop);
        var cached=await other;
        var choice=await backdrop;
        if(choice!=null){
            var key=ImageCache.CheckKey(choice.Url);
            m.Pictures.RemoveAll(p=>p.Role=="backdrop"&&ImageCache.CheckKey(ImageCache.FullBackdrop(p.Url))==key);
            m.Pictures.Insert(0,choice);
        }else m.Pictures.RemoveAll(p=>p.Role=="backdrop");
        foreach(var p in cached.Where(p=>p.Url!="")){
            var i=m.Pictures.FindIndex(pic=>pic.Role==p.Role);
            if(p.Source=="bgm"||p.Width==m.Pictures[i].Width&&p.Height==m.Pictures[i].Height)m.Pictures[i]=p;
            else m.Pictures.Insert(i,p);
        }
        m.Pictures=m.Pictures.DistinctBy(p=>p.Url).ToList();
        if(!m.Pictures.Any(p=>p.Role=="backdrop")&&
            m.Pictures.FirstOrDefault(p=>p.Source=="bgm"&&p.Role=="poster") is {} visual&&
            ImageCache.WideEnough(visual.Width,visual.Height)&&
            (!filter||Art.Inspector==null||(await Art.CheckBackdrop(visual.Url,visual.Width,visual.Height,ct)).State=="normal"))
            m.Pictures.Add(visual with {Role="backdrop"});
        return m;
    }
    // Supplement only the artwork. Provider IDs, episode IDs and the user's
    // collection continue to belong to the primary match.
    async Task<List<ArtworkLink>> Supplement(Meta m,Work before,Settings settings,CancellationToken ct)
    {
        if(m.Source!="bgm"||before.Kind!=Media.Anime)return new();
        bool same=before.Source==m.Source&&before.SourceId==m.Id;
        var draft=new Work{Kind=before.Kind,Source=m.Source,SourceId=m.Id,BangumiId=m.Id,Year=m.Year,Season=before.Season,
            Platform=m.Type,Premiere=m.Premiere,SearchNames=m.SearchNames,ArtLinks=same?before.ArtLinks.ToList():new(),
            IgnoredArtSources=same?before.IgnoredArtSources.ToList():new()};
        int existing=draft.ArtLinks.Count;
        bool automatic=settings.FetchMetadata&&m.Year!=null&&ArtTitles.Format(m)!=""&&
            (!same||before.Backdrop=="")&&before.CanUpdate("backdrop");
        if(Online.Has("tmdb")){
            var sources=Targets(draft,m,false,true).Where(s=>Family(s)=="tmdb");
            if(automatic)await Discover(draft,m,sources,new(),new(),ct);
            var tmdb=ArtworkSources(draft).FirstOrDefault(s=>Family(s.Source)=="tmdb");
            if(tmdb!=null){
                try{
                    var art=await Online.Details(tmdb.Source,tmdb.SourceId,tmdb.Season,ct);
                    m.Pictures=m.Pictures.Concat(art.Pictures.Select(p=>p with{Source=tmdb.Source})).DistinctBy(p=>p.Url).ToList();
                }catch(ProviderException){/* Primary metadata remains usable. */}
            }
        }
        // TMDB TV backdrops belong to the whole show. Prefer an entry-specific
        // image for a season or cour, retaining the series images as fallbacks.
        bool seasonal=ArtTitles.Format(m) is "tv" or "web";
        if(settings.KitsuArtwork&&settings.FetchMetadata&&!draft.IgnoredArtSources.Contains("kitsu")&&
           (m.Backdrop==""||seasonal)&&before.CanUpdate("backdrop")&&(!same||before.Backdrop==""||seasonal&&SeriesDefault(before))){
            try{
                Meta? entry=null;
                var row=KitsuIndex(draft);
                if(automatic&&row==null&&m.Backdrop=="")await Discover(draft,m,new[]{"kitsu"},new(),new(),ct);
                var kitsu=ArtworkSources(draft).FirstOrDefault(s=>s.Source=="kitsu");
                if(kitsu!=null)entry=await Online.ArtIdentity(kitsu.Source,kitsu.SourceId,ct);
                else if(seasonal&&row!=null&&await Online.KitsuByIndex(row,ct,m.Premiere) is {} mapped){
                    entry=mapped.Entry;
                    draft.ArtLinks.Add(LinkOf(entry,draft.Season));
                }
                if(entry!=null){
                    var images=entry.Pictures.Where(p=>p.Role=="backdrop"||m.Poster=="").Select(p=>p with{Source="kitsu"});
                    m.Pictures.InsertRange(0,images);
                }
            }catch(ProviderException){/* Try again on a later refresh. */}
        }
        // A gallery may carry a background even when the localized details
        // endpoint has none. Only consult positively linked sources, never
        // arbitrary search candidates or episode stills.
        if(settings.FetchMetadata&&before.CanUpdate("backdrop")&&(!same||before.Backdrop=="")&&m.Backdrop==""){
            foreach(var target in ArtworkSources(draft).Where(x=>x.Source=="maze"||Family(x.Source)=="tmdb"&&Online.Has("tmdb"))){
                try{
                    var page=await Online.Images(target,false,ct);
                    var best=BackdropCandidates(page.Options).Where(p=>!settings.FilterSoftBackdrops||
                        Art.CachedQuality(p.Url,p.Width,p.Height) is null or {State:"normal"}).Take(5).ToArray();
                    if(best.Length==0)continue;
                    m.Pictures.AddRange(best.Select(p=>new Picture("backdrop",p.Url,p.Language,p.Width,p.Height){Source=target.Source}));
                    break;
                }catch(ProviderException){/* A gallery failure must not discard the primary details. */}
            }
        }
        return draft.ArtLinks.Skip(existing).ToList();
    }
    public Task Match(string id,string source,long sourceId,bool confirmed,bool artOnly,CancellationToken ct)
        =>Match(id,source,sourceId,confirmed,artOnly,ct,null);
    static bool SameSearch(Work start,Work live)=>SameAnchor(start,live)&&
        (start.Query,start.Year,start.Manual)==(live.Query,live.Year,live.Manual);
    async Task Match(string id,string source,long sourceId,bool confirmed,bool artOnly,CancellationToken ct,Work? search)
    {
        var snapshot=Store.Read();var before=snapshot.Get(id);
        // Automatic matching can spend several seconds in Search before reaching Details.
        if(search!=null&&(!snapshot.Settings.FetchMetadata||!SameSearch(search,before)))
            throw new InvalidOperationException("作品或自动匹配设置已更改，已跳过旧搜索结果。");
        if(!artOnly&&source=="bgm"&&before.Kind!=Media.Anime)throw new ArgumentException("仅动漫可绑定 Bangumi 账户条目。");
        if(before.Locked.Contains("all"))throw new InvalidOperationException("请先解除整部作品的资料锁定。");
        bool local=false;
        Meta m;
        try{
            m=await Online.Details(source,sourceId,before.Season,ct);
        }catch(ProviderException)when(confirmed&&!artOnly&&source=="bgm"&&AnimeIndex.Get(sourceId)!=null){
            m=AnimeIndex.Get(sourceId)!.Metadata();local=true;
        }
        if(!artOnly&&source=="bgm"&&before.Files.Count>0&&m.Episodes.Count>0&&
           before.Files.Any(f=>f.Number!=null)&&!before.Files.Any(v=>m.Episodes.Any(e=>e.Number==v.Number))&&!confirmed)
            throw new ProviderException("分集编号与本地文件不符，请确认季和条目。",409);
        if(search!=null&&!Store.ReadSettings().FetchMetadata)throw new InvalidOperationException("已关闭自动匹配。");
        var links=artOnly?new List<ArtworkLink>():await Supplement(m,before,snapshot.Settings,ct);
        m=await Cache(m,snapshot.Settings.FilterSoftBackdrops,ct);
        ct.ThrowIfCancellationRequested();
        Store.Update(db=>{
            var w=db.Get(id);
            if(!SameAnchor(before,w)||w.Locked.Contains("all")||
                search!=null&&(!db.Settings.FetchMetadata||!SameSearch(search,w)))
                throw new InvalidOperationException("条目已被更改，请刷新后再试。");
            if(!snapshot.Settings.FilterSoftBackdrops&&db.Settings.FilterSoftBackdrops)
                m.Pictures.RemoveAll(p=>p.Role=="backdrop");
            if(!artOnly&&(!db.Settings.KitsuArtwork||!db.Settings.FetchMetadata)){
                m.Pictures.RemoveAll(p=>p.Source=="kitsu");
                links.RemoveAll(link=>link.Target.Source=="kitsu");
            }
            if(!artOnly&&(!w.IgnoredArtSources.SequenceEqual(before.IgnoredArtSources)||
               !w.ArtLinks.Select(x=>x.Target).SequenceEqual(before.ArtLinks.Select(x=>x.Target)))){
                // A concurrent gallery selection takes precedence over this old fetch.
                m.Pictures.RemoveAll(p=>p.Source is "tmdbMovie" or "tmdbTv" or "kitsu");
                links.Clear();
            }
            Apply(w,m,confirmed,artOnly);
            if(!artOnly&&!local)w.LastDetailCheck=DateTimeOffset.UtcNow;
            w.ArtLinks.AddRange(links);
            if(!artOnly&&source=="bgm"&&before.SourceId==0&&!confirmed)w.BangumiMatched=true;
            if(local){w.Fetched=null;w.MatchNote="已绑定本地索引，网络恢复后可重新获取简介与图片";}
        });
    }
    public static Meta? Best(Work w,IEnumerable<Meta> results)
    {
        var query=Canonical(w.Query);if(query==""||w.Kind==Media.Anime&&w.Season>1)return null;
        var matches=results.Where(m=>(Canonical(m.Title)==query||Canonical(m.Original)==query)
            &&(!w.Year.HasValue||m.Year==w.Year)).Take(2).ToList();
        if(matches.Count!=1)return null;
        var hit=matches[0];
        if(w.Kind!=Media.Movie&&hit.Total>0&&w.Files.Any(f=>f.Number>hit.Total))return null;
        return hit;
    }
    internal static bool MissingDetails(Work w)=>w.Source=="bgm"&&w.SourceId>0&&(
        w.Fetched==null||w.Rating==null||
        w.CanUpdate("poster")&&(w.Poster==""||ImageCache.Trusted(w.Poster))||
        w.CanUpdate("backdrop")&&(w.Backdrop==""||ImageCache.Trusted(w.Backdrop)));
    public async Task<RefreshReport> Refresh(bool force,IProgress<ProgressEvent>? progress,CancellationToken ct,bool gapsOnly=false,bool incremental=false)
    {
        var initial=Store.Read();
        var now=DateTimeOffset.UtcNow;
        if(initial.Settings.FetchMetadata&&initial.Works.Any(w=>w.SourceId==0&&w.Kind==Media.Anime&&w.Files.Any(v=>v.Number>50))){
            Store.Update(db=>AnimeIndex.Link(db));
            initial=Store.Read();
        }
        bool Due(Work w){
            if(!initial.Settings.FetchMetadata||w.Locked.Contains("all")||w.Manual&&w.SourceId==0)return false;
            if(incremental&&!force&&(w.Fetched.HasValue||!w.Files.Any(f=>!f.Missing)))return false;
            var missing=MissingDetails(w);
            if(gapsOnly&&!missing)return false;
            if(force||missing&&w.LastDetailCheck==null&&w.Fetched!=null)return true;
            if(now-w.LastAttempt<TimeSpan.FromMinutes(30))return false;
            return !w.Fetched.HasValue||now-w.Fetched>TimeSpan.FromDays(3)||
                missing&&now-w.LastDetailCheck>TimeSpan.FromHours(6);
        }
        var todo=initial.Works.Where(Due).OrderByDescending(MissingDetails).ToList();
        var warnings=new HashSet<string>();
        var paused=new HashSet<string>();
        int updated=0,synced=0,i=0;
        foreach(var w in todo){
            ct.ThrowIfCancellationRequested();
            if(!Store.ReadSettings().FetchMetadata)break;
            int before=updated;
            progress?.Report(new("metadata",++i,todo.Count,w.Title));
            string source=w.SourceId!=0?w.Source:w.Kind switch {Media.Anime=>"bgm",Media.Tv=>Online.Has("tmdb")?"tmdbTv":"maze",_=>"tmdbMovie"};
            // Never submit a list of titles derived from local files to a third party.
            if(source=="bgm"&&Online.UsingMirror)continue;
            if(source.StartsWith("tmdb")&&!Online.Has("tmdb")){warnings.Add("电影及 TMDB 资料需要在设置中填写读取令牌。");continue;}
            if(paused.Contains(source)&&source!="bgm")continue;
            try{
                if(paused.Contains(source))throw new ProviderException("Bangumi 暂不可用，已保留本地资料。");
                long sourceId=w.SourceId;
                if(sourceId==0){
                    Meta? candidate;
                    if(w.Kind==Media.Anime&&w.Files.Any(f=>f.Number>50)){
                        // Long-running single-subject series can legitimately exceed 50.
                        // Require a unique, exact indexed title and verified episode count.
                        var row=AnimeIndex.Exact(w);
                        if(row==null)continue;
                        candidate=await Online.Details("bgm",row.Id,w.Season,ct,preview:true);
                        if(candidate.Total<=0||w.Files.Any(v=>v.Number>candidate.Total)){
                            MarkPending(w,"连续集号可能跨季，请确认条目");continue;
                        }
                    }else candidate=Best(w,await Online.Search(source,w.Query,w.Season,ct,false));
                    if(candidate==null){MarkPending(w,"没有唯一匹配，请手动选择");continue;}
                    sourceId=candidate.Id;
                }
                await Match(w.Id,source,sourceId,false,false,ct,w);updated++;
                if(source=="bgm"&&!paused.Contains("maze")){
                    var saved=Store.Read().Get(w.Id);
                    if(saved.Backdrop==""&&saved.CanUpdate("backdrop")&&saved.AlternateTvId==null)
                        try{await FillAlternate(saved,false,ct);}catch(ProviderException fail){if(fail.Status is 0 or 429 or >=500)paused.Add("maze");}
                }
            }catch(ProviderException ex){
                MarkPending(w,ex.Message);warnings.Add(ex.Message);
                if(ex.Status is 0 or 401 or 403 or 429 or >=500)paused.Add(source);
                if(source=="bgm"&&ex.Status!=409&&w.BangumiId!=null&&!paused.Contains("maze")&&
                    (w.Poster==""||w.Backdrop==""||w.Summary=="")){
                    try{if(await FillAlternate(w,true,ct))updated++;}
                    catch(ProviderException fail){if(fail.Status is 0 or 429 or >=500)paused.Add("maze");}
                }
            }catch(Exception ex)when(ex is ArgumentException or InvalidOperationException){warnings.Add("有条目已变化，已跳过。");}
            if(source=="bgm"&&initial.Settings.KitsuArtwork&&!paused.Contains("kitsu")){
                var saved=Store.Read().Works.Find(x=>x.Id==w.Id);
                try{
                    if(saved!=null&&await FillKitsu(saved,ct)&&updated==before)updated++;
                }catch(ProviderException fail){if(fail.Status is 0 or 403 or 429 or >=500)paused.Add("kitsu");}
            }
        }
        if(gapsOnly)return new(updated,0,0,warnings.Take(4).ToArray());
        var cloud=await SyncBangumi("",progress,ct);
        synced=cloud.Synced;
        return new(updated,synced,Store.Read().Works.Count(w=>w.MatchNote!=""||w.SourceId==0&&!w.Manual),
            cloud.Messages.Concat(warnings).Distinct().Take(4).ToArray());
    }
    void MarkPending(Work before,string text)
    {
        Store.Update(db=>{
            if(!db.Settings.FetchMetadata)return;
            var w=db.Works.Find(w=>w.Id==before.Id&&SameSearch(before,w)&&!w.Locked.Contains("all"));
            if(w!=null){w.LastAttempt=w.LastDetailCheck=DateTimeOffset.UtcNow;w.MatchNote=text;}
        });
    }
    public async Task<bool> Pull(string id,bool force,CancellationToken ct,string? expectedUser=null,long? expectedSubject=null)
    {
        await bangumiGate.WaitAsync(ct);
        try{return await ReadCollection(id,force,ct,expectedUser,expectedSubject);}
        finally{bangumiGate.Release();}
    }
    static bool SameProgress(Work saved,Work live)
    {
        // Ignore playback clock ticks, but guard edits to the episode mapping or watched state.
        static IEnumerable<(string,decimal?,bool,bool)> Videos(Work w)=>
            w.Files.Select(f=>(f.Id,f.Number,f.Watched,f.ProgressDirty));
        return saved.Source==live.Source&&saved.SourceId==live.SourceId&&Videos(saved).SequenceEqual(Videos(live))&&
            saved.Episodes.Select(e=>(e.Id,e.Number)).SequenceEqual(live.Episodes.Select(e=>(e.Id,e.Number)));
    }
    async Task<bool> ReadCollection(string id,bool force,CancellationToken ct,string? expectedUser,long? expectedSubject)
    {
        var db=Store.Read();var w=db.Get(id);var user=db.Settings.BangumiUser;
        if(user==""||!w.Confirmed||w.BangumiId==null)throw new InvalidOperationException("请先登录，并确认对应的 Bangumi 条目。");
        if(expectedUser!=null&&(expectedUser!=user||expectedSubject!=w.BangumiId))
            throw new InvalidOperationException("账户或条目已变更，请重新确认读取。");
        var session=force?await Online.BangumiSession(user,ct):null;
        var state=await Online.Pull(w.BangumiId.Value,user,ct);
        if(state==null)return false;
        Dictionary<long,int>? states=null;
        if(w.Episodes.Count>0&&w.Files.Count>0)states=await Online.EpisodeState(w.BangumiId.Value,ct);
        return Store.Change(current=>{
            var live=current.Get(id);
            if(session?.Invoke()==false||current.Settings.BangumiUser!=user||live.BangumiId!=w.BangumiId||
               live.Account!=w.Account||states!=null&&!SameProgress(w,live)||
               (live.Status,live.Score,live.Comment,live.PendingBangumi)!=(w.Status,w.Score,w.Comment,w.PendingBangumi))
                throw new InvalidOperationException("账户、条目或本地内容已变更，已保留本地内容。");
            return Providers.ApplyCloud(live,state,user,states,force);
        });
    }
    // Querying the sync dialog must not apply a full pull over an unsent review.
    async Task<string> Visibility(string id,string user,long subject,bool? change,CancellationToken ct)
    {
        await bangumiGate.WaitAsync(ct);
        try{
            bool Matches(Library db)=>user!=""&&subject>0&&db.Settings.BangumiUser==user&&
                db.Works.Any(w=>w.Id==id&&w.Kind==Media.Anime&&w.BangumiId==subject&&w.Confirmed&&
                    (w.Account==""||w.Account==user)&&(!change.HasValue||w.Status!=0));
            var db=Store.Read();
            if(!Matches(db))throw new InvalidOperationException("请先核对当前账户和 Bangumi 条目。");
            var prior=db.Get(id);
            if(change==false&&db.Settings.BangumiPrivate)throw new InvalidOperationException("请先关闭 Bangumi 私密模式。");
            if(change.HasValue&&prior.PendingBangumi!=null)throw new InvalidOperationException("请等待观看状态同步完成后再更改可见性。");
            var session=await Online.BangumiSession(user,ct);
            bool Current(Library now)=>session()&&Matches(now)&&(!change.HasValue||
                (now.Get(id).PendingBangumi==null&&now.Get(id).Private==prior.Private&&
                 now.Settings.BangumiPrivate==db.Settings.BangumiPrivate));
            var actual=await Online.CollectionVisibility(subject,user,ct);
            if(!Current(Store.Read()))throw new ProviderException("账户或条目已变更，请重新核对。",409);
            if(change is bool desired){
                if(actual==null)throw new ProviderException("云端尚未收藏这部作品。",404);
                if(actual!=desired){
                    await Online.PatchVisibility(subject,desired,()=>Current(Store.Read()),ct);
                    actual=await Online.CollectionVisibility(subject,user,ct);
                    if(actual!=desired)throw new ProviderException("未能确认云端可见性，请在「我的评分」中重新核对。",409);
                }
                Store.Update(now=>{
                    if(!Current(now))throw new ProviderException("账户或条目已变更，请重新核对云端可见性。",409);
                    // Leave independent drafts, status, episode progress and last full sync intact.
                    now.Get(id).Private=desired;
                });
            }
            return actual switch{true=>"private",false=>"public",null=>"none"};
        }finally{bangumiGate.Release();}
    }
    public async Task Push(string id,bool episodes,CancellationToken ct,bool? isPrivate=null,string? expectedUser=null,long? expectedSubject=null,
        (int Status,int Score,string Comment)? expectedReview=null)
    {
        await bangumiGate.WaitAsync(ct);
        try{await SubmitCollection(id,episodes,ct,isPrivate,expectedUser,expectedSubject,expectedReview);}
        finally{bangumiGate.Release();}
    }
    async Task SubmitCollection(string id,bool episodes,CancellationToken ct,bool? isPrivate,string? expectedUser,long? expectedSubject,
        (int Status,int Score,string Comment)? expectedReview)
    {
        var db=Store.Read();var w=db.Get(id);var user=db.Settings.BangumiUser;
        if(w.Status==0)throw new InvalidOperationException("无状态的作品不会提交到 Bangumi。请先选择观看状态。");
        if(user==""||w.Account!=""&&user!=w.Account)throw new InvalidOperationException("当前账号与条目不一致。请先从当前账号读取。");
        if(!w.Confirmed||w.BangumiId==null||w.Kind!=Media.Anime)throw new InvalidOperationException("提交前请先确认 Bangumi 条目。");
        if((expectedUser!=null&&user!=expectedUser)||(expectedSubject!=null&&w.BangumiId!=expectedSubject))
            throw new InvalidOperationException("账户或条目已变更，请重新确认提交。");
        if(expectedReview is {} draft&&(w.Status,w.Score,w.Comment)!=draft)
            throw new InvalidOperationException("观看状态、评分或短评已有变更，请重新确认上传。");
        if(db.Settings.BangumiPrivate&&isPrivate==false)throw new InvalidOperationException("请先关闭 Bangumi 私密模式。");
        var previousPrivate=w.Private;
        w.Private=db.Settings.BangumiPrivate||(isPrivate??w.Private);
        if(w.Private&&episodes)throw new InvalidOperationException("私密收藏不会提交单集动态，请取消勾选分集。");
        var session=await Online.BangumiSession(user,ct);
        bool Current(Library now){
            var entry=now.Works.Find(x=>x.Id==id);
            return session()&&now.Settings.BangumiUser==user&&now.Settings.BangumiPrivate==db.Settings.BangumiPrivate&&
                entry is {Confirmed:true}&&entry.BangumiId==w.BangumiId&&entry.Account==w.Account&&
                (!episodes||SameProgress(w,entry))&&
                (entry.Status,entry.Score,entry.Comment,entry.Private)==(w.Status,w.Score,w.Comment,previousPrivate);
        }
        await Online.Push(w,episodes,ct,()=>Current(Store.Read()));
        var verified=expectedReview.HasValue?await Online.VerifiedReview(w,user,ct):null;
        bool saved=expectedReview.HasValue?verified!=null
            :await Online.CollectionVisibility(w.BangumiId.Value,user,ct)==w.Private;
        if(!saved)
            throw new ProviderException("云端返回的收藏与提交内容不一致，请在「我的评分」中重新核对。",409);
        Store.Update(current=>{
            if(!Current(current))throw new ProviderException("账户、条目或本地内容已变更，请重新核对。",409);
            var live=current.Get(id);
            live.Dirty=false;live.ReviewOnly=false;live.Private=w.Private;
            if(live.PendingBangumi==w.PendingBangumi)live.PendingBangumi=null;
            if(verified!=null)live.CloudProgress=verified.Progress;
            live.LastSync=DateTimeOffset.UtcNow;live.Account=user;
            if(episodes){
                var done=Providers.EpisodeChanges(w);
                foreach(var v in live.Files.Where(v=>v.ProgressDirty))
                    if(w.Files.Any(f=>f.Id==v.Id&&f.Watched==v.Watched&&f.Number==v.Number)&&
                       w.Episodes.Any(e=>e.Number==v.Number&&done.ContainsKey(e.Id)))v.ProgressDirty=false;
            }
        });
    }
    public async Task<int> ImportCollection(CancellationToken ct,IProgress<ProgressEvent>? progress)
    {
        string user=Store.Read().Settings.BangumiUser;
        if(user=="")throw new InvalidOperationException("请先连接 Bangumi 账号。");
        int imported=0;
        var current=await Online.BangumiSession(user,ct);
        for(int offset=0;offset<20000;){
            ct.ThrowIfCancellationRequested();
            if(!current())throw new InvalidOperationException("账号已更换，本次导入已停止。");
            var (entries,received,total)=await Online.CollectionPage(user,offset,ct);
            if(received==0)break;
            imported+=Store.Change(db=>{
                int n=0;
                if(!current()||db.Settings.BangumiUser!=user)throw new InvalidOperationException("账号已更换，本次导入已停止。");
                foreach(var entry in entries){
                    var m=entry.Meta;
                    if(db.Works.Any(w=>w.BangumiId==m.Id))continue;
                    var work=new Work{Kind=Media.Anime,Key="bgm:"+m.Id,Title=m.Title,Query=m.Original!=""?m.Original:m.Title,Manual=true};
                    Apply(work,m,true);Providers.ApplyCloud(work,entry.State,user);
                    // The collection response contains no episode list or background.
                    work.Fetched=work.LastAttempt=null;
                    db.Works.Add(work);n++;
                }
                return n;
            });
            // A page may include unavailable subjects. They still count towards the next offset.
            offset+=received;
            progress?.Report(new("import",offset,Math.Max(0,total),"Bangumi"));
            if(total>=0?offset>=total:received<50)break;
        }
        return imported;
    }
}
