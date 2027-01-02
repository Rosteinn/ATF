using System.Text.Json;

namespace ATF;

// Artwork lookups are independent from metadata matching. They never bind a new account/episode ID.
public sealed record ArtSource(string Source,long SourceId,int Season=1);
public sealed record ArtOption(string Role,string Url,string Preview,string Source,string Caption="",int Width=0,int Height=0,
    string Language="",bool Still=false,bool Current=false,string Identity="")
{
    public BackdropQuality? Quality {get;init;}
    public bool Original {get;init;}
    public string Scope {get;init;}="";
    internal int EpisodeNumber {get;init;}
    internal bool DeclaredSize {get;init;}
}
public sealed record ArtPage(string Ticket,List<ArtOption> Images,List<ArtSource> Sources,List<string> Notes);
public sealed partial class Providers
{
    public async Task<(List<ArtOption> Options,List<string> Notes)> Images(ArtSource item,bool stills,CancellationToken ct)
    {
        var (source,id,season)=item;
        if(id<=0||season is <0 or >99)throw new ArgumentException("图片来源编号或季数无效。");
        var list=new List<ArtOption>();
        var notes=new List<string>();
        var known=new HashSet<string>();
        void Add(string role,string src,string preview="",string caption="",int width=0,int height=0,string language="",bool still=false,int episode=0)
        {
            if(!ImageCache.Trusted(src)||!known.Add(role+"|"+src))return;
            list.Add(new(role,src,ImageCache.Trusted(preview)?preview:src,source,caption,width,height,language,still){EpisodeNumber=episode});
        }
        if(source=="maze"){
            if(stills){
                var ep=await Request(Maze+"shows/"+id+"/episodes",ct);
                foreach(var e in ep.Items().Where(e=>e.I("season",-1)==season)){
                    var im=e.At("image");
                    Add("backdrop",im.S("original",im.S("medium")),im.S("medium"),"第 "+e.I("number")+" 集",still:true);
                }
            }else{
                var pics=await Request(Maze+"shows/"+id+"/images",ct);
                foreach(var p in pics.Items().OrderByDescending(x=>x.B("main"))){
                    var kind=p.S("type");var res=p.At("resolutions");var full=res.At("original");
                    string role=kind switch{"background" or "banner"=>"backdrop","poster"=>"poster",_=>""};
                    if(role!="")Add(role,full.S("url"),res.At("medium").S("url"),kind=="banner"?"横幅":"",full.I("width"),full.I("height"));
                }
                try{
                    var seasons=await Request(Maze+"shows/"+id+"/seasons",ct);
                    foreach(var s in seasons.Items().Where(s=>s.I("number",-1)==season)){
                        var im=s.At("image");
                        Add("poster",im.S("original",im.S("medium")),im.S("medium"),"第 "+season+" 季");
                    }
                }catch(ProviderException ex)when(list.Count>0){notes.Add("季度封面暂不可用。"+ex.Message);}
            }
        }else if(source is "tmdbTv" or "tmdbMovie"){
            var token=Token("tmdb");
            var path=Tmdb+(source=="tmdbTv"?"tv/":"movie/")+id;
            void Read(JsonElement data,string caption)
            {
                // No language query parameter here. Users should see every language, even text-free art.
                foreach(var role in new[]{"backdrop","poster","logo"}){
                    foreach(var image in data.At(role+"s").Items().OrderByDescending(x=>x.D("vote_average")).ThenByDescending(x=>x.I("width"))){
                        var file=image.S("file_path");
                        var full=TImage("original",file);
                        Add(role,full,TImage(role=="backdrop"?"gallery":"poster",file),caption,
                            image.I("width"),image.I("height"),image.S("iso_639_1"));
                    }
                }
            }
            if(stills&&source=="tmdbTv"){
                var data=await Request(path+"/season/"+season,ct,token);
                foreach(var episode in data.At("episodes").Items()){
                    var file=episode.S("still_path");
                    int number=episode.I("episode_number");
                    Add("backdrop",TImage("original",file),TImage("thumb",file),"第 "+number+" 集",still:true,episode:number);
                }
            }else if(!stills){
                Read(await Request(path+"/images",ct,token),"");
                if(source=="tmdbTv"){
                    try{Read(await Request(path+"/season/"+season+"/images",ct,token),"第 "+season+" 季");}
                    catch(ProviderException ex)when(list.Count>0){notes.Add("季度封面暂不可用。"+ex.Message);}
                }
            }
        }else if(source=="kitsu"&&!stills){
            list.AddRange(KitsuOptions(await KitsuById(id,ct)));
        }else if(source=="bgm"&&!stills){
            // One retry for a dropped anonymous GET. Never retry a rate limit,
            // refused request, cancelled operation or an account write.
            JsonElement detail;
            try{detail=await Request(Bangumi+"subjects/"+id,ct);}
            catch(ProviderException e)when(e.InnerException is HttpRequestException&&!ct.IsCancellationRequested){
                await Task.Delay(450,ct);
                detail=await Request(Bangumi+"subjects/"+id,ct);
            }
            if(detail.I("type")!=2||detail.L("id")!=id||detail.B("nsfw"))throw new ProviderException("请选择公开的动漫条目。");
            var im=detail.At("images");
            Add("poster",BangumiNetwork.Cover(im.S("large",im.S("common",im.S("medium")))),BangumiNetwork.Cover(im.S("medium")),"条目封面");
        }else throw new ArgumentException("不支持这个图片来源。");
        return(list,notes);
    }
}

