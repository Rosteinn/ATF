#if DEBUG
using System.Net;
using System.Text;
using System.Text.Json;

namespace ATF.Desktop;

// All non-search requests (including related subjects) use the month fixture.
internal sealed class SearchHttp:DelegatingHandler
{
    internal static readonly List<string> Queries=new();
    public SearchHttp():base(new MonthlyHttp()){}
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var uri=request.RequestUri!;
        if(uri.AbsolutePath!="/v0/search/subjects")return await base.SendAsync(request,ct);
        if(request.Method!=HttpMethod.Post||request.Headers.Authorization!=null||uri.Host!="api.bgm.tv")
            throw new InvalidOperationException("Unexpected search traffic");
        var text=Json.Read<JsonElement>(await request.Content!.ReadAsStringAsync(ct)).S("keyword");
        int count;
        lock(Queries){Queries.Add(text);count=Queries.Count(q=>q==text);}
        if(text=="重试"&&count==1)return new(HttpStatusCode.TooManyRequests);
        if(text=="慢请求")await Task.Delay(1400,ct);
        var offset=int.Parse(System.Web.HttpUtility.ParseQueryString(uri.Query)["offset"]!);
        var rows=Enumerable.Range(1+offset,text=="空结果"?0:offset==0?6:2)
            .Select(n=>new{id=800000+n,type=2,name="Letters "+n,name_cn=text+" "+n,eps=12,platform="TV",
                date="2022-01-01",rating=new{score=8.1},summary="简介"}).ToArray();
        return new(HttpStatusCode.OK){Content=new StringContent(Json.Write(new{total=rows.Length==0?0:8,offset,data=rows}),
            Encoding.UTF8,"application/json")};
    }
}

