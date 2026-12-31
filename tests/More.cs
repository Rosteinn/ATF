// Offline service checks and optional read-only public API smoke test.
using ATF;
using System.Text.Json;
using System.Net;
using System.Text;

public static partial class Checks
{
    sealed class MemorySecrets:ISecrets
    {
        readonly Dictionary<string,string> d=new();
        public string Get(string key)=>d.GetValueOrDefault(key,"");
        public void Set(string key,string value)=>d[key]=value;
    }
    sealed class FakeHttp:HttpMessageHandler
    {
        public readonly List<(string Method,string Url,string Body,bool Auth)> Calls=new();
        public bool Offline;
        public string? Invalid;
        public object? CollectionList;
        public Action<string>? OnRequest;
        public int? BadCode;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)
        {
            var url=r.RequestUri!.AbsoluteUri;
            string body=r.Content==null?"":await r.Content.ReadAsStringAsync(ct);
            Calls.Add((r.Method.ToString(),url,body,r.Headers.Authorization!=null));
            OnRequest?.Invoke(r.RequestUri.AbsolutePath);
            if(Offline)throw new HttpRequestException();
            if(BadCode!=null)return new HttpResponseMessage((HttpStatusCode)BadCode);
            if(Invalid!=null)return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Invalid)};
            if(url.StartsWith("https://image.tmdb.org")||url.StartsWith("https://lain.bgm.tv"))
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="))};
            object a=new{id=400602,type=2,name="Example",name_cn="演示番剧",summary="线上简介",eps=2,date="2023-01-01",platform="TV",images=new{large="https://lain.bgm.tv/pic/cover/l/a.jpg"},rating=new{score=8.6},tags=new[]{new{name="日常"}}};
            object search=new{total=1,data=new[]{a}};
            object response=r.RequestUri.AbsolutePath switch{
                "/api/edge/mappings"=>new{data=Array.Empty<object>()},
                "/v0/search/subjects"=>search,
                "/v0/subjects/400602"=>a,
                "/v0/episodes"=>new{total=2,data=new[]{new{id=190,sort=1,name_cn="故事的开始",type=0},new{id=191,sort=2,name_cn="故事的结尾",type=0}}},
                "/v0/me"=>new{username="tester",nickname="用户"},
                "/v0/users/tester/collections/400602"=>new{type=3,rate=9,comment="远端短评",ep_status=1,@private=!Calls.Any(x=>x.Method=="POST"&&x.Body.Contains("\"private\":false"))},
                "/v0/users/tester/collections"=>CollectionList??new{total=1,data=new[]{new{type=3,rate=9,comment="短评",ep_status=1,@private=true,subject=a}}},
                "/v0/users/-/collections/400602/episodes"=>new{total=2,data=new[]{new{episode=new{id=190},type=2},new{episode=new{id=191},type=0}}},
                "/v0/users/-/collections/400602"=>new{},
                "/3/tv/209867"=>new{id=209867,name="示例剧",original_name="Example TV",poster_path="/a123.jpg",backdrop_path="/b.jpg",overview="剧的简介",images=new{logos=new[]{new{file_path="/logo.png",width=500,height=180}}}},
                "/3/tv/209867/season/1"=>new{overview="第一季简介",episodes=new[]{new{id=987,episode_number=1,name="双城",overview="示例"}}},
                "/3/movie/19"=>new{id=19,title="示例电影",original_title="Movie",release_date="2013-09-08",poster_path="/aa.jpg",backdrop_path="/ba.jpg",overview="电影的简介"},
                "/shows/41"=>new{id=41,name="Blue",summary="<p>TV &amp; cinema</p>",_embedded=new {episodes=new[]{new{id=882,season=2,number=8,name="Test"}}}},
                "/shows/41/seasons"=>new[]{new{number=1,image=new{original="https://static.tvmaze.com/one.jpg"}},new{number=2,image=new{original="https://static.tvmaze.com/two.jpg"}}},
                "/shows/41/images"=>new[]{new{type="background",resolutions=new{original=new{url="https://static.tvmaze.com/a.jpg"}}}},
                _=>throw new Exception("unexpected request "+r.RequestUri.AbsolutePath)
            };
            if(r.Method==HttpMethod.Patch||r.Method==HttpMethod.Post&&!url.Contains("/search/"))return new HttpResponseMessage(HttpStatusCode.NoContent);
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Json.Write(response),Encoding.UTF8,"application/json")};
        }
    }
    static async Task NetworkChecks()
    {
        using var live=new Providers(new MemorySecrets());
        using var art=new ImageCache(Temp("live-art"));
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(100));
        var ct=cancel.Token;
        async Task Try(string name,Func<Task<Meta>> operation){
            try{
                var found=await operation();
                Console.WriteLine($"ONLINE {name} OK: source={found.Source} #{found.Id}; title={found.Title}; episodeCount={found.Episodes.Count}, art={found.Pictures.Count}, summaryLength={found.Summary.Length}");
                if(found.Poster!=""){
                    string img=await art.PreferLocal(found.Poster,ct);
                    Console.WriteLine("Artwork cache "+(img.StartsWith(ImageCache.LocalUrl)?"OK":"unavailable"));
                }
            }catch(Exception e){Console.WriteLine($"ONLINE {name} UNAVAILABLE: {e.Message}");}
        }
        await Try("Bangumi search",async()=>(await live.Search("bgm","葬送のフリーレン",1,ct)).First());
        await Try("Bangumi detail",()=>live.Details("bgm",400602,1,ct));
        await Try("TVmaze search",async()=>(await live.Search("maze","Breaking Bad",1,ct)).First());
        await Try("TVmaze detail",()=>live.Details("maze",169,1,ct));
        using var altStore=new LibraryStore(Temp("live-db"));
        var catalog=new Catalog(altStore,live,art,new MemorySecrets());
        foreach(var bgmId in new[]{253L,400602L}){
            var row=AnimeIndex.Get(bgmId)!;
            var w=new Work{Kind="anime",Query=row.Original,Title=row.Titles[0],BangumiId=bgmId,SourceId=bgmId,Source="bgm",Year=row.Year};
            altStore.Update(x=>x.Works.Add(w));
            try{
                var ok=await catalog.FillAlternate(w,true,ct);
                var entry=altStore.Read().Get(w.Id);
                Console.WriteLine($"ONLINE alternate #{bgmId} match={ok} EP={entry.Episodes.Count}, images={entry.Pictures.Count}, poster={entry.Poster.StartsWith(ImageCache.LocalUrl)}, backdrop={entry.Backdrop.StartsWith(ImageCache.LocalUrl)}");
                Ok(entry.BangumiId==bgmId&&entry.Episodes.All(e=>e.Id==0),"no crossed episode IDs");
            }catch(ProviderException ex){Console.WriteLine("Alternate unavailable: "+ex.Message);}
        }
    }
    static async Task OtherChecks()
    {
        var keys=new MemorySecrets();
        var fake=new FakeHttp();
        using var net=new Providers(keys,fake);
        using var cache=new ImageCache(Temp("art"),fake);
        using var store=new LibraryStore(Temp("metadata"));
        var c=new Catalog(store,net,cache,keys);
        var token=CancellationToken.None;
        Ok(!store.Read().Settings.SpoilerGuard,"new library shows artwork and episode information");
        Ok(!Json.Read<Settings>("{}").SpoilerGuard,"a missing preference defaults to off");
        await c.Execute("settings",Json.Read<JsonElement>("{\"spoilerGuard\":true}"),null,token);
        await c.Execute("settings",Json.Read<JsonElement>("{\"showSpotlight\":true}"),null,token);
        using(var reopened=new LibraryStore(Temp("metadata")))
            Ok(reopened.Read().Settings.SpoilerGuard,"opt-in persists after other settings and reopen");
        await c.Execute("settings",Json.Read<JsonElement>("{\"spoilerGuard\":false}"),null,token);
        using(var reopened=new LibraryStore(Temp("metadata")))
            Ok(!reopened.Read().Settings.SpoilerGuard&&reopened.Read().Settings.BangumiPrivate,"off persists separately from Bangumi privacy");
        Eq(fake.Calls.Count,0,"spoiler preferences are local only");
        Ok(AnimeIndex.Count>8000,"schedule index embedded");
        Eq(AnimeIndex.Exact(new Work{Kind="anime",Query="Sousou no Frieren"})?.Id,400602L,"romaji");
        Eq(AnimeIndex.Exact(new Work{Kind="anime",Query="葬送的芙莉莲",Season=2})?.Id,515759L,"season selection");
        Eq(AnimeIndex.Exact(new Work{Kind="anime",Query="魔女之旅",Year=1977}),null,"incorrect year");
        Eq(AnimeIndex.Search("负一不存在 13501").Count,0,"no ghost results");
        var animation=AnimeIndex.Get(253)!;
        Eq(Catalog.AlternateMatch(animation,new[]{new Meta{Type="Scripted",Year=1998,Title="Cowboy Bebop"}}),null,"live-action title rejected");
        Eq(Catalog.AlternateMatch(animation,new[]{new Meta{Type="Animation",Year=2021,Title="Cowboy Bebop"}}),null,"wrong remake rejected");
        var showMatch=new Meta{Id=123,Type="Animation",Year=1998,Title="Cowboy Bebop"};
        Eq(Catalog.AlternateMatch(animation,new[]{showMatch})?.Id,123L,"matched TV anime");
        Eq(AnimeIndex.Exact(new Work{Kind="anime",Query="Vinland Saga"})?.Year,2019,"unambiguous original");
        var one=new Work {Kind="anime",Title="A",Query="A",BangumiId=253,Season=1,Key="a"};
        var two=new Work {Kind="anime",Title="B",Query="B",BangumiId=253,Season=1,Key="b"};
        one.Files.Add(new Video {Path="first.mkv",Number=1});two.Files.Add(new Video {Path="second.mkv",Number=1});
        var combine=new Library{Works=new(){one,two}};
        AnimeIndex.Link(combine);
        Eq(combine.Works.Count,1,"two releases, one show");Eq(combine.Works.Single().Files.Count,2,"two releases preserved");
        var locked=Json.Clone(combine.Works.Single());locked.Id=Media.Id();locked.Locked.Add("title");locked.Title="locked";
        combine.Works.Single().Manual=true;combine.Works.Add(locked);AnimeIndex.Link(combine);
        Eq(combine.Works.Count,2,"preserve separate custom entries");
        var untouched=new Work{Kind=Media.Anime,Query="A",Key="a",BangumiId=253,SourceId=253};
        var paused=new Work{Kind=Media.Anime,Query="B",Key="b",BangumiId=253,SourceId=253,Status=0};
        var duplicates=new Library{Works=new(){untouched,paused}};
        AnimeIndex.Link(duplicates);
        Eq(duplicates.Works.Single().Id,paused.Id,"merging a release retains paused sync and no status");
        var reviewed=new Work{Kind=Media.Anime,Query="C",Key="c",BangumiId=253,SourceId=253,Score=8,Comment="旧片库"};
        duplicates.Works.Add(reviewed);
        AnimeIndex.Link(duplicates);
        Eq(duplicates.Works.Count,2,"preserve two independent viewing choices even without pending edits");
        var mixed=new Work{Kind=Media.Tv,Query="Love Death and Robots",Season=2};
        Ok(Catalog.Best(mixed,new[]{new Meta{Title="Love, Death & Robots"}})!=null,"ampersand alias");
        Eq(Providers.ParseLink("https://bgm.tv/subject/400602","local"),("bgm",400602L),"Bangumi link");
        Eq(Providers.ParseLink("https://www.themoviedb.org/tv/42-title","bgm"),("tmdbTv",42L),"TMDB link");
        Eq(Providers.ParseLink("https://bgm.tv.evil.example/subject/8","bgm"),null,"domain validation");
        Ok(!ImageCache.Trusted("file:///z:/private.jpg")&&!ImageCache.Trusted("https://lain.bgm.tv@localhost/a")&&!ImageCache.Trusted("https://localhost/a")&&!ImageCache.Trusted("https://image.tmdb.org:1234/a"),"image domain validation");
        Throws<InvalidDataException>(()=>ImageCache.PictureType(Encoding.UTF8.GetBytes("<svg onload='x'>")),"no scriptable images");
        Ok(LibraryActions.SearchUrl("nyaa","a b &?").EndsWith("a%20b%20%26%3F"),"browser encoded");
        Throws<ArgumentException>(()=>LibraryActions.SearchUrl("shell","a"),"no arbitrary launch");
        var music=new Work{Query="Same",Kind="movie",Year=2014};
        Eq(Catalog.Best(music,new[]{new Meta{Title="Same",Year=2015}}),null,"matching year");
        Eq(Catalog.Best(music,new[]{new Meta{Title="Same",Year=2014},new Meta{Title="Same",Year=2014}}),null,"no ambiguous match");
        string f=Fixture("More/葬送的芙莉莲 - 01.mkv");Fixture("More/葬送的芙莉莲 - 02.mkv");
        var result=c.Scan(new[]{new MediaRoot{Path=Path.GetDirectoryName(f)!,Kind="anime"}},token);
        Eq(result.Created,1,"indexed scan");Eq(fake.Calls.Count,0,"local scan has no HTTP calls");
        var original=store.Read().Works.Single();string id=original.Id;
        Eq(original.BangumiId,400602L,"offline exact id");
        Ok(!original.Confirmed,"automatic match not authorized for publication");
        keys.Set("bgm","test-invalid-bearer");
        try{await net.Push(original,true,token);throw new Exception("push accepted");}catch(InvalidOperationException){count++;}
        Eq(fake.Calls.Count,0,"blocked push before network");
        var sr=await net.Search("bgm","动画",1,token);
        Eq(sr.Single().Title,"演示番剧","remote search");Ok(!fake.Calls.Last().Auth,"public query without secret");
        keys.Set("tmdb","fake-token");
        await c.Match(id,"bgm",400602,true,false,token);
        var w=store.Read().Get(id);
        Eq(w.Episodes.Count,2,"episode count");Eq(w.Episodes.First().Title,"故事的开始","episode title");Eq(w.Rating,8.6m,"site rating");
        Ok(w.Poster.StartsWith(ImageCache.LocalUrl)&&w.Backdrop.StartsWith(ImageCache.LocalUrl)&&w.Logo.StartsWith(ImageCache.LocalUrl),"separate cached art");
        Ok(fake.Calls.Where(x=>x.Url.StartsWith("https://image.")||x.Url.StartsWith("https://lain.")).All(x=>!x.Auth),"no token leakage to image sites");
        store.Update(db=>{
            var x=db.Get(id);
            LibraryActions.Edit(x,JsonSerializer.SerializeToElement(new{title="喜欢的名字",summary="自定义简介",tags="收藏",focus=85}));
            LibraryActions.SetImage(x,"backdrop",ImageCache.LocalUrl+"manual.png",true);
            LibraryActions.CorrectEpisode(x,x.Files[0].Id,1,"自定义集名",false);
            LibraryActions.Rate(x,3,7,"本地短评");LibraryActions.Watched(x,x.Files[0],true);
            db.Settings.BangumiUser="tester";
        });
        var report=await c.Refresh(true,null,token);
        Eq(report.Updated,1,"refresh");Eq(report.Synced,0,"protect dirty account");
        c.Scan(null,token);w=store.Read().Get(id);
        Eq(w.Title,"喜欢的名字","title lock");Eq(w.Summary,"自定义简介","summary lock");Eq(w.Backdrop,ImageCache.LocalUrl+"manual.png","background lock");Eq(w.Files[0].Caption,"自定义集名","episode lock");
        Eq(w.Comment,"本地短评","preserve local comment");Eq(w.Focus,85,"focal position");
        Eq(Providers.EpisodeChanges(w).Count,1,"only changed progress");
        Ok(fake.Calls.All(x=>!x.Url.Contains("collections/")),"no automatic uploads");
        store.Update(db=>db.Settings.BangumiPrivate=false);
        try{await c.Push(id,true,token);throw new Exception("private collection posted episode activity");}
        catch(InvalidOperationException){count++;}
        await c.Push(id,false,token);
        var submit=fake.Calls.Single(x=>x.Url.EndsWith("/collections/400602")&&x.Method=="POST");
        Ok(submit.Auth&&submit.Body.Contains("\"private\":true")&&submit.Body.Contains("\"rate\":7")&&!submit.Body.Contains("ep_status"),"account body");
        await c.Execute("push",JsonSerializer.SerializeToElement(new{id,user="tester",subjectId=400602,confirmed=true,episodes=true,@private=false}),null,token);
        Ok(!store.Read().Get(id).Private,"confirmed public submission round trip");
        Ok(fake.Calls.Any(x=>x.Method=="PATCH"&&x.Body.Contains("\"episode_id\":[190]")&&x.Body.Contains("\"type\":2")),"watched mapping");
        Ok(await c.Pull(id,false,token),"pull");
        w=store.Read().Get(id);Eq(w.Comment,"远端短评","cloud comment");Eq(w.Score,9,"cloud score");Ok(w.Files[0].Watched&&!w.Files[1].Watched,"cloud watched");
        Eq(await c.ImportCollection(token,null),0,"collection dedupe");
        var show=await net.Details("maze",41,2,token);
        Eq(show.Summary,"TV & cinema","HTML removed");Eq(show.Episodes.Single().Number,8m,"TV season episode");Eq(show.Backdrop,"https://static.tvmaze.com/a.jpg","TV background");
        Eq(show.Poster,"https://static.tvmaze.com/two.jpg","specific season poster");
        var film=await net.Details("tmdbMovie",19,1,token);Eq(film.Title,"示例电影","movie");Eq(film.Total,1,"movie item");Eq(film.Year,2013,"movie year");
        var season=await net.Details("tmdbTv",209867,1,token);Eq(season.Summary,"第一季简介","season summary");Eq(season.Episodes.Count,1,"season episode");
        Eq((await net.Me("fake",token)).Username,"tester","identity");
        fake.Offline=true;
        var down=await c.Refresh(true,null,token);
        Ok(down.Messages.Length>0,"offline warning");Eq(store.Read().Get(id).Summary,"自定义简介","offline keeps user data");
        fake.Offline=false;fake.BadCode=429;
        try{await net.Search("maze","Title",1,token);throw new Exception("rate error missing");}catch(ProviderException e){Eq(e.Status,429,"rate limit");}
        fake.BadCode=null;fake.Invalid="<html>error</html>";
        try{await net.Search("bgm","Title",1,token);throw new Exception("error missing");}catch(ProviderException){count++;}
        Eq(store.Check(),"ok","final integrity");
        Console.WriteLine($"Metadata + simulated account · {count}");
    }
}
