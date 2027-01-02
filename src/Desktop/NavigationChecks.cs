#if DEBUG
namespace ATF.Desktop;
internal sealed partial class MainForm
{
    async Task CheckNavigation(Func<string,Task> click,Func<string,Task> wait,Func<string,Task> capture)
    {
        var web=view.CoreWebView2;
        Task<string> Eval(string expression)=>web.ExecuteScriptAsync(expression);
        void Mark(string line)=>File.AppendAllText(Path.Combine(data,"navigation.txt"),line+"\n");
        async Task Input(string button){
            await Task.Delay(175);
            foreach(var type in new[]{"mousePressed","mouseReleased"}){
                await web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Write(new{type,button,x=330,y=175,clickCount=1}));
            }
        }
        async Task NativeMessage(int type,int button){
            await Task.Delay(180);
            var msg=Message.Create(Handle,type,(IntPtr)(button<<16),(IntPtr)(button<<16));
            WndProc(ref msg);
            if(msg.Result!=(IntPtr)1)throw new InvalidOperationException("Browser command ignored");
        }
        await click("#side [data-go=settings]");
        await wait("document.querySelector('#currentGraphics small.selectable')");
        await Eval("document.querySelector('#currentGraphics').scrollIntoView({block:'center'})");
        await Task.Delay(300);
        Mark("Renderer "+await Eval("document.querySelector('#currentGraphics').innerText"));
        Mark("Composition "+Json.Write(await GraphicsInfo()));
        await capture("gpu");
        bool software=File.Exists(Path.Combine(data,"software.flag"));
        if(software==useGpu)throw new InvalidOperationException("Unexpected acceleration");
        await click("[data-pref=hardwareAcceleration]");
        await wait("document.querySelector('#currentGraphics').innerText.includes('重启后')");
        if(catalog.Store.Read().Settings.HardwareAcceleration==useGpu)throw new InvalidOperationException("Hardware setting not stored");
        await click("[data-pref=hardwareAcceleration]");
        await wait("!document.querySelector('#currentGraphics').innerText.includes('重启后')");
        if(software){File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS software mode / GPU preference / persistence");Close();return;}
        ClientSize=new Size(1360,748);
        await wait("document.querySelector('#toast').hidden");
        await click("#side [data-go=anime]");
        await Eval("window.navLog=[];window.addEventListener('hostnavigation',e=>window.navLog.push('native '+e.detail));new MutationObserver(()=>window.navLog.push(document.documentElement.dataset.page)).observe(document.documentElement,{attributes:true,attributeFilter:['data-page']})");
        var vinland=catalog.Store.Read().Works.Single(w=>w.BangumiId==240386);
        var tile=".tile[data-open='"+vinland.Id+"']";
        await wait("document.querySelector("+Json.Write(tile+" img")+")?.naturalWidth");
        await click(tile);
        var reduced=await Eval("matchMedia('(prefers-reduced-motion: reduce)').matches");
        if(reduced!="true")await wait("document.documentElement.dataset.moving==='cover'");
        await Task.Delay(540);
        Mark("Transition "+await Eval("[window.navLog,document.documentElement.dataset.page,document.documentElement.dataset.moving,document.querySelector('.detail-art img')?.naturalWidth]"));
        await wait("!document.documentElement.dataset.moving&&document.querySelector('.detail-art img')?.naturalWidth>0");
        await wait("document.querySelector('.detail-art').getBoundingClientRect().top===0 && !document.querySelector('#heading').getClientRects().length && !document.querySelector('#find').getClientRects().length && !document.querySelector('#menu').getClientRects().length");
        await Task.Delay(260);await capture("vinland");Mark("flush title-free hero / cover transition (reduce motion "+reduced+")");
        await click("[data-act=resource]");
        await wait("document.querySelectorAll('[data-act=goResource]').length===2&&Array.from(document.querySelectorAll('[data-act=goResource]')).every(e=>getComputedStyle(e).backgroundColor==='rgb(0, 0, 0)'&&getComputedStyle(e).color==='rgb(255, 255, 255)')");
        await capture("resource");
        await Input("back");await wait("!document.querySelector('dialog[open]')&&document.querySelector('.detail-top')");
        Mark("WebView2 mouse button 4 closes resource dialog without navigation");
        await Input("back");await wait("document.documentElement.dataset.page==='anime'");
        if(reduced!="true")await wait("document.documentElement.dataset.moving==='cover'");
        await wait("!document.documentElement.dataset.moving");
        await Input("forward");await wait("document.querySelector('.detail-text h1')?.innerText.includes("+Json.Write(vinland.Title)+")");
        await Task.Delay(480);
        Mark("WebView2 back/forward no double dispatch");
        await NativeMessage(0x020C,1);
        await wait("document.documentElement.dataset.page==='anime'");
        await NativeMessage(0x020C,2);
        await wait("document.querySelector('.detail-top')");
        await NativeMessage(0x0319,1);
        await wait("document.documentElement.dataset.page==='anime'");
        await NativeMessage(0x0319,2);
        await wait("document.querySelector('.detail-top')");
        Mark("Windows XBUTTON1/2 + APPCOMMAND");
        await Task.Delay(410);
        await Eval("window.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowLeft',altKey:true}))");
        await wait("document.documentElement.dataset.page==='anime'");
        await Eval("window.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowRight',altKey:true}))");
        await wait("document.querySelector('.detail-top')");
        await Eval("document.dispatchEvent(new KeyboardEvent('keydown',{key:'k',ctrlKey:true}))");
        await wait("document.activeElement.id==='search'&&document.querySelector('.search').getBoundingClientRect().width>0&&document.querySelector('.detail-art').getBoundingClientRect().top===0");
        await Eval("document.querySelector('#search').value='星际';document.querySelector('#search').dispatchEvent(new Event('input'))");
        await wait("document.documentElement.dataset.page==='search'&&document.querySelector('.tile')");
        await click(".tile");await wait("document.querySelector('.detail-text h1')?.innerText.includes('星际')");
        await Input("back");await wait("document.documentElement.dataset.page==='search'&&document.querySelector('#search').value==='星际'");
        await Input("back");await wait("document.querySelector('.detail-text h1')?.innerText.includes("+Json.Write(vinland.Title)+")");
        await click("#side [data-go=tv]");await Input("forward");await Task.Delay(210);
        await wait("document.documentElement.dataset.page==='tv'");
        Mark("Alt arrows / search / linear history after branching");
        await click("#side [data-go=home]");await Task.Delay(420);
        await Eval("document.querySelector('#view').scrollTop=150");
        await Task.Delay(150);
        var scroll=await Eval("document.querySelector('#view').scrollTop");
        await click("#side [data-go=anime]");await Input("back");
        await wait("document.documentElement.dataset.page==='home'&&Math.abs(document.querySelector('#view').scrollTop-"+scroll+")<=2");
        Mark("back restores scroll "+scroll);
        await wait("!document.documentElement.dataset.moving");
        async Task Escape(){
            foreach(string type in new[]{"keyDown","keyUp"})
                await web.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",Json.Write(new{type,key="Escape",code="Escape",windowsVirtualKeyCode=27}));
        }
        await Escape();
        await wait("document.documentElement.dataset.page==='tv'&&!document.documentElement.dataset.moving");
        await click("#side [data-go=anime]");await click(tile);
        await wait("document.querySelector('.detail-actions .resource-button')&&!document.documentElement.dataset.moving");
        await click(".detail-actions .resource-button");
        await wait("document.querySelector('#modal[open][data-name=resource]')");
        await Escape();await wait("!document.querySelector('#modal').open&&document.querySelector('.detail-top')");
        await Escape();await wait("document.documentElement.dataset.page==='anime'&&!document.documentElement.dataset.moving");
        Mark("Esc on home with history, dialog then detail");
        await click("#side [data-go=settings]");await click("[data-pref=motion]");
        await wait("document.documentElement.dataset.motion==='no'");
        await click("#side [data-go=anime]");
        await click(tile);
        await wait("document.querySelector('.detail-top')");
        if(await Eval("!!document.documentElement.dataset.moving")=="true")throw new InvalidOperationException("Unexpected animation");
        ClientSize=new Size(876,575);await Task.Delay(440);await capture("vinland-small");
        await click("#back");await wait("document.documentElement.dataset.page==='anime'");
        await click("#find");
        await Eval("document.querySelector('#search').value='海盗战记';document.querySelector('#search').dispatchEvent(new Event('input'))");
        await wait("document.documentElement.dataset.page==='search'&&document.querySelector("+Json.Write(tile)+")&&document.querySelectorAll('.posters .tile').length===1");
        await click("#endSearch");
        await wait("document.documentElement.dataset.page==='search'&&!document.querySelector('#search').value&&document.activeElement.id==='search'&&document.querySelectorAll('.posters .tile').length>1");
        await click("#endSearch");
        await wait("document.documentElement.dataset.page==='anime'");
        Mark("Alternate Chinese title found");
        await Eval("Array.from(document.querySelectorAll('.tile')).find(t=>t.title.includes('Kimetsu')).click()");
        await wait("document.querySelector('.detail-art.no-back')");
        await capture("no-back");
        if(await Eval("window.smokeErrors.length")!="0")throw new InvalidOperationException("JS errors");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS native / WebView mouse back-forward / toolbar/ motion / software toggle / search / small view");
        Close();
    }
}
#endif
