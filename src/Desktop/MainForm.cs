using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Diagnostics;
using System.Text.Json;

namespace ATF.Desktop;

internal sealed partial class MainForm : Form
{
    const string AppHost="app.atf.invalid";
    const string Origin="https://"+AppHost+"/index.html";
    readonly WebView2 view=new(){Dock=DockStyle.Fill};
    readonly string initialColorMode;
    readonly Catalog catalog;
    readonly RenderCache renderCache;
    readonly string data;
    readonly bool test,selfCheck;
    readonly CancellationTokenSource stop=new();
    readonly Dictionary<long,CancellationTokenSource> pending=new();
    bool closing,trackOnClose,startingPlayer;
    PotPlayerTracker? tracking;
    public int Result {get;private set;}
    protected override bool ShowWithoutActivation=>test;
    protected override CreateParams CreateParams
    {
        get{
            var cp=base.CreateParams;
            if(test)cp.ExStyle|=0x08000000|0x00000020; // Keep the invisible test form out of user input.
            return cp;
        }
    }
    public MainForm(Catalog catalog,string data,bool test,bool selfCheck)
    {
        this.catalog=catalog;this.data=data;this.test=test;this.selfCheck=selfCheck;
        renderCache=new RenderCache(catalog.Art);
        Text="ATF · AnimeTvFilm Manager";ShowIcon=true;
        Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath)??Icon;
        StartPosition=FormStartPosition.CenterScreen;
        var area=Screen.PrimaryScreen!.WorkingArea;
        MinimumSize=new Size(Math.Min(850,area.Width),Math.Min(590,area.Height));
        ClientSize=new Size(Math.Min(1440,(int)(area.Width*.92)),Math.Min(920,(int)(area.Height*.89)));
        var preferences=catalog.Store.ReadSettings();
        trackOnClose=preferences.TrackOnClose;
        useGpu=preferences.HardwareAcceleration;
        initialColorMode=preferences.ColorMode;
        updates=CreateUpdates();
        updates.Changed+=state=>Send(new{appUpdate=state});
        SetWindowColors(StartsDark(initialColorMode));
        BindCaption();
        Controls.Add(view);
        BindInput();
        if(test){Opacity=0;ShowInTaskbar=false;ClientSize=new Size(1360,844);}
        if(!test)Load+=(_,_)=>{
            var working=Screen.FromControl(this).WorkingArea;
            var scale=DeviceDpi/96.0;
            MinimumSize=new Size(Math.Min((int)(720*scale),working.Width),Math.Min((int)(495*scale),working.Height));
            Size=new Size((int)Math.Min(1440*scale,working.Width*.92),(int)Math.Min(940*scale,working.Height*.92));
            Location=new Point(working.Left+(working.Width-Width)/2,working.Top+(working.Height-Height)/2);
        };
        Shown+=Initialize;
        Activated+=(_,_)=>{if(!test)Send(new{returned=true});};
        FormClosing+=(_,e)=>{
            if(!closing&&!test&&e.CloseReason==CloseReason.UserClosing&&tracking!=null&&!exitRequested&&
               trackOnClose&&KeepTracking()){
                e.Cancel=true;return;
            }
            if(!closing){
                closing=true;
                captionClock.Stop();
                updateClock.Stop();
                if(updates.Busy)updates.Cancel(exiting:true);
                stop.Cancel();DisconnectFolders();tracking?.Dispose();tracking=null;
            }
            if((pending.Count!=0||updates.Busy)&&e.CloseReason!=CloseReason.WindowsShutDown)e.Cancel=true;
        };
        FormClosed+=(_,e)=>{
            RemoveTray();view.Dispose();stop.Dispose();updateClock.Dispose();
            if(!test&&Result==0&&e.CloseReason==CloseReason.UserClosing&&updates.Ready)StartInstaller();
            updates.Dispose();
        };
    }
    async void Initialize(object? sender,EventArgs args)
    {
        try{
            var index=Task.Run(renderCache.ReadIndex,stop.Token);
            // Local diagnostic opt-in, confined to this profile. Normal installations use
            // the runtime's default renderer. The compatibility path keeps GPU compositing.
            compatibleGpu=useGpu&&File.Exists(Path.Combine(data,"compat-render.flag"));
            var options=new CoreWebView2EnvironmentOptions(!useGpu?"--disable-gpu":
                compatibleGpu?"--disable-features=SkiaGraphite":"");
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(data,"WebView"),options);
            if(closing)return;
            await view.EnsureCoreWebView2Async(env);
            await index;
            if(closing)return;
            var web=view.CoreWebView2;
            SetWebColors(initialColorMode);
            var settings=web.Settings;
            settings.AreDevToolsEnabled=false;settings.AreHostObjectsAllowed=false;
            settings.IsStatusBarEnabled=false;settings.AreDefaultContextMenusEnabled=false;
            settings.IsZoomControlEnabled=true;settings.IsPasswordAutosaveEnabled=false;settings.IsGeneralAutofillEnabled=false;
            settings.IsWebMessageEnabled=true;settings.AreBrowserAcceleratorKeysEnabled=false;
            web.SetVirtualHostNameToFolderMapping(AppHost,Path.Combine(AppContext.BaseDirectory,"ui"),CoreWebView2HostResourceAccessKind.DenyCors);
            // Only this WebView maps the image cache. Enable canvas sampling of cached art
            // for the title bar. No database, credential or media directory is mapped here.
            web.SetVirtualHostNameToFolderMapping(ImageCache.LocalHost,catalog.Art.DirectoryPath,CoreWebView2HostResourceAccessKind.Allow);
            BindBangumiNetwork(web);
            web.NavigationStarting+=(_,e)=>e.Cancel=!string.Equals(e.Uri,Origin,StringComparison.OrdinalIgnoreCase);
            web.NewWindowRequested+=(_,e)=>e.Handled=true;
            web.DownloadStarting+=(_,e)=>e.Cancel=true;
            web.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            web.WebMessageReceived+=Receive;
            web.NavigationCompleted+=(_,e)=>{if(!e.IsSuccess&&!closing)Fail(new InvalidOperationException("界面资源加载失败，请完整解压运行包。"));};
#if DEBUG
            if(test&&!selfCheck)PrepareSmoke();
#endif
            web.Navigate(Origin);
            if(selfCheck){
                for(int n=0;n<160&&!closing;n++){
                    var ok=await web.ExecuteScriptAsync("document.documentElement.dataset.ready==='true' && document.querySelectorAll('.feature').length===3 && !!document.querySelector('.empty-library') && !document.querySelector('#brand,.spotlight,.hero')");
                    if(ok=="true"&&catalog.Store.Check()=="ok"){
                        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS / SQLite / WebView2 / frontend bridge / empty library / no default banner");
                        Close();return;
                    }
                    await Task.Delay(100);
                }
                if(!closing)Fail(new InvalidDataException("桌面启动检查失败。"));
                return;
            }
#if DEBUG
            if(test)await Smoke();
#endif
        }catch(Exception ex){if(!closing)Fail(ex);}
    }
    void Fail(Exception ex)
    {
        Result=1;
        if(test)File.WriteAllText(Path.Combine(data,"failed.txt"),ex.ToString());
        else MessageBox.Show(this,"无法启动界面，请确保已安装 Microsoft Edge WebView2 运行时并完整解压应用。\n"+ex.Message,"ATF",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        Close();
    }
    void Send(object msg)
    {
        if(!closing&&!view.IsDisposed&&view.CoreWebView2!=null)view.CoreWebView2.PostWebMessageAsJson(Json.Write(msg));
    }
    async void Receive(object? sender,CoreWebView2WebMessageReceivedEventArgs e)
    {
        if(closing||e.Source!=Origin)return;
        var payload=e.WebMessageAsJson;
        JsonElement message;
        try{
            using var doc=JsonDocument.Parse(payload);
            if(payload.Length>100000){
                var request=doc.RootElement.L("seq");
                if(request>0)Send(new{seq=request,ok=false,error="提交内容过长，请精简后重试。"});
                return;
            }
            message=doc.RootElement.Clone();
        }catch(JsonException){return;}
        var seq=message.L("seq");var method=message.S("cmd");var args=message.At("args");
        if(method=="caption"){TintCaption(args);return;}
        if(method=="captionBack"){SetCaptionBack(args.B("enabled"));return;}
        if(method=="cancel"){if(pending.TryGetValue(args.L("seq"),out var other))other.Cancel();return;}
        if(seq<1||pending.ContainsKey(seq))return;
        if(pending.Count>=32){
            Send(new{seq,ok=false,error="后台繁忙，请稍后重试。"});
            return;
        }
        using var cts=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        pending.Add(seq,cts);
        var progress=new Progress<ProgressEvent>(value=>Send(new{seq,progress=value}));
        try{
            object? value;
            if(restoring)throw new InvalidOperationException("正在恢复片库，请稍后再试。");
            if(method=="appUpdate")value=UpdateCommand(args);
            else if(method=="prepareDisplay")value=await Task.Run(()=>renderCache.Prepare(catalog.Store.Read(),cts.Token),cts.Token);
            else if(method=="graphics")value=await GraphicsInfo();
            else if(method is "oneDriveTarget" or "backupFolder" or "backupOpen" or "chooseRestore" or "restoreBackup")
                value=await NativeBackup(method,args,cts.Token);
            else if(method is "pickRoot" or "pickImage" or "pickPlayer" or "pickSub" or "play" or "folder" or "web" or "resource" or "pickFiles")
                value=await Native(method,args,progress,cts.Token);
            else value=await Task.Run(()=>catalog.Execute(method,args,progress,cts.Token),cts.Token);
            bool themeChanged=method=="restoreBackup"||method=="settings"&&args.At("colorMode").ValueKind==JsonValueKind.String;
            if(!closing&&(themeChanged||method=="settings"&&args.At("trackOnClose").ValueKind!=JsonValueKind.Undefined)){
                var saved=await Task.Run(catalog.Store.ReadSettings,cts.Token);
                trackOnClose=saved.TrackOnClose;
                if(themeChanged&&!closing)SetWebColors(saved.ColorMode);
            }
            if(method is "pickRoot" or "rootDrop" or "scan" or "restoreBackup"||method=="settings"&&args.At("watchFolders").ValueKind!=JsonValueKind.Undefined||method=="snapshot"&&!connectedFolders)
                await ConnectFolders();
            var response=new{seq,value,ok=true,captionBack=customCaption,accounts=catalog.Online.Connections(),previewFiles=method=="snapshot"?renderCache.Files:null};
            if(method=="snapshot"||value is PremiereMonth or BangumiSearchPage){
                // Never serialize entire libraries or catalogues on the window thread.
                string json=await Task.Run(()=>Json.Write(response),cts.Token);
                if(!closing&&!view.IsDisposed)view.CoreWebView2.PostWebMessageAsJson(json);
            }else Send(response);
        }catch(Exception ex){
            string text=ex switch {
                OperationCanceledException=>"已取消。", UnauthorizedAccessException=>"没有读取权限，请选择可访问的目录。",
                HttpRequestException=>"暂时无法访问图片服务，请稍后再试。",
                Microsoft.Data.Sqlite.SqliteException=>"数据库暂不可写，请检查磁盘空间或关闭其他 ATF 窗口。",
                System.Security.Cryptography.CryptographicException=>"无法加密保存凭据，请检查 Windows 账户。",
                System.ComponentModel.Win32Exception=>"程序启动失败，请检查 PotPlayer 或默认浏览器设置。",
                ArgumentException or InvalidOperationException or ProviderException or IOException or InvalidDataException=>ex.Message,
                _=>"操作未完成，请重试。"
            };
            if(test)File.AppendAllText(Path.Combine(data,"events.log"),method+" "+ex+"\n");
            Send(new{seq,ok=false,error=text,accounts=catalog.Online.Connections()});
        }finally{
            pending.Remove(seq);if(closing&&pending.Count==0&&!updates.Busy&&!IsDisposed)BeginInvoke(Close);
        }
    }
    string[] OpenFiles(string title,string filter,bool multiple=false)
    {
        using var d=new OpenFileDialog{Title=title,Filter=filter,CheckFileExists=true,Multiselect=multiple,RestoreDirectory=true,DereferenceLinks=true};
        return d.ShowDialog(this)==DialogResult.OK?d.FileNames:Array.Empty<string>();
    }
    static string Filter(string name,IEnumerable<string> exts)=>name+"|"+string.Join(';',exts.Select(x=>"*"+x));
    static void OpenBrowser(string url)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var u)||u.Scheme!="https"||u.UserInfo.Length>0)throw new InvalidOperationException("无效的站点。");
        Process.Start(new ProcessStartInfo(u.AbsoluteUri){UseShellExecute=true})?.Dispose();
    }
    async Task<object?> Native(string method,JsonElement args,IProgress<ProgressEvent> progress,CancellationToken ct)
    {
#if DEBUG
        if(test&&method=="resource"&&File.Exists(Path.Combine(data,"monthly.flag"))){
            string link=LibraryActions.SearchUrl(args.S("site"),args.S("query"));
            File.AppendAllText(Path.Combine(data,"test-links.txt"),link+Environment.NewLine);return true;
        }
#endif
        if(test)throw new InvalidOperationException("测试模式已关闭外部启动和系统选取。");
        var id=args.S("id");var file=args.S("file");
        Work CurrentWork()=>catalog.Store.FindWork(id)??throw new ArgumentException("未找到这部作品，请刷新片库。");
        switch(method){
            case "pickRoot":
            case "pickFiles":{
                var kind=Media.CheckKind(args.S("kind"));
                string[] paths;
                if(method=="pickRoot"){
                    using var dlg=new FolderBrowserDialog{Description="选择作品文件夹或整座媒体库",UseDescriptionForTitle=true,ShowNewFolderButton=false,Multiselect=true};
                    if(dlg.ShowDialog(this)!=DialogResult.OK)return null;
                    paths=dlg.SelectedPaths;
                }else paths=OpenFiles("选择一个或多个视频",Filter("本地视频",MediaNames.Videos),true);
                if(paths.Length==0)return null;
                var list=paths.Select(p=>new MediaRoot{Path=p,Kind=kind,SingleFile=method=="pickFiles"}).ToList();
                return await Task.Run(()=>catalog.Scan(list,ct,args.B("fetchMetadata",true),progress:progress),ct);
            }
            case "pickImage":{
                var path=OpenFiles("选择图片","静态图片|*.jpg;*.jpeg;*.png;*.webp;*.avif").FirstOrDefault();
                if(path==null)return null;
                var image=await Task.Run(()=>catalog.Art.Import(path),ct);
                await Task.Run(()=>catalog.Store.Update(db=>{
                    var work=db.Get(id);Catalog.Remember(work,args.S("role"));
                    LibraryActions.SetImage(work,args.S("role"),image,true);
                }),ct);
                return true;
            }
            case "pickPlayer":{
                var path=OpenFiles("选择 PotPlayer 播放器","PotPlayer|PotPlayerMini64.exe;PotPlayerMini.exe;PotPlayer.exe;PotPlayer64.exe").FirstOrDefault();
                if(path==null)return null;
                if(!Playback.IsPlayer(path))throw new InvalidOperationException("请选择 PotPlayer 的主程序。");
                await Task.Run(()=>catalog.Store.Update(db=>db.Settings.Player=path),ct);return true;
            }
            case "pickSub":{
                var path=OpenFiles("关联本地字幕",Filter("字幕",MediaNames.Subtitles)).FirstOrDefault();
                if(path==null)return null;
                await Task.Run(()=>catalog.Store.Update(db=>LibraryActions.AddSubtitle(db.Get(id).FileById(file),path)),ct);return true;
            }
            case "play":{
                if(startingPlayer)throw new InvalidOperationException("正在准备播放，请稍候。");
                startingPlayer=true;
                try{
                    var (w,v,resume,start)=await Task.Run(()=>{
                        var work=CurrentWork();var video=work.FileById(file);
                        var settings=catalog.Store.ReadSettings();
                        var path=settings.Player.Length>0?settings.Player:Playback.FindPlayer();
                        bool seek=settings.ResumePlayback&&!args.B("fromStart")&&Viewing.CanResume(video);
                        return (work,video,seek,Playback.Command(path,video,settings.SubLanguage,seek));
                    },ct);
                    ct.ThrowIfCancellationRequested();
                    var player=Process.Start(start)??throw new InvalidOperationException("PotPlayer 没有启动。");
                    tracking?.Dispose();
                    var ui=SynchronizationContext.Current!;
                    PotPlayerTracker? active=null;
                    active=new(player,catalog.Store,w,v,result=>ui.Post(_=>{
                        if(!closing)Send(new{viewing=result});
                    },null),notice=>ui.Post(_=>{
                        if(closing||tracking!=active)return;
                        tracking?.Dispose();tracking=null;
                        Send(new{playbackStopped=true,notice});
                        if(inTray)Close();
                    },null),!resume);
                    tracking=active;
                    return true;
                }finally{startingPlayer=false;}
            }
            case "folder":{
                var dir=await Task.Run(()=>{
                    var path=file!=""?Path.GetDirectoryName(CurrentWork().FileById(file).Path)!:data;
                    if(!Directory.Exists(path))throw new DirectoryNotFoundException("目录暂不可访问。");
                    return path;
                },ct);
                ct.ThrowIfCancellationRequested();
                Process.Start(new ProcessStartInfo(dir){UseShellExecute=true})?.Dispose();return true;
            }
            case "resource":OpenBrowser(LibraryActions.SearchUrl(args.S("site"),args.S("query")));return true;
            case "web":{
                var target=args.S("target");
                if(target=="bgm"&&catalog.Online.UsingMirror)
                    throw new InvalidOperationException("请先在网络设置中切换到 Bangumi 官方网站。");
                string url=target switch{
                    "bgm"=>"https://next.bgm.tv/demo/access-token",
                    "tmdb"=>"https://www.themoviedb.org/settings/api",
                    "homeBgm"=>"https://bgm.tv/",
                    "premiere" when args.L("subjectId")>0=>"https://bgm.tv/subject/"+args.L("subjectId"),
                    "homeTmdb"=>"https://www.themoviedb.org/",
                    "homeMaze"=>"https://www.tvmaze.com/",
                    "homeKitsu"=>"https://kitsu.app/",
                    "index"=>"https://github.com/bangumi-data/bangumi-data",
                    "license"=>"https://creativecommons.org/licenses/by/4.0/",
                    "mazeLicense"=>"https://creativecommons.org/licenses/by-sa/4.0/",
                    "source"=>SourceLink(await Task.Run(CurrentWork,ct)),
                    "altSource" when (await Task.Run(CurrentWork,ct)).AlternateTvId is >0 and var tvId=>"https://www.tvmaze.com/shows/"+tvId,
                    _=>throw new ArgumentException("无效的站点。")
                };
                ct.ThrowIfCancellationRequested();
                OpenBrowser(url);return true;
            }
        }
        return null;
    }
    static string SourceLink(Work w)=>w.Source switch {
        "bgm"=>"https://bgm.tv/subject/"+w.SourceId,
        "tmdbTv"=>"https://www.themoviedb.org/tv/"+w.SourceId,
        "tmdbMovie"=>"https://www.themoviedb.org/movie/"+w.SourceId,
        "maze"=>"https://www.tvmaze.com/shows/"+w.SourceId,
        _=>throw new ArgumentException("尚未关联资料源。")
    };
}