public sealed partial class Catalog
{
    // Keep a small, transient set of allowed choices instead of letting the renderer supply URLs or paths.
    sealed record Choices(string Ticket,string Id,string Source,long SourceId,int Season,List<ArtOption> Items,ArtSource? Verified);
    readonly Queue<Choices> tickets=new();
    static string ActiveImage(Work w,string role)=>role switch{
        "poster"=>w.Poster,"backdrop"=>w.Backdrop,"logo"=>w.Logo,_=>throw new ArgumentException("图片用途无效。")
    };
    static string OriginLabel(string url)=>Uri.TryCreate(url,UriKind.Absolute,out var u)?u.Host switch {
        "image.tmdb.org"=>"tmdb","static.tvmaze.com" or "static2.tvmaze.com"=>"maze",
        "lain.bgm.tv"=>"bgm","media.kitsu.app"=>"kitsu",_=>"local"}:"local";
    static ArtSource? LinkedTmdb(long bgmId,int season)
    {
        var parts=AnimeIndex.Get(bgmId)?.Tmdb?.Split('/');
        if(parts==null||parts.Length<2||parts[0] is not ("tv" or "movie")||!long.TryParse(parts[1],out var id)||id<=0)return null;
        if(parts.Length>=4&&parts[2]=="season"&&int.TryParse(parts[3],out var n))season=n;
        return new(parts[0]=="tv"?"tmdbTv":"tmdbMovie",id,Math.Clamp(season,0,99));
    }
    // TVmaze mostly indexes English show titles. Translate only known aliases of the selected work.
    public static string ArtQuery(Work work,string provider,string text)
    {
        var title=Media.Required(text);
        if(provider is not ("maze" or "kitsu")||Providers.ParseLink(title,provider)!=null||Uri.TryCreate(title,UriKind.Absolute,out _))return title;
        if(work.BangumiId is long id&&AnimeIndex.Get(id) is {} item){
            if(item.Titles.Append(work.Title).Append(work.Original).Any(t=>t.Equals(title,StringComparison.OrdinalIgnoreCase))){
                if(title.Any(c=>c>127))return Queries(item).FirstOrDefault()??title;
            }
        }
        if(work.Kind==Media.Tv&&work.Title==title&&work.Original.Length>0&&work.Original.All(c=>c<128))return work.Original;
        return title;
    }
    public List<ArtSource> ArtworkSources(Work w)
    {
        var result=new List<ArtSource>();
        if(w.Source is "maze" or "tmdbTv" or "tmdbMovie" or "bgm"&&w.SourceId>0)
            result.Add(new(w.Source,w.SourceId,w.Season));
        if(w.BangumiId is >0)result.Add(new("bgm",w.BangumiId.Value,w.Season));
        void Add(ArtSource src){
            if(!w.IgnoredArtSources.Contains(Family(src.Source)))result.Add(src);
        }
        foreach(var link in w.ArtLinks)Add(link.Target);
        if(w.AlternateTvId is >0)Add(new("maze",w.AlternateTvId.Value,w.Season));
        if(w.BangumiId is >0&&LinkedTmdb(w.BangumiId.Value,w.Season) is {} mapped)Add(mapped);
        return result.DistinctBy(x=>Family(x.Source)).ToList();
    }
    public async Task<ArtPage> Artwork(string id,string source,long sourceId,int season,bool stills,CancellationToken ct)
    {
        var w=Store.Read().Get(id);
        List<ArtOption> items=new();
        List<string> notes=new();
        var sources=ArtworkSources(w);
        var verified=stills?null:sources.FirstOrDefault(x=>x.Source==source&&x.SourceId==sourceId&&x.Season==season);
        if(source=="library"){
            var saved=w.Pictures.Concat(w.ArtHistory).Where(p=>p.Source is "bgm" or "tmdb" or "tmdbMovie" or "tmdbTv" or "kitsu" or "maze"&&Art.IsStored(p.Url))
                .DistinctBy(p=>(p.Role,p.Url)).ToDictionary(p=>(p.Role,p.Url));
            void Cached(Picture p,bool active=false){
                var provider=OriginLabel(p.Url);
                if(saved.TryGetValue((p.Role,p.Url),out var match)){p=match;provider=match.Source!;}
                items.Add(new(p.Role,p.Url,p.Url,provider,"",p.Width,p.Height,p.Language,Current:active));
            }
            foreach(var role in new[]{"backdrop","poster","logo"}){
                var current=ActiveImage(w,role);
                if(current!="")Cached(new(role,current),true);
            }
            foreach(var p in w.ArtHistory.Concat(w.Pictures)){
                if(p.Role is not ("poster" or "backdrop" or "logo"))continue;
                Cached(p);
            }
        }else if(source=="kitsuAuto"){
            if(stills||!Store.ReadSettings().KitsuArtwork||w.IgnoredArtSources.Contains("kitsu")||KitsuIndex(w) is not {} row)
                return new("",new(),new(),new());
            var lookup=await Online.KitsuByIndex(row,ct,w.Premiere);
            if(lookup==null)return new("",new(),new(),new());
            items=lookup.Value.Options;
            sources=new(){new("kitsu",lookup.Value.Id,season)};
        }else{
            if(source=="mazeAuto"){
                if(w.BangumiId is not long bid||AnimeIndex.Get(bid) is not {} row)
                    return new("",new(),new(),new(){"暂未关联 TVmaze，可用跨站匹配查找。"});
                Meta? match=null;
                foreach(var query in Queries(row)){
                    match=AlternateMatch(row,await Online.Search("maze",query,w.Season,ct));
                    if(match!=null)break;
                }
                if(match==null)return new("",new(),new(),new(){"未找到唯一的 TVmaze 条目，请按片名搜索。"});
                sourceId=match.Id;source="maze";
            }
            var item=new ArtSource(source,sourceId,season);
            (items,notes)=await Online.Images(item,stills,ct);
            if(stills&&source=="tmdbTv"&&w.Kind==Media.Anime&&w.BangumiId is long subject&&
               sources.Contains(item)&&AnimeIndex.TmdbPart(subject) is {} part&&part.Show==sourceId&&part.Season==season){
                items.RemoveAll(p=>p.EpisodeNumber<part.First||p.EpisodeNumber>part.Last);
                string span=part.Last is int end?$"第 {part.First}–{end} 集":$"第 {part.First} 集起";
                notes.Add($"本条目对应 TMDB 第 {season} 季{span}。");
            }
            sources=new(){item};
        }
        ct.ThrowIfCancellationRequested();
        var output=new List<ArtOption>();var known=new HashSet<string>();
        // Bangumi's subject image needs a header check to identify wide art.
        // Other originals are assessed on demand, separately from this query.
        if(source=="bgm"&&items.FirstOrDefault(p=>p.Role=="poster") is {} cover){
            var url=await Art.PreferLocal(cover.Url,ct);
            var (width,height)=Art.Dimensions(url);
            if(width>0&&height>0){
                var sized=cover with{Width=width,Height=height};
                items[items.IndexOf(cover)]=sized;
                if(ImageCache.WideEnough(width,height))items.Add(sized with{Role="backdrop",Caption="横版主图"});
            }
        }
        var local=w.Pictures.Concat(w.ArtHistory).Select(p=>p.Url).Concat(new[]{w.Poster,w.Backdrop,w.Logo})
            .Where(url=>url.StartsWith(ImageCache.LocalUrl,StringComparison.Ordinal)).Select(ImageCache.Identity).ToHashSet();
        foreach(var p in items){
            var isWeb=ImageCache.Trusted(p.Url);
            if(!isWeb&&!Art.IsStored(p.Url))continue;
            var inspect=p.Role=="backdrop"&&!p.Still;
            var requested=inspect?ImageCache.FullBackdrop(p.Url):p.Url;
            var full=isWeb?Art.Existing(requested)??requested:p.Url;
            var identity=ImageCache.GalleryIdentity(requested,full,local);
            if(!known.Add(p.Role+"|"+identity))continue;
            var preview=full!=requested?full:p.Preview;
            if(inspect&&full.StartsWith("https://image.tmdb.org/t/p/original/",StringComparison.Ordinal))
                preview=full.Replace("/t/p/original/","/t/p/w780/");
            var quality=inspect?Art.CachedQuality(full,isWeb?p.Width:0,isWeb?p.Height:0):null;
            // A series image is not season-specific merely because the query included a season.
            string scope=inspect?p.Source switch{
                "tmdbTv" or "maze"=>"series",
                "bgm" or "kitsu" when verified!=null||source=="kitsuAuto"=>"entry",
                "bgm" or "kitsu" when source=="library"&&w.Pictures.Any(x=>x.Role==p.Role&&x.Url==p.Url&&x.Source==p.Source)=>"entry",
                _=>""
            }:"";
            output.Add(p with { Identity=identity,Url=full,Preview=preview,Quality=quality,DeclaredSize=isWeb,Scope=scope,
                Original=requested.StartsWith("https://image.tmdb.org/t/p/original/",StringComparison.Ordinal),
                Current=p.Current||ActiveImage(w,p.Role)==full});
        }
        var ticket=Media.Id();
        if(output.Count>0)lock(tickets){
            while(tickets.Count>=24)tickets.Dequeue();
            tickets.Enqueue(new(ticket,id,w.Source,w.SourceId,w.Season,output,verified));
        }
        return new(ticket,output,sources,notes);
    }
    public async Task<BackdropQuality> InspectBackdrop(string id,string ticket,int index,CancellationToken ct)
    {
        Choices? batch;
        lock(tickets)batch=tickets.FirstOrDefault(t=>t.Ticket==ticket&&t.Id==id);
        if(batch==null||index<0||index>=batch.Items.Count||batch.Items[index] is not {Role:"backdrop",Still:false} item)
            throw new ArgumentException("横图已失效，请重新打开图集。");
        // Historical local references may name an old display-sized copy.
        // Only compare declared dimensions for a genuine original endpoint.
        return await Art.CheckBackdrop(item.Url,item.DeclaredSize?item.Width:0,item.DeclaredSize?item.Height:0,ct);
    }
    static bool SuitableBackdrop(string source,int width,int height)
    {
        if(!ImageCache.WideEnough(width,height))return false;
        if(source!="kitsu")return width<=height*3L;
        // Kitsu also serves full-size 1899 x 459 entry banners. Keep enough
        // vertical detail for cropping and exclude thin header strips.
        return width<=height*4L||height>=400&&width*2L<=height*9L;
    }
    static IEnumerable<ArtOption> BackdropCandidates(IEnumerable<ArtOption> options)=>options
        .Where(p=>p.Role=="backdrop"&&!p.Still&&(p.Width==0||p.Height==0||
            SuitableBackdrop(p.Source,p.Width,p.Height)))
        .OrderByDescending(p=>p.Language=="").ThenByDescending(p=>p.Width>=1280).ThenByDescending(p=>p.Width);
    // Gallery results supplied by arbitrary user searches must never change a work.
    // An automatic fill needs an exact provider/ID/season match both before and after I/O.
    public async Task<string?> FillBackdrop(string id,string ticket,CancellationToken ct)
    {
        Choices? batch;
        lock(tickets)batch=tickets.FirstOrDefault(t=>t.Ticket==ticket&&t.Id==id);
        if(batch?.Verified is not {} target)return null;
        bool Allowed(Library db,Work? w)=>w!=null&&w.CanUpdate("backdrop")&&
            (w.Backdrop==""||target.Source=="kitsu"&&SeriesDefault(w))&&
            db.Settings.FetchMetadata&&(target.Source!="kitsu"||db.Settings.KitsuArtwork)&&
            (w.Source,w.SourceId,w.Season)==(batch.Source,batch.SourceId,batch.Season)&&ArtworkSources(w).Contains(target);
        var before=Store.Read();
        if(!Allowed(before,before.Works.Find(x=>x.Id==id)))return null;
        bool filter=before.Settings.FilterSoftBackdrops&&Art.Inspector!=null;
        int failures=0,attempts=0;
        foreach(var option in BackdropCandidates(batch.Items)){
            if(filter&&Art.CachedQuality(option.Url,option.Width,option.Height) is {State:not "normal"})continue;
            if(++attempts>5)break;
            var url=Art.IsStored(option.Url)?option.Url:await Art.PreferLocal(option.Url,ct);
            ct.ThrowIfCancellationRequested();
            if(!Art.IsStored(url)){
                if(++failures>=2)break;
                continue;
            }
            var (width,height)=Art.Dimensions(url);
            if(!SuitableBackdrop(target.Source,width,height))continue;
            if(filter&&(await Art.CheckBackdrop(url,option.Width,option.Height,ct)).State!="normal")continue;
            ct.ThrowIfCancellationRequested();
            return Store.Change(db=>{
                var w=db.Works.Find(x=>x.Id==id);
                if(w==null||!Allowed(db,w)||db.Settings.FilterSoftBackdrops!=before.Settings.FilterSoftBackdrops)return null;
                LibraryActions.SetImage(w,"backdrop",url,false);
                w.Pictures.RemoveAll(p=>p.Role=="backdrop"&&p.Url==url);
                w.Pictures.Insert(0,new Picture("backdrop",url,option.Language,width,height){Source=target.Source});
                return option.Identity;
            });
        }
        return null;
    }
    public async Task SelectArtwork(string id,string role,string ticket,int index,CancellationToken ct,int? focus=null)
    {
        Choices? batch;
        lock(tickets)batch=tickets.FirstOrDefault(t=>t.Ticket==ticket&&t.Id==id);
        if(batch==null||index<0||index>=batch.Items.Count)throw new ArgumentException("图集已过期，请重新搜索。");
        var p=batch.Items[index];
        if(p.Role!=role)throw new ArgumentException("请选择对应的图片。");
        var url=ImageCache.Trusted(p.Url)?await Art.Fetch(p.Url,ct):p.Url;
        if(!Art.IsStored(url))throw new IOException("未找到图片，请重新选择。");
        ct.ThrowIfCancellationRequested();
        Store.Update(db=>{
            var w=db.Get(id);
            if((w.Source,w.SourceId,w.Season)!=(batch.Source,batch.SourceId,batch.Season))
                throw new InvalidOperationException("作品关联已更改，请重新打开图集。");
            Remember(w,role);
            LibraryActions.SetImage(w,role,url,true);
            // Keep a manual search result available offline without making
            // it the work's metadata default or changing the matched subject.
            if(p.Source=="bgm")KeepPicture(w,new(role,url,p.Language,p.Width,p.Height){Source=p.Source});
            if(role=="backdrop"&&focus.HasValue)w.Focus=Math.Clamp(focus.Value,0,100);
        });
    }
    public static void Remember(Work w,string role)
    {
        var old=ActiveImage(w,role);
        if(!old.StartsWith(ImageCache.LocalUrl,StringComparison.Ordinal))return;
        KeepPicture(w,w.ArtHistory.FirstOrDefault(x=>x.Url==old&&x.Role==role)??new(role,old));
    }
    static void KeepPicture(Work w,Picture picture)
    {
        w.ArtHistory.RemoveAll(x=>x.Url==picture.Url&&x.Role==picture.Role);
        w.ArtHistory.Insert(0,picture);
        if(w.ArtHistory.Count>24)w.ArtHistory.RemoveRange(24,w.ArtHistory.Count-24);
    }
}
