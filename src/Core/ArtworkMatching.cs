namespace ATF;
public sealed partial class Catalog
{
    static string Family(string source)=>source is "tmdbMovie" or "tmdbTv"?"tmdb":source;
    static bool Primary(Work w,string provider)=>Family(provider)==Family(w.Source)&&w.SourceId>0||
        provider=="bgm"&&w.BangumiId is >0;
    static bool SameAnchor(Work a,Work b)=>(a.Kind,a.Source,a.SourceId,a.BangumiId,a.Season)==(b.Kind,b.Source,b.SourceId,b.BangumiId,b.Season);
    // A manually linked picture can identify a local-only work without
    // turning it into a Bangumi collection or changing its metadata source.
    static ArtSource? ArtAnchor(Work w)
    {
        if(w.SourceId>0&&w.Source is "bgm" or "tmdbTv" or "tmdbMovie" or "maze")return new(w.Source,w.SourceId,w.Season);
        if(w.BangumiId is >0)return new("bgm",w.BangumiId.Value,w.Season);
        return w.ArtLinks.FirstOrDefault(l=>l.Manual)?.Target;
    }
    static ArtworkLink LinkOf(Meta m,int season,bool manual=false)=>new(
        new(m.Source,m.Id,m.Source is "maze" or "tmdbTv"?season:1),m.Title,ArtTitles.From(m),manual);
    static List<TitleName> PublicNames(Work w,Meta? anchor=null)
    {
        var names=new List<TitleName>();
        if(anchor!=null)names.AddRange(ArtTitles.From(anchor));
        if(w.BangumiId is >0&&AnimeIndex.Get(w.BangumiId.Value) is {} row){
            names.Add(new(row.Original,"original"));
            names.AddRange(row.English.Select(x=>new TitleName(x,"en")));
            names.AddRange(row.Titles.Take(10).Select(x=>new TitleName(x,"alias")));
        }
        foreach(var link in w.ArtLinks)names.AddRange(link.Names.Take(10));
        names.AddRange(w.SearchNames);
        return ArtTitles.Clean(names);
    }
    async Task<List<Meta>> SearchGroup(string source,string text,int season,CancellationToken ct,bool manual=false)
        =>source=="kitsu"?await Online.SearchKitsu(text,ct):await Online.Search(source,text,season,ct,manual);

    // Link and numeric lookups retain their exact meaning. Only expand a
    // human search when it names the current work, never a different title.
    async Task<List<Meta>> SearchPictures(Work w,string source,string text,CancellationToken ct)
    {
        var query=ArtQuery(w,source,text);
        var hits=await SearchGroup(source,query,w.Season,ct,true);
        if(Providers.ParseLink(text,source)!=null||long.TryParse(text,out _)||Uri.TryCreate(text,UriKind.Absolute,out _))return hits;
        var names=PublicNames(w);
        if(!names.Select(n=>n.Text).Append(w.Title).Append(w.Original).Any(x=>string.Equals(x,text.Trim(),StringComparison.OrdinalIgnoreCase)))return hits;
        if(hits.Count>0&&source is "maze" or "kitsu"&&query!=text)return hits;
        if(names.Count==0&&w.SourceId>0){
            try{names=PublicNames(w,await Online.ArtIdentity(w.Source,w.SourceId,ct));}
            catch(ProviderException)when(hits.Count>0){return hits;}
        }
        foreach(var other in ArtTitles.Queries(names,source).Where(x=>!x.Equals(query,StringComparison.OrdinalIgnoreCase)).Take(4)){
            try{hits.AddRange(await SearchGroup(source,other,w.Season,ct));}
            catch(ProviderException)when(hits.Count>0){break;}
        }
        return hits.DistinctBy(x=>(x.Source,x.Id)).Take(32).ToList();
    }

