#if DEBUG
using System.Drawing.Imaging;
using Microsoft.Web.WebView2.Core;
namespace ATF.Desktop;

internal sealed partial class MainForm
{
    async Task CheckCalm(Func<string,Task> click,Func<string,Task> wait,Func<Task> idle)
    {
        var web=view.CoreWebView2;
        Task<string> Eval(string code)=>web.ExecuteScriptAsync(code);
        var vinland=catalog.Store.Read().Works.Single(w=>w.BangumiId==240386);
        var tile=".tile[data-open='"+vinland.Id+"']";
        const string busy="document.documentElement.dataset.moving";
        async Task ChangeStyle(string mode){
            await click("#side [data-go=settings]");await wait("document.querySelector('[data-pref=motionStyle]')");await idle();
            await Eval("(()=>{const style=document.querySelector('[data-pref=motionStyle]');style.value="+Json.Write(mode)+";style.dispatchEvent(new Event('change',{bubbles:true}));})()");
            await wait("document.documentElement.dataset.style==="+Json.Write(mode));
            await Eval("document.querySelector('[data-pref=motionStyle]').scrollIntoView({block:'center'})");
            await Task.Delay(315);
            if(mode=="slow")await CaptureFrame("slow");
            RequireFrame(catalog.Store.Read().Settings.MotionStyle==mode,"load preferences "+mode);
            await click("#side [data-go=anime]");await wait("document.querySelector("+Json.Write(tile+" img")+")?.naturalWidth");await idle();
            await Eval("document.querySelector("+Json.Write(tile)+").scrollIntoView({block:'nearest'})");
        }
        async Task Reduce(bool yes){
            await web.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia",Json.Write(new{features=new[]{new{name="prefers-reduced-motion",value=yes?"reduce":"no-preference"}}}));
            await wait("matchMedia('(prefers-reduced-motion: reduce)').matches==="+(yes?"true":"false"));
        }
        await Reduce(false);
        var client=RectangleToScreen(ClientRectangle);
        RequireFrame(client.Y==Top&&client.Height==view.Height+BandSize,"single title bar occupies top of OS frame");
        await wait("document.querySelectorAll('.shot:not([hidden])').length>=2");
        await Eval("Array.from(document.querySelectorAll('.shot')).find(e=>e.ariaPressed==='false'&&!e.hidden).click()");
        await wait("document.querySelector('.slide.visible.dissolve')&&document.querySelector('.slide.outgoing')");
        await Task.Delay(280);
        RequireFrame(await Eval("getComputedStyle(document.querySelector('.slide.outgoing')).opacity==='1'&&getComputedStyle(document.querySelector('.slide.visible')).animationDuration==='1.1s'")=="true","carousel keeps opaque artwork under the next slide");
        const string toggle="document.querySelector('[data-act=toggleSlides]').title";
        var before=await Eval(toggle);
        await click("[data-act=toggleSlides]");
        var chosen=await Eval(toggle);
        RequireFrame(before!=chosen,"manual slideshow toggle");
        await click("#side [data-go=anime]");await idle();await click("#back");await idle();
        await wait("document.querySelectorAll('.shot:not([hidden])').length>=2");
        RequireFrame(await Eval(toggle)==chosen,"manual slideshow choice survives Back");
        await ChangeStyle("slow");
        await click(tile);await wait(busy+"==='cover'");
        RequireFrame(await Eval("document.documentElement.style.getPropertyValue('--scene-time')==='544ms'")=="true","slower mode 544 ms to detail");
        await wait("document.getAnimations().some(a=>a.effect?.pseudoElement?.includes('group(cover)')&&a.currentTime>130)");
        await using(var output=File.Create(Path.Combine(data,"transition.png")))
            await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,output);
        await idle();
        using(var bitmap=new Bitmap(Width,Height,PixelFormat.Format24bppRgb)){
            using var g=Graphics.FromImage(bitmap);
            var dc=g.GetHdc();try{PrintWindow(Handle,dc,2);}finally{g.ReleaseHdc(dc);}
            bitmap.Save(Path.Combine(data,"outer.png"),ImageFormat.Png);
        }
        await click("#back");await wait(busy+"==='cover'");
        RequireFrame(await Eval("document.documentElement.style.getPropertyValue('--scene-time')==='462ms'")=="true","slower mode 462 ms to grid");
        await idle();
        await ChangeStyle("fade");
        await click(tile);await wait(busy+"==='fade'");
        RequireFrame(await Eval("!document.querySelector('[style*=view-transition-name]')")=="true","fade only, no cover movement");
        await idle();
        await click("#back");await wait("document.documentElement.dataset.page==='anime'");await idle();
        await Reduce(true);
        await click(tile);await wait("document.querySelector('.detail-top')");
        RequireFrame(await Eval("!document.documentElement.dataset.moving&&!document.getAnimations().length")=="true"&&!captionClock.Enabled,"system reduced motion disables caption and scene tweens");
        await click("#back");await idle();await Reduce(false);
        await ChangeStyle("soft");
        await click(tile);await wait(busy+"==='cover'");
        await Reduce(true);await idle();
        RequireFrame(await Eval("document.querySelector('.detail-top')!==null&&!document.querySelector('[style*=view-transition-name]')&&!document.getAnimations().length")=="true","system setting changed during the transition");
        await click("#back");await idle();await Reduce(false);
        await Eval("(()=>{const nav=d=>window.dispatchEvent(new CustomEvent('hostnavigation',{detail:d}));document.querySelector("+Json.Write(tile)+").click();nav(-1);nav(1);nav(-1);nav(1)})()");
        await wait("document.documentElement.dataset.page==='detail'");await idle();
        RequireFrame(await Eval("document.querySelector('.detail-text h1')?.textContent.includes("+Json.Write(vinland.Title)+")&&!document.querySelector('[style*=view-transition-name]')")=="true","rapid alternating inputs preserve destination and release cover");
        await Eval("document.querySelector('#view').dispatchEvent(new WheelEvent('wheel',{bubbles:true}))");
        await click("#back");await wait("document.documentElement.dataset.page==='anime'");await idle();
        await click("#accounts");await wait("document.querySelector('#session-tmdb')");await idle();
        await click("#session-tmdb [data-act=tmdb]");
        await Eval("document.querySelector('#token').value='0'.repeat(32)");
        await click("#modal [data-act=connect]");
        await wait("document.querySelector('#token')?.value===''&&document.querySelector('.dialog-error')?.innerText.includes('API Key')");
        RequireFrame(!catalog.Secrets.Present("tmdb"),"short API key cleared locally");
        await click("#modal [data-act=close]");
        await click("#side [data-go=settings]");await idle();
        await click("[data-pref=motion]");await wait("document.documentElement.dataset.motion==='no'");
        await click("#side [data-go=anime]");await click(tile);
        RequireFrame(await Eval("!!document.querySelector('.detail-top')&&!document.documentElement.dataset.moving&&!document.getAnimations().length")=="true","disabled app motion, detail opens without snapshots or animations");
        await click("#back");await click("#side [data-go=settings]");
        await click("[data-pref=motion]");await wait("document.documentElement.dataset.motion==='yes'");
        await click("#side [data-go=home]");await wait(busy+"==='fade'");await idle();
        RequireFrame(await Eval("window.smokeErrors.length")=="0","motion no errors");
    }
}
#endif
