#if DEBUG
using System.Net;
using System.Text;

namespace ATF.Desktop;

internal sealed class ProgressHttp:HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        if(request.Method!=HttpMethod.Get||request.RequestUri!.Host!="api.bgm.tv"||
           request.Headers.Authorization?.Parameter!="progress-test-only")throw new InvalidOperationException("Unexpected sync request");
        var path=request.RequestUri.AbsolutePath;
        object response=path switch{
            "/v0/me"=>new{username="progress",nickname="进度测试"},
            _ when path.StartsWith("/v0/users/progress/collections/")=>new{type=1,rate=0,comment="",@private=true,ep_status=0},
            _=>throw new InvalidOperationException("Unexpected endpoint")
        };
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){
            Content=new StringContent(Json.Write(response),Encoding.UTF8,"application/json")});
    }
}

internal sealed partial class MainForm
{
    void SeedProgress()
    {
        catalog.Secrets.Set("bgm","progress-test-only");
        catalog.Store.Update(db=>{
            db.Settings.Motion=true;db.Settings.BangumiUser="progress";db.Settings.BangumiPrompted=true;
            db.Settings.BangumiSync=true;
        });
    }
    async Task CheckProgress(Func<string,Task> click,Func<string,Task> wait,Func<string,Task> capture,Func<string,Task<string>> eval)
    {
        // Start after startup refresh. Use the normal account button, catalog and IPC progress events.
        await click("#accounts");
        await wait("document.querySelector('[data-act=syncBangumi]')&&!document.querySelector('#job:not([hidden])')");
        catalog.Store.Update(db=>{
            for(int n=1;n<=16;n++)db.Works.Add(new Work{Title="进度测试 "+n,Kind=Media.Anime,
                Source="bgm",SourceId=900000+n,BangumiId=900000+n,Confirmed=true});
        });
        await eval(@"window.rotations=[];window.ring=document.querySelector('#job .spin');
          window.reportWatcher=new MutationObserver(()=>{
            const b=document.querySelector('#job');
            if(b.hidden||!b.title.includes(' / '))return;
            const node=b.querySelector('.spin'),motion=node.getAnimations()[0];
            window.firstMotion??=motion;
            const matrix=new DOMMatrix(getComputedStyle(node).transform);
            window.rotations.push({same:node===window.ring&&motion===window.firstMotion,
                ms:motion?.currentTime??0,iteration:motion?.effect.getComputedTiming().currentIteration??0,
                angle:Math.round(Math.atan2(matrix.b,matrix.a)*180/Math.PI)});
          });window.reportWatcher.observe(document.querySelector('#job'),{attributes:true,attributeFilter:['title']})");
        await click("[data-act=syncBangumi]");
        await wait("window.rotations.length>=4&&document.querySelector('#job .job-label').textContent==='同步进度'");
        await capture("sync");
        await wait("document.querySelector('#job').hidden");
        await eval("window.reportWatcher.disconnect()");
        string history=await eval("window.rotations");
        File.WriteAllText(Path.Combine(data,"angles.json"),history);
        var valid=await eval(@"rotations.length===16&&rotations.every((r,i)=>r.same&&(!i||r.ms>=rotations[i-1].ms))&&
          (matchMedia('(prefers-reduced-motion: reduce)').matches||
            (rotations.at(-1).iteration>=3&&firstMotion.effect.getTiming().iterations===Infinity&&
            firstMotion.effect.getTiming().duration===900&&firstMotion.effect.getTiming().easing==='linear'&&
            new Set(rotations.map(x=>Math.floor((x.angle+180)%360/90))).size===4))");
        if(valid!="true")throw new InvalidOperationException("Discontinuous progress animation: "+history);
        if(File.Exists(Path.Combine(data,"frames.flag"))&&await eval("matchMedia('(prefers-reduced-motion: reduce)').matches")=="false")
            await SampleRing(eval,wait);
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · 16 real progress reports, one persistent indicator, motion preference respected");
        Close();
    }
    // Optional visual regression sequence from the actual button. Sample one open-ended
    // interval, excluding 900 ms itself so a loop never displays the same boundary frame twice.
    async Task SampleRing(Func<string,Task<string>> eval,Func<string,Task> wait)
    {
        var dir=Directory.CreateDirectory(Path.Combine(data,"frames")).FullName;
        view.ZoomFactor=2.0*96/DeviceDpi;
        await Task.Delay(200);
        await eval(@"(()=>{
          const button=document.querySelector('#job');
          document.body.replaceChildren(button);
          button.hidden=false;button.style.cssText='position:fixed;left:22px;top:18px;background:var(--soft)';
        })()");
        await wait("document.querySelector('#job .spin').getAnimations().length===1");
        await eval("window.sampleMotion=document.querySelector('#job .spin').getAnimations()[0];sampleMotion.pause()");
        var box=Json.Read<int[]>(await eval(@"(()=>{
          const r=document.querySelector('#job').getBoundingClientRect();
          return [r.right+22,r.bottom+18].map(n=>Math.ceil(n*devicePixelRatio/2)*2);
        })()"));
        for(int n=0;n<45;n++){
            await eval($"sampleMotion.currentTime={n*20};window.sampleReady=false;requestAnimationFrame(()=>requestAnimationFrame(()=>window.sampleReady=true))");
            await wait("window.sampleReady");
            using var buffer=new MemoryStream();
            await view.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,buffer);
            buffer.Position=0;
            using var frame=new Bitmap(buffer);
            using var button=frame.Clone(new Rectangle(0,0,box[0],box[1]),frame.PixelFormat);
            button.Save(Path.Combine(dir,$"frame{n:00}.png"),System.Drawing.Imaging.ImageFormat.Png);
        }
    }
}
#endif