internal sealed partial class MainForm
{
    async Task CheckSearch(Func<string,Task> click,Func<string,Task> wait,Func<string,Task<string>> eval)
    {
        bool live=File.Exists(Path.Combine(data,"public-search.flag"));
        string term=live?"一拳超人":"冬日来信";
        RequireFrame(!catalog.Secrets.Present("bgm")&&!catalog.Store.Read().Settings.BangumiSync&&
            catalog.Store.Read().Works.Count==0,"isolated library without account or automatic sync");
        SetWebColors("light");
        if(live)Size=new Size(1382,1010);
        async Task Type(string text,bool composition=false){
            await eval("(()=>{const field=document.querySelector('#search');field.value="+Json.Write(text)+
                ";field.dispatchEvent(new InputEvent('input',{bubbles:true,isComposing:"+(composition?"true":"false")+"}))})()");
        }
        async Task Idle()=>await wait("!document.documentElement.dataset.moving");
        async Task Results(){
            await wait("document.querySelector('.search-result .tile')||document.querySelector('.bangumi-search .month-warning')");
            var failure=await eval("document.querySelector('.bangumi-search .month-warning')?.textContent||''");
            RequireFrame(await eval("!!document.querySelector('.search-result .tile')")=="true",
                failure=="\"\""?"search results available":"search error "+failure);
            await Idle();
            RequireFrame(await eval(@"
                (()=>{
                    const head=document.querySelector('.bangumi-search .page-head').getBoundingClientRect();
                    const grid=document.querySelector('.search-grid').getBoundingClientRect();
                    const card=document.querySelector('.search-result .poster').getBoundingClientRect();
                    return grid.top>=head.bottom&&Math.abs(grid.x-head.x)<1&&Math.abs(grid.width-head.width)<1
                        &&card.width>=grid.width*.15&&card.right<=grid.right+1;
                })()
                ")=="true","posters fill the row below the search controls");
        }
        async Task Proof(string name){
            if(!live)return;
            await Task.Delay(420);
            RequireFrame(view.Top==BandSize&&view.Bottom==ClientSize.Height,name+" uses the full area below the title bar");
            await CaptureFrame(name);
        }
        async Task Posters(){
            await wait("document.querySelector('[data-subject=\"127563\"] img')?.naturalWidth&&Array.from(document.querySelectorAll('.search-result .poster img')).every(img=>img.complete)");
        }
        await click("#find");await Type(term);
        await wait("document.querySelector('.search-source [data-value=local][aria-pressed=true]')&&document.querySelector('.empty .search-actions')");
        await Proof("local");
        RequireFrame(SearchHttp.Queries.Count==0,"local scope did not send a query");
        await click(".empty [data-act=searchSource]");await Results();
        await wait("document.querySelector('#search').value==="+Json.Write(term));
        if(live){
            await wait("document.querySelector('[data-subject=\"127563\"] .badge')");
            await Posters();
            await Proof("switch");
        }else{
            var oldSize=Size;
            Size=MinimumSize;SetWebColors("dark");
            await wait("matchMedia('(prefers-color-scheme:dark)').matches");
            await Results();
            await CaptureFrame("search-narrow");
            await click("[data-subject='800001']");
            await wait("document.querySelector('#modal[open] .search-preview')");
            RequireFrame(await eval("document.querySelector('#modal').scrollWidth<=document.querySelector('#modal').clientWidth+1")=="true",
                "preview fits the narrow dark window");
            await click("#modal [data-act=close]");
            Size=oldSize;SetWebColors("light");
        }
        await click(".search-source [data-value=local]");
        await wait("!!document.querySelector('.empty .search-actions')");
        if(!live){
            await click(".search-source [data-value=bgm]");await Results();
            RequireFrame(SearchHttp.Queries.Count==1,"returning to the same term reuses its results");
            await click(".search-source [data-value=local]");
        }
        await click("#back");await wait("document.documentElement.dataset.page==='home'");
        await click("#side [data-go=premieres]");
        await wait("document.querySelector('#monthTerm')");await Idle();
        await eval("(()=>{const field=document.querySelector('#monthTerm');field.value='别名';field.dispatchEvent(new Event('input',{bubbles:true}))})()");
        await click("#find");await wait("document.querySelector('.search-brand')&&!document.querySelector('.search-source')");
        if(!live){
            await Type("输入法",true);await Task.Delay(500);
            RequireFrame(SearchHttp.Queries.Count==1,"unfinished IME text and month filters stay local");
            await Type("慢请求");await wait("document.querySelector('.search-loading')");
            await Type("空结果");await wait("document.querySelector('.bangumi-search h2')?.innerText.includes('暂无匹配')");
            await Type("重试");await click("[data-act=retrySearch]");await Results();
        }
        await Type(term);await wait("document.querySelector('.search-result b.trim')?.innerText.includes("+Json.Write(term)+")");
        await Results();
        if(live){
            await Posters();
            await Proof("discover");
            await click("[data-subject='127563']");
        }else{
            await click("[data-act=moreSearch]");await wait("document.querySelectorAll('.search-result').length===8");
            await click("[data-subject='800002']");
        }
        await wait("document.querySelector('#modal[open][data-name=searchPreview]')");
        await Proof("preview");
        await click("#modal [data-act=previewPremiere]");
        await wait("document.querySelector('.premiere-preview')&&!document.querySelector('.preview-more')");
        await click("#series [data-act=seriesLoad]");
        await wait("document.querySelectorAll('.series-row .tile').length>=2");
        await click("#back");await Results();
        RequireFrame(catalog.Store.Read().Works.Count==0,"preview and series do not collect");
        if(!live){
            RequireFrame(SearchHttp.Queries.Count(q=>q==term)==3,"return restores both pages without a duplicate request");
            await eval("window.searchCard=document.querySelector('[data-subject=\"800002\"]');window.searchCard.dispatchEvent(new MouseEvent('contextmenu',{button:2,bubbles:true,cancelable:true}))");
            await wait("document.querySelector('#premiereMenu:popover-open')");
            RequireFrame(catalog.Store.Read().Works.Count==0,"right click waits for a choice");
            await click("#wishPremiere");
            await wait("document.querySelector('[data-subject=\"800002\"] .month-mark')");
            RequireFrame(await eval("window.searchCard.isConnected&&!window.searchCard.parentElement.querySelector('.search-wish')")=="true",
                "saving a wish updates the badge without rebuilding the grid");
            await click("[data-subject='800001']");
            await click("#modal [data-act=quickSearchWish]");
            await wait("!document.querySelector('#modal').open&&document.querySelectorAll('.search-result .month-mark').length===2");
            RequireFrame(catalog.Store.Read().Works.Count==2&&catalog.Store.Read().Works.All(w=>w.Status==1&&w.PendingBangumi==null),"local wishes remain local");
            // Refresh the snapshot through the normal status page in a credential-free test library.
            catalog.Store.Update(db=>{db.Settings.BangumiSync=true;db.Settings.BangumiPrivate=false;});
            await click("#watchButton");await wait("document.querySelector('[data-watch-id]')");
            await eval("(()=>{const el=document.querySelector('[data-watch-id]');el.value='3';el.dispatchEvent(new Event('change',{bubbles:true}))})()");
            await wait("document.querySelector('#toast').textContent.includes('已移至')");
            await click("#back");await Results();
            await click("[data-subject='800003']");
            await click("#modal [data-act=quickSearchWish]");
            await wait("document.querySelector('#modal[open] [data-act=confirmPremiere][data-quick=true]')");
            await click("#modal [data-act=close]");
            RequireFrame(catalog.Store.Read().Works.Count==2,"cancel public wish before saving or syncing");
            await click(".search-wish[data-value='800003']");
            await click("#modal [data-act=confirmPremiere]");
            await wait("document.querySelectorAll('.search-result .month-mark').length===3");
            RequireFrame(catalog.Store.Read().Works.Count==3,"one confirmed wish from a search card");
            await eval("document.querySelector('#search').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
            await wait("document.querySelectorAll('.search-result').length===6");
            RequireFrame(SearchHttp.Queries.Count(q=>q==term)==4,"Enter refreshes a previous query once");
        }
        await click("#back");
        await wait("document.querySelector('#monthTerm')?.value==='别名'");
        await click("#side [data-go=anime]");await Idle();
        await click("#find");await wait("document.querySelector('.search-source [data-value=local][aria-pressed=true]')");
        RequireFrame(await eval("window.smokeErrors.length")=="0","no WebView errors");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · search source, preview, series and return · "+(live?"anonymous live results":"offline fixture"));
        Close();
    }
}
#endif
