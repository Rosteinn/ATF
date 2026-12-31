#if DEBUG
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;

namespace ATF.Desktop;

internal sealed partial class MainForm
{
    [DllImport("user32.dll")]static extern bool PrintWindow(IntPtr window,IntPtr dc,int flags);
    [DllImport("user32.dll",EntryPoint="SendMessageW")]static extern IntPtr SendTestMessage(IntPtr window,int message,IntPtr wp,IntPtr lp);

    void FrameLog(string line)=>File.AppendAllText(Path.Combine(data,"frame.txt"),line+"\n");
    void RequireFrame(bool ok,string testName)
    {
        if(!ok)throw new InvalidOperationException("Frame check failed: "+testName);
        FrameLog("PASS "+testName);
    }
    async Task CaptureFrame(string name,bool checkWidth=true)
    {
        var web=view.CoreWebView2;
        if(checkWidth){
            var overflow=await web.ExecuteScriptAsync("document.querySelector('#view').scrollWidth>document.querySelector('#view').clientWidth+1");
            RequireFrame(overflow=="false",name+" width / "+ClientSize+" / dpi "+DeviceDpi+" / band "+BandSize+" / WebView "+view.Bounds);
        }
        // Try the real HWND. Some drivers omit the child WebView from WM_PRINT. In that
        // case capture the two client surfaces with each control's own paint method.
        using var bitmap=new Bitmap(ClientSize.Width,ClientSize.Height,PixelFormat.Format24bppRgb);
        using(var g=Graphics.FromImage(bitmap)){
            var dc=g.GetHdc();bool result;
            try{result=PrintWindow(Handle,dc,3);}finally{g.ReleaseHdc(dc);}
            if(name=="warm")bitmap.Save(Path.Combine(data,"native.png"),ImageFormat.Png);
            if(!result||Enumerable.Range(1,10).SelectMany(k=>Enumerable.Range(1,13).Select(n=>bitmap.GetPixel(bitmap.Width*n/14,bitmap.Height*k/11).ToArgb())).Distinct().Count()<3){
                using var png=new MemoryStream();
                await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,png);
                png.Position=0;using var shot=Image.FromStream(png);
                if(Math.Abs(shot.Width-view.Width)>1||Math.Abs(shot.Height-view.Height)>1)throw new InvalidOperationException("surface size mismatch "+shot.Size+" versus "+view.Size);
                g.DrawImageUnscaled(shot,view.Location);
                DrawCaption(g);
                if(captionBack!=null){
                    var saved=g.Save();
                    g.TranslateTransform(captionBack.Left,captionBack.Top);
                    captionBack.DrawArrow(g);
                    g.Restore(saved);
                }
                FrameLog(name+" captured both client surfaces");
            }else FrameLog(name+" captured via PrintWindow");
        }
        bitmap.Save(Path.Combine(data,name+".png"),ImageFormat.Png);
    }
    int Hit(Point client){
        var p=PointToScreen(client);
        var message=Message.Create(Handle,0x84,IntPtr.Zero,(IntPtr)((p.Y<<16)|(p.X&65535)));
        WndProc(ref message);
        return (int)message.Result;
    }
    async Task CheckFrame(Func<string,Task> click,Func<string,Task> wait)
    {
        var web=view.CoreWebView2;
        Task<string> Eval(string code)=>web.ExecuteScriptAsync(code);
        async Task Idle(){
            await wait("!document.documentElement.dataset.moving");
            for(int i=0;i<100&&captionClock.Enabled;i++)await Task.Delay(24);
            await Task.Delay(140);
        }
        RequireFrame(customCaption&&view.Top==BandSize&&view.Bottom==ClientSize.Height,"caption reserved, no duplicate strip");
        RequireFrame(band.SequenceEqual(neutral),"home has neutral caption");
        var back=captionBack??throw new InvalidOperationException("No native back button");
        RequireFrame(back.AccessibleName=="返回上一页"&&back.AccessibleDescription=="Esc"&&
            await Eval("document.querySelector('#back').title==='返回上一页 (Esc)'&&document.querySelector('#back').getAttribute('aria-keyshortcuts')==='Escape'")=="true","native and fallback caption hint Esc");
        void CornerClick(bool frame=false){
            var point=PointToScreen(Point.Empty);
            // A fully transparent smoke window is skipped by desktop cursor hit-testing.
            // Hit-test both native handles at the same physical pixel without moving the user's mouse.
            var location=(IntPtr)((point.Y<<16)|(point.X&65535));
            var buttonHit=SendTestMessage(back.Handle,0x84,IntPtr.Zero,location);
            RequireFrame(back.Enabled&&back.Visible&&Hit(Point.Empty)==1&&buttonHit==(IntPtr)1&&
                back.PointToClient(point)==Point.Empty&&back.ClientRectangle.Contains(Point.Empty),"parent and enabled button hit at pixel 0,0");
            if(frame){
                SendTestMessage(Handle,0x201,(IntPtr)1,IntPtr.Zero); // WM_LBUTTONDOWN at 0,0
                SendTestMessage(Handle,0x202,IntPtr.Zero,IntPtr.Zero);
            }else SendTestMessage(back.Handle,0xF5,IntPtr.Zero,IntPtr.Zero); // BM_CLICK
        }
        RequireFrame(back.Visible&&!back.Enabled&&back.Right<CaptionMarkLeft&&back.Location==Point.Empty&&back.Height==BandSize
            &&Hit(Point.Empty)==1&&Hit(new Point(back.Right-1,0))==1&&Hit(new Point(0,back.Bottom-1))==1
            &&Hit(new Point(back.Left+back.Width/2,back.Top+back.Height/2))==1
            &&captionMark?.Width==CaptionMarkSize&&CaptionMarkSize>Px(18)&&CaptionMarkLeft+CaptionMarkSize<Px(75),
            "native back before widened icon, disabled on home");
        RequireFrame(await Eval("document.querySelector('#back').hidden&&parseFloat(getComputedStyle(document.querySelector('#side')).paddingTop)<=12")=="true","no duplicate back or empty sidebar slot");
        RequireFrame(Hit(new Point(ClientSize.Width/2,BandSize/2))==Caption && Hit(new Point(Px(70),1))==TopEdge,"drag region and top resize edge");
        var outer=PointToClient(Location);
        RequireFrame(outer.X==0||Hit(new Point(outer.X,0))==BackBorder,"outer left window border routes to back");
        foreach(var code in new[]{MinButton,MaxButton,CloseButton}){
            var r=ButtonRect(code);
            RequireFrame(Hit(new Point(r.Left+r.Width/2,r.Height/2))==code,"caption hit "+code);
        }
        var screen=Screen.FromControl(this).WorkingArea;
        var desired=new Size(Math.Min(screen.Width-42,Px(1320)),Math.Min(screen.Height-30,Px(800)));
        if(File.Exists(Path.Combine(data,"dpi.flag"))){
            view.ZoomFactor=1;
            Size=desired;Location=new Point(screen.Left+20,screen.Top+15);
        }
        await Task.Delay(380);
        if(File.Exists(Path.Combine(data,"order.flag"))){
            await CheckOrder(click,wait,Idle);
            RequireFrame(await Eval("window.smokeErrors.length")=="0","no script errors");
            File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS priority / sorting / manual drag / reloading profile");
            Close();return;
        }
        if(File.Exists(Path.Combine(data,"restored-size.flag"))){
            await click("#menu");
            await wait("document.querySelector('#commands:popover-open #homeSize .active')?.dataset.value==='large'&&document.documentElement.dataset.homeSize==='large'");
            RequireFrame(catalog.Store.Read().Settings.HomeCoverSize=="large","home size on process restart");
            if(File.Exists(Path.Combine(data,"proof.flag"))){
                RequireFrame(!catalog.Store.Read().Settings.FilterPremiereScores,"filter disabled on process restart");
                await click("#side [data-go=settings]");await Idle();
                await wait("document.querySelector('.settings [data-pref=filterPremiereScores]')?.checked===false");
            }
            File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS home size and discovery score preference after application restart");
            Close();return;
        }
        if(File.Exists(Path.Combine(data,"sizes.flag"))){
            await click("#menu");await wait("document.querySelector('#commands:popover-open')");
            await Idle();
            RequireFrame(back.Enabled,"native back available for menu");
            CornerClick(frame:true);await wait("!document.querySelector('#commands:popover-open')");
            await Idle();RequireFrame(!back.Enabled,"native back closed menu on initial home");
            string[] sizes={"small","medium","large"};
            int previous=0;
            const string queue=".dashboard .shelf:has([data-go=queue])";
            await wait("document.querySelector('"+queue+" .tile')");
            await Eval("document.querySelector('"+queue+"').scrollIntoView({block:'start',behavior:'instant'})");
            await Eval("document.querySelector('#view').scrollBy({top:-12,behavior:'instant'})");
            await Idle();
            RequireFrame(await Eval("!document.querySelector('#bar #homeSize')&&!document.querySelector('#homeSize').getClientRects().length")=="true","sizes absent from header");
            async Task OpenSizes(){
                await click("#menu");
                await wait("document.querySelector('#commands:popover-open #homeSize')?.getClientRects().length&&document.querySelector('#commands').getAnimations().every(a=>a.playState!=='running')");
                RequireFrame(await Eval(@"(()=>{
                  const menu=document.querySelector('#commands'),box=menu.getBoundingClientRect();
                  const button=document.querySelector('#menu').getBoundingClientRect();
                  return box.top>=0&&box.left>=0&&box.right<=innerWidth+1&&box.bottom<=innerHeight+1&&
                    (box.top>=button.bottom||box.right<=button.left)&&
                    [...menu.querySelectorAll('button')].every(b=>{
                      const r=b.getBoundingClientRect();
                      return r.left>=box.left&&r.top>=box.top&&r.right<=box.right&&r.bottom<=box.bottom&&
                        b.contains(document.elementFromPoint(r.x+r.width/2,r.y+r.height/2));
                    });
                })()")=="true","all commands visible and hit-testable, ellipsis clear");
            }
            foreach(string size in sizes){
                await OpenSizes();
                if(size=="large")await CaptureFrame("home-menu");
                await click("#homeSize [data-value='"+size+"']");
                await wait("document.documentElement.dataset.homeSize==='"+size+"'&&!document.documentElement.dataset.moving&&!document.querySelector('#commands:popover-open')");
                await wait("Array.from(document.querySelectorAll('.dashboard .shelf-row .tile img')).slice(0,4).every(img=>img.complete)");
                await Idle();
                int width=int.Parse(await Eval("document.querySelector('.dashboard .shelf-row .tile').offsetWidth"));
                RequireFrame(width>previous&&catalog.Store.Read().Settings.HomeCoverSize==size,"home size "+size+" persisted");
                RequireFrame(await Eval(@"(()=>{
                    const row=document.querySelector('"+queue+@" .shelf-row'),box=row.getBoundingClientRect(),right=box.right-parseFloat(getComputedStyle(row).paddingRight);
                    const cards=[...row.children].map(c=>c.getBoundingClientRect()).filter(r=>r.left<right-1);
                    return Math.abs(cards.at(-1).right-right)<2||row.scrollWidth<=row.clientWidth+1;
                })()")=="true","whole posters at right edge for "+size);
                previous=width;
                FrameLog("Home "+size+" "+width+" CSS px, row "+await Eval("document.querySelector('"+queue+"').getBoundingClientRect().top"));
                RequireFrame(await Eval("document.querySelector('#view').scrollWidth<=document.querySelector('#view').clientWidth+1")=="true","home width");
                await CaptureFrame("home-"+size);
                if(await Eval("document.querySelector('"+queue+" .shelf-row').scrollWidth>document.querySelector('"+queue+" .shelf-row').clientWidth+1")=="true"){
                    await click(queue+" [data-act=nextShelf]");
                    await wait("document.querySelector('"+queue+" .shelf-row').scrollLeft>10");
                    await Task.Delay(650);
                    await click(queue+" [data-act=previousShelf]");
                    await wait("document.querySelector('"+queue+" .shelf-row').scrollLeft<1");
                }
            }
            await click("#side [data-go=settings]");await Idle();
            await wait("document.querySelector('.settings [data-pref=filterPremiereScores]')?.checked");
            if(File.Exists(Path.Combine(data,"proof.flag")))await CaptureFrame("score-settings");
            await click("#menu");
            await wait("document.querySelector('#commands:popover-open #homeSize')?.hidden&&!document.querySelector('#homeSize').getClientRects().length");
            await click("#menu");
            await click("[data-act=network]");
            await wait("document.querySelector('#netResults .row')&&!document.querySelector('#proxyGroup')");
            await Idle();
            await wait("document.querySelector('#modal').getAnimations().every(a=>a.playState!=='running')");
            await Task.Delay(280);await CaptureFrame("network");
            await click("#modal [data-act=close]");await click("#side [data-go=home]");await Idle();
            await wait("document.querySelector('#homeSize .active').dataset.value==='large'");
            var fullSize=Size;
            Size=MinimumSize;await Idle();
            const string fits="document.querySelector('#bar').scrollWidth<=document.querySelector('#bar').clientWidth+1&&document.querySelector('#menu').getBoundingClientRect().right<=innerWidth+1";
            RequireFrame(await Eval(fits)=="true","compact home toolbar");
            await CaptureFrame("home-compact");
            await click("#find");
            await wait("!document.querySelector('#homeSize').getClientRects().length&&document.activeElement.id==='search'");
            RequireFrame(await Eval(fits)=="true","compact search toolbar");
            await click("#endSearch");
            await OpenSizes();
            await wait("document.querySelector('#homeSize .active').dataset.value==='large'");
            await CaptureFrame("home-compact-menu");
            await click("#menu");
            Size=fullSize;await Idle();
            if(File.Exists(Path.Combine(data,"proof.flag"))){
                await click("#menu");await wait("document.querySelector('#commands:popover-open')");
                await Idle();RequireFrame(back.Enabled,"native back available for menu");
                back.PerformClick();await wait("!document.querySelector('#commands:popover-open')");
                await Idle();RequireFrame(back.Enabled&&await Eval("document.documentElement.dataset.page==='home'")=="true","closing menu preserved previous history");
                await click("#side [data-go=anime]");await Idle();
                await wait("document.querySelectorAll('.posters .tile .badge').length>=10");
                await CaptureFrame("anime-library");
                foreach(long id in new long[]{441939,255209}){
                    var w=catalog.Store.Read().Works.Single(x=>x.BangumiId==id);
                    await click(".tile[data-open='"+w.Id+"']");
                    await wait("document.querySelector('.detail-art>img')?.naturalWidth>0");
                    await Idle();await CaptureFrame("detail-"+id);
                    CornerClick();await wait("document.documentElement.dataset.page==='anime'");await Idle();
                }
                foreach(var sample in catalog.Store.Read().Works.Where(w=>w.BangumiId is 604826 or 567936)){
                    await click(".tile[data-open='"+sample.Id+"']");
                    await wait("document.querySelector('.detail-art>img')?.naturalWidth>0&&!document.documentElement.dataset.moving");
                    await Idle();
                    RequireFrame(await Eval("document.querySelectorAll('.detail-actions .resource-button').length===1&&!document.querySelector('#view #keyword,#view #queryName,#view [data-act=goResource]')&&getComputedStyle(document.querySelector('.resource-button')).backgroundColor==='rgb(0, 0, 0)'")=="true","same collapsed resource button before and after premiere");
                    await CaptureFrame("resource-"+sample.BangumiId);
                    await click(".detail-actions .resource-button");
                    await wait("document.querySelector('#modal[open][data-name=resource] #queryName')&&document.querySelectorAll('#modal [data-act=goResource]').length===2");
                    await Idle();await Task.Delay(230);
                    if(sample.BangumiId==604826)await CaptureFrame("resource-dialog");
                    back.PerformClick();await wait("!document.querySelector('#modal').open");await Idle();
                    CornerClick();await wait("document.documentElement.dataset.page==='anime'");await Idle();
                }
                var neutralWork=catalog.Store.Read().Works.FirstOrDefault(x=>x.Status==0);
                if(neutralWork!=null){
                    await click(".tile[data-open='"+neutralWork.Id+"']");
                    await wait("document.querySelector('#status')?.value==='0'&&document.querySelector('#status').selectedOptions[0].textContent==='无状态'");
                    await Idle();await CaptureFrame("no-status");
                    RequireFrame(await Eval("document.querySelectorAll('.detail-actions .resource-button').length===1&&!document.querySelector('#view #keyword,#view #queryName,#view [data-act=goResource]')")=="true","collapsed resources in library");
                    await click(".detail-actions .resource-button");
                    await wait("document.querySelector('#modal[open][data-name=resource] #keyword')");
                    await Idle();await Task.Delay(230);await CaptureFrame("resource-dialog-single");
                    back.PerformClick();await wait("!document.querySelector('#modal').open");await Idle();
                    back.PerformClick();await wait("document.documentElement.dataset.page==='anime'");await Idle();
                }
                await click("#watchButton");await Idle();
                await wait("document.querySelector('.status-page .status-meta')&&document.querySelector('#heading').textContent==='状态'");
                var works=catalog.Store.Read().Works;
                RequireFrame(await Eval("document.querySelectorAll('.status-entry select').length")==works.Count.ToString(),"one status control per entry");
                await CaptureFrame("status");
                await click("[data-act=statusGroup][data-value=queue]");await Idle();
                await click(".status-page [data-act=filter][data-value=anime]");await Idle();
                RequireFrame(await Eval("document.querySelectorAll('.status-entry').length")==works.Count(x=>x.Kind=="anime"&&x.Status is 1 or 3).ToString(),"combined status and kind");
                await click(".status-entry .tile");await Idle();
                back.PerformClick();await wait("document.querySelector('.status-page .status-meta')");await Idle();
                RequireFrame(await Eval("document.querySelector('.status-groups .active').dataset.value==='queue'&&document.querySelector('.page-tools .segment .active').dataset.value==='anime'")=="true","back kept both filters");
                await click(".status-page [data-act=layout][data-value=list]");await Idle();
                await CaptureFrame("status-list");
                Size=MinimumSize;await Idle();await CaptureFrame("status-small");
                await click(".status-page [data-act=layout][data-value=grid]");await Idle();
                await CaptureFrame("status-grid-small");
                await click("#side [data-go=settings]");await Idle();
                await click(".settings [data-pref=filterPremiereScores]");await Idle();
                RequireFrame(!catalog.Store.Read().Settings.FilterPremiereScores,"disable filter before process restart");
                RequireFrame(await Eval("window.smokeErrors.length")=="0","home size script errors");
                File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS home small/medium/large aligned edges, arrows, library, search popup, detail and back");
                Close();return;
            }
        }
        var originalBounds=Bounds;
        if(File.Exists(Path.Combine(data,"calm.flag"))){
            await CheckCalm(click,wait,Idle);
            File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS motion / opacity / reduce motion / rapid navigation / full native bounds");
            Close();return;
        }
        var vinland=catalog.Store.Read().Works.Single(w=>w.BangumiId==240386);
        var cowboy=catalog.Store.Read().Works.Single(w=>w.BangumiId==253);
        await click("#side [data-go=anime]");await Idle();
        var tile=".tile[data-open='"+vinland.Id+"']";
        await wait("document.querySelector("+Json.Write(tile+" img")+")?.naturalWidth");
        await Eval("document.querySelector("+Json.Write(tile)+").scrollIntoView({block:'nearest'});window.sequence=[];window.listenMotion=()=>{const cs=key=>getComputedStyle(document.documentElement,'::view-transition-'+key+'(root)');const old=cs('old'),next=cs('new');if(old.animationName==='scene-out')window.sequence.push([Math.round(performance.now()),Number(old.opacity),Number(next.opacity),getComputedStyle(document.documentElement,'::view-transition-group(cover)').animationDuration]); if(window.listening)requestAnimationFrame(listenMotion)};window.listening=true;requestAnimationFrame(listenMotion)");
        await click(tile);
        await wait("document.querySelector('.detail-art>img')?.naturalWidth>0");
        await Task.Delay(160);
        await CaptureFrame("half",false);await Idle();
        await Eval("window.listening=false");
        FrameLog("motion "+await Eval("[sequence.length,sequence[0],sequence[Math.floor(sequence.length/2)],sequence.at(-1)]"));
        await CaptureFrame("warm");
        RequireFrame(!band.SequenceEqual(neutral)&&!captionClock.Enabled,"blurred colors / cached JPG");
        RequireFrame(await Eval("window.sequence.length>3&&window.sequence.every(x=>x[2]===1)&&window.sequence.some(x=>x[1]>.1&&x[1]<.9)")=="true","opaque destination throughout crossfade");
        var warm=(byte[])band.Clone();
        var normally=Size;
        pressed=MaxButton;EndPress(MaxButton);
        await Task.Delay(550);
        var client=RectangleToScreen(ClientRectangle);
        FrameLog("maximized bounds "+client+" vs working area "+screen);
        RequireFrame(WindowState==FormWindowState.Maximized&&Math.Abs(client.Top-screen.Top)<=2&&Math.Abs(client.Bottom-screen.Bottom)<=2
            &&Hit(Point.Empty)==1&&Hit(new Point(Px(70),1))==Caption,"maximized back owns corner with adjacent drag area");
        await Idle();
        await CaptureFrame("max");
        await click("#menu");await wait("document.querySelector('#commands:popover-open')");
        await Idle();CornerClick(frame:true);await wait("!document.querySelector('#commands:popover-open')");
        await Idle();RequireFrame(await Eval("document.documentElement.dataset.page==='detail'")=="true","one corner press closes one menu");
        pressed=MaxButton;EndPress(MaxButton);
        await Task.Delay(550);
        FrameLog("restore "+WindowState+" "+Bounds+" vs "+originalBounds+" / RestoreBounds "+RestoreBounds);
        RequireFrame(WindowState==FormWindowState.Normal&&Size==normally,"restore original size");
        for(int n=0;n<2;n++){
            pressed=MaxButton;EndPress(MaxButton);await Task.Delay(450);
            RequireFrame(WindowState==FormWindowState.Maximized,"repeat maximize");
            pressed=MaxButton;EndPress(MaxButton);await Task.Delay(450);
            RequireFrame(WindowState==FormWindowState.Normal&&Size==normally,"repeat restore original size");
        }
        pressed=MinButton;EndPress(MinButton);
        await Task.Delay(450);
        RequireFrame(WindowState==FormWindowState.Minimized,"minimize");
        PostMessage(Handle,0x112,(IntPtr)0xF120,IntPtr.Zero);
        await Task.Delay(500);
        RequireFrame(WindowState==FormWindowState.Normal&&Size==normally&&view.Top==BandSize,"restore from minimized");
        RequireFrame(band.SequenceEqual(warm),"artwork color survives restore");
        await click("#back");await wait("document.documentElement.dataset.page==='anime'");await Idle();
        RequireFrame(band.SequenceEqual(neutral),"reset tint on return");
        await click(".tile[data-open='"+cowboy.Id+"']");
        await wait("document.querySelector('.detail-art>img')?.naturalWidth>0");await Idle();
        RequireFrame(!band.SequenceEqual(neutral)&&!band.SequenceEqual(warm),"different artwork changes tint");
        await CaptureFrame("contrast");
        await click("#back");await wait("document.documentElement.dataset.page==='anime'");await Idle();
        await Eval("Array.from(document.querySelectorAll('.tile')).find(t=>t.title.includes('Kimetsu')).click()");
        await wait("document.querySelector('.detail-art.no-back')");await Idle();
        RequireFrame(band.SequenceEqual(neutral),"no image remains neutral");
        await CaptureFrame("missing");
        await click("#side [data-go=home]");await wait("document.documentElement.dataset.page==='home'");await Idle();
        await CaptureFrame("start");
        await click("#accounts");await wait("document.querySelector('#session-tmdb')");await Idle();
        await click("#session-tmdb [data-act=tmdb]");await click(".token-help summary");await Task.Delay(400);
        RequireFrame(await Eval("document.querySelector('.token-help').open&&document.querySelector('#token').value===''")=="true","TMDB instructions, blank credential input");
        await CaptureFrame("tokenhelp");await click("#modal [data-act=close]");
        await click("#side [data-go=anime]");await wait("document.documentElement.dataset.page==='anime'");await Idle();
        RequireFrame(await Eval("window.smokeErrors.length")=="0","no script errors");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS frame / caption colors / motion / max-restore / TMDB / queue where requested");
        Close();
    }
}
#endif
