namespace ATF;

// Persistent intent. The revision prevents an old response from acknowledging a later edit.
// A zero subject is bound only after a unique match or explicit confirmation.
public sealed record BangumiChange(string Revision,string User,long Subject,int Status,bool CreateOnly,bool Private);
public sealed record BangumiReport(int Synced,int Written,int Pending,string[] Messages);

public sealed partial class Providers
{
    // Pin the credential for the batch without exposing it to the catalog or the UI.
    internal async Task<Func<bool>> BangumiSession(string user,CancellationToken ct)
    {
        var credential=Token("bgm");
        var account=await CheckSession("bgm",user,ct);
        bool Current()=>Has("bgm")&&secrets.Get("bgm")==credential;
        if(account==null||!Current()||!string.Equals(account.Username,user,StringComparison.OrdinalIgnoreCase))
            throw new ProviderException("未能验证当前 Bangumi 账号，已保留本地进度。请在设置中检查连接。",401);
        return Current;
    }
    // Never send rate, comment, tags, episode data, local paths or empty review fields.
    internal async Task<CloudState> WriteStatus(long id,string user,int status,bool isPrivate,bool create,
        Func<bool> stillCurrent,CancellationToken ct)
    {
        var token=Token("bgm");
        var payload=new Dictionary<string,object>{{"type",Media.ValidateStatus(status)}};
        // Do not make a private collection public even if the setting is changed later.
        if(isPrivate||create)payload["private"]=isPrivate;
        await Request(Bangumi+"users/-/collections/"+id,ct,token,payload,create?HttpMethod.Post:HttpMethod.Patch,
            stillCurrent:stillCurrent);
        var saved=await Request(Bangumi+$"users/{Escape(user)}/collections/{id}",ct,token);
        if(saved.I("type")!=status||isPrivate&&!saved.B("private"))
            throw new ProviderException("Bangumi 尚未确认收藏状态或私密设置，已保留本地更改。",409);
        return ReadState(saved,id);
    }
}

public sealed partial class Catalog
{
    readonly SemaphoreSlim bangumiGate=new(1,1);

