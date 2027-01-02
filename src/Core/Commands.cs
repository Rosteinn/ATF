using System.Text.Json;

namespace ATF;

/// <summary>UI-independent typed operations over the local catalog. Desktop-only actions stay in the host.</summary>
public sealed partial class Catalog
{
    public object Snapshot()
    {
        var db=Store.Read();
        db.Relations.Clear(); // Access the selected series on demand instead of transferring every cached graph.
        db.SyncLog.Clear();
        // A disconnected media location is not a deletion. Project it only onto this UI snapshot.
        var offline=db.Roots.Where(r=>r.Unavailable).Select(r=>r.Id).ToHashSet();
        if(offline.Count!=0)
            foreach(var video in db.Works.SelectMany(w=>w.Files).Where(v=>offline.Contains(v.Root)))video.Missing=true;
        string player=db.Settings.Player.Length>0?db.Settings.Player:Playback.FindPlayer();
        return new {db,version=BuildInfo.Version,player,playerAvailable=Playback.IsPlayer(player),probe=Playback.FindProbe()!=null,
            backupDirectory=Backups.Target(db.Settings),
            accounts=Online.Connections(),bangumi=Online.Has("bgm"),tmdb=Online.Has("tmdb"),indexSize=AnimeIndex.Count,
            english=db.Works.Where(x=>x.BangumiId.HasValue).Select(x=>x.BangumiId!.Value)
                .Distinct().ToDictionary(b=>b,b=>AnimeIndex.Get(b)?.English??Array.Empty<string>()),
            aliases=db.Works.Where(x=>x.BangumiId.HasValue).Select(x=>x.BangumiId!.Value)
                .Distinct().ToDictionary(b=>b,b=>AnimeIndex.Get(b)?.Titles??Array.Empty<string>())};
    }
    public async Task<object?> Execute(string command,JsonElement args,IProgress<ProgressEvent>? report,CancellationToken ct)
    {
        string id=args.S("id"),file=args.S("file");
        // Commands must be safe even if an old dialog or shortcut outlives a source change.
        if(Online.UsingMirror&&(command is "import" or "pull" or "push" or "setVisibility" or "cloudVisibility" or "syncBangumi"||
           command is "credential" or "disconnect" or "checkConnections"&&args.S("provider")=="bgm"))
            throw new InvalidOperationException(BangumiNetwork.Paused);
        void Edit(Action<Work> operation)=>Store.Update(db=>operation(db.Get(id)));
        void Settings(Action<Settings> operation)=>Store.Update(db=>operation(db.Settings));
        switch(command){
            case "snapshot":return Snapshot();
            case "fillGaps":return await Refresh(false,report,ct,gapsOnly:true);
            case "fillBackdrop":return await FillBackdrop(id,args.S("ticket"),ct);
            case "syncJournal":return Store.Read().SyncLog;
            case "clearJournal":Store.Update(db=>db.SyncLog.Clear());break;
            case "backup":return Backups.Save(args.B("automatic"),ct);
            case "calendar":return await Calendar(args.B("force"),ct);
            case "premieres":return await Premieres(args.I("year"),args.I("month",-1),args.B("force"),ct,report,args.I("offset"));
            case "searchBangumi":return await SearchBangumi(args.S("query"),args.I("offset"),ct);
            case "addPremiere":return await AddPremiere(args.I("year"),args.I("month",-1),args.L("subjectId"),ct,
                args.B("fromSearch"),args.S("skipWishPromptFor"));
            case "series":return await Series(await SeriesOriginFor(args,ct),args.B("online"),ct,args.B("initial"));
            case "seriesDetails":return await SeriesDetails(await SeriesOriginFor(args,ct),args.S("key"),ct);
            case "addSeries":return AddSeries(await SeriesOriginFor(args,ct),args.S("key"),args.B("all"),args.S("skipWishPromptFor"));
            case "networkSites":return Providers.NetworkSites;
            case "network":return await Online.CheckNetwork(args.S("site"),ct,report);
            case "bangumiNetwork":SetNetwork(args.S("mode"),args.B("confirmed"));break;
            case "checkConnections":
                if(args.S("provider") is not ("bgm" or "tmdb"))throw new ArgumentException("请选择要验证的账户。");
                return await VerifyConnections(args.S("provider"),ct);
            case "scan":return Scan(null,ct,quiet:args.B("automatic"),progress:report);
            case "watchScan":return Scan(null,ct,watchRoot:Media.Required(id),quiet:true,progress:report);
            case "refresh":return await Refresh(args.B("force"),report,ct,incremental:args.B("incremental"));
            case "syncBangumi":return await SyncBangumi(id,report,ct);
            case "rootDrop":Store.Update(db=>LibraryActions.DropRoot(db,id));break;
            case "restoreExcluded":Store.Update(db=>db.Excluded.Clear());return Scan(null,ct);
            case "wish":return Store.Change(db=>{
                int count=db.Works.Count;
                var w=LibraryActions.Create(db,args.S("kind"),args.S("title"),args.I("season",1));
                if(db.Works.Count>count)QueueNewAnime(db,w);
                return w.Id;
            });
            case "remove":Store.Update(db=>LibraryActions.Remove(db,db.Get(id)));break;
            case "move":Store.Update(db=>LibraryActions.Move(db,db.Get(id),db.Get(args.S("target")),file));break;
            case "edit":Edit(w=>LibraryActions.Edit(w,args));break;
            case "status":Store.Update(db=>SetStatus(db,db.Get(id),args.I("status",-1)));break;
            case "finish":Store.Update(db=>Viewing.Answer(db,db.Get(id),file,args.B("done")));break;
            case "safeImage":Edit(w=>{
                if(w.Backdrop==""||w.Backdrop!=args.S("url"))throw new InvalidOperationException("横图已更新，请重新预览。");
                w.ApprovedBackdrop=args.B("allow")?w.Backdrop:"hidden";
            });break;
            case "rate":Store.Update(db=>{
                var w=db.Get(id);
                if(db.Settings.BangumiMirror&&w.Kind==Media.Anime)throw new InvalidOperationException(BangumiNetwork.Paused);
                LibraryActions.Rate(w,args.I("status",-1),args.I("score",-1),args.S("comment"));
            });break;
            case "watched":Store.Update(db=>{
                var w=db.Get(id);
                ChangeWatched(db,w,w.FileById(file),args.B("value"));
            });break;
            case "episode":Edit(w=>LibraryActions.CorrectEpisode(w,file,args.At("number").ValueKind==JsonValueKind.Number?args.D("number"):null,args.S("caption"),args.B("auto")));break;
            case "selectSub":Edit(w=>LibraryActions.ChooseSub(w.FileById(file),args.I("index")));break;
            case "inspect":{
                var v=Store.Read().Get(id).FileById(file);
                var track=await Playback.Inspect(v,ct);
                Edit(w=>{var f=w.FileById(file);f.Duration=track.Duration;f.Tracks=track.Tracks;});
                return new{duration=track.Duration,tracks=track.Tracks};
            }
            case "search":return await Online.Search(args.S("source"),args.S("query"),args.I("season",1),ct);
            case "match":await Match(id,args.S("source"),args.L("sourceId"),true,args.B("artOnly"),ct);break;
            case "confirm":Edit(w=>{
                if(w.SourceId<=0)throw new InvalidOperationException("请先匹配作品。");
                if(args.L("subjectId")>0&&w.BangumiId!=args.L("subjectId"))throw new InvalidOperationException("作品已重新匹配，请重新核对。");
                w.Confirmed=true;
            });break;
            case "refetch":{
                var w=Store.Read().Get(id);
                if(w.SourceId==0)throw new InvalidOperationException("请先匹配作品。");
                await Match(id,w.Source,w.SourceId,false,false,ct);break;
            }
            case "artSearch":{
                var work=Store.Read().Get(id);string source=args.S("source");
                return await SearchPictures(work,source,args.S("query"),ct);
            }
            case "artMatch":return await ResolveArtwork(id,args.B("explicit"),ct);
            case "artLink":return await SetArtLink(id,args.S("source"),args.L("sourceId"),args.B("remove"),ct);
            case "artwork":return await Artwork(id,args.S("source","library"),args.L("sourceId"),args.I("season",1),args.B("stills"),ct);
            case "backdropQuality":return await InspectBackdrop(id,args.S("ticket"),args.I("index",-1),ct);
            case "selectArtwork":await SelectArtwork(id,args.S("role"),args.S("ticket"),args.I("index",-1),ct,
                args.At("focus").ValueKind==JsonValueKind.Number?args.I("focus",50):null);break;
            case "choosePicture":{
                string role=args.S("role");var w=Store.Read().Get(id);
                int index=args.I("index",-1);
                var p=index<0?w.Pictures.FirstOrDefault(pic=>pic.Role==role):w.Pictures.ElementAtOrDefault(index);
                if(p!=null&&p.Role!=role)throw new ArgumentException("请选择对应的图片。");
                string url=p?.Url??"";
                if(role=="backdrop"&&index<0&&p!=null){
                    var pick=await AutomaticBackdrop(w.Pictures.Where(x=>x.Role==role),Store.ReadSettings().FilterSoftBackdrops,ct);
                    if(pick==null)throw new InvalidOperationException("默认横图中没有合适的图片，已保留当前选择。");
                    url=pick.Url;
                }
                if(ImageCache.Trusted(url))url=await Art.Fetch(role=="backdrop"?ImageCache.FullBackdrop(url):url,ct);
                Edit(work=>{Remember(work,role);LibraryActions.SetImage(work,role,url,index>=0);});break;
            }
            case "settings":Store.Update(db=>{
                var s=db.Settings;
                if(s.BangumiMirror&&new[]{"bangumiSync","bangumiPrivate","bangumiPrompted","confirmPublicWish","pullOnOpen"}
                    .Any(key=>args.At(key).ValueKind!=JsonValueKind.Undefined))
                    throw new InvalidOperationException(BangumiNetwork.Paused);
                if(args.At("bangumiSync").ValueKind==JsonValueKind.True){
                    if(s.BangumiUser==""||!Online.Has("bgm"))throw new InvalidOperationException("请先连接 Bangumi 账户。");
                    s.BangumiSync=true;s.BangumiPrompted=true;
                }else if(args.At("bangumiSync").ValueKind==JsonValueKind.False){
                    StopAutoSync(db);s.BangumiPrompted=true;
                }
                if(args.B("bangumiPrompted")&&s.BangumiUser!=""&&args.S("user")==s.BangumiUser)
                    s.BangumiPrompted=true;
                s.BangumiPrivate=args.B("bangumiPrivate",s.BangumiPrivate);
                s.ConfirmPublicWish=!s.BangumiSync||s.BangumiPrivate||s.BangumiUser==""||
                    args.B("confirmPublicWish",s.ConfirmPublicWish);
                if(s.BangumiPrivate){
                    foreach(var w in db.Works.Where(x=>x.PendingBangumi is {Private:false}))
                        w.PendingBangumi=w.PendingBangumi! with{Private=true};
                }
                s.FetchMetadata=args.B("fetchMetadata",s.FetchMetadata);
                s.KitsuArtwork=args.B("kitsuArtwork",s.KitsuArtwork);
                s.FilterSoftBackdrops=args.B("filterSoftBackdrops",s.FilterSoftBackdrops);
                s.PullOnOpen=args.B("pullOnOpen",s.PullOnOpen);
                s.ScanOnOpen=args.B("scanOnOpen",s.ScanOnOpen);
                s.WatchFolders=args.B("watchFolders",s.WatchFolders);
                s.HideExtras=args.B("hideExtras",s.HideExtras);
                s.ResumePlayback=args.B("resumePlayback",s.ResumePlayback);
                s.TrackOnClose=args.B("trackOnClose",s.TrackOnClose);
                s.AutoWatched=args.B("autoWatched",s.AutoWatched);
                s.AskOnFinish=args.B("askOnFinish",s.AskOnFinish);
                s.SpoilerGuard=args.B("spoilerGuard",s.SpoilerGuard);
                s.FilterPremiereScores=args.B("filterPremiereScores",s.FilterPremiereScores);
                s.RecordSync=args.B("recordSync",s.RecordSync);
                s.AutoBackup=args.B("autoBackup",s.AutoBackup);
                if(!s.AskOnFinish)foreach(var work in db.Works)work.PendingFinish="";
                s.Motion=args.B("motion",s.Motion);
                if(args.S("colorMode") is "system" or "light" or "dark")s.ColorMode=args.S("colorMode");
                if(args.S("homeCoverSize") is "small" or "medium" or "large")s.HomeCoverSize=args.S("homeCoverSize");
                if(args.S("motionStyle") is "soft" or "slow" or "fade")s.MotionStyle=args.S("motionStyle");
                if(args.S("statusPriority") is "watching" or "wish" or "custom")s.StatusPriority=args.S("statusPriority");
                if(args.S("libraryOrder") is "added" or "title" or "year" or "score" or "played" or "mine" or "manual")s.LibraryOrder=args.S("libraryOrder");
                s.ReverseOrder=args.B("reverseOrder",s.ReverseOrder);
                s.HardwareAcceleration=args.B("hardwareAcceleration",s.HardwareAcceleration);
                s.ShowSpotlight=args.B("showSpotlight",s.ShowSpotlight);
                s.AutoRotate=args.B("autoRotate",s.AutoRotate);
                if(args.S("subLanguage") is "sc" or "tc" or "en" or "ja" or "off")s.SubLanguage=args.S("subLanguage");
            });break;
            case "moveInOrder":Store.Update(db=>LibraryActions.MoveInOrder(db,id,args.S("target"),args.B("after")));break;
            case "resetPlayer":Settings(s=>s.Player="");break;
            case "credential":{
                string key=args.S("provider"),token=Media.Text(args.S("token"),4096);
                if(token.Length<8||token.Any(c=>c<'!'||c>'~'))throw new ArgumentException("请粘贴有效的访问令牌，无需 Bearer 前缀。");
                if(key=="bgm"){
                    var user=await Online.Me(token,ct);
                    Online.ReplaceToken(key,token);
                    Store.Update(db=>{
                        var s=db.Settings;
                        if(s.BangumiUser!=user.Username){
                            StopAutoSync(db);s.BangumiPrivate=true;
                        }
                        s.BangumiUser=user.Username;s.BangumiDisplay=user.Display;
                        s.BangumiPrompted=s.BangumiSync;
                    });
                }else if(key=="tmdb"){
                    await Online.VerifyTmdb(token,ct);
                    Online.ReplaceToken(key,token);
                }else throw new ArgumentException("无效的资料源。");
                break;
            }
            case "disconnect":{
                var key=args.S("provider");
                if(key is not ("bgm" or "tmdb"))throw new ArgumentException("无效的资料源。");
                Online.ReplaceToken(key,"");
                if(key=="bgm")Store.Update(db=>{
                    StopAutoSync(db);
                    var s=db.Settings;
                    s.BangumiDisplay="";s.BangumiUser="";s.BangumiPrompted=false;s.BangumiPrivate=true;
                });
                break;
            }
            case "import":return await Journal("","导入收藏",()=>ImportCollection(ct,report),n=>$"新增 {n} 部动漫。");
            case "pull":return await Journal(id,"手动读取",()=>Pull(id,true,ct,args.S("user"),args.L("subjectId")),
                saved=>saved?"已更新本地收藏和进度。":"没有可应用的云端记录。");
            case "cloudVisibility":return await Visibility(id,args.S("user"),args.L("subjectId"),null,ct);
            case "setVisibility":{
                if(!args.B("confirmed")||args.At("private").ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new InvalidOperationException("请确认这条收藏的可见性。");
                return await Journal(id,"更改可见性",()=>Visibility(id,args.S("user"),args.L("subjectId"),args.B("private"),ct),
                    result=>result=="public"?"已核对 · 公开":"已核对 · 仅自己可见");
            }
            case "push":{
                if(!args.B("confirmed"))throw new InvalidOperationException("请先确认提交账户更改。");
                bool? visibility=args.At("private").ValueKind is JsonValueKind.True or JsonValueKind.False?args.B("private"):null;
                var draft=args.At("review");
                (int Status,int Score,string Comment)? expected=null;
                if(draft.ValueKind!=JsonValueKind.Undefined){
                    if(!visibility.HasValue||draft.ValueKind!=JsonValueKind.Object||draft.At("comment").ValueKind!=JsonValueKind.String)
                        throw new InvalidOperationException("请在我的评分中确认提交内容和可见性。");
                    expected=(Media.ValidateStatus(draft.I("status",-1)),Media.ValidateScore(draft.I("score",-1)),Media.Text(draft.S("comment"),380));
                }
                await Journal(id,"手动提交",async()=>{
                    await Push(id,args.B("episodes"),ct,visibility,visibility.HasValue?args.S("user"):null,visibility.HasValue?args.L("subjectId"):null,expected);
                    return true;},
                    _=>args.B("episodes")?"已提交收藏、评分短评和分集进度。":"已提交收藏及评分短评。");break;
            }
            default:throw new ArgumentException("未知操作。");
        }
        return true;
    }
}
