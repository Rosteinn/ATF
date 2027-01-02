#if DEBUG
using Microsoft.Web.WebView2.Core;
using System.Net;
using System.Text;
using System.Text.Json;

namespace ATF.Desktop;

// For --smoke with account.flag only. Requests terminate in memory, including simulated token validation.
internal sealed class SmokeAccount:HttpMessageHandler
{
    internal static SmokeAccount Instance { get; }=new();
    int status;
    int score=10;
    string comment="测试短评";
    bool isPrivate=true;
    internal int StatusWrites,ReviewWrites,VisibilityWrites,Reads;
    internal bool Offline,RejectReview;
    internal int DelayRead;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        HttpResponseMessage Ok(object value)=>new(HttpStatusCode.OK){
            Content=new StringContent(Json.Write(value),Encoding.UTF8,"application/json")};
        if(request.Headers.Authorization?.Parameter!="offline-qa-only")throw new InvalidOperationException("Unexpected credential");
        switch(request.RequestUri!.AbsolutePath){
            case "/v0/me":return Ok(new{username="demo",nickname="测试账户"});
            case "/v0/users/demo/collections/1":
                Reads++;
                if(DelayRead>0)await Task.Delay(DelayRead,ct);
                if(Offline)throw new HttpRequestException();
                if(status==0)return new(HttpStatusCode.NotFound);
                return Ok(new{type=status,@private=isPrivate,rate=score,comment,ep_status=ReviewWrites==0?5:6,subject_id=1});
            case "/v0/users/-/collections/1/episodes" when request.Method==HttpMethod.Get:
                return Ok(new{total=0,data=Array.Empty<int>()});
            case "/v0/users/-/collections/1":
                var json=Json.Read<JsonElement>(await request.Content!.ReadAsStringAsync(ct));
                if(request.Method==HttpMethod.Patch&&json.EnumerateObject().Select(p=>p.Name).SequenceEqual(new[]{"private"})){
                    VisibilityWrites++;
                    isPrivate=json.B("private");return new(HttpStatusCode.NoContent);
                }
                if(request.Method==HttpMethod.Post&&json.EnumerateObject().Select(p=>p.Name).Order().SequenceEqual(new[]{"comment","private","rate","type"})){
                    if(RejectReview)return new(HttpStatusCode.TooManyRequests);
                    status=Media.ValidateStatus(json.I("type"));score=Media.ValidateScore(json.I("rate"));
                    comment=json.S("comment");isPrivate=json.B("private");ReviewWrites++;
                    return new(HttpStatusCode.NoContent);
                }
                if(!json.B("private")||json.EnumerateObject().Any(x=>x.Name is not ("type" or "private")))
                    throw new InvalidOperationException("Only private automatic status changes are allowed");
                StatusWrites++;status=Media.ValidateStatus(json.I("type"));return new(HttpStatusCode.NoContent);
            default:throw new InvalidOperationException("Unexpected request in offline UI check");
        }
    }
}
internal sealed partial class MainForm
{
    async Task CheckAccount(Func<string,Task> click,Func<string,Task> wait,Func<string,Task> capture,Func<string,Task<string>> eval)
    {
        async Task Login(){
            await click("#session-bgm [data-act=account]");
            await wait("document.querySelector('#modal[open] #token')?.type==='password'");
            await eval("document.querySelector('#token').value='offline-qa-only'");
            await click("#modal [data-act=connect]");
            await wait("document.querySelector('#modal[open][data-name=offerBangumi] [data-act=enableBangumi]')");
        }
        if(Text!="ATF · AnimeTvFilm Manager"||!ShowIcon||Icon==null)throw new InvalidOperationException("Missing ATF application identity");
        await click("#accounts");
        await wait("document.querySelector('[data-pref=bangumiSync]')?.disabled&&document.querySelector('[data-pref=bangumiPrivate]')?.checked");
        await Login();
        await eval("document.querySelector('#toast').hidden=true");
        await capture("offer");
        await click("#modal .dialog-foot [data-act=close]");
        await wait("!document.querySelector('#modal').open&&!document.querySelector('[data-pref=bangumiSync]').checked");
        await wait("document.querySelector('#session-bgm b')?.textContent.includes('用户名：测试账户')");
        if(catalog.Store.Read().Settings.BangumiSync||!catalog.Store.Read().Settings.BangumiPrompted)
            throw new InvalidOperationException("Dismissing the prompt must not enable sync");
        await click("#session-bgm [data-act=checkConnections]");await Task.Delay(440);
        if(await eval("document.querySelector('#modal').open")=="true")throw new InvalidOperationException("Prompt repeated");
        await Login();await click("#modal [data-act=enableBangumi]");
        await wait("document.querySelector('[data-pref=bangumiSync]')?.checked&&document.querySelector('[data-act=syncBangumi]')");
        await eval("document.querySelector('#toast').hidden=true;document.querySelector('#accountHeading').scrollIntoView()");
        await capture("enabled");
        await click("[data-act=syncBangumi]");
        await wait("document.querySelector('#toast').innerText.includes('已同步')");
        await click("[data-pref=bangumiPrivate]");
        await wait("document.querySelector('[data-pref=bangumiPrivate]').closest('label').innerText.includes('默认公开')");
        await click("[data-pref=bangumiPrivate]");
        await wait("document.querySelector('[data-pref=bangumiPrivate]').closest('label').innerText.includes('仅自己可见')");
        Seed();
        catalog.Store.Update(db=>{
            var w=db.Works.Single(x=>x.BangumiId==1);w.Confirmed=true;w.Status=1;w.Files[0].ProgressDirty=true;
        });
        view.CoreWebView2.Reload();
        await wait("document.querySelector('.slide.visible .to-detail')&&!document.querySelector('#modal').open");
        await click(".slide.visible .to-detail");await wait("document.querySelector('#status')?.value==='1'");
        await eval("const s=document.querySelector('#status');s.value='3';s.dispatchEvent(new Event('change',{bubbles:true}))");
        await wait("document.querySelector('.sync-strip')?.innerText.includes('仅自己可见')");
        var entry=catalog.Store.Read().Works.Single(w=>w.BangumiId==1);
        if(entry.Status!=3||entry.Account!="demo"||entry.PendingBangumi!=null||!entry.Private)
            throw new InvalidOperationException("Detail status was not sent");
        var remote=SmokeAccount.Instance;
        const string main=".detail-actions [data-act=review]",card=".review-card",local="[data-act=saveReview]",upload="[data-act=uploadReview]";
        const string visible="[name=reviewPrivacy][value=public]",hidden="[name=reviewPrivacy][value=private]";
        const string locked="document.querySelector('#cloudVisibility')?.textContent==='私密'";
        const string open="document.querySelector('#cloudVisibility')?.textContent==='公开'";
        const string closed="!document.querySelector('#modal').open";
        const string chosen="document.querySelectorAll('#submitVisibility input:checked').length===1";
        const string decide="[data-act=confirmReviewAction]";
        const string yellow="getComputedStyle(document.querySelector('.detail-actions [data-act=review] svg')).fill===(matchMedia('(prefers-color-scheme:dark)').matches?'rgb(255, 189, 24)':'rgb(229, 147, 9)')";
        const string hollow="getComputedStyle(document.querySelector('.detail-actions [data-act=review] svg')).fill==='none'";
        async Task Edit(int status,int score,string comment){
            await click(".stars [data-value='"+score+"']");
            await eval("(()=>{const s=document.querySelector('#reviewStatus');s.value='"+status+"';s.dispatchEvent(new Event('change',{bubbles:true}));document.querySelector('#comment').value="+Json.Write(comment)+"})()");
        }
        async Task Shot(string name){
            await eval("document.querySelector('#toast').hidden=true");
            await wait("document.querySelector('.review-service img.bangumi-tv')?.naturalWidth===16");
            RequireFrame(await eval(@"
                ['.sync-strip','.review-service'].every(selector=>{
                  const account=document.querySelector(selector+' .bangumi-identity'),who=account.querySelector('b'),subject=account.querySelector('.bangumi-subject');
                  const a=getComputedStyle(who),b=getComputedStyle(subject);
                  return who.textContent==='测试账户'&&subject.textContent==='Bangumi #1'&&
                    who.getBoundingClientRect().right<subject.getBoundingClientRect().left&&
                    Number(a.fontWeight)>Number(b.fontWeight)&&parseFloat(a.fontSize)>parseFloat(b.fontSize)&&a.color!==b.color;
                })
                ")=="true","account precedes secondary subject number "+name);
            await capture(name);
            RequireFrame(await eval("(()=>{const m=document.querySelector('#modal'),f=m.querySelector('.dialog-foot'),b=m.querySelector('.dialog-body');return b.scrollWidth<=b.clientWidth+1&&f.scrollWidth<=f.clientWidth+1&&f.getBoundingClientRect().bottom<=innerHeight})()")=="true","editor fits "+name);
            RequireFrame(await eval("document.querySelector('#submitVisibility').getBoundingClientRect().bottom<=document.querySelector('.dialog-foot').getBoundingClientRect().top")=="true","visibility is above the buttons "+name);
        }
        await wait("document.querySelector('.sync-strip img.bangumi-tv')?.naturalWidth===16&&!document.querySelector('.sync-strip button')&&!document.querySelector('[data-act=syncAccount]')");
        await click(main);
        await wait(locked+"&&"+chosen+"&&document.querySelector('"+visible+"').disabled&&document.querySelector('"+hidden+"').checked");
        await wait("!document.querySelector('#private')&&document.querySelector('#modal').innerText.includes('私密模式已开启')");
        await Shot("private");
        await click("#modal [data-act=close]");
        await click("#accounts");
        await wait("document.querySelector('[data-pref=bangumiSync]')?.checked");
        await click("[data-pref=bangumiPrivate]");
        await wait("document.querySelector('[data-pref=bangumiPrivate]').closest('label').innerText.includes('默认公开')");
        await click("#side [data-go=home]");await click(".slide.visible .to-detail");
        await wait("document.querySelector('.review-score svg.fill')&&document.querySelector('.review-score').textContent.trim()==='10 / 10'");
        var profile=view.CoreWebView2.Profile;
        var mode=profile.PreferredColorScheme;
        profile.PreferredColorScheme=CoreWebView2PreferredColorScheme.Light;
        await wait("matchMedia('(prefers-color-scheme:light)').matches&&"+yellow);
        await eval("document.querySelector('#toast').hidden=true");
        await capture("status-line");
        await eval("document.querySelector('.review-card').scrollIntoView({block:'center',behavior:'instant'});document.querySelector('#toast').hidden=true");
        await capture("review-star");
        remote.DelayRead=600;
        await click(card);
        await wait("document.querySelector('#modal[open] #comment')&&!document.querySelector('"+local+"').disabled&&document.querySelector('"+upload+"').disabled");
        await Edit(2,9,"等待查询时输入的短评");
        await wait(locked+"&&"+chosen+"&&document.querySelector('"+hidden+"').checked&&document.querySelector('#comment').value==='等待查询时输入的短评'");
        remote.DelayRead=0;
        await Edit(2,10,"最后一封信寄给了过去的自己。");
        await Shot("review-light");
        var initialSize=Size;
        Size=MinimumSize;
        await Shot("review-compact");
        RequireFrame(await eval(@"
            (()=>{
              const row=document.querySelector('.review-service'),who=row.querySelector('b'),subject=row.querySelector('.bangumi-subject');
              const original=who.textContent,number=subject.textContent;
              try{
                who.textContent='LongAccountName'.repeat(12);subject.textContent='Bangumi #123456';
                return who.scrollWidth>who.clientWidth&&who.clientWidth>0&&subject.scrollWidth<=subject.clientWidth+1&&
                  subject.getBoundingClientRect().right<row.querySelector('[data-act=pullAsk]').getBoundingClientRect().left;
              }finally{who.textContent=original;subject.textContent=number}
            })()
            ")=="true","long names leave the subject ID and action visible");
        Size=initialSize;
        profile.PreferredColorScheme=CoreWebView2PreferredColorScheme.Dark;
        await wait("matchMedia('(prefers-color-scheme:dark)').matches&&"+yellow);
        await Shot("review-dark");
        profile.PreferredColorScheme=mode;
        await Edit(2,9,"等待查询时输入的短评");
        await Shot("retained");
        await eval("window.controlsY=()=>['#comment','#submitVisibility','[data-act=saveReview]'].map(s=>document.querySelector(s).getBoundingClientRect().top);window.ys=controlsY()");
        await click(visible);
        await wait(chosen+"&&!document.querySelector('#sendEpisodes').closest('label').hidden&&document.querySelector('"+visible+"').checked");
        RequireFrame(await eval("controlsY().every((y,i)=>Math.abs(y-ys[i])<1)")=="true","switching visibility does not shift controls");
        await click("#sendEpisodes");await click(hidden);
        await wait(chosen+"&&!document.querySelector('#sendEpisodes').checked&&document.querySelector('#sendEpisodes').closest('label').hidden");
        await click(visible);await click(local);
        await wait(closed+"&&document.querySelector('.review-card').innerText.includes('等待查询时输入的短评')");
        var changed=catalog.Store.Read().Get(entry.Id);
        RequireFrame(changed.Status==2&&changed.Score==9&&changed.Private&&changed.PendingBangumi==null&&changed.Dirty&&
            remote.StatusWrites==1&&remote.ReviewWrites==0&&remote.VisibilityWrites==0,"local only keeps privacy, no status or full upload");
        await click(main);
        await wait(locked+"&&document.querySelector('"+hidden+"').checked&&document.querySelector('#reviewStatus').value==='2'");
        await click(visible);await click("[data-act=visibilityAsk]");
        await wait("!document.querySelector('.review-decision').hidden&&document.querySelector('.review-decision').innerText.includes('保留云端原有评分')");
        await click(decide);
        await wait(open+"&&!document.querySelector('.review-editor').inert&&document.querySelector('#comment').value==='等待查询时输入的短评'");
        RequireFrame(remote.VisibilityWrites==1&&remote.ReviewWrites==0,"only visibility was changed");
        await Shot("public");
        await click(hidden);await Edit(4,8,"");
        await click(upload);await wait("document.querySelector('.review-decision').innerText.includes('清空云端')");
        await click("[data-act=cancelReviewAction]");
        await wait("!document.querySelector('.review-editor').inert&&document.querySelector('#reviewStatus').value==='4'&&document.querySelector('.stars').dataset.value==='8'");
        RequireFrame(remote.ReviewWrites==0,"cancel did not save or upload");
        await Edit(4,8,"仅本人可见");await click(upload);
        await wait(closed+"&&document.querySelector('.sync-strip').innerText.includes('云端 6 集 · 仅自己可见')");
        changed=catalog.Store.Read().Get(entry.Id);
        RequireFrame(changed.Private&&changed.Status==4&&changed.Comment=="仅本人可见"&&changed.Score==8&&!changed.Dirty&&changed.Files[0].ProgressDirty&&remote.ReviewWrites==1,"one private upload without episode writes");
        await click(".review-card [data-act=review]");await wait(locked);
        await click(visible);await Edit(2,10,"公开上传测试");await click(upload);
        await wait("!document.querySelector('.review-decision').hidden&&document.querySelector('.review-decision').innerText.includes('公开')");
        await click(decide);
        await wait(closed+"&&document.querySelector('.sync-strip').innerText.includes('公开')");
        changed=catalog.Store.Read().Get(entry.Id);
        RequireFrame(!changed.Private&&changed.Status==2&&changed.Score==10&&changed.Comment=="公开上传测试"&&!changed.Dirty&&remote.ReviewWrites==2,"public upload through lower edit button");
        remote.Offline=true;
        await click(main);
        await wait("document.querySelector('#cloudVisibility')?.textContent==='未能核对'&&document.querySelector('"+upload+"').disabled");
        await Edit(3,6,"离线草稿");
        await Shot("offline");
        remote.Offline=false;
        await click("[data-act=retryVisibility]");await wait(open+"&&document.querySelector('#comment').value==='离线草稿'");
        remote.RejectReview=true;
        await click(upload);
        await wait("document.querySelector('.dialog-error')?.innerText.includes('已保存到本地')&&document.querySelector('#comment').value==='离线草稿'");
        changed=catalog.Store.Read().Get(entry.Id);
        RequireFrame(changed.Status==3&&changed.Dirty&&changed.Score==6&&changed.Comment=="离线草稿"&&changed.PendingBangumi==null&&remote.ReviewWrites==2,"failed upload retained the draft");
        remote.RejectReview=false;
        await wait(open);
        await click("[data-act=pullAsk]");await click(decide);
        await wait(closed+"&&document.querySelector('.review-card').innerText.includes('公开上传测试')");
        await click(main);await wait(open);
        await Edit(0,7,"本地保留");await wait("document.querySelector('"+upload+"').disabled");
        await click(local);
        await wait(closed+"&&document.querySelector('#status').value==='0'");
        await click(card);await wait(open+"&&document.querySelector('"+upload+"').disabled");
        await Edit(1,8,"保留原条目");
        await wait("!document.querySelector('"+upload+"').disabled");
        await click("#modal [data-act=close]");
        RequireFrame(remote.ReviewWrites==2&&remote.StatusWrites==1,"no extra automatic writes");
        await click(main);await click("#modal [data-act=star][data-value='0']");await click(local);
        await wait(closed+"&&!document.querySelector('.review-score')&&"+hollow);
        await wait("document.querySelector('.detail-actions [data-act=review]').textContent.trim()==='我的评分'");
        await click(card);await click("#modal [data-act=star][data-value='1']");await click(local);
        await wait(closed+"&&document.querySelector('.detail-actions [data-act=review]').textContent.trim()==='我的评分 1'&&"+yellow);
        RequireFrame(remote.ReviewWrites==2&&remote.StatusWrites==1,"clearing and restoring the star remained local");
        await click("#accounts");
        await wait("document.querySelector('[data-pref=bangumiSync]')?.checked");
        await click("[data-pref=bangumiSync]");
        await wait("document.querySelector('[data-pref=pullOnOpen]')&&!document.querySelector('[data-act=syncBangumi]')");
        await eval("document.querySelector('#toast').hidden=true;document.querySelector('#accountHeading').scrollIntoView()");
        await capture("disabled");
        await eval("document.querySelector('img[alt=ATF]').scrollIntoView({block:'center'})");
        await wait("document.querySelector('img[alt=ATF]')?.naturalWidth>0&&document.body.innerText.includes('AnimeTvFilm Manager')");
        await wait("(()=>{const r=document.querySelector('img[alt=ATF]').getBoundingClientRect();return r.height===46&&Math.abs(r.width/r.height-1.1025)<.001})()");
        await capture("identity");
        if(customCaption){
            RequireFrame(captionMark?.Width==CaptionMarkSize&&CaptionMarkLeft+CaptionMarkSize<Px(75),
                "ATF mark at native caption resolution, clear of title");
            await CaptureFrame("identity-window");
        }
        catalog.Store.Update(db=>{
            var row=db.Works.Single(w=>w.Id==entry.Id);
            row.Files.Clear();row.LastVideo="";row.LastPlay=DateTimeOffset.UtcNow;
            row.Status=1;row.Score=0;row.Comment="";row.Dirty=false;row.ReviewOnly=false;row.CloudProgress=0;
            db.Settings.PullOnOpen=false;db.Settings.SpoilerGuard=false;
        });
        profile.PreferredColorScheme=CoreWebView2PreferredColorScheme.Light;
        view.CoreWebView2.Reload();
        await wait("document.querySelector('.slide.visible .play-now:disabled')?.textContent.trim()==='无本地资源'");
        await click(".slide.visible .to-detail");
        await wait("document.querySelector('.sync-strip .bangumi-identity b')?.textContent==='测试账户'&&document.querySelector('.sync-strip .bangumi-subject')?.textContent==='Bangumi #1'");
        await wait("document.querySelector('.detail-actions [data-act=play]:disabled + [data-act=resource]:enabled')&&document.querySelector('.detail-actions [data-act=play]')?.textContent.trim()==='无本地资源'");
        await eval("document.querySelector('#toast').hidden=true");
        await capture("no-local-light");
        profile.PreferredColorScheme=CoreWebView2PreferredColorScheme.Dark;
        await wait("matchMedia('(prefers-color-scheme:dark)').matches");
        await capture("no-local-dark");
        await click(".detail-actions [data-act=resource]");
        await wait("document.querySelector('#modal[open] #keyword')");
        await click("#modal [data-act=close]");
        profile.PreferredColorScheme=mode;
        await click("#accounts");
        await wait("document.querySelector('#session-bgm .bangumi-identity b')?.textContent==='用户名：测试账户'");
        await eval("document.querySelector('#accountHeading').scrollIntoView()");
        await click("#session-bgm [data-act=account]");
        await wait("document.querySelector('#modal .bangumi-identity b')?.textContent==='测试账户'");
        await click("#modal [data-act=disconnect]");
        await wait("document.querySelector('[data-pref=bangumiSync]')?.disabled");
        await wait("!document.querySelector('#session-bgm b')?.textContent.includes('用户名：')");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · unified review, local-only status, private/public radio, visibility-only PATCH, cloud pull, offline, retry, failed upload, light/dark, zero status, name before ID, no local files, search, disconnect");
        Close();
    }
}
#endif
