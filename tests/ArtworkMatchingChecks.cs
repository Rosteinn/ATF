using System.Net;
using System.Text;
using System.Text.Json;
using ATF;

public static partial class Checks
{
    sealed class IdentityHttp:HttpMessageHandler
    {
        public string Fault="";
        public List<(string Host,string Path,string Query)> Calls=new();
        public TaskCompletionSource<bool>? Hold;
        public TaskCompletionSource<bool> Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage msg,CancellationToken ct)
        {
            var uri=msg.RequestUri!;
            if(msg.Method!=HttpMethod.Get||uri.Scheme!="https"||!uri.IsDefaultPort||
               (msg.Headers.Authorization!=null)!=(uri.Host=="api.themoviedb.org"))
                throw new Exception("public API only / TMDB auth boundary");
            var path=uri.AbsolutePath;
            var args=System.Web.HttpUtility.ParseQueryString(uri.Query);
            var q=args["query"]??args["filter[text]"]??"";
            Calls.Add((uri.Host,path,q));
            if(Hold!=null){Entered.TrySetResult(true);await Hold.Task.WaitAsync(ct);}
            object result;
            object Movie(int id,string name="劇場版 星の手紙〈夜の旅〉",string date="2026-08-28",int genre=16)=>new{
                id,title="星星的信件：夜行",original_title=name,release_date=date,genre_ids=new[]{genre},
                backdrop_path="/skies.jpg",poster_path="/cover.jpg",
                translations=new{translations=new[]{new{iso_639_1="en",data=new{title="A Journey Under Stars"}}}},
                alternative_titles=new{titles=new[]{new{iso_3166_1="TW",title="星信之夜"}}}};
            object Anime(int n)=>new{type="anime",id=n.ToString(),attributes=new{
                subtype="movie",startDate="2026-08-28",canonicalTitle="A Journey Under Stars",
                titles=new{ja_jp="星の手紙 〈夜の旅〉",en="A Journey Under Stars",en_jp="Hoshi no Tegami"},
                coverImage=new{original="https://media.kitsu.app/cover.jpg"}}};
            switch(path){
                case "/v0/subjects/945002":
                    if(Fault=="offline")throw new HttpRequestException();
                    result=new{id=945002,type=2,name="劇場版 星の手紙〈夜の旅〉",name_cn="剧场版 星之信〈夜行〉",
                        date="2026-08-28",platform="剧场版",eps=1,images=new{large="https://lain.bgm.tv/tall.jpg"},
                        infobox=new[]{new{key="别名",value=new[]{new{k="英语",v="Star Mail the Movie -Night Journey-"},
                            new{k="",v="https://example.invalid/private"},new{k="",v=@"C:\folder\movie.mkv"}}}}};
                    break;
                case "/v0/episodes":result=new{total=0,data=Array.Empty<object>()};break;
                case "/3/search/movie":
                    if(Fault=="rate")return new(HttpStatusCode.TooManyRequests);
                    var hits=new List<object>{Movie(902,date:"2025-08-28"),Movie(903,genre:28),Movie(904,"劇場版 星の手紙〈朝の旅〉")};
                    if(q.StartsWith("劇場版"))hits.Add(Movie(901));
                    if(q.StartsWith("Star")&&Fault=="ambiguous")hits.Add(Movie(905));
                    result=new{results=hits};
                    break;
                case "/3/movie/901":result=Fault=="wrongId"?Movie(999):Movie(901);break;
                case "/3/movie/901/images":
                    result=new{backdrops=new[]{new{file_path="/skies.jpg",width=3840,height=2160}}};break;
                case "/3/movie/905":result=Movie(905);break;
                case "/api/edge/anime":
                    var found=Fault=="fragment"?q=="Night Journey":q=="A Journey Under Stars";
                    result=new{data=found?new[]{Anime(771)}:Array.Empty<object>()};break;
                case "/api/edge/anime/771":result=new{data=Anime(771)};break;
                default:throw new Exception("Unexpected provider request "+path);
            }
            return new(HttpStatusCode.OK){Content=new StringContent(Json.Write(result),Encoding.UTF8,"application/json")};
        }
    }
    static async Task ArtworkMatchingChecks()
    {
        var ct=CancellationToken.None;
        using var api=new IdentityHttp();
        var secrets=new MemorySecrets();
        secrets.Set("tmdb","fixture-only");
        using var online=new Providers(secrets,api);
        using var db=new LibraryStore(Temp("identity-catalog"));
        using var art=new ImageCache(Temp("identity-pictures"),new GalleryHttp());
        var c=new Catalog(db,online,art,secrets);
        string New(){
            var item=new Work{Kind="anime",Title="PRIVATE TITLE",Original="PRIVATE ORIGINAL",Query="PRIVATE FILE",
                Source="bgm",SourceId=945002,BangumiId=945002,Confirmed=true,Year=2026,Status=3,Score=9,
                Dirty=true,Comment="PRIVATE COMMENT",Poster="https://lain.bgm.tv/favorite.jpg",Locked=new(){"poster"}};
            db.Update(x=>x.Works.Add(item));return item.Id;
        }
        var id=New();
        var result=await c.ResolveArtwork(id,false,ct);
        if(result.Sources.Count!=3)Console.WriteLine(Json.Write(result)+" "+string.Join(", ",api.Calls.Select(c=>c.Query)));
        Eq(result.Sources.Count,3,"public alias bridge discovers 2 other providers");
        Ok(result.Sources.Contains(new("tmdbMovie",901))&&result.Sources.Contains(new("kitsu",771)),"same record without bundled index");
        Eq(result.Links.Count,2,"confirmed links persist");
        Eq(result.Candidates.Count,0,"no ambiguity");
        Ok(api.Calls.Any(c=>c.Query.StartsWith("劇場版"))&&api.Calls.Any(c=>c.Query.StartsWith("剧场版"))&&
           api.Calls.Any(c=>c.Query.StartsWith("Star Mail")),"original, Chinese and English queries");
        Ok(api.Calls.Any(c=>c.Host=="kitsu.app"&&c.Query=="A Journey Under Stars"),"TMDB English alias reaches Kitsu");
        Ok(!api.Calls.Any(c=>c.Host=="api.tvmaze.com"||c.Path.Contains("/tv/")||c.Query.Contains("PRIVATE")||
            c.Query.Contains("://")||c.Query.Contains(@"\")),"no TV fallthrough, path or private fields");
        var stored=db.Read().Get(id);
        Ok(stored.ArtLinks.Any(x=>x.Names.Any(n=>n.Text=="星信之夜")),"regional alternative");
        Ok(stored.Dirty&&stored.Status==3&&stored.Score==9&&stored.Comment=="PRIVATE COMMENT"&&stored.BangumiId==945002&&
            stored.Confirmed&&stored.Title=="PRIVATE TITLE"&&stored.Poster.EndsWith("favorite.jpg")&&stored.Locked.SetEquals(new[]{"poster"}),
            "no implicit picture, metadata or collection changes");
        api.Calls.Clear();
        var cached=await c.ResolveArtwork(id,false,ct);
        Eq(api.Calls.Count,0,"bound links reusable offline");
        Eq(Json.Write(cached.Sources),Json.Write(result.Sources),"reopened IDs");
        await Reject<ArgumentException>(()=>c.SetArtLink(id,"bgm",901,false,ct),"primary subject cannot be repointed");
        var manual=await c.SetArtLink(id,"tmdbMovie",905,false,ct);
        Ok(manual.Links.Single(x=>x.Manual).Target.SourceId==905,"manual override of one provider");
        Eq(manual.Sources.Count(x=>x.Source.StartsWith("tmdb")),1,"one TMDB record");
        var removed=await c.SetArtLink(id,"tmdbMovie",905,true,ct);
        Eq(removed.Sources.Count,2,"remove auxiliary binding");
        api.Calls.Clear();await c.ResolveArtwork(id,false,ct);
        Eq(api.Calls.Count,0,"manually removed source stays removed");
        db.Update(x=>x.Settings.KitsuArtwork=false);
        api.Fault="ambiguous";api.Calls.Clear();
        var ambiguous=await c.ResolveArtwork(New(),false,ct);
        Eq(ambiguous.Sources.Count,1,"two exact same-date releases require confirmation");
        Ok(ambiguous.Candidates.Any(x=>x.Id==901)&&ambiguous.Candidates.Any(x=>x.Id==905),"ambiguity presented");
        Ok(api.Calls.All(x=>x.Host!="kitsu.app"),"Kitsu disabled");
        api.Fault="wrongId";
        var wrong=await c.ResolveArtwork(New(),false,ct);
        Eq(wrong.Links.Count,0,"reject details for other ID");
        api.Fault="offline";
        var offline=await c.ResolveArtwork(New(),false,ct);
        Ok(offline.Notes.Count>0&&offline.Sources.Count==1,"offline stays on primary");
        api.Fault="rate";api.Calls.Clear();
        await c.ResolveArtwork(New(),false,ct);
        Eq(api.Calls.Count(x=>x.Host=="api.themoviedb.org"),1,"no retry on throttling");
        api.Fault="fragment";api.Calls.Clear();
        online.ReplaceToken("tmdb","");
        db.Update(x=>x.Settings.KitsuArtwork=true);
        var fragment=await c.ResolveArtwork(New(),false,ct);
        Ok(fragment.Sources.Any(x=>x.SourceId==771)&&!api.Calls.Any(x=>x.Host=="api.themoviedb.org"),"subtitle lookup without credentials");
        api.Calls.Clear();db.Update(x=>x.Settings.FetchMetadata=false);
        var disabled=await c.ResolveArtwork(New(),false,ct);
        Eq(api.Calls.Count,0,"automatic lookup disabled");
        api.Fault="";online.ReplaceToken("tmdb","fixture-only");
        db.Update(x=>x.Settings.FetchMetadata=true);
        var fresh=New();
        await c.Match(fresh,"bgm",945002,false,false,ct);
        var updated=db.Read().Get(fresh);
        Ok(art.IsStored(updated.Backdrop)&&updated.ArtLinks.Any(x=>x.Target.SourceId==901)&&updated.CanUpdate("backdrop")&&
            updated.Poster.EndsWith("favorite.jpg")&&updated.ApprovedBackdrop=="","auto-fill without replacing chosen cover or approving spoilers");
        var display=(await c.Artwork(fresh,"library",0,1,false,ct)).Images.Single(i=>i.Current&&i.Role=="backdrop");
        var original=(await c.Artwork(fresh,"tmdbMovie",901,1,false,ct)).Images.Single();
        Eq(display.Identity,original.Identity,"TMDB display cache and original are the same gallery choice");
        Ok(original.Original&&original.Url==art.Existing("https://image.tmdb.org/t/p/original/skies.jpg")&&
            display.Url==original.Url&&original.Width==3840&&art.Existing("https://image.tmdb.org/t/p/w1280/skies.jpg")==null,
            "auto-fill and gallery use the same original, not the resized TMDB copy");
        var only=new Work{Kind="anime",Title="PRIVATE LOCAL TITLE",Status=1};
        db.Update(d=>d.Works.Add(only));
        api.Calls.Clear();
        await c.ResolveArtwork(only.Id,true,ct);
        Eq(api.Calls.Count,0,"never send a local-only title automatically");
        await c.SetArtLink(only.Id,"bgm",945002,false,ct);
        var linked=await c.ResolveArtwork(only.Id,false,ct);
        var afterLink=db.Read().Get(only.Id);
        Ok(linked.Sources.Any(s=>s.Source=="tmdbMovie"&&s.SourceId==901)&&linked.Sources.Any(s=>s.Source=="kitsu"&&s.SourceId==771),
            "manual public record can seed matches for a local-only entry");
        Ok(afterLink.SourceId==0&&afterLink.BangumiId==null&&afterLink.Status==1&&afterLink.Title==only.Title&&
            !api.Calls.Any(call=>call.Query.Contains("PRIVATE")),"image link remains separate from collection");
        var matched=(List<Meta>)(await c.Execute("artSearch",JsonSerializer.SerializeToElement(new{id=fresh,source="tmdbMovie",query=updated.Title}),null,ct))!;
        Ok(matched.Any(m=>m.Id==901),"single-provider search also tries public aliases");
        db.Update(x=>LibraryActions.Edit(x.Get(fresh),JsonSerializer.SerializeToElement(new{title="A",season=2})));
        var reset=db.Read().Get(fresh);
        Ok(reset.ArtLinks.Count==0&&reset.Platform==""&&reset.SourceId==0,"changing season removes identity");
        var stale=New();
        api.Hold=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var late=c.SetArtLink(stale,"tmdbMovie",901,false,ct);
        await api.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        db.Update(x=>{var work=x.Get(stale);work.BangumiId=work.SourceId=888888;});
        api.Hold.SetResult(true);
        await Reject<InvalidOperationException>(()=>late,"late link for different subject");
        Eq(db.Read().Get(stale).ArtLinks.Count,0,"no stale side effect");
        var race=New();
        api.Hold=new(TaskCreationOptions.RunContinuationsAsynchronously);
        api.Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending=c.ResolveArtwork(race,true,ct);
        await api.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var latch=api.Hold;api.Hold=null;
        await c.SetArtLink(race,"tmdbMovie",905,false,ct);
        latch.SetResult(true);
        var latest=await pending;
        Ok(latest.Links.Count==1&&latest.Links.Single().Manual&&latest.Links.Single().Target.SourceId==905,
            "a manual lock wins over an earlier batch of suggestions");
        Eq(db.Read().Get(race).ArtLinks.Count,1,"do not retain aliases derived from the superseded source");
        Console.WriteLine("Cross-provider artwork · "+count);
    }
}
