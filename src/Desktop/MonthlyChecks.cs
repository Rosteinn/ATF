#if DEBUG
using System.Net;
using System.Text;

namespace ATF.Desktop;

// Entirely local subject catalogue for interaction tests. A second, optional run can read
// two public, previously cached months. No user token is read or supplied in either mode.
internal sealed class MonthlyHttp:HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var uri=request.RequestUri!;
        if(request.Method!=HttpMethod.Get||request.Headers.Authorization!=null||uri.Host!="api.bgm.tv"||
            uri.AbsolutePath!="/v0/subjects")throw new InvalidOperationException("Unexpected month traffic");
        var q=System.Web.HttpUtility.ParseQueryString(uri.Query);
        int month=int.Parse(q["month"]??"0"),year=int.Parse(q["year"]!);
        if(month==4)await Task.Delay(1200,ct);
        if(month==5)return new(HttpStatusCode.TooManyRequests);
        var rows=Enumerable.Range(1,month==0?170:36).Select(n=>new{
            id=800000+month*100+n,type=2,name="手紙 "+n,name_cn="冬日来信 "+n,eps=12,
            platform=n==4?"剧场版":n%2==0?"WEB":"TV",
            date=n==5?null:new DateOnly(year,month==0?(n-1)%12+1:month,(n-1)%24+1).ToString("yyyy-MM-dd"),
            summary="一封迟到的来信，让两位故友重逢。",rating=new{score=n==3?0.0:n==8?10.0:n==168?9.2:n==7?9.1:8.1},
            collection=n is 6 or 8 or 9
                ?new{wish=1,doing=2,collect=n==6?290:n==8?291:292,on_hold=3,dropped=3}
                :new{wish=n==2?310:Math.Max(0,60-n),doing=n==1?870:230-n,collect=265,on_hold=3,dropped=1},
            infobox=new[]{new{key="英文名",value="Letters & Snow "+n}}
        }).ToArray();
        return new HttpResponseMessage(HttpStatusCode.OK){
            Content=new StringContent(Json.Write(new{total=rows.Length,offset=0,data=rows}),Encoding.UTF8,"application/json")};
    }
}