    static void QueueNewAnime(Library db,Work w)
    {
        // A release or a new episode of an existing work must never reset the user's progress.
        if(w.Status!=1||w.Account!=""||w.LastSync!=null||w.Dirty||w.PendingBangumi!=null||w.LastPlay!=null)return;
        QueueStatus(db,w,true);
    }
    static bool QueueStatus(Library db,Work w,bool createOnly)
    {
        var s=db.Settings;
        if(s.BangumiMirror){
            // A mirror wish is local even if its first file arrives after switching back.
            // Leave unrelated pending writes and disposable scan placeholders alone.
            if(w.Kind==Media.Anime&&w.PendingBangumi?.Status!=w.Status){
                w.PendingBangumi=null;
                if(w.Manual||w.Confirmed||!createOnly){w.Dirty=true;w.ReviewOnly=false;}
            }
            return false;
        }
        if(w.Status==0||!s.BangumiSync||s.BangumiUser==""||w.Kind!=Media.Anime||
           w.Source is not ("" or "bgm")||w.Account!=""&&w.Account!=s.BangumiUser||
           w.PendingBangumi is {} old&&old.User!=s.BangumiUser)return false;
        // Local drafts do not set visibility. Existing private collections are
        // protected separately by checking the remote state before writing.
        w.PendingBangumi=new(Media.Id(),s.BangumiUser,w.BangumiId??0,w.Status,createOnly,
            s.BangumiPrivate||w.PendingBangumi?.Private==true);
        return true;
    }
    public static void SetStatus(Library db,Work w,int status,bool createOnly=false)
    {
        status=Media.ValidateLocalStatus(status);
        if(status==0){
            Viewing.StatusChanging(w,0);
            w.Status=0;
            w.PendingBangumi=null;
            return;
        }
        if(w.Status==status)return;
        Viewing.StatusChanging(w,status);
        w.Status=status;
        if(!QueueStatus(db,w,createOnly)&&(!createOnly||db.Settings.BangumiMirror&&w.Kind==Media.Anime)){
            w.Dirty=true;w.ReviewOnly=false;
        }
    }
    static void ChangeWatched(Library db,Work w,Video file,bool watched)
    {
        var before=w.Status;var dirty=w.Dirty;
        LibraryActions.Watched(w,file,watched);
        if(!watched||w.Status==2)w.PendingFinish="";
        if(before!=w.Status){
            if(QueueStatus(db,w,false))w.Dirty=dirty;
            else w.ReviewOnly=false;
        }
    }
    // Opting out belongs to the account shown in the single-title confirmation.
    // Commit it alongside the new wish, never on opening or cancelling a dialog.
    static void RememberPublicWishChoice(Settings settings,string account)
    {
        if(!settings.BangumiMirror&&account!=""&&account==settings.BangumiUser&&settings.BangumiSync&&!settings.BangumiPrivate)
            settings.ConfirmPublicWish=false;
    }
    static void StopAutoSync(Library db)
    {
        db.Settings.BangumiSync=false;
        db.Settings.ConfirmPublicWish=true;
        foreach(var w in db.Works.Where(x=>x.PendingBangumi!=null)){
            if(!w.PendingBangumi!.CreateOnly){w.Dirty=true;w.ReviewOnly=false;}
            w.PendingBangumi=null;
        }
    }
    static bool SafeLink(Work w)
    {
        if(w.Kind!=Media.Anime||w.Source!="bgm"||w.BangumiId is not >0||w.BangumiId!=w.SourceId)return false;
        if(w.Confirmed)return true;
        if(w.Files.Any(v=>v.Number>50&&w.Season<=1||w.Total>0&&v.Number>w.Total))return false;
        return w.BangumiMatched||w.LastSync!=null||AnimeIndex.Exact(w)?.Id==w.BangumiId;
    }
    static bool Eligible(Work w,string user,bool automatic)
    {
        if(w.Status==0)return false;
        if(w.Account!=""&&w.Account!=user)return false;
        if(w.PendingBangumi is {} q){
            if(!automatic||q.User!=user||q.Status!=w.Status||q.Subject!=0&&q.Subject!=w.BangumiId)return false;
            if(q.CreateOnly&&!w.Manual&&!w.Files.Any(f=>!f.Missing))return false;
        }else if(w.Dirty&&!(automatic&&w.ReviewOnly))return false;
        return (automatic||w.Confirmed)&&SafeLink(w);
    }
    static bool SameTarget(Library db,Work prior,string user,bool automatic)
    {
        var s=db.Settings;
        var live=db.Works.Find(x=>x.Id==prior.Id);
        return !s.BangumiMirror&&s.BangumiUser==user&&s.BangumiSync==automatic&&(automatic||s.PullOnOpen)&&
            live!=null&&live.BangumiId==prior.BangumiId&&live.Account==prior.Account&&live.Status==prior.Status&&
            live.PendingBangumi==prior.PendingBangumi&&Eligible(live,user,automatic);
    }

