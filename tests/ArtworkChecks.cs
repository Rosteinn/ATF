using ATF;
using System.Net;
using System.Text;
using System.Text.Json;

public static partial class Checks
{
    sealed class GalleryHttp:HttpMessageHandler
    {
        public bool FailDownload,ReturnHtml,Offline,DropOnce;
        public bool WideDownload;
        public int AuthCode=200;
        public int BgmCode=200;
        public bool RefuseSeason;
        public int Pictures;
        public string Username="tester";
        public readonly List<(string Url,bool Auth)> Requests=new();
        public TaskCompletionSource<bool>? Pause;
        public readonly TaskCompletionSource<bool> Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var uri=request.RequestUri!;
            lock(Requests)Requests.Add((uri.AbsoluteUri,request.Headers.Authorization!=null));
            if(Offline)throw new HttpRequestException("offline");
            if(DropOnce){DropOnce=false;throw new HttpRequestException("interrupted");}
            if(Pause!=null){Entered.TrySetResult(true);await Pause.Task.WaitAsync(ct);}
            if(uri.Host=="lain.bgm.tv"){
                // Progressive JPEG with a preceding APP segment, or portrait
                // baseline JPEG. Only the header is read for aspect ratio.
                byte[] header=uri.AbsolutePath switch{
                    "/wide.jpg"=>new byte[]{255,216,255,224,0,4,0,0,255,194,0,11,8,2,208,5,0,1,1,17,0,255,217},
                    "/invalid.jpg"=>new byte[]{255,216,255,224,255,255,0,0,255,192,0,0,0,0},
                    "/wide.png"=>new byte[]{137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82,0,0,5,0,0,0,2,208},
                    "/wide.webp"=>new byte[]{82,73,70,70,22,0,0,0,87,69,66,80,86,80,56,88,10,0,0,0,0,0,0,0,255,4,0,207,2,0},
                    "/simple.webp"=>new byte[]{82,73,70,70,22,0,0,0,87,69,66,80,86,80,56,32,10,0,0,0,0,0,0,157,1,42,0,5,208,2},
                    "/lossless.webp"=>new byte[]{82,73,70,70,17,0,0,0,87,69,66,80,86,80,56,76,5,0,0,0,47,255,196,179,0},
                    _=>new byte[]{255,216,255,192,0,11,8,7,189,5,120,1,1,17,0,255,217}
                };
                return new(HttpStatusCode.OK){Content=new ByteArrayContent(header)};
            }
            if(uri.Host is "image.tmdb.org" or "static.tvmaze.com"){
                Pictures++;
                if(FailDownload)return new(HttpStatusCode.BadGateway);
                if(WideDownload)return new(HttpStatusCode.OK){Content=new ByteArrayContent(
                    new byte[]{255,216,255,224,0,4,0,0,255,194,0,11,8,2,208,5,0,1,1,17,0,255,217})};
                var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
                return new(HttpStatusCode.OK){Content=new ByteArrayContent(ReturnHtml?Encoding.UTF8.GetBytes("<html>not an image</html>"):png)};
            }
            if(uri.Host=="api.themoviedb.org"&&AuthCode!=200)return new((HttpStatusCode)AuthCode);
            if(uri.Host=="api.bgm.tv"&&BgmCode!=200)return new((HttpStatusCode)BgmCode);
            if(RefuseSeason&&uri.AbsolutePath.Contains("/season/"))return new(HttpStatusCode.NotFound);
            object MediaSet()=>new{
                posters=Enumerable.Range(1,34).Select(n=>new{file_path="/p"+n+".jpg",iso_639_1=n%2==0?"fr":"zh",width=1200,height=1800,vote_average=n*.2}),
                backdrops=Enumerable.Range(1,96).Select(n=>new{file_path="/b"+n+".jpg",width=3840,height=2160}),
                logos=new[]{new{file_path="/logo.png"},new{file_path="/logo.png"},new{file_path="/../bad.jpg"}}
            };
            object data=uri.AbsolutePath switch {
                "/3/authentication"=>new{success=true},
                "/3/tv/44/images" or "/3/movie/66/images"=>MediaSet(),
                "/3/tv/44/season/2/images"=>new{posters=new[]{new{file_path="/onlyseason.jpg"},new{file_path="/p2.jpg"}}},
                "/3/tv/44/season/2"=>new{episodes=new[]{new{episode_number=4,still_path="/e4.png"}}},
                "/3/tv/94664/season/1" or "/3/tv/94664/season/2" or "/3/tv/94664/season/3"=>
                    new{episodes=Enumerable.Range(1,uri.AbsolutePath[^1] switch{'1'=>23,'2'=>24,_=>14})
                        .Select(n=>new{episode_number=n,still_path="/e"+n+".jpg"})},
                "/v0/me"=>new{username=Username,nickname="新昵称"},
                "/v0/subjects/253"=>new{id=253,name="Portrait sample",type=2,images=new{large="https://lain.bgm.tv/large.jpg",medium="https://lain.bgm.tv/m.jpg"}},
                "/v0/subjects/316007"=>new{id=316007,name="Landscape sample",type=2,images=new{large="https://lain.bgm.tv/wide.jpg"}},
                "/v0/subjects/99"=>new{id=99,type=2,images=new{large="https://lain.bgm.tv/invalid.jpg"}},
                "/v0/subjects/91"=>new{id=91,type=2,images=new{large="https://lain.bgm.tv/wide.png"}},
                "/v0/subjects/92"=>new{id=92,type=2,images=new{large="https://lain.bgm.tv/wide.webp"}},
                "/v0/subjects/93"=>new{id=93,type=2,images=new{large="https://lain.bgm.tv/simple.webp"}},
                "/v0/subjects/94"=>new{id=94,type=2,images=new{large="https://lain.bgm.tv/lossless.webp"}},
                "/v0/episodes"=>new{data=Array.Empty<object>(),total=0},
                "/shows/41/images"=>new[]{
                    new{type="poster",resolutions=new{original=new{url="https://static.tvmaze.com/poster.jpg",width=800,height=1200}}},
                    new{type="banner",resolutions=new{original=new{url="https://static.tvmaze.com/wide.jpg",width=800,height=120}}},
                    new{type="background",resolutions=new{original=new{url="https://static.tvmaze.com/land.jpg",width=3840,height=2160}}},
                    new{type="background",resolutions=new{original=new{url="https://example.net/untrusted.jpg",width=3840,height=2160}}},
                    new{type="poster",resolutions=new{original=new{url="https://static.tvmaze.com/poster.jpg",width=800,height=1200}}}
                },
                "/shows/41/seasons"=>new[]{new{number=2,image=new{original="https://static.tvmaze.com/poster-season2.jpg"}}},
                "/shows/41/episodes"=>new[]{new{season=1,number=1,image=new{original="https://static.tvmaze.com/other.jpg"}},new{season=2,number=6,image=new{original="https://static.tvmaze.com/correct.jpg"}}},
                _=>throw new Exception("Unexpected endpoint "+uri.Host+uri.AbsolutePath)
            };
            return new(HttpStatusCode.OK){Content=new StringContent(Json.Write(data),Encoding.UTF8,"application/json")};
        }
    }
    static async Task Reject<T>(Func<Task> task,string message) where T:Exception
    {
        try{await task();}catch(T){count++;return;}
        throw new Exception("Expected error "+message);
    }
    static async Task ArtworkChecks()
    {
        var keys=new MemorySecrets();
        using var media=new GalleryHttp();
        using var api=new GalleryHttp();
        using var store=new LibraryStore(Temp("art-db"));
        var artDir=Temp("art-gallery");
        using var images=new ImageCache(artDir,media);
        using var net=new Providers(keys,api);
        var c=new Catalog(store,net,images,keys);
        var ct=CancellationToken.None;
        Task<object?> Cmd(string name,object args)=>c.Execute(name,JsonSerializer.SerializeToElement(args),null,ct);
        Eq(net.Connection("tmdb").State,"none","no credentials");
        Eq(net.Connection("bgm").Saved,false,"empty account");
        await Cmd("checkConnections",new{provider="tmdb"});
        await Cmd("checkConnections",new{provider="bgm"});
        Eq(api.Requests.Count,0,"no credentials do not contact providers");
        keys.Set("tmdb","demo-tmdb-secret");
        keys.Set("bgm","demo-bgm-secret");
        Eq(net.Connection("tmdb").State,"pending","await contact");
        await c.VerifyConnections("",ct);
        Eq(net.Connection("tmdb").State,"active","TMDB verified");
        Eq(net.Connection("bgm").State,"active","BGM verified");
        Eq(store.Read().Settings.BangumiDisplay,"新昵称","sync name");
        var summary=Json.Write(c.Snapshot());
        Ok(!summary.Contains("demo-tmdb-secret")&&!summary.Contains("demo-bgm-secret"),"tokens not in snapshot");
        api.Offline=true;
        await c.VerifyConnections("",ct);
        Eq(net.Connection("tmdb").State,"offline","timeout not treated as revocation");
        Ok(net.Connection("tmdb").Saved&&net.Has("bgm"),"preserve credentials");
        api.Offline=false;api.AuthCode=403;api.BgmCode=429;
        await c.VerifyConnections("",ct);
        Eq(net.Connection("tmdb").State,"restricted","forbidden not necessarily expired");
        Eq(net.Connection("bgm").State,"offline","rate limited");
        api.AuthCode=401;api.BgmCode=401;
        await c.VerifyConnections("",ct);
        Eq(net.Connection("tmdb").State,"expired","invalidated TMDB");
        Ok(!net.Has("bgm")&&net.Connection("bgm").Saved,"BGM expired not usable");
        api.Offline=true;await c.VerifyConnections("bgm",ct);
        Eq(net.Connection("bgm").State,"expired","offline check cannot mask known expiry");
        api.Offline=false;api.AuthCode=200;api.BgmCode=200;
        await c.VerifyConnections("tmdb",ct);
        Eq(net.Connection("tmdb").State,"active","validation restored");
        Eq(net.Connection("bgm").State,"expired","other provider unchanged");
        api.Username="different";
        await c.VerifyConnections("bgm",ct);
        Eq(net.Connection("bgm").State,"changed","account mismatch pauses sync");
        Eq(store.Read().Settings.BangumiUser,"tester","cannot silently switch accounts");
        api.Username="tester";await c.VerifyConnections("bgm",ct);
        Eq(net.Connection("bgm").State,"active","account restored");
        api.AuthCode=401;
        await Reject<ProviderException>(()=>Cmd("credential",new{provider="tmdb",token="new-but-invalid"}),"reject bad credential");
        Eq(keys.Get("tmdb"),"demo-tmdb-secret","preserve saved token");
        Eq(net.Connection("tmdb").State,"active","failed new token should not revoke old one");
        await Reject<ProviderException>(()=>net.Images(new("tmdbTv",44,2),false,ct),"401 during artwork request");
        Eq(net.Connection("tmdb").State,"expired","immediate failed-request expiry");
        api.AuthCode=200;
        await Cmd("credential",new{provider="tmdb",token="replacement-test"});
        Eq(net.Connection("tmdb").State,"active","new token connected");
        api.BgmCode=401;
        await Reject<ProviderException>(()=>net.Images(new("bgm",253),false,ct),"public request rejected");
        Eq(net.Connection("bgm").State,"active","public API 401 cannot expire personal account");
        api.BgmCode=200;

        var w=new Work{Title="测试作品",Kind="anime",Score=9,Source="bgm",SourceId=253,BangumiId=253,AlternateTvId=41,Season=2,
            Confirmed=true,Comment="保留短评",Dirty=true,LastPlay=DateTimeOffset.UtcNow,Files=new(){new Video{Number=6,Watched=true}}};
        store.Update(db=>db.Works.Add(w));
        var id=w.Id;
        var alias=Catalog.ArtQuery(w,"maze","星际牛仔");
        Ok(alias.ToLowerInvariant().Contains("cowboy"),"TVmaze uses the indexed English name for a known Chinese alias");
        Eq(Catalog.ArtQuery(w,"maze","other title"),"other title","respect manual title");
        Eq(Catalog.ArtQuery(w,"maze","1121"),"1121","respect direct ID");
        Eq(Catalog.ArtQuery(w,"tmdbTv","星际牛仔"),"星际牛仔","no translation for TMDB");
        var initial=(ArtPage)(await Cmd("artwork",new{id}))!;
        Ok(initial.Sources.Any(x=>x.Source=="maze"&&x.SourceId==41),"linked show available");
        Ok(initial.Sources.Any(x=>x.Source=="bgm"&&x.SourceId==253),"correct Bangumi lookup");
        var gallery=await c.Artwork(id,"tmdbTv",44,2,false,ct);
        Eq(gallery.Images.Count(p=>p.Role=="backdrop"),96,"all backgrounds above old cap");
        Ok(gallery.Images.Where(p=>p.Role=="backdrop").All(p=>p.Scope=="series"),"show images are shared");
        Eq(gallery.Images.Count(p=>p.Role=="poster"),35,"all posters plus season");
        Eq(gallery.Images.Count(p=>p.Role=="logo"),1,"no duplicates, no path traversal");
        Ok(gallery.Images.Any(p=>p.Language=="fr"),"no narrow language filter");
        Ok(gallery.Images.Any(p=>p.Caption=="第 2 季"),"season poster");
        Ok(gallery.Images.All(p=>p.Url.Contains("/original/")&&p.Url!=p.Preview),"full image and thumbnail");
        Ok(api.Requests.Where(x=>x.Url.Contains("/images")).All(x=>!x.Url.Contains("language=")),"request all languages");
        Eq(media.Pictures,0,"opening gallery does not cache all originals");
        var movie=await c.Artwork(id,"tmdbMovie",66,1,false,ct);
        Eq(movie.Images.Count,131,"complete film gallery");
        api.RefuseSeason=true;
        var part=await c.Artwork(id,"tmdbTv",44,2,false,ct);
        Eq(part.Images.Count,131,"main artwork survives season failure");Eq(part.Notes.Count,1,"partial result signalled");
        api.RefuseSeason=false;
        var tv=await c.Artwork(id,"maze",41,2,false,ct);
        Eq(tv.Images.Count,4,"show image role mapping, duplicates, allow list");
        Eq(tv.Images.Count(p=>p.Role=="backdrop"),2,"include banners");
        var still=await c.Artwork(id,"maze",41,2,true,ct);
        Ok(still.Images.Count==1&&still.Images[0].Still&&still.Images[0].Caption=="第 6 集","season scoped opt-in stills");
        var linked=await c.Artwork(id,"tmdbTv",44,2,true,ct);
        Eq(linked.Images.Single().Still,true,"TMDB still");
        foreach(var (subject,season,startEpisode,endEpisode) in new[]{(277554,1,1,11),(325585,1,12,23),(373247,2,1,12),(444557,2,13,24),(501963,3,1,14)}){
            var item=new Work{Kind=Media.Anime,Title="季度测试",Source="bgm",SourceId=subject,BangumiId=subject};
            store.Update(db=>db.Works.Add(item));
            var target=c.ArtworkSources(item).Single(x=>x.Source=="tmdbTv");
            Eq(target,new ArtSource("tmdbTv",94664,season),"linked TMDB season");
            var frames=await c.Artwork(item.Id,target.Source,target.SourceId,target.Season,true,ct);
            Ok(frames.Images.Select(x=>x.Caption).SequenceEqual(Enumerable.Range(startEpisode,endEpisode-startEpisode+1).Select(n=>$"第 {n} 集")),
                "TMDB season partition "+subject);
            Eq(await c.FillBackdrop(item.Id,frames.Ticket,ct),null,"stills never auto-fill");
            if(subject==444557){
                Eq((await c.Artwork(item.Id,"tmdbTv",94664,1,true,ct)).Images.Count,23,"no partition on other season");
                Eq((await c.Artwork(item.Id,"tmdbTv",44,2,true,ct)).Images.Count,1,"no partition on unrelated series");
            }
            store.Update(db=>db.Works.RemoveAll(x=>x.Id==item.Id));
        }
        var bg=await c.Artwork(id,"bgm",253,1,false,ct);
        Eq(bg.Images.Single().Role,"poster","portrait subject visual stays in covers");
        Eq((bg.Images.Single().Width,bg.Images.Single().Height),(1400,1981),"Bangumi portrait resolution");
        var wide=await c.Artwork(id,"bgm",316007,1,false,ct);
        Eq(wide.Images.Count,2,"landscape subject visual available in both tabs");
        var landscape=wide.Images.Single(p=>p.Role=="backdrop");
        Eq((landscape.Width,landscape.Height,landscape.Source),(1280,720,"bgm"),"Bangumi landscape resolution");
        Eq(landscape.Url,wide.Images.Single(p=>p.Role=="poster").Url,"reuse same cached image for both roles");
        var malformed=await c.Artwork(id,"bgm",99,1,false,ct);
        Eq(malformed.Images.Single().Role,"poster","broken header cannot invent a landscape");
        await Reject<ArgumentException>(()=>c.SelectArtwork(id,"backdrop",bg.Ticket,0,ct),"portrait cannot be used as a backdrop");
        await c.SelectArtwork(id,"backdrop",wide.Ticket,wide.Images.IndexOf(landscape),ct,38);
        var applied=store.Read().Get(id);
        Eq(applied.Backdrop,landscape.Url,"select landscape from Bangumi");
        Eq(applied.BangumiId,w.BangumiId,"manual image lookup never rebinds the work");
        Eq(applied.Poster,"","landscape does not overwrite the cover");
        var manual=(await c.Artwork(id,"library",0,1,false,ct)).Images.Single(p=>p.Role=="backdrop"&&p.Current);
        Eq((manual.Source,manual.Width,manual.Height),("bgm",1280,720),"manual choice keeps source offline");
        Ok(applied.Pictures.All(p=>p.Url!=landscape.Url),"manual source does not alter metadata defaults");
        Eq(media.Requests.Count(r=>r.Url=="https://lain.bgm.tv/wide.jpg"),1,"cache reuse");
        Ok(media.Requests.All(x=>!x.Auth),"artwork host never receives credentials");
        Ok(api.Requests.Where(x=>x.Url.StartsWith("https://api.tvmaze.com")).All(x=>!x.Auth),"TVmaze never receives secrets");
        await Reject<ArgumentException>(()=>c.SelectArtwork("other","backdrop",gallery.Ticket,0,ct),"wrong work");
        await Reject<ArgumentException>(()=>c.SelectArtwork(id,"backdrop","unknown",0,ct),"invalid ticket");
        await Reject<ArgumentException>(()=>c.SelectArtwork(id,"backdrop",gallery.Ticket,-1,ct),"negative selection");
        var first=gallery.Images.FindIndex(x=>x.Role=="backdrop");
        await Reject<ArgumentException>(()=>c.SelectArtwork(id,"poster",gallery.Ticket,first,ct),"wrong role");
        await Cmd("selectArtwork",new{id,role="backdrop",ticket=gallery.Ticket,index=first,focus=28});
        var chose=store.Read().Get(id);
        Ok(images.IsStored(chose.Backdrop),"chosen image cached");
        Eq(chose.Poster,"","cover unaffected");Eq(chose.Focus,28,"persisted crop");
        Ok(chose.Locked.Contains("backdrop")&&!chose.Locked.Contains("poster"),"only selected role locked");
        Eq(chose.Score,9,"no score write");Eq(chose.Comment,w.Comment,"no review write");
        Eq(chose.LastPlay,w.LastPlay,"no history write");Eq(Json.Write(chose.Files),Json.Write(w.Files),"local file states untouched");
        Eq(chose.BangumiId,w.BangumiId,"not a re-match");
        await c.SelectArtwork(id,"backdrop",gallery.Ticket,first,ct);
        Eq(media.Pictures,1,"reuse cached choice");
        var poster=gallery.Images.FindIndex(x=>x.Role=="poster");
        media.FailDownload=true;
        await Reject<IOException>(()=>c.SelectArtwork(id,"poster",gallery.Ticket,poster,ct),"image host outage");
        Eq(store.Read().Get(id).Poster,"","no mutation on download failure");
        media.FailDownload=false;media.ReturnHtml=true;
        await Reject<InvalidDataException>(()=>c.SelectArtwork(id,"poster",gallery.Ticket,poster,ct),"reject HTML response");
        media.ReturnHtml=false;
        await c.SelectArtwork(id,"poster",gallery.Ticket,poster,ct);
        var both=store.Read().Get(id);
        Ok(images.IsStored(both.Poster)&&both.Poster!=chose.Backdrop,"independent cover cache");Eq(both.Backdrop,chose.Backdrop,"kept background");
        Catalog.Apply(both,new Meta{Source="bgm",Id=253,Title="Web title",Pictures=new(){new("poster","https://lain.bgm.tv/poster.jpg"),new("backdrop","https://image.tmdb.org/t/p/w1280/backdrop.jpg")}},false);
        Eq(both.Focus,28,"changing cover preserves horizontal crop");
        Eq(both.Poster,store.Read().Get(id).Poster,"manual cover survives refresh");Eq(both.Backdrop,chose.Backdrop,"manual background survives refresh");
        await c.SelectArtwork(id,"backdrop",still.Ticket,0,ct);
        var after=await c.Artwork(id,"library",0,2,false,ct);
        Ok(after.Images.Any(p=>p.Url==chose.Backdrop&&!p.Current),"can return to previous picture");
        Ok(after.Images.Any(p=>p.Url==landscape.Url&&p.Source=="bgm"&&!p.Current),"history keeps manual Bangumi label");
        Eq(after.Images.Count(x=>x.Role=="backdrop"&&x.Current),1,"one current image");
        Ok(media.Requests.All(x=>!x.Auth),"never forward credentials to image CDN");
        Ok(!images.IsStored(ImageCache.LocalUrl+"../secrets/foo.bin"),"untrusted path");
        store.Update(db=>db.Get(id).Season=3);
        await Reject<InvalidOperationException>(()=>c.SelectArtwork(id,"poster",gallery.Ticket,poster,ct),"stale association");
        await Cmd("disconnect",new{provider="tmdb"});
        Eq(net.Connection("tmdb").State,"none","disconnected");
        await Reject<ProviderException>(()=>c.Artwork(id,"tmdbMovie",66,1,false,ct),"missing token");
        var before=api.Requests.Count;
        api.DropOnce=true;
        foreach(int sample in new[]{91,92,93,94}){
            var file=(await c.Artwork(id,"bgm",sample,1,false,ct)).Images.Single(p=>p.Role=="backdrop");
            Eq((file.Width,file.Height),(1280,720),"PNG/WebP recognition "+sample);
        }
        Eq(api.Requests.Count-before,5,"one dropped anonymous connection retried once");
        before=api.Requests.Count;api.BgmCode=429;
        await Reject<ProviderException>(()=>c.Artwork(id,"bgm",91,1,false,ct),"honor throttling");
        Eq(api.Requests.Count-before,1,"no retry after rate limit");
        api.BgmCode=200;
        var auto=new Work{Kind="anime",Title="Unmatched"};
        store.Update(db=>db.Works.Add(auto));
        await c.Match(auto.Id,"bgm",316007,true,false,ct);
        var automatic=store.Read().Get(auto.Id);
        Eq(automatic.Backdrop,landscape.Url,"wide Bangumi image fills an empty backdrop");
        Eq(automatic.Poster,automatic.Backdrop,"one cached file for two roles");
        Ok(automatic.CanUpdate("backdrop")&&automatic.ApprovedBackdrop=="","automatic picture stays unlocked and protected");
        before=api.Requests.Count;
        var offline=await c.Artwork(auto.Id,"library",0,1,false,ct);
        Eq(offline.Images.Count(p=>p.Current&&p.Source=="bgm"&&p.Width==1280),2,"preserve source and size offline");
        Eq(api.Requests.Count,before,"cached sources use no network");
        store.Update(db=>db.Get(auto.Id).Backdrop=chose.Backdrop);
        await c.Match(auto.Id,"bgm",316007,false,false,ct);
        Eq(store.Read().Get(auto.Id).Backdrop,chose.Backdrop,"fallback keeps an existing backdrop");
        await c.Match(auto.Id,"bgm",253,true,false,ct);
        Eq(store.Read().Get(auto.Id).Backdrop,"","portrait does not fill a backdrop");
        store.Update(db=>LibraryActions.SetImage(db.Get(auto.Id),"backdrop",chose.Backdrop,true));
        await c.Match(auto.Id,"bgm",316007,true,false,ct);
        Eq(store.Read().Get(auto.Id).Backdrop,chose.Backdrop,"fallback respects a locked backdrop");
        Eq(store.Check(),"ok","integrity after image changes");
        using var otherHttp=new GalleryHttp{AuthCode=401,Pause=new()};
        using var check=new Providers(keys,otherHttp);
        check.ReplaceToken("tmdb","test-old");
        var request=check.CheckSession("tmdb","",ct);
        await otherHttp.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        check.ReplaceToken("tmdb","test-new");otherHttp.Pause.SetResult(true);await request;
        Eq(check.Connection("tmdb").State,"active","late response ignored after credential change");
        Console.WriteLine($"Image picker + sessions · {count}");
    }
}
