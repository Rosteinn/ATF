using ATF;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

public static partial class Checks
{
    // All identities and responses here are local fixtures. The tests never contact either server.
    sealed class RouteHttp:HttpMessageHandler
    {
        public string Fault="";
        public int Requests;
        public int Official;
        public int Mirror;
        public TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var url=request.RequestUri!;
            Interlocked.Increment(ref Requests);
            bool mirror=url.Host is "api.agm.lat" or "lain.agm.lat";
            if(mirror){
                Interlocked.Increment(ref Mirror);
                if(request.Headers.Authorization!=null||request.Headers.Contains("Cookie")||request.Headers.Referrer!=null||
                   url.Scheme!="https"||url.UserInfo!=""||!url.IsDefaultPort)
                    throw new InvalidOperationException("Mirror request must be anonymous");
            }else if(url.Host=="api.bgm.tv")Interlocked.Increment(ref Official);
            HttpResponseMessage Result(object body)=>new(HttpStatusCode.OK){
                Content=new StringContent(Json.Write(body),Encoding.UTF8,"application/json")};
            if(url.Host=="api.themoviedb.org")return Result(new{success=true});
            if(url.Host=="api.tvmaze.com")return Result(new{id=1121});
            if(url.Host=="kitsu.app")return Result(new{data=new{id="1",type="anime"}});
            switch(Fault){
                case "slow":Started.TrySetResult();await Task.Delay(Timeout.Infinite,ct);break;
                case "timeout":throw new TaskCanceledException();
                case "reset":throw new HttpRequestException("Connection reset",new IOException("socket",
                    new SocketException((int)SocketError.ConnectionReset)));
                case "tls":throw new HttpRequestException("certificate error",new System.Security.Authentication.AuthenticationException());
                case "malformed":return Result(new{bad=true});
                case "redirect":return new(HttpStatusCode.Redirect){Headers={Location=new Uri("https://other.invalid/")}};
            }
            if(int.TryParse(Fault,out var status))return new((HttpStatusCode)status);
            if(url.Host=="lain.agm.lat"&&url.PathAndQuery=="/pic/cover/l/aa/bb/940001_demo.jpg")
                return new(HttpStatusCode.OK){Content=new ByteArrayContent(new byte[]{255,216,255,224,0,16,74,70,73,70,0,1})};
            if(url.AbsolutePath=="/v0/me"&&!mirror&&request.Headers.Authorization?.Parameter=="fake-token")
                return Result(new{username="demo"});
            if(url.AbsolutePath=="/v0/subjects/253"&&request.Method==HttpMethod.Get)return Result(new{id=253});
            if(url.AbsolutePath=="/v0/search/subjects"&&request.Method==HttpMethod.Post){
                var json=Json.Read<JsonElement>(await request.Content!.ReadAsStringAsync(ct));
                if(json.EnumerateObject().Count()!=2||json.S("keyword")!="镜像测试"||json.At("filter").B("nsfw",true)||
                   json.At("filter").At("type").Items().Single().GetInt32()!=2)
                    throw new InvalidOperationException("Unexpected search fields");
            }else if(url.AbsolutePath!="/v0/subjects"||request.Method!=HttpMethod.Get)
                throw new InvalidOperationException("Unexpected endpoint or method");
            var item=new{id=940001,type=2,name_cn=mirror?"镜像测试":"官网测试",name="Mirror Story",platform="TV",
                images=new{large="https://lain."+(mirror?"agm.lat":"bgm.tv")+"/pic/cover/l/aa/bb/940001_demo.jpg"}};
            return Result(new{total=1,offset=0,data=new[]{item}});
        }
    }

    static async Task BangumiNetworkChecks()
    {
        var start=count;
        var keys=new MemorySecrets();keys.Set("bgm","fake-token");
        var api=new RouteHttp();
        using var net=new Providers(keys,api);
        using var art=new ImageCache(Temp("route/art"),new RouteHttp());
        using var db=new LibraryStore(Temp("route"));
        var c=new Catalog(db,net,art,keys);
        var reasons=new List<BangumiInterruption>();
        net.BangumiInterrupted+=reasons.Add;
        Task<object?> Run(string name,object input)=>c.Execute(name,JsonSerializer.SerializeToElement(input),null,default);
        Task Switch(bool on)=>Run("bangumiNetwork",new{mode=on?"mirror":"official",confirmed=on});
        async Task Reject<T>(Task action,string name)where T:Exception{
            try{await action;}catch(T){Ok(true,name);return;}
            throw new Exception("Expected "+typeof(T).Name+" · "+name);
        }
        Ok(!net.UsingMirror&&!db.ReadSettings().BangumiMirror,"official by default");
        await Reject<ArgumentException>(Run("bangumiNetwork",new{mode="mirror"}),"explicit confirmation");
        await Reject<ArgumentException>(Run("bangumiNetwork",new{mode="other",confirmed=true}),"fixed destinations only");
        await Run("settings",new{bangumiMirror=true});
        Ok(!db.ReadSettings().BangumiMirror&&!net.UsingMirror,"preference cannot bypass confirmation");
        await Reject<OperationCanceledException>(c.Premieres(2026,0,true,new CancellationToken(true)),"cancelled");
        foreach(var error in new[]{"401","403","429","500","tls","malformed","redirect"}){
            api.Fault=error;
            await Reject<ProviderException>(c.Premieres(2026,0,true,default),error);
        }
        Eq(reasons.Count,0,"HTTP, malformed response, TLS and user cancellation never offer a mirror");
        foreach(var error in new[]{"timeout","reset"}){
            api.Fault=error;
            await Reject<ProviderException>(c.Premieres(2026,0,true,default),error);
        }
        Ok(reasons.SequenceEqual(new[]{BangumiInterruption.Timeout,BangumiInterruption.Reset}),"correct reason, once per failed request");
        Ok(!net.UsingMirror&&api.Mirror==0,"no unapproved traffic");
        api.Fault="";
        var first=await c.Premieres(2026,0,false,default);
        Eq(first.Items.Single().Subject.Title,"官网测试","official data");
        db.Update(lib=>{
            lib.Settings.BangumiSync=true;lib.Settings.BangumiUser="demo";lib.Settings.BangumiPrivate=false;
            lib.Settings.FetchMetadata=false;
        });
        var old=(string)(await Run("wish",new{kind="anime",title="原有待看"}))!;
        Ok(db.Read().Get(old).PendingBangumi!=null,"prior queued change");
        api.Fault="slow";
        var pending=net.Me("fake-token",default);
        await api.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Switch(true);
        await Reject<OperationCanceledException>(pending,"switch cancels in-flight official account validation");
        Eq(reasons.Count,2,"switch does not trigger another prompt");
        Ok(net.UsingMirror&&db.ReadSettings().BangumiMirror&&net.Connection("bgm") is {Saved:true,Usable:false,State:"paused"},
            "session suspended, credential kept");
        api.Fault="";
        int before=api.Requests;
        foreach(var action in new[]{"import","pull","push","setVisibility","cloudVisibility","syncBangumi","credential","disconnect","checkConnections"})
            await Reject<InvalidOperationException>(Run(action,new{provider="bgm",token="fake-token"}),action);
        await Reject<InvalidOperationException>(Run("settings",new{bangumiPrivate=false}),"blocked account preference");
        await Reject<ProviderException>(net.Me("fake-token",default),"block authenticated requests at network boundary");
        await Reject<ArgumentException>(Run("searchBangumi",new{query=@"C:\library\private.mkv"}),"block local path");
        Eq((await c.SyncBangumi("",null,default)).Written,0,"background sync paused");
        Eq(api.Requests,before,"no personal traffic");
        Ok(db.Read().Get(old).PendingBangumi!=null,"switch keeps earlier pending changes");
        await Run("status",new{id=old,status=3});
        Ok(db.Read().Get(old) is {Status:3,PendingBangumi:null,Dirty:true},"new local status supersedes old queued wish");
        var mirror=await c.Premieres(2026,0,false,default);
        Eq(mirror.Items.Single().Subject.Title,"镜像测试","mirror never inherits fresh official listing");
        var image=mirror.Items.Single().Subject.Poster;
        Eq(image,"https://lain.bgm.tv/pic/cover/l/aa/bb/940001_demo.jpg","store official cover identity");
        Eq(ImageCache.PictureType(await art.ReadMirrorCover(image,default)),".jpg","load approved cover anonymously");
        foreach(var invalid in new[]{image+"?token=fake",image.Replace("cover","user"),image.Replace("https","http"),image.Replace("lain.bgm.tv","unrelated.invalid")})
            await Reject<InvalidDataException>(art.ReadMirrorCover(invalid,default),"only public cover paths");
        var page=(BangumiSearchPage)(await Run("searchBangumi",new{query="镜像测试"}))!;
        Eq(page.Items.Single().Subject.Title,"镜像测试","anonymous public search");
        before=api.Requests;
        var diagnostic=await net.CheckNetwork("mirror",default);
        Ok(api.Requests==before+1&&diagnostic.State=="ok"&&diagnostic.Host=="api.agm.lat","diagnose only the selected host");
        var title=await c.AddPremiere(2026,0,940001,default);
        Ok(db.Read().Get(title.Id) is {Status:1,PendingBangumi:null,Dirty:true},"wish stays local");
        await Reject<InvalidOperationException>(Run("rate",new{id=title.Id,status=1,score=7,comment="测试"}),"personal rating disabled");
        var film=(string)(await Run("wish",new{kind="movie",title="本地影片"}))!;
        await Run("rate",new{id=film,status=2,score=7,comment="本机短评"});
        Eq(db.Read().Get(film).Score,7,"local movie rating remains available");
        api.Fault="timeout";
        await Reject<ProviderException>(c.Premieres(2026,1,false,default),"mirror timeout");
        Eq(reasons.Count,2,"no recursive mirror prompts");
        api.Fault="";
        var saved=c.Backups.Save(false,default)!;
        using(var reopened=new Providers(keys,new RouteHttp()))
        using(var otherArt=new ImageCache(Temp("route/art"))){
            var other=new Catalog(db,reopened,otherArt,keys);
            Ok(reopened.UsingMirror,"stored preference initializes next launch");
            var cache=await other.Premieres(2026,0,false,default);
            Ok(cache.Cached&&cache.Items.Single().Subject.Title=="镜像测试","stored mirror cache");
        }
        await Switch(false);
        Ok(net.Has("bgm")&&!net.UsingMirror&&db.ReadSettings().BangumiSync&&!db.ReadSettings().BangumiPrivate,"original account preferences restored");
        Eq((await net.Me("fake-token",default)).Username,"demo","official account available");
        var again=await c.Premieres(2026,0,false,default);
        Ok(again.Cached&&again.Items.Single().Subject.Title=="官网测试","retain separate official cache");
        var file=Fixture("mirror-files/Mirror Story - 01.mkv");
        Eq(c.Scan(new[]{new MediaRoot{Kind=Media.Anime,Path=Path.GetDirectoryName(file)!}},default).Created,0,"late file attaches to local wish");
        Ok(db.Read().Get(title.Id) is {Files.Count:1,PendingBangumi:null,Dirty:true},"no delayed mirror upload on scan");
        before=api.Requests;
        await c.SyncBangumi("",null,default);
        Eq(api.Requests,before,"returning to official does not submit local changes");
        await Run("status",new{id=title.Id,status=3});
        Eq(db.Read().Get(title.Id).PendingBangumi?.Status,3,"new official status can sync normally");
        c.Backups.Restore(saved.Path,c.Backups.Inspect(saved.Path).Fingerprint,default);
        Ok(!db.ReadSettings().BangumiMirror&&!net.UsingMirror,"backup cannot import mirror consent");
        Console.WriteLine($"Bangumi mirror · {count-start} checks");
    }
}