    // Shared by startup, scan completion, "sync now" and an immediate single-item flush.
    public async Task<BangumiReport> SyncBangumi(string only,IProgress<ProgressEvent>? progress,CancellationToken ct)
    {
        await bangumiGate.WaitAsync(ct);
        try{
            var db=Store.Read();var s=db.Settings;var user=s.BangumiUser;
            if(s.BangumiMirror||Online.UsingMirror)return new(0,0,0,Array.Empty<string>());
            bool automatic=s.BangumiSync;
            var notes=new HashSet<string>();
            int synced=0,written=0;
            bool failed=false;
            BangumiReport Done(){
                int pending=Store.Read().Works.Count(x=>x.PendingBangumi?.User==user&&(only==""||x.Id==only));
                if(user!=""&&s.RecordSync&&(automatic||s.PullOnOpen&&only=="")&&(only==""||notes.Count>0))
                    LogSync(only,automatic?"自动同步":"读取进度",failed?"failed":pending>0||notes.Count>0?"pending":"ok",
                        $"同步 {synced} 部 · 提交 {written} 部 · 待同步 {pending} 部"+(notes.Count==0?"":"。"+notes.First()));
                return new(synced,written,pending,notes.Take(3).ToArray());
            }
            if(user==""||!automatic&&(!s.PullOnOpen||only!=""))return Done();
            var candidates=db.Works.Where(w=>only==""||w.Id==only&&w.PendingBangumi!=null)
                .Where(w=>Eligible(w,user,automatic)).OrderByDescending(w=>w.PendingBangumi!=null).ToList();
            if(db.Works.Any(w=>(only==""||w.Id==only)&&w.PendingBangumi?.User==user&&!Eligible(w,user,automatic)))
                notes.Add("有动漫需匹配或核对 Bangumi 条目，已保留本地状态。");
            if(candidates.Count==0)return Done();
            if(!Online.Has("bgm")){failed=true;notes.Add("请重新连接 Bangumi，待同步更改已保留。");return Done();}
            Func<bool> session;
            try{session=await Online.BangumiSession(user,ct);}
            catch(ProviderException ex){failed=true;notes.Add(ex.Message);return Done();}
            int i=0;
            foreach(var w in candidates){
                ct.ThrowIfCancellationRequested();
                if(!session())break;
                progress?.Report(new(automatic?"sync":"cloud",++i,candidates.Count,w.Title));
                if(!SameTarget(Store.Read(),w,user,automatic))continue;
                var pending=w.PendingBangumi;
                var subject=w.BangumiId!.Value;
                try{
                    var remote=await Online.Pull(subject,user,ct);
                    var before=remote?.Status;
                    bool sent=false;
                    // A newly downloaded work already on Bangumi inherits its cloud collection.
                    if(pending!=null&&(remote==null||!pending.CreateOnly&&
                       (remote.Status!=pending.Status||(s.BangumiPrivate||pending.Private)&&!remote.Private))){
                        bool privacy=s.BangumiPrivate||pending.Private||remote?.Private==true;
                        bool Current(){
                            var now=Store.Read();
                            return session()&&SameTarget(now,w,user,true)&&(!now.Settings.BangumiPrivate||privacy);
                        }
                        remote=await Online.WriteStatus(subject,user,pending.Status,privacy,remote==null,Current,ct);
                        written++;sent=true;
                    }
                    // An absent collection is never re-created just by opening the app.
                    if(remote==null)continue;
                    Dictionary<long,int>? episodes=null;
                    if(only==""&&w.Files.Count>0&&w.Episodes.Any(e=>e.Id>0)){
                        try{episodes=await Online.EpisodeState(subject,ct);}
                        catch(ProviderException ex)when(ex.Status is 404 or 400){
                            notes.Add("部分单集记录暂不可用，已保留本地分集标记。");
                        }
                    }
                    if(!session())break;
                    if(Store.Change(current=>{
                        if(!SameTarget(current,w,user,automatic))return false;
                        var live=current.Get(w.Id);
                        if(episodes!=null&&!SameProgress(w,live))episodes=null;
                        live.PendingBangumi=null;
                        // Acknowledging a status must not discard an independent review draft.
                        if(pending!=null&&live.Dirty)live.ReviewOnly=true;
                        if(!Providers.ApplyCloud(live,remote,user,episodes,trustedMatch:automatic))return false;
                        if(sent||pending!=null||w.Status!=live.Status||w.CloudProgress!=live.CloudProgress){
                            string from=sent?(before.HasValue?StatusText(before.Value):"未收藏"):StatusText(w.Status);
                            string to=StatusText(live.Status);
                            var note=from==to?"已核对 · "+to:from+" → "+to;
                            RecordSync(current,sent?"提交状态":"读取状态","ok",
                                note+(remote.Private?" · 仅自己可见":" · 公开")+(episodes!=null?$" · 云端 {remote.Progress} 集":""),live);
                        }
                        return true;
                    }))synced++;
                }catch(ProviderException ex){
                    failed=true;
                    LogSync(w.Id,"同步失败","failed",Failure(ex));
                    notes.Add(ex.Message);
                    if(ex.Status is 0 or 401 or 403 or 429 or >=500)break;
                }catch(ArgumentException){notes.Add("有条目的云端记录格式异常，已保留本地进度。");}
            }
            return Done();
        }catch(OperationCanceledException ex){
            LogSync(only,"同步中止","skipped",Failure(ex));throw;
        }finally{bangumiGate.Release();}
    }
}
