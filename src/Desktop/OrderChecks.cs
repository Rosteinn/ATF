#if DEBUG
namespace ATF.Desktop;

internal sealed partial class MainForm
{
    async Task CheckOrder(Func<string,Task> click,Func<string,Task> wait,Func<Task> idle)
    {
        var web=view.CoreWebView2;
        Task<string> Eval(string code)=>web.ExecuteScriptAsync(code);
        var all=catalog.Store.Read().Works;
        var queue=all.Where(w=>w.Status is 1 or 3).ToArray();
        var anime=queue.Where(w=>w.Kind=="anime").ToArray();
        var before=Json.Write(all);
        const string cards="Array.from(document.querySelectorAll('#view .tile,#view .list-item'))";
        async Task<Work[]> Listed(){
            var selected=Json.Read<string[]>(await Eval(cards+".map(e=>e.dataset.open)"));
            return selected.Select(id=>all.Single(w=>w.Id==id)).ToArray();
        }
        async Task Select(string selector,string value){
            await Eval("(()=>{const el=document.querySelector("+Json.Write(selector)+"); el.value="+Json.Write(value)+"; el.dispatchEvent(new Event('change',{bubbles:true}))})()");
        }
        async Task Apply(string priority,string key,bool reverse=false,string preview=""){
            await click("#order");
            await wait("document.querySelector('#sortMenu:popover-open #sortKey')");
            await click("#sortMenu input[value='"+priority+"']");
            await Select("#sortKey",key);
            await Select("#sortDirection",reverse?"1":"0");
            RequireFrame(await Eval("document.querySelector('#sortLabel').innerText")==Json.Write(priority=="custom"?"排序方式":"组内排序"),priority+" + "+key+" / group control");
            if(preview!=""){
                await Task.Delay(395);await CaptureFrame(preview);
            }
            await Eval("window.lastSortControl=document.querySelector('#order')");
            await click("#sortMenu .primary");
            await wait("document.querySelector('#order')!==window.lastSortControl");
            await idle();
            var pref=catalog.Store.Read().Settings;
            RequireFrame(pref.StatusPriority==priority&&pref.LibraryOrder==key&&pref.ReverseOrder==reverse,"persist "+priority+" / "+key+" / reverse "+reverse);
        }
        async Task Drag(int from,int to){
            await Eval("window.dragTrace=[];for(const name of ['pointerdown','pointerup'])document.addEventListener(name,e=>dragTrace.push([name,e.clientX,e.clientY,e.target.closest('[data-open]')?.tagName]),{once:true})");
            var points=Json.Read<double[][]>(await Eval(cards+".map(t=>{const r=t.getBoundingClientRect();return [Math.round(r.x+r.width/2),Math.round(r.y+r.height/2)]})"));
            var a=points[from];var b=points[to];
            async Task Pointer(string type,double f,int buttons){
                await web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Write(new{
                    type,button="left",buttons,x=a[0]+(b[0]-a[0])*f,y=a[1]+(b[1]-a[1])*f,clickCount=1
                }));
            }
            await Pointer("mousePressed",0,1);
            for(int j=1;j<=8;j++){await Pointer("mouseMoved",j/8d,1);await Task.Delay(22);}
            var active=await Eval("[!!document.querySelector('.lifting'),!!document.querySelector('.drop-after,.drop-before'),!!document.querySelector('.drop-blocked')]");
            await Pointer("mouseReleased",1,0);await Task.Delay(300);
            FrameLog("drag "+from+"->"+to+" "+active+" "+await Eval("window.dragTrace"));
            RequireFrame(await Eval("!document.querySelector('.lifting,.drop-after,.drop-before,.drop-blocked')&&document.documentElement.dataset.page!=='detail'")=="true","drop stays on shelf");
        }
        await click("#side [data-go=anime]");await wait("document.querySelector('#order')");await idle();
        await click("[data-act=filter][data-value=queue]");await idle();
        var original=await Listed();
        RequireFrame(original.Length==anime.Length&&original.Select(w=>w.Id).Distinct().Count()==anime.Length,"merged anime count "+anime.Length);
        RequireFrame(original.TakeWhile(w=>w.Status==3).Count()==anime.Count(w=>w.Status==3),"original watching priority");
        await CaptureFrame("queue");
        await Apply("wish","year",false,"menu");
        var wished=await Listed();
        RequireFrame(wished.TakeWhile(w=>w.Status==1).Count()==anime.Count(w=>w.Status==1),"wish first");
        foreach(var g in wished.GroupBy(w=>w.Status))
            RequireFrame(g.Select(w=>w.Year??0).SequenceEqual(g.Select(w=>w.Year??0).OrderDescending()),"years descend within "+g.Key);
        await CaptureFrame("wishfirst");
        await Apply("watching","score",true);
        var viewed=await Listed();
        RequireFrame(viewed.TakeWhile(w=>w.Status==3).Count()==anime.Count(w=>w.Status==3),"watching first");
        foreach(var g in viewed.GroupBy(w=>w.Status)){
            var scores=g.Select(w=>w.Rating??decimal.MaxValue);
            RequireFrame(scores.SequenceEqual(scores.Order()),"score asc within "+g.Key);
        }
        await Apply("custom","year");
        var combined=await Listed();
        RequireFrame(combined.Select(w=>w.Year??0).SequenceEqual(combined.Select(w=>w.Year??0).OrderDescending()),"custom order interleaves statuses");
        await Apply("watching","manual",false,"manualmenu");
        var start=await Listed();
        await Drag(0,1);
        var moved=await Listed();
        RequireFrame(moved[0].Id==start[1].Id&&moved[1].Id==start[0].Id,"manual movement within group");
        var last=moved.Count(w=>w.Status==3)-1;
        await Drag(last,last+1);
        RequireFrame((await Listed()).SequenceEqual(moved),"priority blocks crossing");
        await Apply("custom","manual");
        var free=await Listed();
        var other=Array.FindIndex(free,w=>w.Status!=free[0].Status);
        await Drag(0,other);
        var mixed=await Listed();
        RequireFrame(mixed[other].Id==free[0].Id,"manual cross-group movement");
        await click(".sort-tools [data-value=list]");await idle();
        await Eval("const firstRow=document.querySelector('.list-item');firstRow.focus();firstRow.dispatchEvent(new KeyboardEvent('keydown',{bubbles:true,key:'ArrowDown',altKey:true}))");
        await Task.Delay(350);
        var keyboard=await Listed();
        RequireFrame(keyboard[0].Id==mixed[1].Id&&keyboard[1].Id==mixed[0].Id,"keyboard alt-down list");
        await click("#watchButton");await idle();
        RequireFrame((await Listed()).Length==all.Count,"all works in status page");
        await click("[data-act=statusGroup][data-value=queue]");await idle();
        var union=await Listed();
        RequireFrame(union.Length==queue.Length&&union.All(w=>w.Status is 1 or 3),"all kinds combined "+union.Length);
        await click("[data-act=filter][data-value=anime]");await idle();
        RequireFrame((await Listed()).SequenceEqual(keyboard),"same manual order after category filter");
        await click(".list-item");await idle();await click("#back");await idle();
        RequireFrame((await Listed()).SequenceEqual(keyboard),"restore after details");
        await click(".sort-tools [data-value=grid]");await idle();
        Size=new Size(Px(735),Px(540));await Task.Delay(460);
        await click("#order");await Task.Delay(465);
        RequireFrame(await Eval("(()=>{const r=document.querySelector('#sortMenu').getBoundingClientRect();return r.y>=0&&r.bottom<=innerHeight&&r.left>=0&&r.right<=innerWidth})()")=="true","compact sort menu fits");
        await CaptureFrame("smallmenu");
        await click("#sortMenu .sort-footer button");
        RequireFrame(await Eval("window.smokeErrors.length")=="0","sort and drag no errors");
        web.Reload();await wait("document.documentElement.dataset.ready==='true'&&document.documentElement.dataset.page==='home'");
        await Eval("window.smokeErrors=[];window.addEventListener('error',e=>window.smokeErrors.push(e.message));window.addEventListener('unhandledrejection',e=>window.smokeErrors.push(String(e.reason)))");
        await click(".shelf-link[data-go=queue]");await idle();
        RequireFrame((await Listed()).SequenceEqual(union),"manual order after UI reload");
        using(var readback=new LibraryStore(data)){
            var persisted=readback.Read();
            RequireFrame(persisted.Settings.StatusPriority=="custom"&&persisted.Settings.LibraryOrder=="manual"&&persisted.Settings.ManualOrder.Count==all.Count,"persisted by independent SQLite connection");
            RequireFrame(Json.Write(persisted.Works)==before,"media and personal status fields untouched");
        }
    }
}
#endif
