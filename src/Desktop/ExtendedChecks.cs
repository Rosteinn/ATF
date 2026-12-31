#if DEBUG
using System.Net;
using System.Text;
using ATF;

namespace ATF.Desktop;
internal sealed class ExtendedHttp:HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var path=request.RequestUri!.AbsolutePath;
        object reply=path switch{
            "/v0/subjects/820002"=>new{id=820002,type=2,name="Letters II",name_cn="昨日来信 第二季",date="2026-11-01",eps=12,summary="续集介绍示例"},
            "/v0/subjects/820003"=>new{id=820003,type=2,name="Letters Special",name_cn="昨日来信 特别篇",date="2026-07-01",eps=1,summary="番外篇介绍示例"},
            "/v0/episodes"=>new{total=1,data=new[]{new{id=201,sort=1,airdate="2026-11-01",type=0}}},
            _=>new{}
        };
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Json.Write(reply),Encoding.UTF8,"application/json")});
    }
}
internal sealed partial class MainForm
{
    async Task CheckWatch(Func<string,Task> click,Func<string,Task> wait,Func<string,Task> capture)
    {
        await click("#side [data-go=settings]");await click("[data-pref=watchFolders]");
        await wait("document.querySelector('[data-pref=watchFolders]')?.checked");
        if(monitors.Count!=1)throw new Exception("No folder watcher");
        await click("#side [data-go=home]");
        var baseName=Path.Combine(data,"downloads","Orion - 01");
        var partial=baseName+".mkv.part";var path=baseName+".mkv";
        await File.WriteAllTextAsync(partial,"partial");await Task.Delay(400);
        // Files named like a video before completion must still be ignored while open for writes.
        File.Move(partial,path);
        await using(var writer=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.ReadWrite)){
            await writer.WriteAsync(new byte[48]);await writer.FlushAsync();
            await Task.Delay(15700);
            if(catalog.Store.Read().Works.Count!=0)throw new Exception("Writing file imported");
        }
        await File.WriteAllTextAsync(baseName+".chs.ass","[Script Info]");
        await Task.Delay(15800);
        await wait("document.querySelector('.tile')");
        var w=catalog.Store.Read().Works.Single();
        if(w.Status!=1||w.Files.Single().Subs.Count!=1)throw new Exception("Watched import status or subtitle");
        await click(".tile");await wait("document.querySelector('.file-panel')");await capture("watch-ready");
        File.Move(path,partial);
        await Task.Delay(13100);
        await wait("document.querySelector('.detail-actions [data-act=play]:disabled')?.textContent.trim()==='无本地资源'");
        File.Move(partial,path);
        await Task.Delay(13100);
        await wait("document.querySelector('.detail-actions [data-act=play]:enabled')?.dataset.file==="+Json.Write(w.Files[0].Id));
        await click("#side [data-go=settings]");await click("[data-pref=watchFolders]");
        await wait("!document.querySelector('[data-pref=watchFolders]')?.checked");
        if(monitors.Count!=0)throw new Exception("Watcher was not released");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · real FileSystemWatcher, incomplete and open-for-write excluded, finished video + subtitle imported to wish, toggle releases watcher");
        Close();
    }
    void SeedExtended()
    {
        string sample=Path.Combine(data,"sample");
        var titles=Path.Combine(sample,"titles.json");
        var art=File.Exists(titles)?Json.Read<List<Meta>>(File.ReadAllText(titles)):new();
        var artEntries=File.Exists(titles)?Json.Read<List<System.Text.Json.JsonElement>>(File.ReadAllText(titles)):new();
        var today=DateOnly.FromDateTime(DateTime.Now);
        catalog.Store.Update(db=>{
            db.Settings.AutoRotate=false;
            for(int j=0;j<db.Works.Count;j++){
                var w=db.Works[j];
                if(j<art.Count){
                    var m=art[j];w.Title=m.Title;w.Original=m.Original;w.Year=m.Year;w.Tags=m.Tags;
                    w.Summary=m.Summary;w.Rating=m.Rating;
                    string Image(string role){
                        var path=artEntries[j].S(role);
                        return path!=""&&Path.GetFileName(path)==path?catalog.Art.Import(Path.Combine(sample,path)):"";
                    }
                    w.Poster=Image("poster");w.Backdrop=Image("backdrop");
                }
                w.Season=1;w.Kind=j==5?Media.Tv:Media.Anime;
                w.LastPlay=DateTimeOffset.UtcNow.AddHours(-j);
                if(w.Files.Count==0)w.Files.Add(new(){Path=Path.Combine(data,$"Preview {j}.mkv"),Number=1,Size=2000000});
                if(j<5){
                    w.Source="bgm";w.BangumiId=w.SourceId=810000+j;w.Confirmed=true;
                    var n=today.AddDays(j);
                    w.Episodes.RemoveAll(e=>e.Number==6);
                    w.Episodes.Add(new(601,6,"SPOILER TEXT","SPOILER INFO",AirDate:n));
                }
                if(j>0)w.ApprovedBackdrop=w.Backdrop;
                var v=w.Files.FirstOrDefault(x=>x.Id==w.LastVideo)??w.Files[0];
                w.LastVideo=v.Id;v.PositionMs=473000;v.DurationMs=1440000;
                w.Score=0;w.Comment="";
                for(int month=1;month<=today.Month;month++){
                    for(int d=1;d<=Math.Min(26,month==today.Month?today.Day:26);d+=3+j){
                        db.Viewing.Add(new(){Day=new(today.Year,month,d),WorkId=w.Id,Kind=w.Kind,Title=w.Title,
                            PlayedMs=(11+(d*month+j*17)%100)*60000,Completed=j%2==0?1:0});
                    }
                }
            }
            db.SyncLog.Add(new(DateTimeOffset.UtcNow,"提交状态","ok","待看 → 正在看 · 仅自己可见",db.Works[0].Title));
            db.SyncLog.Add(new(DateTimeOffset.UtcNow.AddHours(-2),"自动同步","failed","请检查 Bangumi 账户连接和权限。"));
            db.SyncLog.Add(new(DateTimeOffset.UtcNow.AddDays(-1),"导入收藏","ok","新增 3 部动漫。"));
            var root=db.Works[0];
            db.Relations["bgm-810000"]=new(DateTimeOffset.UtcNow,new(){
                new("bgm",820002,2,root.Title+" 第二季","Letters II","","续集",today.Year+1,null,12),
                new("bgm",820003,1,root.Title+" 特别篇","Letters Special","","番外篇",today.Year,null,1)});
            foreach(var n in new[]{820002,820003})db.Relations["bgm-"+n]=new(DateTimeOffset.UtcNow,new());
        });
    }
    async Task CheckExtended(Func<string,Task> click,Func<string,Task> wait,Func<string,Task> capture,Func<string,Task<string>> eval)
    {
        async Task Menu(string item){await click("#menu");await click("#"+item);}
        async Task NoOverflow(string selector){
            if(await eval($"Array.from(document.querySelectorAll({Json.Write(selector)})).some(e=>e.scrollWidth>e.clientWidth+2)")=="true")
                throw new InvalidOperationException("Overflow "+selector);
        }
        var w=catalog.Store.Read().Works.First();
        if(catalog.Store.Read().Settings.SpoilerGuard)throw new Exception("Spoiler mode should be off on first launch");
        await wait($"document.querySelector('.slide[data-id=\"{w.Id}\"]')");
        await click(".air-item");
        await wait("document.querySelector('.detail-art img')&&document.querySelector('#view').innerHTML.includes('SPOILER')&&!document.querySelector('[data-act=unveil]')");
        await click("#side [data-go=settings]");
        const string guard="[data-pref=spoilerGuard]";
        await wait("document.querySelectorAll('[data-pref=spoilerGuard]').length===1&&!document.querySelector('[data-pref=spoilerGuard]').checked&&document.querySelector('.spoiler-state').textContent==='已关闭'&&document.querySelector('#spoilerHelp').textContent.includes('横图')");
        await capture("spoiler-off");
        await eval("window.guardSwitch=document.querySelector('[data-pref=spoilerGuard]');guardSwitch.focus()");
        await click(guard);
        await wait("guardSwitch.checked&&guardSwitch===document.activeElement&&document.querySelector('.spoiler-state').textContent==='已开启'");
        await capture("spoiler-on");
        if(!catalog.Store.Read().Settings.SpoilerGuard)throw new Exception("Spoiler setting not saved");
        await click("#side [data-go=home]");
        await wait("document.querySelector('.air-item')&&document.querySelector('[data-act=day]')");
        // Exercise a rollover in the isolated renderer with and without a pending navigation transition.
        await eval("window.prevWeek=document.querySelector('.air-week');window.savedATFDate=Date.prototype.toDateString;Date.prototype.toDateString=()=> 'test day';window.dispatchEvent(new Event('focus'))");
        await wait("window.prevWeek!==document.querySelector('.air-week')");
        await eval("window.prevWeek=document.querySelector('.air-week');Date.prototype.toDateString=window.savedATFDate;window.dispatchEvent(new Event('focus'))");
        await wait("window.prevWeek!==document.querySelector('.air-week')");
        if(await eval($"!!document.querySelector('.slide[data-id=\"{w.Id}\"]')")=="true")throw new InvalidOperationException("Untrusted banner in spotlight");
        await click("[data-act=today]");await eval("document.querySelector('.air-week').scrollIntoView({block:'center'})");await capture("calendar");
        await click(".air-item");
        await wait("document.querySelector('.file-panel')&&document.querySelector('.air-detail')");
        await wait("document.querySelectorAll('.series-row .tile').length===3");
        await wait("!document.querySelector('.detail-art img')&&!document.querySelector('#view').innerHTML.includes('SPOILER')&&document.querySelector('#fileProgress').innerText.includes('07:53')");
        await capture("shield");
        await wait("document.querySelectorAll('.detail-actions .resource-button').length===1&&!document.querySelector('#view [data-act=goResource]')");
        await NoOverflow(".detail-actions");
        await click(".detail-actions .resource-button");
        await wait("document.querySelector('#modal[open][data-name=resource]')&&document.querySelectorAll('#modal [data-act=goResource]').length===2");
        await click("#modal [data-act=close]");
        await click("[data-act=unveil]");await wait("document.querySelector('.detail-art img')&&document.querySelector('#view').innerHTML.includes('SPOILER')");
        await capture("revealed");
        await click("#side [data-go=settings]");
        await wait("document.querySelector('[data-pref=spoilerGuard]')?.checked");
        await click("#back");
        await wait("document.querySelector('[data-act=unveil]')?.textContent.includes('临时显示')&&!document.querySelector('.detail-art img')&&!document.querySelector('#view').innerHTML.includes('SPOILER')");
        await click("[data-act=unveil]");
        await click("[data-act=safeImage]");
        await wait("document.querySelector('.detail-art img')&&!document.querySelector('#view').innerHTML.includes('SPOILER')");
        await eval("document.querySelector('#toast').hidden=true;document.querySelector('#view').scrollTop=99999");await capture("series");
        await click("[data-act=seriesDetail]:not([disabled])");
        await wait("document.querySelector('#seriesCard[open] details')&&document.querySelector('.series-row')");
        if(catalog.Store.Read().Works.Count!=6)throw new Exception("Preview modified library");
        await click("[data-act=seriesClose]");await wait("!document.querySelector('#seriesCard[open]')");
        await click("[data-act=seriesAll]");
        await wait("!document.querySelector('[data-act=seriesAll]')&&document.querySelectorAll('.series-row [data-owned]').length===3");
        var db=catalog.Store.Read();
        if(db.Works.Count!=8||db.Get(w.Id).Status!=3||db.Works.TakeLast(2).Any(x=>x.Status!=1))throw new Exception("Bulk add changed statuses");
        await click("#side [data-go=home]");await wait("document.querySelector('.dashboard')");
        await Menu("openWall");await wait("document.querySelectorAll('.wall-poster').length===6");
        await eval("document.querySelector('#toast').hidden=true");
        await capture("wall");
        await click("[data-act=wallFilter][data-value=anime]");await wait("document.querySelectorAll('.wall-poster').length===5");
        await click(".wall-controls [data-act=wallMode]");await wait("document.documentElement.classList.contains('wall-mode')");
        await click(".wall-poster");await wait("document.querySelector('.detail-top')");
        await click("#back");await wait("document.querySelector('.wall-grid')&&document.documentElement.classList.contains('wall-mode')");
        await click("#exitWall");await Menu("openAnnual");
        await wait("document.querySelectorAll('.activity .heat-cell').length>=365");
        await capture("annual");await click(".month-chart button");
        await wait("document.querySelector('.month-chart button[aria-pressed=true]')");
        ClientSize=new Size(820,590);await Task.Delay(200);await capture("annual-small");
        await NoOverflow(".annual-charts,.annual,.time-row,.activity");
        await click(".activity button");
        await wait("document.querySelector('.time-list [data-act=selectDay]')&&document.querySelector('.time-list [data-open]')");
        await capture("annual-day");
        await click(".time-list [data-act=selectDay]");
        await wait("!document.querySelector('.time-list [data-act=selectDay]')");
        await click("#side [data-go=settings]");await wait("document.querySelector('.backup-panel')");
        await NoOverflow(".spoiler-setting");
        await eval("for(let i=0;i<3;i++)document.querySelector('[data-pref=spoilerGuard]').click()");
        await wait("!document.querySelector('[data-pref=spoilerGuard]').checked&&document.querySelector('.spoiler-state').textContent==='已关闭'");
        await capture("spoiler-small");
        if(catalog.Store.Read().Settings.SpoilerGuard)throw new Exception("Last switch selection lost");
        await eval("document.querySelector('.backup-panel').scrollIntoView({block:'center'})");await capture("settings-small");
        await click("[data-act=journal]");await wait("document.querySelectorAll('.journal-row').length===3");
        await click("[data-act=journalIssues]");await wait("document.querySelectorAll('.journal-row').length===1");
        await capture("journal");await click("#modal [data-act=close]");
        var mockDrive=Directory.CreateDirectory(Path.Combine(data,"OneDrive-test")).FullName;
        await click("[data-act=oneDriveAsk]");
        await wait("document.querySelector('#modal[open] .path')?.textContent.includes('OneDrive-test')");
        if(catalog.Store.Read().Settings.BackupFolder!="")throw new Exception("Backup path changed before consent");
        await click("#modal [data-target=oneDrive]");
        await wait("!document.querySelector('#modal[open]')&&document.querySelector('.backup-panel .path').textContent.includes('OneDrive-test')");
        await click("[data-act=backup]");await wait("document.querySelector('#modal[open][data-name=backupDone]')");
        if(!Directory.GetFiles(Path.Combine(mockDrive,"ATF","Backups"),"*.zip").Any())throw new Exception("Missing simulated OneDrive backup");
        await click("#modal [data-act=close]");
        ClientSize=new Size(1360,844);await Task.Delay(220);
        catalog.Store.Update(db=>{
            var live=db.Get(w.Id);live.Total=10;live.PendingFinish=live.Files.Last().Id;live.Files.Last().Watched=true;
        });
        view.CoreWebView2.Reload();
        await wait("document.querySelector('#modal[open][data-name=finish]')");
        await capture("finish");await click("[data-act=finishYes]");
        await wait("document.querySelector('#modal[open][data-name=offerReview]')");
        if(catalog.Store.Read().Get(w.Id).Status!=2)throw new Exception("Finish confirmation failed");
        await click("[data-act=finishReview]");await wait("document.querySelector('#reviewStatus')?.value==='2'");
        await click(".stars [data-value='9']");await eval("document.querySelector('#comment').value='本地评价'");
        await click("[data-act=saveReview]");await wait("!document.querySelector('#modal').open");
        var saved=catalog.Store.Read().Get(w.Id);
        if(saved.Score!=9||saved.Comment!="本地评价"||saved.PendingFinish!="")throw new Exception("Review target changed");
        if(!KeepTracking()||Visible||!inTray)throw new Exception("Could not hide while tracking");
        await Task.Delay(220);
        ReturnToLibrary();
        if(!Visible||inTray||tray!=null)throw new Exception("Could not reactivate the same instance");
        if(customCaption){
            Invalidate(BandRect);Update();
            RequireFrame(!CaptionStopped&&captionBuffer?.Size==BandRect.Size,"title bar repaints after tray restore");
        }
        await wait("document.querySelector('.detail-top')&&!document.querySelector('#modal').open");
        await Task.Delay(380);
        if(await eval("document.querySelector('#modal').open")=="true")throw new Exception("Repeated completion prompt");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · calendar, spoiler default off, persistent switch, temporary reveal and reset, rapid toggle, series and add all, resume, wall and back, annual, journal, backup, finish and review, hide and restore");
        Close();
    }
}
#endif
