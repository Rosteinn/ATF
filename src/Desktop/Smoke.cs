#if DEBUG
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace ATF.Desktop;

// Runs in the application's own WebView2 with a scratch database. Only the optional
// public-month fixture loads public poster images. Resource URLs never launch a browser.
internal sealed partial class MainForm
{
    void PrepareSmoke()
    {
        if(catalog.Secrets.Present("bgm")||catalog.Secrets.Present("tmdb"))
            throw new InvalidOperationException("请使用不含账户凭据的独立测试目录。");
        var firstDetail=File.Exists(Path.Combine(data,"detail.flag"));
        bool large=File.Exists(Path.Combine(data,"large.flag"));
        bool manage=File.Exists(Path.Combine(data,"management.flag"));
        bool sample=File.Exists(Path.Combine(data,"sample.flag"))&&!File.Exists(Path.Combine(data,"restored-size.flag"));
        bool shelves=sample||File.Exists(Path.Combine(data,"shelves.flag"));
        bool motion=shelves||File.Exists(Path.Combine(data,"motion.flag"));
        if((motion||firstDetail||large||manage)&&catalog.Store.Read().Works.Count!=0)throw new InvalidOperationException("详情测试需要空片库。");
        catalog.Store.Update(db=>{
            db.Settings.ScanOnOpen=false;db.Settings.FetchMetadata=false;db.Settings.PullOnOpen=false;db.Settings.BangumiSync=false;
            db.Settings.Motion=motion||firstDetail||large||File.Exists(Path.Combine(data,"nav.flag"))||File.Exists(Path.Combine(data,"frame.flag"));
        });
        catalog.Secrets.Set("bgm","private-test-only");
        if(catalog.Secrets.Get("bgm")!="private-test-only")throw new InvalidOperationException("DPAPI roundtrip");
        catalog.Secrets.Set("bgm","");
        if(firstDetail)Seed();
        if(large)SeedLarge();
        if(manage)SeedManagement();
        if(File.Exists(Path.Combine(data,"quality.flag"))&&catalog.Store.Read().Works.Count==0)SeedQuality();
        if(File.Exists(Path.Combine(data,"appearance.flag"))&&catalog.Store.Read().Works.Count==0)Seed();
        if(motion){Seed();SeedExtended();SeedMotion();}
        if(shelves)catalog.Store.Update(db=>{
            for(int i=1;i<=21;i++){
                var w=LibraryActions.Create(db,Media.Anime,"放映室 "+i,1);
                w.Status=i>16?2:1;
                w.Poster=db.Works[0].Poster;
            }
        });
        if(sample)PrepareNavigationSamples();
        if(File.Exists(Path.Combine(data,"progress.flag")))SeedProgress();
        if(File.Exists(Path.Combine(data,"extended.flag"))){Seed();SeedExtended();}
        if(File.Exists(Path.Combine(data,"watch.flag"))){
            var folder=Directory.CreateDirectory(Path.Combine(data,"downloads"));
            catalog.Scan(new[]{new MediaRoot{Kind=Media.Anime,Path=folder.FullName}},default);
        }
    }
    // Local test art and names for the frame, navigation and sorting checks.
    // This never requires a prebuilt database or a real user's artwork.
    void PrepareNavigationSamples()
    {
        var file=Path.Combine(data,"banner.jpg");
        File.WriteAllBytes(file,MotionHttp.Picture(1600,720,Color.DarkOrange));
        var banner=catalog.Art.Import(file);
        catalog.Store.Update(db=>{
            var first=db.Works[0];
            string art=first.Poster,contrast=first.Backdrop;
            string[] titles={"冰海战记","星际牛仔","Kimetsu no Yaiba","测试系列"};
            string[] originals={"Vinland Saga","Cowboy Bebop","Kimetsu no Yaiba","Series"};
            long[] subjects={240386,253,245665,567936,0,0,441939,255209,604826,464376};
            db.SyncLog.Clear();db.Viewing.Clear();db.Relations.Clear();
            var now=DateTimeOffset.UtcNow;
            for(int i=0;i<db.Works.Count;i++){
                var w=db.Works[i];
                w.Poster=i==2?"":art;
                w.Backdrop=i switch {
                    0=>banner,
                    1 or 3 or 6 or 7 or 8=>contrast,
                    _=>""
                };
                w.Added=now.AddDays(-i);w.Year=2025-i%12;w.Rating=6+i%32/10m;
                if(i<subjects.Length&&subjects[i]!=0){
                    w.Source="bgm";w.BangumiId=w.SourceId=subjects[i];w.Season=1;
                    var indexed=AnimeIndex.Get(subjects[i])!;
                    w.Year=indexed.Year;
                    w.Original=w.Query=i<originals.Length?originals[i]:indexed.Original;
                    if(i>=titles.Length)w.Title=indexed.Titles[0];
                }
                if(i<titles.Length){w.Title=titles[i];w.LastPlay=i<2?w.Added:null;}
                if(i==22)w.Kind=Media.Movie;
                if(i==23)w.Status=0;
            }
        });
    }
    void Seed()
    {
        var artwork=Path.Combine(data,"test.png");
        using(var bmp=new Bitmap(240,120)){using(var g=Graphics.FromImage(bmp))g.Clear(Color.DarkSlateGray);bmp.Save(artwork,System.Drawing.Imaging.ImageFormat.Png);}
        var img=catalog.Art.Import(artwork);
        var portrait=Path.Combine(data,"portrait.jpg");
        var cover=File.Exists(portrait)?catalog.Art.Import(portrait):"";
        catalog.Store.Update(db=>{
            string[] titles={"昨日来信","雾港","轨道之外","拾光旅人","赤夜","北境"};
            string[] orig={"Letters from Yesterday","Harbour in the Fog","Out of Orbit","The Time Traveler","Red Night","Into the North"};
            for(int n=0;n<titles.Length;n++){
                var kind=new[]{"anime","tv","movie"}[n%3];
                var w=LibraryActions.Create(db,kind,titles[n],n==1?2:1);
                w.Year=2025-n;
                w.Original=orig[n];w.Total=kind=="movie"?1:12;
                w.Tags="剧情 · 青春 · 日常";w.Status=n<4?3:1;w.Rating=8.6m-n*.2m;
                w.Summary="春假第一天，一封没有寄件人地址的信被放进了旧车站的投递箱里。";
                if(n==0){w.Backdrop=img;w.Poster=cover;w.Score=8;w.LastPlay=DateTimeOffset.UtcNow;w.Source="bgm";w.SourceId=1;w.BangumiId=1;}
                if(n<4){
                    for(int j=1;j<=(w.Kind=="movie"?1:10);j++){
                        var video=new Video{Number=j,Path=Path.Combine(data,"Example Show S01E"+j.ToString("D2")+".mkv"),
                            Size=898733133,Quality="1080p",Watched=j<=5,Root="demo",Tracks="H.264 · AAC"};
                        video.Path=Path.Combine(data,"Example "+n+" S01E"+j.ToString("D2")+".mkv");
                        if(j==6){w.LastVideo=video.Id;video.Subs.Add(new Sub(Path.Combine(data,"Example.06.SC.ass"),"简中","同名"));video.Subs.Add(new Sub(Path.Combine(data,"Example.06.TC.ass"),"繁中","同名"));}
                        w.Files.Add(video);w.Episodes.Add(new(j,j,j==6?"春天寄来的信":"第 "+j+" 话","本集简介。"));
                    }
                }
            }
        });
    }
    async Task Smoke()
    {
        var web=view.CoreWebView2;
        Task<string> Eval(string code)=>web.ExecuteScriptAsync(code);
        async Task Wait(string condition){
            for(int r=0;r<160;r++){
                if((await Eval("!!("+condition+")"))=="true")return;
                await Task.Delay(75);
            }
            File.WriteAllText(Path.Combine(data,"trace.txt"),await Eval("JSON.stringify(window.navLog)"));
            await Capture("failure");
            throw new InvalidOperationException("UI timeout "+condition+" / "+await Eval("document.body?.innerText?.slice(0,420)")+" / "+await Eval("JSON.stringify(window.smokeErrors)"));
        }
        async Task Click(string selector){
            var expr="document.querySelector("+Json.Write(selector)+")";
            await Wait(expr);
            await Eval(expr+".click()");
            await Task.Delay(80);
        }
        async Task Capture(string name){
            await Task.Delay(180);
            await using var output=File.Create(Path.Combine(data,name+".png"));
            await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,output);
            string metrics=await Eval("JSON.stringify({width:innerWidth,height:innerHeight,main:document.querySelector('#view')?.scrollWidth,client:document.querySelector('#view')?.clientWidth,images:Array.from(document.querySelectorAll('img')).filter(x=>x.complete&&x.naturalWidth>0).length,controls:document.querySelectorAll('button').length})");
            File.AppendAllText(Path.Combine(data,"sizes.txt"),name+" "+metrics+"\n");
            if(await Eval("document.querySelector('#view')?.scrollWidth>document.querySelector('#view')?.clientWidth+1")=="true")throw new InvalidOperationException("Overflow "+name);
        }
        await Wait("document.documentElement.dataset.ready==='true'");
        var scale=await Eval("window.devicePixelRatio");
        if(double.TryParse(scale,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var dpi)&&dpi>1.01)view.ZoomFactor=1/dpi;
        await Task.Delay(225);
        await Eval("window.smokeErrors=[];window.addEventListener('error',e=>window.smokeErrors.push(e.message));window.addEventListener('unhandledrejection',e=>window.smokeErrors.push(String(e.reason)))");
        await Capture("01-home");
        if(File.Exists(Path.Combine(data,"restore.flag"))){
            await CheckRestore(Click,Wait,Eval,Capture);return;
        }
        if(File.Exists(Path.Combine(data,"large.flag"))){
            await CheckLarge(Wait,Eval,Capture);return;
        }
        if(File.Exists(Path.Combine(data,"management.flag"))){
            await CheckManagement(Click,Wait,Eval);return;
        }
        if(File.Exists(Path.Combine(data,"bridge.flag"))){
            async Task Probe(string args) {
                await Eval(@"window.probe=null;import('./bridge.js').then(({request})=>{
                    Promise.race([
                        request('snapshot',"+args+@").then(s=>s.db?'ok':'empty',e=>e.message),
                        new Promise(resolve=>setTimeout(()=>resolve('timeout'),1800))
                    ]).then(result=>window.probe=result)
                })");
                await Wait("typeof window.probe==='string'");
            }
            // Fill all slots without starting network or filesystem work.
            using var simulated=new CancellationTokenSource();
            for(int n=1;n<=32;n++)pending.Add(-n,simulated);
            string busy;
            try{await Probe("{}");busy=await Eval("window.probe");}
            finally{for(int n=1;n<=32;n++)pending.Remove(-n);}
            await Probe("{text:'a'.repeat(100001)}");
            var large=await Eval("window.probe");
            await Probe("{}");
            RequireFrame(busy.Contains("繁忙")&&large.Contains("过长")&&await Eval("window.probe==='ok'&&!window.smokeErrors.length")=="true",
                "each rejected request settles and a later request succeeds: "+busy+" / "+large);
            File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · busy and long messages terminate, subsequent reads recover");
            Close();return;
        }
        if(File.Exists(Path.Combine(data,"quality.flag"))){
            await CheckQuality(Click,Wait,Eval,Capture);return;
        }
        if(File.Exists(Path.Combine(data,"close.flag"))){
            CheckClose();return;
        }
        if(File.Exists(Path.Combine(data,"appearance.flag"))){
            await CheckAppearance(Click,Wait,Eval);return;
        }
        if(File.Exists(Path.Combine(data,"status.flag"))){
            if(catalog.Store.Read().Works.Count!=0)throw new InvalidOperationException("状态测试需要空片库。");
            Seed();web.Reload();await Wait("document.querySelectorAll('.dashboard .tile').length>=6");
            await Wait("document.documentElement.dataset.ready==='true'");
            await Click("#watchButton");
            await Wait("document.querySelectorAll('.status-entry select').length===6&&!document.querySelector('#watchMenu')");
            var targets=catalog.Store.Read().Works.GroupBy(w=>w.Kind).Select(g=>g.First()).ToArray();
            foreach(var w in targets){
                await Click("[data-act=filter][data-value='"+w.Kind+"']");
                await Wait("document.querySelectorAll('.status-entry select').length===2");
                var next=w.Kind=="movie"?2:w.Kind=="tv"?4:5;
                var group=next==2?"done":next==4?"paused":"dropped";
                var selector="[data-watch-id='"+w.Id+"']";
                await Eval("(()=>{const t=window.previous=document.querySelector("+Json.Write(selector)+");t.value='"+next+"';t.dispatchEvent(new Event('change',{bubbles:true}))})()");
                await Wait("!window.previous.isConnected&&document.querySelector("+Json.Write(selector)+")?.value==='"+next+"'");
                await Click("[data-act=statusGroup][data-value='"+group+"']");
                await Wait("document.querySelectorAll('.status-entry').length===1&&document.querySelector("+Json.Write(selector)+")");
                await Click("[data-act=statusGroup][data-value=status]");
                await Wait("document.querySelectorAll('.status-entry').length===2");
                var saved=catalog.Store.Read().Get(w.Id);
                RequireFrame(saved.Status==next&&saved.Score==w.Score&&saved.Files.Count==w.Files.Count&&saved.PendingBangumi==null,"status only "+w.Kind);
                if(w.Kind=="anime")await Click("[data-act=layout][data-value=list]");
            }
            await Click("[data-act=filter][data-value='']");
            await Click("[data-act=statusGroup][data-value=queue]");
            await Wait("document.querySelectorAll('.status-entry').length===3");
            await Click("[data-act=statusGroup][data-value=pending]");
            await Click("[data-act=resetStatus]");await Wait("document.querySelectorAll('.status-entry').length===6");
            await Capture("mixed-status");
            foreach(var w in targets){
                var selector="[data-watch-id='"+w.Id+"']";
                await Eval("(()=>{const t=window.previous=document.querySelector("+Json.Write(selector)+");t.value='0';t.dispatchEvent(new Event('change',{bubbles:true}))})()");
                await Wait("!window.previous.isConnected&&document.querySelector("+Json.Write(selector)+")?.value==='0'");
                var saved=catalog.Store.Read().Get(w.Id);
                RequireFrame(saved.Status==0&&saved.PendingBangumi==null&&saved.Score==w.Score&&saved.Files.Count==w.Files.Count,"unmark without data loss "+w.Kind);
            }
            await Click("[data-act=statusGroup][data-value=unmarked]");
            await Wait("document.querySelectorAll('.status-entry').length===3&&document.querySelectorAll('.status-entry option:checked[value=\"0\"]').length===3");
            await Click("#side [data-go=anime]");await Click("[data-act=filter][data-value='0']");
            await Wait("document.querySelectorAll('#view [data-open]').length===1");
            await Capture("unmarked-only");
            File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS mixed status edits, grid and list, all kinds, counts and empty reset");
            Close();return;
        }
        if(File.Exists(Path.Combine(data,"shelves.flag"))){
            await CheckShelves(Click,Wait,Eval);return;
        }
        if(File.Exists(Path.Combine(data,"motion.flag"))){
            await CheckMotion(Wait,Eval,Capture);return;
        }
        if(File.Exists(Path.Combine(data,"detail.flag"))){
            await CheckFirstDetail(Wait,Eval);return;
        }
        if(File.Exists(Path.Combine(data,"update.flag"))){
            await CheckUpdatesWindow(Click,Wait,Eval);return;
        }
        if(File.Exists(Path.Combine(data,"search.flag"))){
            await CheckSearch(Click,Wait,Eval);return;
        }
        if(File.Exists(Path.Combine(data,"mirror.flag"))){
            await CheckMirror(Click,Wait,Capture,Eval);return;
        }
        if(File.Exists(Path.Combine(data,"monthly.flag"))){
            await CheckMonthly(Click,Wait,Capture,Eval);return;
        }
        if(File.Exists(Path.Combine(data,"progress.flag"))){
            await CheckProgress(Click,Wait,Capture,Eval);return;
        }
        if(File.Exists(Path.Combine(data,"watch.flag"))){
            await CheckWatch(Click,Wait,Capture);return;
        }
        if(File.Exists(Path.Combine(data,"extended.flag"))){
            await CheckExtended(Click,Wait,Capture,Eval);return;
        }
        if(File.Exists(Path.Combine(data,"account.flag"))){
            await CheckAccount(Click,Wait,Capture,Eval);return;
        }
        if(File.Exists(Path.Combine(data,"prepared.flag"))){
            await Wait("document.querySelector('.tile')");
            if(catalog.Store.Read().Works.All(w=>!w.LastPlay.HasValue))
                await Wait("!document.querySelector('.spotlight:not([hidden])')");
            await Capture("real-front");
            if(File.Exists(Path.Combine(data,"frame.flag"))){
                await CheckFrame(Click,Wait);return;
            }
            if(File.Exists(Path.Combine(data,"kitsu.flag"))){
                await CheckSources(Click,Wait,Capture);return;
            }
            if(File.Exists(Path.Combine(data,"nav.flag"))){
                await CheckNavigation(Click,Wait,Capture);return;
            }
            if(File.Exists(Path.Combine(data,"demo.flag"))){
                // Simulated play timestamps are written only to the disposable copy selected by --smoke.
                catalog.Store.Update(db=>{
                    int n=0;var start=DateTimeOffset.UtcNow;
                    foreach(var w in db.Works.Where(w=>w.Backdrop!="").OrderByDescending(w=>w.BangumiId==253).ThenBy(w=>w.Title).Take(5)){
                        w.LastPlay=start.AddHours(-n++);w.LastVideo=w.Files.First().Id;w.Status=3;
                    }
                });
                web.Reload();await Wait("document.querySelectorAll('.shot:not([hidden])').length===5");
                await Wait("document.querySelector('.slide.visible .slide-art')?.naturalWidth>0");
                await Capture("five");
                await Click(".shot[data-index='2']");await Wait("document.querySelector('.slide.visible').dataset.slide==='2'");
                await Capture("five-alt");
                ClientSize=new Size(876,575);await Task.Delay(310);await Capture("five-small");ClientSize=new Size(1360,844);await Task.Delay(320);
                await Click(".shot[data-index='0']");
                await Click(".slide.visible [data-act=heroArt]");await Wait("document.querySelector('#pictureList .picture-option')");
                await Click("#modal [data-act=close]");await Click("#back");
            }
            await Click("#side [data-go=anime]");await Wait("document.querySelector('.tile')");await Capture("real-anime");
            await Eval("Array.from(document.querySelectorAll('.tile')).find(b=>b.innerText.includes('星际牛仔')).click()");
            await Wait("document.querySelector('.file-panel')");await Wait("document.querySelector('.detail-art > img')?.naturalWidth>0 && document.querySelector('.portrait img')?.naturalWidth>0");
            await Capture("real-anime-detail");
            await Click("[data-act=art]");await Capture("real-art");await Click("#modal [data-act=close]");
            if(File.Exists(Path.Combine(data,"public-images.flag"))){
                // Read-only public fixtures. Never query a private title or contact a real account.
                var prior=catalog.Store.Read().Works.First(w=>w.BangumiId==253);
                if(prior.AlternateTvId!=1121||catalog.Online.Has("bgm")||catalog.Online.Has("tmdb"))throw new InvalidOperationException("Unexpected gallery test profile");
                await Click(".portrait[data-act=art]");
                await Wait("document.querySelectorAll('.picture-option').length>=4");
                await Eval("document.querySelector('#artProvider').value='maze';document.querySelector('#artQuery').value='星际牛仔'");
                await Click("#modal [data-act=artFind]");
                await Wait("document.querySelector('#artCandidates [data-act=imageSource]')");
                await Task.Delay(850);await Capture("find-images");
                await Wait("document.querySelector('#modal [data-act=imageSource]').dataset.sourceId==='1121'");
                await Click("#modal [data-act=imageSource]");
                await Wait("document.querySelectorAll('.picture-option img').length>=4");
                await Wait("Array.from(document.querySelectorAll('.picture-option img')).some(x=>x.naturalWidth>0)");
                await Task.Delay(950);
                await Capture("choose-poster");
                await Eval("Array.from(document.querySelectorAll('.picture-option:not(.is-current)')).find(b=>b.querySelector('img').naturalWidth>0)?.click()");
                await Wait("document.querySelector('#modal [data-act=applyArtwork]:not([disabled])')");
                await Capture("preview-poster");
                await Click("#modal [data-act=applyArtwork]");
                await Wait("!document.querySelector('dialog[open]')");
                var saved=catalog.Store.Read().Get(prior.Id);
                if(saved.Poster==prior.Poster||!saved.Locked.Contains("poster")||saved.Backdrop!=prior.Backdrop||!catalog.Art.IsStored(saved.Poster))
                    throw new InvalidOperationException("Poster change did not persist");
                await Click("[data-act=art][data-role=backdrop]");
                await Click("#modal [data-act=stills]");
                await Wait("document.querySelectorAll('.picture-option').length===9");
                await Wait("Array.from(document.querySelectorAll('.picture-option img')).filter(x=>x.naturalWidth>0).length>=4");
                await Task.Delay(800);await Capture("episode-art");
                await Click("#modal [data-act=artNext]");
                await Wait("document.querySelector('#imagePager')?.innerText.includes('2 /')");
                await Wait("Array.from(document.querySelectorAll('.picture-option img')).some(x=>x.naturalWidth>0)");
                await Eval("Array.from(document.querySelectorAll('.picture-option')).find(b=>b.querySelector('img').naturalWidth>0).click()");
                await Wait("document.querySelector('#modal [data-act=applyArtwork]:not([disabled])')");
                await Capture("preview-backdrop");
                await Click("#modal [data-act=artCrop]");
                await Eval("document.querySelector('#artFocus').value=37;document.querySelector('#artFocus').dispatchEvent(new Event('input',{bubbles:true}))");
                await Wait("document.querySelector('.home-crop img').style.objectPosition==='50% 37%'");
                await Capture("preview-crop");
                await Click("#modal [data-act=applyArtwork]");
                await Wait("!document.querySelector('dialog[open]')");
                var final=catalog.Store.Read().Get(prior.Id);
                if(final.Focus!=37||final.Poster!=saved.Poster||final.Backdrop==prior.Backdrop||!final.Locked.Contains("backdrop")||!catalog.Art.IsStored(final.Backdrop)||
                   final.SourceId!=prior.SourceId||final.BangumiId!=prior.BangumiId||final.Title!=prior.Title||final.Score!=prior.Score||
                   final.LastPlay!=prior.LastPlay||Json.Write(prior.Files)!=Json.Write(final.Files))throw new InvalidOperationException("Unexpected gallery side effects");
                await Capture("after-switch");
                web.Reload();
                await Wait("document.querySelector('.slide.visible .slide-art')?.src==="+Json.Write(final.Backdrop)+"&&document.querySelector('.slide.visible .slide-art')?.naturalWidth>0");
                await Capture("after-reload");
                await Click("#side [data-go=tv]");await Wait("document.querySelector('.tile')");await Click(".tile");
                await Click("[data-act=art][data-role=backdrop]");await Click("#modal [data-act=artRefresh]");
                await Wait("document.querySelector('#artNotice').hidden||!document.querySelector('#artNotice .spin')");
                await Wait("document.querySelectorAll('.picture-option img').length>=9");
                await Task.Delay(1500);await Capture("choose-backdrop");
                await Click("#modal [data-act=close]");
                File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · live search / covers / episode stills / second page / preview / independent locks / reload / season artwork");
                Close();return;
            }
            await Click("#back");await Wait("document.querySelector('.tile')");
            await Eval("Array.from(document.querySelectorAll('.tile')).find(b=>b.innerText.includes('地。')).click()");
            await Wait("document.querySelectorAll('.episode').length===8");await Wait("document.querySelectorAll('.versions-bar button').length===2");
            await Click(".versions-bar button:nth-of-type(2)");await Capture("real-versions");
            await Click("#side [data-go=tv]");await Wait("document.querySelector('.tile')");await Click(".tile");await Wait("document.querySelector('.file-panel')");
            await Capture("real-tv");
            File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · real posters, backdrops, library, series, versions");
            Close();return;
        }
        if(File.Exists(Path.Combine(data,"testRoots.json"))){
            var roots=Json.Read<List<MediaRoot>>(File.ReadAllText(Path.Combine(data,"testRoots.json")));
            await Task.Run(()=>catalog.Scan(roots,CancellationToken.None));
            catalog.Store.Update(db=>AnimeIndex.Link(db));
            web.Reload();await Wait("document.querySelector('.tile')");await Capture("real-home");
            await Click("#menu");
            await Wait("document.querySelector('#commands:popover-open #sync')?.innerText.trim()==='重新扫描'&&!document.querySelector('#bar [data-act=scan]')");
            await Capture("rescan-menu");
            await Click("#commands #sync");
            await Wait("!document.querySelector('#sync').dataset.busy&&!document.querySelector('#toast').hidden&&!document.querySelector('#commands').matches(':popover-open')");
            var afterClick=catalog.Store.Read();
            await Eval("document.querySelector('#toast').hidden=true");
            foreach(var type in new[]{"rawKeyDown","keyUp"})
                await web.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",Json.Write(new{type,key="F5",code="F5",windowsVirtualKeyCode=116}));
            await Wait("!document.querySelector('#sync').dataset.busy&&!document.querySelector('#toast').hidden");
            var afterKey=catalog.Store.Read();
            if(afterClick.Works.Count!=afterKey.Works.Count||!afterKey.Roots.Any(r=>r.LastScan>afterClick.Roots.Single(prev=>prev.Id==r.Id).LastScan))
                throw new InvalidOperationException("Repeated scan did not update media locations correctly");
            await Click("[data-go=anime]");await Capture("real-library");
            await Click(".tile");await Wait("document.querySelector('.file-panel')");await Capture("real-detail");
            File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · menu rescan, F5, repeat scan, library and episode selection");Close();return;
        }
        await Click("#accounts");await Wait("document.querySelector('#session-bgm')");
        await Eval("document.querySelector('#toast').hidden=true");
        await Eval("window.showSessionTest=(state,saved,message)=>window.dispatchEvent(new CustomEvent('connections',{detail:{bgm:{state,saved,message,usable:state==='offline'},tmdb:{state:'none',saved:false,usable:false}}}));window.showSessionTest('expired',true,'访问令牌已失效，请重新连接。')");
        await Wait("!document.querySelector('#connectionAlert').hidden && document.querySelector('#accounts').classList.contains('session-issue')&&document.querySelector('#session-bgm').innerText.includes('重新连接')");
        await Capture("expired");
        await Click("#connectionAlert button");await Click("#session-bgm [data-act=account]");
        await Wait("document.querySelector('#token')?.type==='password'&&document.querySelector('#token')?.value===''");
        await Click("#modal [data-act=close]");
        await Eval("window.showSessionTest('offline',true,'暂时无法连接，已保留令牌。')");
        await Wait("document.querySelector('#connectionAlert').hidden && document.querySelector('#session-bgm').innerText.includes('暂时离线')");
        await Eval("window.showSessionTest('none',false,'未连接')");
        await Click("#side [data-go=home]");await Click("#watchButton");
        await Wait("document.querySelector('#heading').textContent==='状态'&&!document.querySelector('#watchMenu')&&document.querySelector('.status-page .empty')");
        await Click("[data-act=statusGroup][data-value=queue]");await Wait("document.querySelector('.status-groups .active').dataset.value==='queue'");
        await Click("#side [data-go=home]");await Wait("document.querySelector('.empty-library')");
        await Click("#menu");await Wait("document.querySelector('#commands').matches(':popover-open')");await Click("#add");await Wait("document.querySelector('#modal[open] .choose-types')");
        await Click("#modal [data-kind=tv]");await Capture("02-import");
        await Click("#modal [data-act=close]");
        Seed();catalog.Store.Update(db=>db.Works.Single(w=>w.BangumiId==1).Files[7].Missing=true);
        web.Reload();await Wait("document.querySelectorAll('.tile').length>=6");
        await Eval("window.smokeErrors=[];window.addEventListener('error',e=>window.smokeErrors.push(e.message));window.addEventListener('unhandledrejection',e=>window.smokeErrors.push(String(e.reason)))");
        await Capture("03-library");
        await Click("#side [data-go=anime]");await Wait("document.querySelectorAll('.tile').length===2");await Capture("04-anime");
        await Click("#side [data-go=home]");await Click(".slide.visible .to-detail");
        await Wait("document.querySelectorAll('.episode').length===10");
        await Wait("document.querySelector('.detail-art img')?.naturalWidth>0");await Capture("05-detail");
        await Click("[data-act=more]");await Click("#modal [data-act=confirm]");
        await Wait("document.querySelector('#modal[open] [data-act=confirmLink]')&&document.querySelector('#modal [data-act=source]')");
        await Wait("document.querySelector('#modal .bangumi-subject')?.textContent==='#1'");
        await Click("#modal [data-act=close]");
        await Click("[data-act=inspect]");
        await Wait("document.querySelector('#modal[open]')?.innerText.includes('H.264')&&document.querySelectorAll('#modal .chip').length===2");
        await Click("#modal [data-act=close]");
        await Click(".episode:nth-child(8)");
        await Wait("document.querySelector('.detail-actions [data-act=play]:disabled')?.textContent.trim()==='无本地资源'&&document.querySelector('.file-intro [data-act=play]:disabled')");
        await Click(".episode:nth-child(7)");await Wait("document.querySelector('.episode.current').innerText.includes('07')");
        await Wait("document.querySelector('.detail-actions [data-act=play]:enabled')?.dataset.file===document.querySelector('#fileProgress').dataset.file");
        await Click("[data-act=watched]");await Wait("document.querySelector('.episode.current.seen')");
        await Click("[data-act=review]");await Click("#modal [data-act=star][data-value='9']");
        await Eval("document.querySelector('#comment').value='本地短评输入测试'");
        await Wait("document.querySelector('#cloudVisibility')?.textContent==='待核对条目'");
        await Wait("document.querySelector('.review-service .bangumi-identity b')?.textContent==='Bangumi'&&document.querySelector('.review-service .bangumi-subject')?.textContent==='#1'");
        await Click("#modal [data-act=confirm]");await Click("#modal [data-act=confirmReviewAction]");
        await Wait("document.querySelector('#cloudVisibility')?.textContent==='账户未连接'&&document.querySelector('#modal [data-act=uploadReview]').disabled&&document.querySelector('#comment').value==='本地短评输入测试'");
        await Click("#modal [data-act=saveReview]");await Wait("document.querySelector('.review-card')?.innerText.includes('本地短评')");
        await Click("[data-act=edit]");await Capture("06-edit");
        await Eval("document.querySelector('#title').value='已修改的片名'");
        await Click("#modal [data-act=saveEdit]");await Wait("document.querySelector('.detail-text h1')?.innerText==='已修改的片名'");
        await Click("[data-act=art]");await Capture("07-pictures");await Click("#modal [data-act=close]");
        await Click("#back");await Click("#accounts");await Wait("document.querySelector('#session-bgm')");await Capture("08-accounts");
        await Click("#side [data-go=settings]");await Capture("09-settings");
        await Click("#side [data-go=home]");await Click("#menu");await Click("#newWish");
        if(await Eval("!!document.querySelector('#modal[open] [data-act=wish]')")=="true")await Click("#modal [data-act=wish]");
        await Wait("document.querySelector('#newtitle')");await Eval("document.querySelector('#newtitle').value='魔女之旅'");await Click("#modal [data-act=create]");
        await Wait("document.querySelector('.detail-text h1')?.innerText==='魔女之旅'");
        await Click("[data-act=match]");await Wait("document.querySelector('#results .candidate')");await Capture("10-search");
        await Click("#modal [data-act=close]");await Click("#side [data-go=movie]");await Click(".tile");await Wait("document.querySelector('.detail-body')?.innerText.includes('本地版本')");
        await Capture("11-movie");
        await Click(".review-card");
        await Wait("document.querySelector('#modal[open] #reviewStatus')&&!document.querySelector('.review-cloud')&&!document.querySelector('#modal [data-act=uploadReview]')");
        await Click("#modal [data-act=star][data-value='7']");await Click("#modal [data-act=saveReview]");
        await Wait("!document.querySelector('#modal').open&&document.querySelector('.review-score')?.textContent.trim()==='7 / 10'");
        await Click("#side [data-go=tv]");await Wait("document.querySelector('.tile')");await Click(".tile");
        await Capture("12-tv");
        ClientSize=new Size(890,610);await Task.Delay(300);await Click("#side [data-go=home]");await Capture("13-small-home");
        await Click(".slide.visible .to-detail");await Capture("14-small-detail");
        await Eval("document.querySelector('#search').value='魔女';document.querySelector('#search').dispatchEvent(new Event('input'))");
        await Wait("document.querySelector('#heading')?.textContent==='搜索结果'");
        await Wait("document.querySelectorAll('.tile').length===1");
        var checkedDb=catalog.Store.Read();
        var edited=checkedDb.Works.Single(w=>w.Title=="已修改的片名");
        if(edited.Score!=9||!edited.Locked.Contains("title")||!edited.Files[6].Watched)throw new InvalidOperationException("Persistence failed");
        if(await Eval("window.smokeErrors.length")!="0")throw new InvalidOperationException("JS "+await Eval("window.smokeErrors"));
        await Click("#side [data-go=home]");await Wait("document.querySelector('.slide.visible')");
        await Click("#side [data-go=settings]");await Click("[data-pref=showSpotlight]");await Wait("!document.querySelector('[data-pref=showSpotlight]').checked");
        await Click("#side [data-go=home]");await Wait("document.querySelector('.shelf-row .tile')&&!document.querySelector('.spotlight')");
        await Click("#side [data-go=settings]");await Click("[data-pref=showSpotlight]");await Wait("document.querySelector('[data-pref=showSpotlight]').checked");
        var vertical=Path.Combine(data,"portrait-test.png");
        using(var bmp=new Bitmap(60,90)){using(var g=Graphics.FromImage(bmp))g.Clear(Color.Gray);bmp.Save(vertical,System.Drawing.Imaging.ImageFormat.Png);}
        var tall=catalog.Art.Import(vertical);
        catalog.Store.Update(db=>{
            var ts=DateTimeOffset.UtcNow;var rows=db.Works.ToList();
            rows.Reverse(); // The only true landscape belongs to the sixth most recent work.
            for(int n=0;n<rows.Count;n++){
                rows[n].LastPlay=ts.AddMinutes(-n);
                if(n==0)rows[n].Backdrop=tall;
                else if(n==1)rows[n].Backdrop=ImageCache.LocalUrl+new string('F',64)+".jpg";
                else if(n<5)rows[n].Backdrop="";
            }
        });
        web.Reload();
        await Wait("document.querySelectorAll('.slide').length===2&&Array.from(document.querySelectorAll('.slide-art')).every(x=>x.complete)");
        await Wait("document.querySelector('.spotlight').hidden && document.querySelector('.shelf-row .tile')");
        await Capture("ineligible");
        await Click("#side [data-go=home]");await Click("#find");await Wait("document.activeElement.id==='search'");
        await Click("#endSearch");await Wait("document.querySelector('.search').hidden");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · WebView2, DPAPI, navigation, playback selection, status, comments, title lock, account settings, offline search, broken/portrait/old images hidden, expiry vs offline, high and small viewport");
        Close();
    }
}
#endif
