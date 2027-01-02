using System.Net;
using System.Text;
using System.Text.Json;
using ATF;

public static partial class Checks
{
    sealed class SiteWire:HttpMessageHandler
    {
        public int Calls;
        public string LastHost="";
        public bool Wait;
        public int TlsFailures;
        public bool Busy;
        public TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            var u=request.RequestUri!;
            LastHost=u.Host;
            Ok(u.Scheme=="https"&&u.IsDefaultPort&&u.UserInfo==""&&u.Query==""&&u.Fragment=="","fixed HTTPS endpoint");
            Ok(request.Content==null&&request.Headers.Authorization==null&&!request.Headers.Contains("Cookie")&&
               request.Headers.Referrer==null&&request.Headers.ProxyAuthorization==null,"no credentials or user data");
            if(Wait){Started.TrySetResult();await Task.Delay(Timeout.Infinite,ct);}
            if(TlsFailures>0){
                TlsFailures--;
                throw new HttpRequestException(HttpRequestError.SecureConnectionError,"Simulated TLS failure");
            }
            if(Busy)return new(HttpStatusCode.TooManyRequests);
            string? data=u.Host switch{
                "api.bgm.tv" or "api.agm.lat"=>"{\"id\":253}",
                "api.themoviedb.org"=>"{\"status_code\":7}",
                "api.tvmaze.com"=>"{\"id\":1121}",
                "kitsu.app"=>"{\"data\":{\"id\":\"1\",\"type\":\"anime\"}}",
                _=>null
            };
            if(data==null){
                Ok(request.Method==HttpMethod.Head&&u.AbsolutePath=="/","no file or web page downloads");
                return new(HttpStatusCode.Found){Headers={Location=new Uri("https://another.invalid/")}};
            }
            Ok(request.Method==HttpMethod.Get,"anonymous API read");
            return new(u.Host=="api.themoviedb.org"?HttpStatusCode.Unauthorized:HttpStatusCode.OK){
                Content=new StringContent(data,Encoding.UTF8,"application/json")};
        }
    }

    static async Task NetworkSitesChecks()
    {
        var start=count;
        var keys=new MemorySecrets();keys.Set("bgm","fake-bangumi");keys.Set("tmdb","fake-tmdb");
        var wire=new SiteWire();
        using var net=new Providers(keys,wire);
        using var art=new ImageCache(Temp("sites/art"));
        using var store=new LibraryStore(Temp("sites"));
        var c=new Catalog(store,net,art,keys);
        Task<object?> Call(string cmd,object args,CancellationToken ct=default)=>c.Execute(cmd,JsonSerializer.SerializeToElement(args),null,ct);
        _=await Call("snapshot",new{});
        var sites=(IReadOnlyList<NetworkSite>)(await Call("networkSites",new{}))!;
        File.WriteAllText(Temp("network-sites.json"),Json.Write(sites));
        Eq(sites.Count,sites.Select(x=>x.Key).Distinct().Count(),"unique test keys");
        Eq(sites.Count,sites.Select(x=>x.Host).Distinct().Count(),"one row per domain");
        Ok(sites.All(x=>x.Source.Length>0&&x.Group.Length>0&&x.Purpose.Length>5),"every site has a purpose");
        string[] expected={
            "api.bgm.tv","bgm.tv","next.bgm.tv","lain.bgm.tv","api.agm.lat","lain.agm.lat",
            "api.themoviedb.org","image.tmdb.org","www.themoviedb.org","api.tvmaze.com","www.tvmaze.com",
            "static.tvmaze.com","static2.tvmaze.com","kitsu.app","media.kitsu.app","nyaa.si","share.dmhy.org",
            "api.github.com","github.com","release-assets.githubusercontent.com","objects.githubusercontent.com",
            "github-releases.githubusercontent.com","creativecommons.org","developer.microsoft.com"
        };
        Ok(expected.ToHashSet().SetEquals(sites.Select(x=>x.Host)),"runtime API, artwork, web, installer and update hosts");
        foreach(var input in new[]{"","all","https://example.invalid","api.bgm.tv","mirror?path=/me"}){
            try{await Call("network",new{site=input});throw new Exception("unlisted probe accepted");}
            catch(ArgumentException){count++;}
        }
        try{await Call("checkConnections",new{});throw new Exception("unscoped account check");}
        catch(ArgumentException){count++;}
        Eq(wire.Calls,0,"opening settings and listing sites never connects");
        store.Update(db=>{
            db.Settings.FetchMetadata=true;
            db.Settings.BangumiSync=db.Settings.PullOnOpen=false;
            db.Works.Add(new Work{Kind=Media.Tv,Source="maze",SourceId=110,Title="No local files"});
            db.Works.Add(new Work{Kind=Media.Tv,Source="maze",SourceId=111,Title="Already fetched",
                Fetched=DateTimeOffset.UtcNow.AddDays(-10),Files=new(){new Video{Path=Temp("sites/seen.mkv")}}});
            db.Works.Add(new Work{Kind=Media.Tv,Source="maze",SourceId=112,Title="Removed",
                Files=new(){new Video{Path=Temp("sites/removed.mkv"),Missing=true}}});
        });
        await Call("refresh",new{incremental=true});
        Eq(wire.Calls,0,"background scan skips stale, missing and nonlocal entries");
        foreach(var site in sites){
            int before=wire.Calls;
            var check=(SourceCheck)(await Call("network",new{site=site.Key}))!;
            Eq(wire.Calls,before+1,"no redirects or retries for a responding host");
            Eq(check.Attempts,1,"a responding host needs only one probe");
            Eq(wire.LastHost,site.Host,"only selected host");
            Eq(check.Host,site.Host,"result belongs to selected host");
            Eq(check.State,check.Status==302?"responded":"ok","header reply differs from validated service");
            Ok(!net.UsingMirror&&!store.ReadSettings().BangumiMirror,"diagnosis never changes settings");
        }
        await Call("bangumiNetwork",new{mode="mirror",confirmed=true});
        Eq(wire.Calls,sites.Count,"switching does not test anything");
        await Call("network",new{site="bgm"});
        Ok(wire.Calls==sites.Count+1&&wire.LastHost=="api.bgm.tv"&&net.UsingMirror,"test official independently of mirror");
        using var stop=new CancellationTokenSource();
        wire.Wait=true;
        var running=Call("network",new{site="mirror-art"},stop.Token);
        await wire.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        stop.Cancel();
        try{await running;throw new Exception("cancelled probe returned");}catch(OperationCanceledException){count++;}
        Eq(wire.Calls,sites.Count+2,"cancelling does not retry");
        wire.Wait=false;
        int baseline=wire.Calls;
        wire.TlsFailures=1;
        var recovered=(SourceCheck)(await Call("network",new{site="bgm"}))!;
        Ok(recovered.State=="ok"&&recovered.Attempts==2&&wire.Calls==baseline+2,"transient TLS failure is retried once");
        wire.TlsFailures=2;
        var failed=(SourceCheck)(await Call("network",new{site="mirror-art"}))!;
        Ok(failed.State=="offline"&&failed.Note=="安全连接失败"&&failed.Attempts==2&&
            wire.Calls==baseline+4&&wire.LastHost=="lain.agm.lat","stop after two failed attempts on the same site");
        wire.Busy=true;
        var limited=(SourceCheck)(await Call("network",new{site="bgm"}))!;
        Ok(limited.Status==429&&limited.Attempts==1&&wire.Calls==baseline+5,"respect rate limits");
        wire.Busy=false;
        wire.TlsFailures=1;
        using var abortRetry=new CancellationTokenSource();
        var reporter=new Progress<ProgressEvent>(_=>abortRetry.Cancel());
        try{await net.CheckNetwork("bgm",abortRetry.Token,reporter);throw new Exception("retry was not cancelled");}
        catch(OperationCanceledException)when(abortRetry.IsCancellationRequested){count++;}
        Eq(wire.Calls,baseline+6,"cancelling the retry delay never contacts the server again");
        Console.WriteLine($"Network sites · {sites.Count} hosts · {count-start} checks · {Temp("network-sites.json")}");
    }
}