internal sealed partial class MainForm
{
    async Task CheckMonthly(Func<string,Task> click,Func<string,Task> wait,Func<string,Task> capture,Func<string,Task<string>> eval)
    {
        bool live=File.Exists(Path.Combine(data,"public-month.flag"));
        async Task Change(string selector,string value,string type="change"){
            await wait("document.querySelector("+Json.Write(selector)+")");
            await eval("(()=>{const e=document.querySelector("+Json.Write(selector)+");e.value="+Json.Write(value)+
                ";e.dispatchEvent(new Event('"+type+"',{bubbles:true}))})()");
        }
        async Task Fits(){
            var errors=await eval(@"Array.from(document.querySelectorAll('#side,.months,.month-strip,.month-options,.detail-main,.detail-text,.detail-actions,.month-filters,.preview-more,.dialog-body,.dialog-foot')).filter(n=>n.scrollWidth>n.clientWidth+2||(n.id==='side'&&n.scrollHeight>n.clientHeight+1)).map(n=>n.className||n.id)");
            if(errors!="[]")throw new Exception("Monthly layout overflow: "+errors);
            RequireFrame(await eval(@"[...document.querySelectorAll('.month-strip')].every(strip=>{
                const all=strip.querySelector('[data-act=wholeYear]').getBoundingClientRect();
                const jan=strip.querySelector('[data-act=chooseMonth][data-value=""1""]').getBoundingClientRect();
                return all.right<=jan.left&&Math.abs(all.top-jan.top)<1;
            })")=="true","whole year directly before January");
        }
        async Task Ready(){
            await wait("document.querySelector('.month-grid .tile')&&!document.querySelector('.month-strip [data-act=refreshMonth]').disabled");
        }
        async Task CapturePeriod(string name){
            var box=Json.Read<int[]>(await eval(@"(()=>{
                const r=document.querySelector('.month-strip').getBoundingClientRect();
                return [Math.floor(r.left)-12,Math.floor(r.top)-14,Math.ceil(r.width)+24,Math.ceil(r.height)+20];
            })()"));
            // DevTools clips use device-independent pixels. The test host compensates for Windows DPI with page zoom.
            var zoom=view.ZoomFactor;
            var clip=new{x=box[0]*zoom,y=box[1]*zoom,width=box[2]*zoom,height=box[3]*zoom,scale=1};
            var result=await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Page.captureScreenshot",Json.Write(new{clip}));
            var png=Json.Read<Dictionary<string,string>>(result)["data"];
            await File.WriteAllBytesAsync(Path.Combine(data,name+".png"),Convert.FromBase64String(png));
        }
        async Task MouseClick(string selector,bool right=false){
            var point=Json.Read<double[]>(await eval("(()=>{const r=document.querySelector("+Json.Write(selector)+").getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2]})()"));
            foreach(var type in new[]{"mousePressed","mouseReleased"}){
                await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Write(new{
                    type,button=right?"right":"left",buttons=type=="mousePressed"?(right?2:1):0,x=point[0],y=point[1],clickCount=1
                }));
            }
        }
        async Task RightClick(string selector){
            var before=catalog.Store.Read().Works.Select(w=>(w.Id,w.Status,w.PendingBangumi)).ToArray();
            await wait("!document.documentElement.dataset.moving&&document.querySelector("+Json.Write(selector)+")");
            await eval("document.querySelector("+Json.Write(selector)+").scrollIntoView({block:'nearest',behavior:'instant'})");
            await Task.Delay(320);
            await MouseClick(selector,true);
            await wait("document.querySelector('#premiereMenu:popover-open #wishPremiere')");
            await Task.Delay(210);
            RequireFrame(before.SequenceEqual(catalog.Store.Read().Works.Select(w=>(w.Id,w.Status,w.PendingBangumi))),"opening menu alone does not change the library");
            RequireFrame(await eval("(()=>{const m=document.querySelector('#premiereMenu'),r=m.getBoundingClientRect();return r.left>=0&&r.top>=0&&r.right<=innerWidth&&r.bottom<=innerHeight&&getComputedStyle(m).backgroundColor===(matchMedia('(prefers-color-scheme: dark)').matches?'rgb(45, 45, 49)':'rgb(255, 255, 255)')})()")=="true","context menu follows active theme inside viewport");
        }
        async Task ChooseWish(string selector,bool proof=false){
            await RightClick(selector);
            await wait("document.querySelector('#wishPremiere:not(:disabled)')?.textContent.trim()==='加入待看'");
            if(proof)await CaptureFrame("discover-menu");
            await MouseClick("#wishPremiere");
            await wait("!document.querySelector('#premiereMenu:popover-open')");
        }
        await click("#side [data-go=premieres]");
        await Change("#monthYear","2026");
        if(live&&File.Exists(Path.Combine(data,"annual.flag"))){
            var area=Screen.FromControl(this).WorkingArea;
            view.ZoomFactor=1;
            ClientSize=new Size(Math.Min(area.Width-45,Px(1310)),Math.Min(area.Height-56,Px(778)));
            await Task.Delay(260);
            await click("[data-act=wholeYear]");await Ready();
            await wait("document.querySelector('[data-act=wholeYear]').getAttribute('aria-pressed')==='true'&&document.querySelectorAll('.month-grid .tile').length>=72");
            await wait("[...document.querySelectorAll('.month-grid .tile img')].slice(0,12).every(x=>x.complete)");
            await wait("!document.documentElement.dataset.moving&&document.querySelector('.month-grid .badge')");
            await Task.Delay(180);await Fits();await CaptureFrame("discover-year");
            RequireFrame(await eval("document.querySelector('.month-summary').textContent.includes('数据来源：Bangumi')")=="true","catalogue attribution");
            await Change("#monthOrder","score");await Ready();
            await wait("document.querySelector('#scoreLimit input:checked')&&!document.querySelector('#scoreLimit').hidden&&!document.documentElement.dataset.moving");
            await wait("[...document.querySelectorAll('.month-grid .tile img')].slice(0,12).every(x=>x.complete)");
            RequireFrame(await eval(@"[...document.querySelectorAll('.month-card')].every(x=>Number(x.querySelector('.tile-text small')?.textContent.replaceAll(',','').match(/(\d+) 人收藏/)?.[1])>300)")=="true","only over 300 in year ranking");
            await Task.Delay(420);await Fits();await CaptureFrame("discover-year-score");
            await Change("#monthOrder","wishes");await Ready();await Fits();
            await eval("document.querySelector('.month-grid .tile:last-child').scrollIntoView({block:'center',behavior:'instant'})");
            await wait("document.querySelectorAll('.month-grid .tile').length>72");
            if(File.Exists(Path.Combine(data,"october.flag"))){
                await eval("document.querySelector('#view').scrollTop=0");
                await Change("#monthOrder","heat");
                await click(".months [data-value='10']");await Ready();
                await wait("!document.documentElement.dataset.moving&&document.querySelector('.month-summary').textContent.includes('数据来源：Bangumi')&&document.querySelector('.month-card[data-act=previewPremiere] .badge')");
                await wait("[...document.querySelectorAll('.month-grid .tile img')].slice(0,12).every(x=>x.complete)");
                await Task.Delay(420);
                await CaptureFrame("discover-october");
                await Change("#monthOrder","score");await Ready();await Fits();
                await wait("document.querySelector('.month-summary').textContent.includes('按评分从高到低')&&[...document.querySelectorAll('.month-card')].map(x=>Number(x.querySelector('.badge')?.textContent.trim()||0)).every((v,i,a)=>!i||a[i-1]>=v)");
                await wait("[...document.querySelectorAll('.month-grid .tile img')].slice(0,12).every(x=>x.complete)");
                await Task.Delay(420);await CaptureFrame("discover-score");
                await Change("#monthOrder","heat");await Ready();
                await wait("[...document.querySelectorAll('.month-grid .tile img')].slice(0,12).every(x=>x.complete)");
                const string first=".month-card[data-act=previewPremiere]:has(.badge)";
                var pick=await eval("document.querySelector('"+first+"').dataset.subject");
                await eval("window.beforeWish=document.querySelector('"+first+" .poster img')");
                var total=catalog.Store.Read().Works.Count;
                await ChooseWish(first+" .poster",true);
                await wait("document.querySelector('.month-card[data-subject='+CSS.escape("+pick+")+'][data-open] .month-mark')?.textContent.includes('待看')&&!document.querySelector('#toast').hidden");
                RequireFrame(catalog.Store.Read().Works.Count==total+1,"clicking menu item adds exactly one local wish");
                RequireFrame(await eval("beforeWish?.isConnected&&beforeWish.naturalWidth>0&&beforeWish.closest('button').dataset.open!==undefined")=="true","kept the same decoded poster");
                await Task.Delay(240);await CaptureFrame("discover-wish");
            }
            File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS public year cache, order, lazy cards, layout");
            Close();return;
        }
        await click(".months [data-value='1']");await Ready();
        await Fits();
        if(live){
            await wait("document.querySelectorAll('.month-grid .tile').length>50");
            await wait("[...document.querySelectorAll('.month-grid .tile img')].slice(0,12).every(x=>x.complete)");
            await capture("monthly");
            await Change("#monthOrder","wishes");await Ready();
            await capture("wishes");
            await click("[data-subject='515759']");
            await wait("document.querySelector('.premiere-preview .portrait img')?.complete&&document.querySelector('.detail-actions .resource-button')&&(!document.querySelector('.preview-hi')||document.querySelector('.preview-hi.ready'))");
            await wait("document.querySelectorAll('.preview-more img').length>3");
            await Task.Delay(950);
            await capture("preview");
            await click(".detail-actions .resource-button");
            await capture("resource");
            await click("#modal [data-act=close]");await click("#back");await Ready();
            await click(".months [data-value='12']");await Ready();
            await wait("[...document.querySelectorAll('.month-grid .tile img')].slice(0,12).every(x=>x.complete)");
            await capture("december");
            await click("[data-subject='567936']");
            await wait("document.querySelector('.premiere-preview .portrait img')?.complete");
            if(DateTime.Today<new DateTime(2026,12,31)&&await eval("!!document.querySelector('.detail-actions .resource-button')")=="true")
                throw new Exception("Future release offered one-click searches early");
            await capture("future");
        }else{
            await wait("document.querySelector('[data-subject=\"800101\"] .badge')?.textContent.trim()==='8.1'&&!document.querySelector('[data-subject=\"800103\"] .badge')");
            await click("[data-act=wholeYear]");await Ready();
            await wait("document.querySelector('.month-grid .tile').dataset.subject==='800001'&&document.querySelector('#monthTerm').placeholder.includes('全年')");
            await Fits();await capture("year");await CapturePeriod("period-year");
            await eval("document.querySelector('#view').scrollTop=999999");
            await wait("document.querySelectorAll('.month-card').length>72");
            await wait("document.querySelector('.month-card:nth-child(73) .badge')?.textContent.trim()==='8.1'");
            await Change("#monthOrder","score");
            await wait("document.querySelector('.month-card').dataset.subject==='800168'");
            await Change("#monthOrder","heat");
            await Change("#monthTerm","Letters & Snow 168","input");
            await wait("document.querySelectorAll('.month-card').length===1");
            await click("[data-subject='800168']");await wait("document.querySelector('.premiere-preview')");
            await click("#back");await Ready();
            await wait("document.querySelector('[data-act=wholeYear]').getAttribute('aria-pressed')==='true'&&document.querySelector('#monthTerm').value.includes('168')");
            await click(".months [data-value='1']");await Ready();
            await wait("document.querySelector('.month-grid .tile').dataset.subject==='800101'");
            await Change("#monthOrder","wishes");
            await wait("document.querySelector('.month-grid .tile').dataset.subject==='800102'");
            await Change("#monthOrder","score");
            await wait("document.querySelector('.month-card').dataset.subject==='800107'&&document.querySelector('.month-card:last-child').dataset.subject==='800103'");
            await wait("document.querySelector('#scoreLimit input:checked')&&!document.querySelector('#scoreLimit').hidden&&!document.documentElement.dataset.moving");
            await Fits();
            await wait("!document.querySelector('[data-subject=\"800106\"],[data-subject=\"800108\"]')&&document.querySelector('[data-subject=\"800109\"]')");
            await eval("document.querySelector('#scoreLimit input').click();document.querySelector('#scoreLimit input').click();document.querySelector('#scoreLimit input').click()");
            await wait("document.querySelector('.month-card').dataset.subject==='800108'&&!document.querySelector('#scoreLimit input').checked&&!document.documentElement.dataset.moving");
            await click("#side [data-go=settings]");
            await wait("document.querySelector('.settings [data-pref=filterPremiereScores]')?.checked===false&&!document.documentElement.dataset.moving");
            RequireFrame(!catalog.Store.Read().Settings.FilterPremiereScores,"disabled in both views and on disk");
            await click(".settings [data-pref=filterPremiereScores]");
            await click("#back");await Ready();
            await wait("document.querySelector('#scoreLimit input:checked')&&document.querySelector('.month-card').dataset.subject==='800107'&&!document.documentElement.dataset.moving");
            RequireFrame(catalog.Store.Read().Settings.FilterPremiereScores,"re-enabled in Settings");
            await Change("#monthOrder","date");await wait("document.querySelector('.month-grid .tile').dataset.subject==='800101'");
            await wait("document.querySelector('#scoreLimit').hidden&&document.querySelector('[data-subject=\"800108\"]')");
            await click("[data-act=monthGroup][data-value=cinema]");await wait("document.querySelectorAll('.month-card').length===1");
            await click("[data-act=monthGroup][data-value=shows]");
            await Change("#monthTerm","Letters & Snow 16","input");
            await wait("document.querySelectorAll('.month-card').length===1");
            await Change("#monthTerm","","input");
            await Change("#monthOrder","wishes");
            await eval("document.querySelector('#view').scrollTop=180");
            await click("[data-subject='800102']");
            await wait("document.querySelector('.premiere-preview .detail-actions .resource-button')");
            await wait("document.querySelector('.preview-more .badge')&&document.querySelector('.premiere-preview .site-rate')?.textContent.trim()==='8.1'");
            if(catalog.Store.Read().Works.Count!=0)throw new Exception("Preview added an entry");
            async Task OpenResources(){
                await wait("!document.querySelector('#modal').open");
                await click(".detail-actions .resource-button");
                await wait("document.querySelector('#modal[open][data-name=resource] #queryName')&&document.querySelector('#keyword')?.value===''");
            }
            RequireFrame(await eval("!document.querySelector('#view [data-act=goResource]')&&getComputedStyle(document.querySelector('.resource-button')).backgroundColor==='rgb(0, 0, 0)'")=="true","collapsed discovery resources");
            await OpenResources();await click("[data-act=goResource][data-site=nyaa]");
            await OpenResources();await click("[data-act=goResource][data-site=dmhy]");
            await OpenResources();await Change("#queryName","冬日来信 2");
            await wait("document.querySelector('#keyword')?.value==='冬日来信 2'");
            await click("[data-act=goResource][data-site=nyaa]");
            await OpenResources();
            await Change("#queryName","Letters & Snow 2");await wait("document.querySelector('#keyword').value==='Letters & Snow 2'");
            await Change("#keyword","Custom + 02","input");await click("[data-act=goResource][data-site=dmhy]");
            await wait("!document.querySelector('#modal').open");
            string[] actual=File.ReadAllLines(Path.Combine(data,"test-links.txt"));
            var expected=new[]{("nyaa","Letters & Snow 2"),("dmhy","冬日来信 2"),("nyaa","冬日来信 2"),("dmhy","Custom + 02")};
            if(!actual.SequenceEqual(expected.Select(x=>LibraryActions.SearchUrl(x.Item1,x.Item2))))
                throw new Exception("Search query or site changed");
            await click("#back");await Ready();
            await wait("document.querySelector('#monthOrder').value==='wishes'&&document.querySelector('#view').scrollTop>100");
            await eval("window.dispatchEvent(new CustomEvent('hostnavigation',{detail:1}))");
            await wait("document.querySelector('.premiere-preview')");
            await click("[data-act=addPremiere]");
            await wait("document.querySelector('#status')?.value==='1'&&document.querySelector('.detail-actions .resource-button')");
            if(catalog.Store.Read().Works.Single() is not {BangumiId:800102,Status:1,PendingBangumi:null})throw new Exception("Wish failed");
            await click("#back");await Ready();await Change("#monthFilter","owned");
            await wait("document.querySelectorAll('.month-card').length===1&&document.querySelector('.month-card[data-open]')");
            await wait("document.querySelector('.month-mark').getBoundingClientRect().right<document.querySelector('.month-card .badge').getBoundingClientRect().left");
            await click(".month-card");await wait("document.querySelector('#status')");
            await click("#back");await Ready();await Change("#monthFilter","all");
            await wait("document.querySelectorAll('.month-card').length>10");
            await eval("window.oldGrid=document.querySelector('.month-grid');window.oldTile=document.querySelector('[data-subject=\"800101\"] .poster');document.querySelector('#view').scrollTop=135");
            await RightClick("[data-subject='800101'] .poster");
            await click("#back");
            await wait("!document.querySelector('#premiereMenu:popover-open')&&document.querySelector('.month-card')");
            RequireFrame(catalog.Store.Read().Works.Count==1,"back dismisses the menu without adding");
            await RightClick("[data-subject='800101'] .tile-text");
            await MouseClick("#heading");
            await wait("!document.querySelector('#premiereMenu:popover-open')&&document.querySelector('.month-card')");
            RequireFrame(catalog.Store.Read().Works.Count==1,"outside click dismisses the menu without adding");
            await RightClick("[data-subject='800101'] .poster");
            foreach(var keyType in new[]{"keyDown","keyUp"})
                await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",Json.Write(new{
                    type=keyType,key="Escape",code="Escape",windowsVirtualKeyCode=27,nativeVirtualKeyCode=27
                }));
            await wait("!document.querySelector('#premiereMenu:popover-open')&&document.querySelector('.month-card')");
            RequireFrame(catalog.Store.Read().Works.Count==1,"Escape dismisses the menu without adding");
            await ChooseWish("[data-subject='800101'] .poster");
            await wait("document.querySelector('[data-subject=\"800101\"][data-open] .month-mark')?.textContent.includes('待看')");
            RequireFrame(await eval("oldGrid===document.querySelector('.month-grid')&&oldTile.isConnected&&oldTile.closest('button').dataset.open&&document.querySelector('#monthOrder').value==='wishes'&&document.documentElement.dataset.page==='premieres'")=="true","right click preserved cards, order and page");
            await RightClick("[data-subject='800101'] .tile-text");
            await wait("document.querySelector('#wishPremiere:disabled')?.textContent.includes('待看')");
            await click("#back");await wait("!document.querySelector('#premiereMenu:popover-open')");
            RequireFrame(catalog.Store.Read().Works.Count==2&&catalog.Store.Read().Works.Count(w=>w.BangumiId==800101&&w.Status==1&&w.PendingBangumi==null)==1,"right click saves an exact local wish once");
            var priorId=catalog.Store.Read().Works.Single(w=>w.BangumiId==800101).Id;
            await click("[data-subject='800101']");await wait("document.querySelector('#status')?.value==='1'");
            await Change("#status","0");
            await wait("document.querySelector('#toast').textContent.includes('已设为无状态')&&document.querySelector('#status').selectedOptions[0].textContent==='无状态'");
            RequireFrame(catalog.Store.Read().Get(priorId).Status==0,"detail unmark saved");
            await click("#back");await Ready();
            await Change("#monthFilter","fresh");
            await wait("document.querySelector('[data-subject=\"800101\"][data-open]')&&!document.querySelector('[data-subject=\"800101\"] .month-mark')");
            await ChooseWish("[data-subject='800101'] .poster");
            await wait("!document.querySelector('[data-subject=\"800101\"]')");
            RequireFrame(catalog.Store.Read().Works.Count==2&&catalog.Store.Read().Get(priorId).Status==1,"re-add reuses unmarked record");
            await ChooseWish("[data-subject='800103'] .poster");
            await wait("!document.querySelector('[data-subject=\"800103\"]')&&document.querySelector('#monthFilter').value==='fresh'");
            await Change("#monthFilter","all");await Ready();
            await click("[data-act=wholeYear]");await Ready();
            await ChooseWish("[data-subject='800001'] .poster");
            await wait("document.querySelector('[data-subject=\"800001\"][data-open] .month-mark')");
            await click("[data-subject='800002']");await wait("document.querySelector('.preview-more .month-card[data-act=previewPremiere]')");
            await ChooseWish(".preview-more .month-card[data-act=previewPremiere] .poster");
            await wait("document.querySelectorAll('.preview-more .month-card[data-open]').length>=2");
            await click("#back");await Ready();
            await click(".months [data-value='4']");await click("#side [data-go=home]");await click("#back");
            await wait("document.querySelector('.month-grid .tile')?.dataset.subject==='800402'");
            await click(".months [data-value='6']");await click(".months [data-value='3']");
            await wait("document.querySelector('.month-grid .tile')?.dataset.subject==='800302'");
            await click(".months [data-value='5']");await wait("document.querySelector('#monthResults .empty [data-act=refreshMonth]')");
            await click(".months [data-value='1']");await Ready();
            await click("[data-subject='800105']");
            await wait("document.querySelector('.premiere-air')?.textContent.includes('待定')&&!document.querySelector('.detail-actions .resource-button')");
        }
        await click("#back");await Ready();ClientSize=new Size(820,590);await Task.Delay(260);
        await Fits();await capture("monthly-small");
        if(!live)await CapturePeriod("period-compact");
        await Change("#monthOrder","score");await Ready();
        await wait("!document.querySelector('#scoreLimit').hidden&&!document.documentElement.dataset.moving");
        await Fits();await capture("score-small");
        await Change("#monthOrder","wishes");await Ready();
        await click(".month-grid [data-act=previewPremiere]");
        await wait("document.querySelector('.premiere-preview')");
        await Fits();await capture("preview-small");
        await click("#back");await Ready();
        if(!live){
            // Exercise the public-visibility safeguard with a credential-free test library.
            int total=catalog.Store.Read().Works.Count;
            catalog.Store.Update(db=>{db.Settings.BangumiSync=true;db.Settings.BangumiPrivate=false;});
            await click("#watchButton");await wait("document.querySelector('[data-watch-id]')");
            await Change("[data-watch-id]","3");
            await wait("document.querySelector('#toast').textContent.includes('已移至')");
            await click("#back");await Ready();
            await ChooseWish(".month-card[data-act=previewPremiere] .poster");
            await wait("document.querySelector('#modal[open] [data-act=confirmPremiere][data-quick=true]')");
            await click("#modal [data-act=close]");
            RequireFrame(catalog.Store.Read().Works.Count==total,"cancel public wish before local or cloud changes");
            await ChooseWish(".month-card[data-act=previewPremiere] .poster");
            await click("#modal [data-act=confirmPremiere]");
            await wait("!document.querySelector('#modal').open&&document.querySelector('#toast').textContent.includes('已加入待看')");
            RequireFrame(catalog.Store.Read().Works.Count==total+1,"confirmed wish remains on discovery page");
        }
        if(await eval("window.smokeErrors.length")!="0")throw new Exception("JS errors: "+await eval("window.smokeErrors"));
        File.WriteAllText(Path.Combine(data,"ok.txt"),live?"PASS · public month, wish order, preview, future release, poster and compact layout":
            "PASS · month switch and cancellation, name selection, both URL targets, wish add and deduplication, filters, history and offline errors");
        Close();
    }
}
#endif