    sealed class SearchRound
    {
        public readonly HashSet<string> Sent=new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<long,Meta> Hits=new();
        public bool Failed;
    }
    async Task<Meta?> ResolveTarget(Work w,Meta anchor,string provider,SearchRound round,int limit,CancellationToken ct)
    {
        var names=PublicNames(w,anchor);
        var anime=w.Kind==Media.Anime;
        List<Meta> Strong()=>round.Hits.Values.Where(x=>ArtTitles.Strong(anchor,names,x,anime)).ToList();
        int attempts=0;
        foreach(var q in ArtTitles.Queries(names,provider)){
            if(round.Sent.Count>=limit||!round.Sent.Add(q))continue;
            foreach(var hit in await SearchGroup(provider,q,w.Season,ct)){
                if(hit.Source==provider&&ArtTitles.Safe(hit.Title)&&ArtTitles.Compatible(anchor,hit,anime))
                    round.Hits.TryAdd(hit.Id,hit);
            }
            // Query the distinct original, English and Chinese forms before
            // deciding. Stop early only after checking those for ambiguity.
            if(++attempts>=3&&Strong().Count>0)break;
        }
        var strong=Strong();
        if(strong.Count!=1)return null;
        var best=strong[0];
        if(provider=="kitsu")return best;
        var verified=await Online.ArtIdentity(provider,best.Id,ct);
        return ArtTitles.Strong(anchor,names,verified,anime)?verified:null;
    }
    static IEnumerable<string> Targets(Work w,Meta anchor,bool kitsu,bool tmdb)
    {
        string form=ArtTitles.Format(anchor);
        if(w.Kind==Media.Anime)yield return "bgm";
        if(tmdb&&(form=="movie"||form=="special"&&anchor.Total==1&&anchor.Premiere.HasValue))yield return "tmdbMovie";
        if(form=="tv"&&w.Season==1){
            if(tmdb)yield return "tmdbTv";
            yield return "maze";
        }
        if(w.Kind==Media.Anime&&kitsu)yield return "kitsu";
    }
    // Resolve only unknown providers. A later provider can supply an alias
    // that an earlier search did not know, so allow one bounded second pass.
    async Task Discover(Work draft,Meta anchor,IEnumerable<string> targets,List<Meta> suggestions,List<string> notes,CancellationToken ct)
    {
        var covered=ArtworkSources(draft).Select(s=>Family(s.Source)).Concat(draft.IgnoredArtSources).ToHashSet();
        var stages=targets.Where(t=>!covered.Contains(Family(t))).Distinct().ToDictionary(x=>x,x=>new SearchRound());
        for(int pass=0;pass<2;pass++){
            bool changed=false;
            foreach(var (target,round) in stages){
                if(round.Failed||covered.Contains(Family(target)))continue;
                ct.ThrowIfCancellationRequested();
                try{
                    ArtworkLink? link=null;
                    if(target=="kitsu"&&KitsuIndex(draft) is {} row){
                        // The mapping response already contains the exact anime. A conflicting
                        // ID or broadcast date must not fall through to a looser franchise search.
                        if(await Online.KitsuByIndex(row,ct,anchor.Premiere??draft.Premiere) is not {} mapped){
                            round.Failed=true;notes.Add("Kitsu 未能核对本条目，可按编号手动关联。");continue;
                        }
                        link=LinkOf(mapped.Entry,draft.Season);
                    }
                    // Keep two requests in reserve for names learned from the
                    // next provider, even when the anchor has many aliases.
                    int limit=pass==0&&stages.Count>1?6:8;
                    if(link==null&&ArtTitles.Format(anchor)!=""&&anchor.Year!=null&&
                       await ResolveTarget(draft,anchor,target,round,limit,ct) is {} hit)link=LinkOf(hit,draft.Season);
                    if(link==null)continue;
                    draft.ArtLinks.Add(link);
                    covered.Add(Family(target));changed=true;
                }catch(ProviderException e){round.Failed=true;notes.Add(e.Message);}
            }
            if(!changed&&!stages.Values.Any(r=>r.Sent.Count==6))break;
        }
        foreach(var (provider,stage) in stages){
            if(covered.Contains(Family(provider))||stage.Failed)continue;
            suggestions.AddRange(stage.Hits.Values.Take(5));
            if(stage.Hits.Count>0)notes.Add(Providers.Label(provider)+" 有待确认的条目。");
            else if(stage.Sent.Count>0)notes.Add(Providers.Label(provider)+" 未找到同名同年的条目。");
        }
    }
    ArtworkMatches Matches(Work w,List<Meta>? suggestions=null,List<string>? notes=null,Meta? anchor=null)
        =>new(ArtworkSources(w),w.ArtLinks,PublicNames(w,anchor),suggestions??new(),notes??new(),w.Platform);
    public async Task<ArtworkMatches> ResolveArtwork(string id,bool explicitSearch,CancellationToken ct)
    {
        var db=Store.Read();
        var before=db.Get(id);
        if(!explicitSearch&&!db.Settings.FetchMetadata)return Matches(before);
        if(ArtAnchor(before) is not {} seed)return Matches(before,notes:new(){"搜索片名或条目编号，锁定一条结果后即可跨站匹配。"});
        var draft=Json.Clone(before);
        var candidates=new List<Meta>();var notes=new List<string>();
        if(explicitSearch)draft.IgnoredArtSources.Clear();
        bool kitsu=db.Settings.KitsuArtwork,tmdb=Online.Has("tmdb");
        var primary=new Meta{Source=seed.Source,Id=seed.SourceId,Type=before.Platform};
        bool Needed(string target)=>!ArtworkSources(draft).Any(x=>Family(x.Source)==Family(target))&&!draft.IgnoredArtSources.Contains(Family(target));
        if(!explicitSearch&&ArtTitles.Format(primary)!=""&&!Targets(draft,primary,kitsu,tmdb).Any(Needed))return Matches(before);
        if(seed.Source.StartsWith("tmdb")&&!tmdb)return Matches(before,notes:new(){"请在设置中连接 TMDB 后再匹配。"});
        if(seed.Source=="kitsu"&&!kitsu)return Matches(before,notes:new(){"请先在设置中启用 Kitsu 图片。"});
        // Start with a real provider record. Never query other services with
        // the raw scan query, a filename, a comment or a user-edited title.
        Meta anchor;
        try{anchor=await Online.ArtIdentity(seed.Source,seed.SourceId,ct);}
        catch(ProviderException e){
            notes.Add(e.Message);
            if(seed.Source!="bgm"||AnimeIndex.Get(seed.SourceId) is not {} row)return Matches(before,notes:notes);
            anchor=row.Metadata();
        }
        draft.Platform=anchor.Type;
        if(!tmdb&&Needed("tmdb"))notes.Add("连接 TMDB 后可查找更多图片。");
        if(draft.Kind==Media.Anime&&draft.Season>1&&Needed("tmdb")&&tmdb)
            notes.Add("多季作品请核对季度后手动关联 TMDB。");
        await Discover(draft,anchor,Targets(draft,anchor,kitsu,tmdb),candidates,notes,ct);
        ct.ThrowIfCancellationRequested();
        if(before.Locked.Contains("all"))return Matches(draft,candidates,notes,anchor);
        return Store.Change(state=>{
            var w=state.Get(id);
            if(!SameAnchor(before,w)||ArtAnchor(w)!=seed||w.Locked.Contains("all"))throw new InvalidOperationException("作品已变更，请重新打开图集。");
            if(!explicitSearch&&!state.Settings.FetchMetadata)return Matches(w);
            // A manual change made while the request was running always wins.
            if(!before.IgnoredArtSources.SequenceEqual(w.IgnoredArtSources)||
               !before.ArtLinks.Where(l=>l.Manual).Select(l=>l.Target).SequenceEqual(w.ArtLinks.Where(l=>l.Manual).Select(l=>l.Target)))
                return Matches(w);
            if(explicitSearch)w.IgnoredArtSources.Clear();
            foreach(var link in draft.ArtLinks.Skip(before.ArtLinks.Count)){
                var family=Family(link.Target.Source);
                if(w.IgnoredArtSources.Contains(family)||w.ArtLinks.Any(x=>Family(x.Target.Source)==family)||
                    family=="kitsu"&&!state.Settings.KitsuArtwork)continue;
                w.ArtLinks.Add(link);
            }
            w.Platform=anchor.Type;
            return Matches(w,candidates,notes,anchor);
        });
    }
    public async Task<ArtworkMatches> SetArtLink(string id,string source,long sourceId,bool remove,CancellationToken ct)
    {
        var w=Store.Read().Get(id);
        if(sourceId<1||source is not ("bgm" or "kitsu" or "tmdbMovie" or "tmdbTv" or "maze")||
            source is "bgm" or "kitsu"&&w.Kind!=Media.Anime||Primary(w,source))
            throw new ArgumentException("主资料来源请在作品详情中重新匹配。");
        if(w.Locked.Contains("all"))throw new InvalidOperationException("请先解除整部作品的资料锁定。");
        var family=Family(source);
        var link=remove?null:LinkOf(await Online.ArtIdentity(source,sourceId,ct),w.Season,true);
        ct.ThrowIfCancellationRequested();
        return Store.Change(state=>{
            var current=state.Get(id);
            if(!SameAnchor(w,current)||current.Locked.Contains("all"))throw new InvalidOperationException("作品已变更，请重新打开图集。");
            if(remove&&!ArtworkSources(current).Any(t=>t.Source==source&&t.SourceId==sourceId))
                throw new InvalidOperationException("图片关联已变更，请重新打开图集。");
            current.ArtLinks.RemoveAll(x=>Family(x.Target.Source)==family);
            current.IgnoredArtSources.RemoveAll(x=>x==family);
            if(link!=null)current.ArtLinks.Add(link);
            else current.IgnoredArtSources.Add(family);
            return Matches(current);
        });
    }
}
