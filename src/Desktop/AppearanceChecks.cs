#if DEBUG
using Microsoft.Web.WebView2.Core;

namespace ATF.Desktop;

internal sealed partial class MainForm
{
    async Task CheckAppearance(Func<string,Task> click,Func<string,Task> wait,Func<string,Task<string>> eval)
    {
        var web=view.CoreWebView2;
        using var menu=new ContextMenuStrip();
        menu.Items.Add("打开 ATF");
        const string selector="[data-pref=colorMode]";
        async Task Colors(bool dark)
        {
            string bg=dark?"rgb(22, 22, 24)":"rgb(243, 243, 243)";
            await wait("getComputedStyle(document.body).backgroundColor==='"+bg+"'");
            for(int n=0;n<80&&darkWindow!=dark;n++)await Task.Delay(25);
            var expected=dark?Color.FromArgb(22,22,24):Color.FromArgb(243,243,243);
            RequireFrame(darkWindow==dark&&BackColor==expected&&view.DefaultBackgroundColor.ToArgb()==expected.ToArgb()&&
                neutral[0]==expected.B&&neutral[2]==expected.R,"native and WebView palette "+bg);
            StyleTrayMenu(menu);
            RequireFrame(menu.Items[0].ForeColor.ToArgb()==(dark?Color.FromArgb(243,243,246):SystemColors.MenuText).ToArgb()&&
                (menu.Renderer is ToolStripProfessionalRenderer {ColorTable:DarkTrayColors})==dark,"tray menu follows the window");
        }
        async Task Choose(string mode)
        {
            await wait("document.querySelector('"+selector+"')");
            await eval("(()=>{let el=window.prevMode=document.querySelector('"+selector+"');el.focus();window.prevY=document.querySelector('#view').scrollTop;el.value='"+mode+
                "';el.dispatchEvent(new Event('change',{bubbles:true}))})()");
            for(int n=0;n<100&&catalog.Store.ReadSettings().ColorMode!=mode;n++)await Task.Delay(25);
            RequireFrame(catalog.Store.ReadSettings().ColorMode==mode,"persisted "+mode);
            if(mode!="system")await Colors(mode=="dark");
            await wait("window.prevMode.isConnected&&window.prevMode===document.activeElement&&window.prevMode.value==='"+
                mode+"'&&Math.abs(window.prevY-document.querySelector('#view').scrollTop)<1");
        }
        async Task Shot(string key)
        {
            await wait("!document.documentElement.dataset.moving");
            await Task.Delay(325);
            RequireFrame(view.Top==BandSize&&view.Bottom==ClientSize.Height,key+" fills window below title bar");
            await CaptureFrame(key);
        }
        var modes=web.Profile.PreferredColorScheme;
        RequireFrame(modes==(initialColorMode=="system"?CoreWebView2PreferredColorScheme.Auto:
            initialColorMode=="dark"?CoreWebView2PreferredColorScheme.Dark:CoreWebView2PreferredColorScheme.Light),"startup preference");
        bool firstDark=await eval("matchMedia('(prefers-color-scheme: dark)').matches")=="true";
        await Colors(firstDark);
        var area=Screen.FromControl(this).WorkingArea;
        var initialZoom=view.ZoomFactor;
        if(area.Width>=Px(1150)&&area.Height>=Px(700)){
            Size=new Size(Math.Min(Px(1280),area.Width),Math.Min(Px(800),area.Height));
            view.ZoomFactor=1;
        }
        await click("#side [data-go=settings]");
        await Choose("light");await Shot("light-settings");
        await Choose("dark");await Shot("dark-settings");
        RequireFrame(await eval("getComputedStyle(document.querySelector('.sheet')).backgroundColor")==Json.Write("rgb(35, 35, 38)"),"elevated settings surface");
        var before=Size;
        var zoom=view.ZoomFactor;
        view.ZoomFactor=initialZoom;Size=MinimumSize;await Shot("dark-compact");Size=before;view.ZoomFactor=zoom;
        await click("#side [data-go=home]");await Shot("dark-home");
        await click("#menu");await wait("document.querySelector('#commands:popover-open')");
        await Shot("dark-menu");await click("#menu");
        await click("#side [data-go=anime]");await Shot("dark-library");
        await click("#order");await wait("document.querySelector('#sortMenu:popover-open')");
        await Shot("dark-sort");await click("#order");
        var w=catalog.Store.Read().Works.First(x=>x.Kind==Media.Anime&&x.Backdrop!="");
        await click(".tile[data-open='"+w.Id+"']");
        await wait("document.querySelector('.detail-art img')?.naturalWidth>0");
        await Shot("dark-detail");
        await wait("getComputedStyle(document.querySelector('.review-score svg.fill')).color==='rgb(255, 193, 91)'");
        RequireFrame(await eval("getComputedStyle(document.querySelector('.detail-text h1')).color")==Json.Write("rgb(243, 243, 246)"),"light heading on picture");
        await click(".detail-actions [data-act=review]");await wait("document.querySelector('#modal[open] #comment')");
        await Shot("dark-review");await click("#modal .dialog-head [data-act=close]");
        await click(".detail-actions .resource-button");await wait("document.querySelector('#modal[open] [data-act=goResource]')");
        await Shot("dark-resource");await click("#modal .dialog-head [data-act=close]");
        await click("#side [data-go=settings]");await Choose("system");
        RequireFrame(web.Profile.PreferredColorScheme==CoreWebView2PreferredColorScheme.Auto,"return to system");
        async Task Emulate(string mode)
        {
            await web.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia",
                Json.Write(new{features=new[]{new{name="prefers-color-scheme",value=mode}}}));
            await Colors(mode=="dark");
        }
        await Emulate("dark");
        await click("#side [data-go=anime]");await click(".tile[data-open='"+w.Id+"']");
        await wait("document.querySelector('.detail-art img')?.naturalWidth>0");
        await eval("window.originalBanner=document.querySelector('.detail-art img');true");
        await Emulate("light");await Shot("light-detail");
        await wait("getComputedStyle(document.querySelector('.review-score svg.fill')).color==='rgb(235, 155, 20)'");
        await Emulate("dark");await Shot("dark-live");
        RequireFrame(await eval("window.originalBanner===document.querySelector('.detail-art img')")=="true","banner preserved across system changes");
        await web.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia","{\"features\":[]}");
        await click("#side [data-go=settings]");
        await Choose("dark");
        RequireFrame(await eval("window.smokeErrors.length")=="0","no runtime errors");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS system, light, dark, live changes, native caption, library, menu, sort, detail and dialogs.");
        Close();
    }
}
#endif
