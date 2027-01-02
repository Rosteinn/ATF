#if DEBUG
using System.Net;
using System.Text;

namespace ATF.Desktop;

// Real WebView2, fake wire and a separate empty database. No browser session or credentials.
internal sealed class MirrorSmokeHttp:HttpMessageHandler
{
    internal static int OfficialCalls,MirrorCalls,Images,Probes,MirrorHeaders,ResourceHeaders,Total;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        Interlocked.Increment(ref Total);
        var uri=request.RequestUri!;
        if(request.Headers.Authorization!=null||request.Headers.Contains("Cookie"))
            throw new InvalidOperationException("Unexpected personal traffic");
        if(request.Method==HttpMethod.Head&&uri.Host is ("nyaa.si" or "share.dmhy.org")&&uri.PathAndQuery=="/"){
            Interlocked.Increment(ref ResourceHeaders);
            return new(HttpStatusCode.OK);
        }
        if(request.Method==HttpMethod.Head&&uri.Host=="lain.agm.lat"&&uri.AbsolutePath=="/"){
            if(Interlocked.Increment(ref MirrorHeaders)==1)
                throw new HttpRequestException(HttpRequestError.SecureConnectionError,"Simulated TLS failure");
            return new(HttpStatusCode.OK);
        }
        if(request.Method!=HttpMethod.Get)throw new InvalidOperationException("Unexpected method");
        if(uri.Host=="api.bgm.tv"){Interlocked.Increment(ref OfficialCalls);throw new TaskCanceledException();}
        await Task.Delay(35,ct);
        if(uri.Host=="lain.agm.lat"&&uri.AbsolutePath=="/pic/cover/l/aa/bb/700001_demo.jpg"){
            Interlocked.Increment(ref Images);
            return new(HttpStatusCode.OK){Content=new ByteArrayContent(MotionHttp.Picture(180,250,Color.SeaGreen))};
        }
        if(uri.Host=="api.agm.lat"&&uri.AbsolutePath=="/v0/subjects/253"){
            Interlocked.Increment(ref Probes);
            return new(HttpStatusCode.OK){Content=new StringContent(Json.Write(new{id=253}),Encoding.UTF8,"application/json")};
        }
        if(uri.Host=="api.agm.lat"&&uri.AbsolutePath=="/v0/subjects"){
            Interlocked.Increment(ref MirrorCalls);
            var row=new{id=700001,type=2,name_cn="镜像测试",platform="TV",rating=new{score=8.1},
                images=new{large="https://lain.agm.lat/pic/cover/l/aa/bb/700001_demo.jpg"}};
            return new(HttpStatusCode.OK){Content=new StringContent(Json.Write(new{total=1,offset=0,data=new[]{row}}),Encoding.UTF8,"application/json")};
        }
        throw new InvalidOperationException("Unexpected network request");
    }
}
internal sealed partial class MainForm
{
    async Task CheckMirror(Func<string,Task> click,Func<string,Task> wait,Func<string,Task> capture,Func<string,Task<string>> eval)
    {
        RequireFrame(!catalog.Online.UsingMirror&&catalog.Store.Read().Works.Count==0,"clean official profile");
        await click("#side [data-go=premieres]");
        await wait("document.querySelector('#modal[open][data-name=mirrorConsent]')?.innerText.includes('连接超时')");
        RequireFrame(MirrorSmokeHttp.OfficialCalls==1&&MirrorSmokeHttp.MirrorCalls==0,"explicit consent before retry");
        await capture("mirror-consent");
        await click("#modal [data-act=useMirror]");
        await wait("document.querySelector('.month-card img')?.naturalWidth===180");
        await wait("!document.querySelector('#mirrorLink').hidden");
        RequireFrame(MirrorSmokeHttp.MirrorCalls==1&&MirrorSmokeHttp.Images>0&&catalog.Store.ReadSettings().BangumiMirror,
            "official timeout, mirror retry and public image via desktop handler");
        await capture("mirror-discovery");
        await click(".month-card");
        await click("[data-act=addPremiere]");
        await wait("document.querySelector('.detail-actions [data-act=review]')?.disabled&&document.querySelector('.review-card')?.ariaDisabled==='true'");
        RequireFrame(catalog.Store.Read().Works.Single() is {Status:1,PendingBangumi:null},"only local wish");
        await wait("[...document.querySelectorAll('#status option')].map(x=>x.value).join(',')==='0,1,3,2,4,5'");
        await click(".sync-strip [data-act=openNetwork]");
        await wait("document.querySelector('#session-bgm [data-act=account]')?.disabled&&document.querySelector('[data-pref=bangumiPrivate]')?.disabled");
        await capture("mirror-settings");
        int before=MirrorSmokeHttp.Total;
        await click("[data-act=network]");
        await wait("document.querySelectorAll('#netResults [data-probe]').length===22&&document.querySelector('#netResults [data-probe=bgm]')?.offsetWidth>0&&!document.querySelector('#netResults [data-probe=mirror]')");
        await capture("network-local-list");
        await click("#netTabs [data-section='2']");
        await wait("document.querySelector('#netResults [data-probe=nyaa]')?.offsetWidth>0");
        RequireFrame(MirrorSmokeHttp.Total==before,"listing and selecting a category stay offline");
        await click("#netAll");
        await wait("document.querySelector('#netSummary')?.innerText.includes('检测完成 2 / 2')");
        RequireFrame(MirrorSmokeHttp.Total==before+2&&MirrorSmokeHttp.ResourceHeaders==2,"check only the visible category");
        before=MirrorSmokeHttp.Total;
        await click("#netTabs [data-section='0']");
        await wait("document.querySelector('#netResults [data-probe=bgm]')?.offsetWidth>0");
        await click("#modal .dialog-foot [data-act=close]");
        await wait("!document.querySelector('#modal').open");
        await click("[data-act=mirrorNetwork]");
        await wait("document.querySelectorAll('#netResults [data-probe]').length===2&&document.querySelector('#netResults [data-probe=mirror]')?.offsetWidth>0&&!document.querySelector('#netResults [data-probe=bgm]')");
        RequireFrame(MirrorSmokeHttp.Total==before,"opening diagnostics stays offline");
        await click("#netResults [data-probe=mirror]");
        await wait("document.querySelector('#netResults section:not([hidden]) .net-state')?.innerText.includes('可访问')");
        RequireFrame(MirrorSmokeHttp.Total==before+1&&MirrorSmokeHttp.Probes==1,"single anonymous mirror test");
        await click("#netAll");
        await wait("document.querySelector('#netSummary')?.innerText.includes('检测完成')&&document.querySelector('#netResults')?.innerText.includes('重试')");
        RequireFrame(MirrorSmokeHttp.Total==before+4&&MirrorSmokeHttp.Probes==2&&MirrorSmokeHttp.MirrorHeaders==2,
            "mirror batch only probes the two mirror hosts and retries one failure");
        await capture("mirror-network-retry");
        await click("#modal .dialog-foot [data-act=close]");
        await wait("!document.querySelector('#modal').open");
        await click("[data-act=chooseNetwork][data-value=official]");
        await wait("document.querySelector('[data-act=account]')?.disabled===false&&document.querySelector('#mirrorLink').hidden");
        RequireFrame(!catalog.Store.ReadSettings().BangumiMirror&&await eval("!window.smokeErrors.length")=="true",
            "official controls available again");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS mirror consent, public image, local wish, status order, disabled personal actions, offline categories, scoped batches, one retry, official restore");
        Close();
    }
}
#endif
