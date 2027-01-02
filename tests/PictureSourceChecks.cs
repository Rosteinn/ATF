using ATF;
using System.Net;
using System.Text;
using System.Text.Json;

public static partial class Checks
{
    sealed class PictureServer : HttpMessageHandler
    {
        public string Fault="";
        public bool GotAuth;
        public readonly List<string> Urls=new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var uri=request.RequestUri!;
            lock(Urls){
                Urls.Add(uri.AbsoluteUri);
                GotAuth|=request.Headers.Authorization!=null;
            }
            if(uri.Host=="media.kitsu.app"){
                var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
                // Header-only dimensions for the mock image cache, no desktop decoder.
                System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16),1899);
                System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20),uri.AbsolutePath.Contains("strip")?300:459);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(png)});
            }
            object Anime(string id="1",bool blocked=false)=>new{
                type="anime",id,attributes=new{
                    canonicalTitle="Cowboy Bebop",titles=new{ja_jp="カウボーイビバップ"},subtype=Fault=="film"?"movie":"TV",
                    startDate=Fault=="remake"?"2021-01-01":"1998-04-03",nsfw=blocked,episodeCount=26,
                    coverImage=new{original=Fault=="otherSource"?"https://example.org/x.jpg":Fault=="strip"?"https://media.kitsu.app/anime/1/strip.jpg":"https://media.kitsu.app/anime/1/cover.jpg",tiny="https://media.kitsu.app/anime/1/tiny.jpg"},
                    posterImage=new{original="https://media.kitsu.app/anime/1/original.jpg",small="https://media.kitsu.app/anime/1/small.jpg"}
                }
            };
            if(request.Method!=HttpMethod.Get)throw new Exception("Unexpected write");
            if(uri.Host=="kitsu.app"&&request.Headers.Accept.Single().MediaType!="application/vnd.api+json")throw new Exception("Kitsu negotiation");
            var status=uri.Host=="api.themoviedb.org"?HttpStatusCode.Unauthorized:HttpStatusCode.OK;
            object payload=uri.AbsolutePath switch{
                "/api/edge/mappings"=>new{
                    meta=new{count=Fault=="ambiguous"?2:1},
                    data=new[]{new{type="mappings",attributes=new{externalId=Fault=="mislink"?"4":"1",externalSite="myanimelist/anime"},
                        relationships=new{item=new{data=new{type="anime",id="1"}}}}},
                    included=new[]{Anime(Fault=="badInclude"?"4":"1",Fault=="blocked")}
                },
                "/api/edge/anime"=>new{data=new[]{Anime(),Anime("122",true),Anime()}},
                "/api/edge/anime/1"=>new{data=Anime()},
                "/v0/subjects/253"=>new{id=253},
                "/3/authentication"=>new{status_code=7,success=false},
                "/shows/1121"=>new{id=1121},
                _=>throw new Exception("Unexpected public endpoint "+uri.AbsolutePath)
            };
            if(Fault=="network"){
                if(uri.Host=="api.bgm.tv")throw new HttpRequestException("offline");
                if(uri.Host=="api.themoviedb.org")status=HttpStatusCode.TooManyRequests;
                if(uri.Host=="api.tvmaze.com")status=HttpStatusCode.Forbidden;
                if(uri.Host=="kitsu.app")payload=new{other=true};
            }
            return Task.FromResult(new HttpResponseMessage(status){Content=new StringContent(Json.Write(payload),Encoding.UTF8,"application/json")});
        }
    }
    static async Task PictureSources()
    {
        var ct=CancellationToken.None;
        var keys=new MemorySecrets();
        using var server=new PictureServer();
        using var cache=new ImageCache(Temp("kitsu-art"),server);
        using var store=new LibraryStore(Temp("kitsu-db"));
        using var online=new Providers(keys,server);
        online.ReplaceToken("tmdb","test-credential");online.ReplaceToken("bgm","test-credential");
        var catalog=new Catalog(store,online,cache,keys);
        Task<object?> Cmd(string key,object args)=>catalog.Execute(key,JsonSerializer.SerializeToElement(args),null,ct);
        Ok(Json.Read<Settings>("{}").HardwareAcceleration,"upgrade defaults to acceleration");
        Ok(Json.Read<Settings>("{}").KitsuArtwork,"extra image source enabled");
        Ok(Json.Read<Settings>("{}").ColorMode=="system","follow Windows on existing and new profiles");
        await Cmd("settings",new{colorMode="dark"});
        await Cmd("settings",new{colorMode="invalid"});
        Ok(store.ReadSettings().ColorMode=="dark","preserve the current theme on invalid updates");
        await Cmd("settings",new{colorMode="light"});
        Ok(Json.Read<Settings>("{}").FilterPremiereScores,"default to over 300 collectors in discovery score order");
        await Cmd("settings",new{filterPremiereScores=false});
        await Cmd("settings",new{hardwareAcceleration=false,kitsuArtwork=false});
        var p=store.Read().Settings;
        Ok(!p.HardwareAcceleration&&!p.KitsuArtwork&&p.Motion,"independent visual settings");
        Ok(p.ColorMode=="light","color mode persists across independent settings");
        await Cmd("settings",new{colorMode="system"});
        Ok(store.ReadSettings().ColorMode=="system","restore live system colors");
        Ok(!p.FilterPremiereScores,"other settings preserve disabled collector filter");
        await Cmd("settings",new{filterPremiereScores=true});
        Ok(store.Read().Settings.FilterPremiereScores,"persist enabled collector filter");
        Ok(p.StatusPriority=="watching" && p.LibraryOrder=="added" && p.MotionStyle=="soft","existing profiles gain calm transitions and grouped sorting");
        await Cmd("settings",new{libraryOrder="score",statusPriority="custom",reverseOrder=true,motionStyle="fade"});
        p=store.Read().Settings;
        Ok(p.StatusPriority=="custom" && p.LibraryOrder=="score" && p.ReverseOrder && p.MotionStyle=="fade","persist sort and motion preferences");
        await Cmd("settings",new{libraryOrder="invalid",statusPriority="invalid",motionStyle="invalid"});
        p=store.Read().Settings;
        Ok(p.StatusPriority=="custom" && p.LibraryOrder=="score" && p.MotionStyle=="fade","ignore unknown sort or motion modes");
        await Cmd("settings",new{statusPriority="wish",motionStyle="slow"});
        p=store.Read().Settings;
        Ok(p.StatusPriority=="wish" && p.LibraryOrder=="score" && p.MotionStyle=="slow","sort key independent of status priority");
        await Cmd("settings",new{kitsuArtwork=true});
        Eq(store.Read().Settings.HardwareAcceleration,false,"persist acceleration setting");
        Eq(store.Read().Settings.HomeCoverSize,"small","default home cover size unchanged");
        foreach(string size in new[]{"medium","large","small"}){
            await Cmd("settings",new{homeCoverSize=size});
            Eq(store.Read().Settings.HomeCoverSize,size,"persisted home cover size");
        }
        await Cmd("settings",new{homeCoverSize="giant"});
        Eq(store.Read().Settings.HomeCoverSize,"small","ignore unsupported home cover size");
        var sources=new[]{"bgm","tmdb","maze","kitsu"};
        var reach=await Task.WhenAll(sources.Select(key=>online.CheckNetwork(key,ct)));
        Ok(reach.All(x=>x.State=="ok")&&reach.Length==4,"public reachability incl. TMDB prompt");
        Eq(online.Connection("tmdb").State,"active","probe does not expire authenticated service");
        server.Fault="network";
        var partial=await Task.WhenAll(sources.Select(key=>online.CheckNetwork(key,ct)));
        Eq(string.Join(",",partial.Select(x=>x.State)),"offline,busy,restricted,failed","service status distinctions");
        Eq(online.Connection("bgm").State,"active","offline probe does not affect credentials");
        server.Fault="";
        var w=new Work{Kind="anime",Title="星际牛仔",Source="bgm",SourceId=253,BangumiId=253,Year=1998,Score=8,Dirty=true};
        store.Update(db=>db.Works.Add(w));
        var id=w.Id;
        var returned=(List<Meta>)(await Cmd("artSearch",new{id,query=w.Title,source="kitsu"}))!;
        Eq(returned.Count,1,"safe Kitsu results deduped");
        Ok(server.Urls.Last().Contains("COWBOY%20BEBOP",StringComparison.OrdinalIgnoreCase),"Chinese aliases resolved");
        Eq(returned[0].Original,"カウボーイビバップ","original name");
        Eq((await online.SearchKitsu("https://kitsu.app/anime/1",ct)).Single().Id,1L,"source link");
        Eq((await online.SearchKitsu("https://kitsu.io/anime/cowboy-bebop",ct)).Single().Year,1998,"slug search");
        Ok(server.Urls.Last().Contains("slug"),"slug resolved without following link");
        await Reject<ArgumentException>(()=>online.SearchKitsu("https://kitsu.app.other.invalid/anime/1",ct),"unrelated host");
        Ok(!ImageCache.Trusted("https://media.kitsu.app.example.org/art.jpg"),"lookalike CDN");
        var page=await catalog.Artwork(id,"kitsuAuto",0,1,false,ct);
        Eq(page.Sources.Single().SourceId,1L,"exact MAL to Kitsu ID");
        Eq(page.Images.Count,2,"poster and backdrop");
        Eq(page.Images.Single(p=>p.Role=="backdrop").Scope,"entry","indexed image belongs to the individual entry");
        Ok(await online.KitsuByIndex(AnimeIndex.Get(253)!,ct,new DateOnly(1998,10,1))==null,"same year, wrong broadcast date rejected");
        Ok(page.Images.All(x=>x.Url!=x.Preview&&x.Source=="kitsu"),"independent preview URLs");
        foreach(string invalid in new[]{"film","remake","ambiguous","blocked","mislink","badInclude"}){
            server.Fault=invalid;
            Eq((await catalog.Artwork(id,"kitsuAuto",0,1,false,ct)).Images.Count,0,"reject "+invalid);
        }
        server.Fault="otherSource";
        Eq((await catalog.Artwork(id,"kitsu",1,1,false,ct)).Images.Count,1,"skip bad host");
        server.Fault="";
        await catalog.SelectArtwork(id,"poster",page.Ticket,page.Images.FindIndex(p=>p.Role=="poster"),ct);
        var selected=store.Read().Get(id);
        Ok(selected.Locked.Contains("poster")&&cache.IsStored(selected.Poster),"Kitsu manual poster");
        server.Fault="strip";
        Ok(!await catalog.FillKitsu(selected,ct),"reject a 1899 by 300 strip");
        server.Fault="";
        Ok(await catalog.FillKitsu(selected,ct),"fills missing background with a 1899 by 459 Kitsu banner");
        var result=store.Read().Get(id);
        Ok(cache.IsStored(result.Backdrop)&&!result.Locked.Contains("backdrop"),"automatic art remains replaceable");
        Eq(result.Poster,selected.Poster,"preserves manual poster");
        Ok(result.BangumiId==253&&result.Dirty&&result.Score==8,"original binding and score untouched");
        Ok(!await catalog.FillKitsu(result,ct),"no redundant download");
        var linked=await catalog.Artwork(id,"kitsu",1,1,false,ct);
        Eq(linked.Images.Single(p=>p.Role=="backdrop").Scope,"entry","direct Kitsu match retained offline");
        store.Update(db=>{
            var entry=db.Get(id);
            entry.Backdrop="https://image.tmdb.org/t/p/original/shared.jpg";
            entry.Pictures.Add(new Picture("backdrop",entry.Backdrop){Source="tmdbTv"});
            entry.Locked.Add("backdrop");
        });
        Eq(await catalog.FillBackdrop(id,linked.Ticket,ct),null,"manual backdrop protected");
        store.Update(db=>db.Get(id).Locked.Remove("backdrop"));
        Ok(await catalog.FillBackdrop(id,linked.Ticket,ct)!=null,"validated 4.14:1 entry banner upgrades a series fallback");
        Eq(store.Read().Get(id).Backdrop,result.Backdrop,"season upgrade");
        Eq(await catalog.FillBackdrop(id,linked.Ticket,ct),null,"entry art not repeatedly replaced");
        Ok(!server.GotAuth,"no credentials sent to public endpoints");
        Console.WriteLine("Kitsu / GPU / network · "+count);
    }
}
