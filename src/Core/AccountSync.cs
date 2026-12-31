using System.Text.Json;

namespace ATF;

public sealed record CollectionEntry(Meta Meta,CloudState State);
public sealed partial class Providers
{
    public async Task<Account> Me(string token,CancellationToken ct)
    {
        var me=await Request(Bangumi+"me",ct,token,observe:false);
        if(me.S("username")=="")throw new ProviderException("Bangumi 没有返回用户信息。");
        return new(me.S("username"),me.S("nickname",me.S("username")));
    }
    public async Task VerifyTmdb(string token,CancellationToken ct)
    {
        var o=await Request(Tmdb+"authentication",ct,token,observe:false);
        if(!o.B("success"))throw new ProviderException("TMDB 令牌校验失败。",401);
    }
    static CloudState ReadState(JsonElement o,long subject)
    {
        // Absent numbers must not silently turn a real rating or progress into zero.
        int status=o.I("type"),score=o.I("rate",-1),progress=o.I("ep_status",-1);
        if(status is <1 or >5||score is <0 or >10||progress<0||
            o.At("private").ValueKind is not (JsonValueKind.True or JsonValueKind.False)||
            o.At("comment").ValueKind is not (JsonValueKind.String or JsonValueKind.Null or JsonValueKind.Undefined)||
            o.At("subject_id").ValueKind!=JsonValueKind.Undefined&&o.L("subject_id")!=subject)
            throw new ProviderException("Bangumi 返回的收藏资料不完整或条目不符，已保留本地内容。",409);
        return new(status,score,o.S("comment"),o.B("private"),progress);
    }
    public async Task<List<CollectionEntry>> Collection(string name,int offset,CancellationToken ct)
        =>(await CollectionPage(name,offset,ct)).Entries;
    internal async Task<(List<CollectionEntry> Entries,int Received,int Total)> CollectionPage(string name,int offset,CancellationToken ct)
    {
        var o=await Request(Bangumi+$"users/{Escape(name)}/collections?subject_type=2&limit=50&offset={Math.Max(0,offset)}",ct,Token("bgm"));
        var page=o.At("data");
        if(page.ValueKind!=JsonValueKind.Array)throw new ProviderException("未能读取 Bangumi 收藏列表。",409);
        var result=new List<CollectionEntry>();
        foreach(var e in page.EnumerateArray()){
            var sub=e.At("subject");
            if(sub.ValueKind!=JsonValueKind.Object)continue;
            var m=BgmMeta(sub);
            if(m.Id>0&&m.Title!="")result.Add(new(m,ReadState(e,m.Id)));
        }
        return (result,page.GetArrayLength(),o.I("total",-1));
    }
    async Task<JsonElement?> ReadCollection(long subjectId,string username,CancellationToken ct)
    {
        try{return await Request(Bangumi+$"users/{Escape(username)}/collections/{subjectId}",ct,Token("bgm"));}
        catch(ProviderException ex)when(ex.Status==404){return null;}
    }
    public async Task<CloudState?> Pull(long subjectId,string username,CancellationToken ct)
        =>await ReadCollection(subjectId,username,ct) is {} item?ReadState(item,subjectId):null;
    // Missing fields and network errors are not evidence of either privacy setting.
    async Task<JsonElement?> CheckedCollection(long subject,string user,CancellationToken ct)
    {
        if(await ReadCollection(subject,user,ct) is not {} item)return null;
        if((item.At("subject_id").ValueKind!=JsonValueKind.Undefined&&item.L("subject_id")!=subject)||
            item.At("private").ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new ProviderException("Bangumi 没有返回可核对的收藏可见性。");
        return item;
    }
    internal async Task<bool?> CollectionVisibility(long subject,string user,CancellationToken ct)
        =>(await CheckedCollection(subject,user,ct))?.B("private");
    internal async Task<CloudState?> VerifiedReview(Work draft,string user,CancellationToken ct)
    {
        if(await CheckedCollection(draft.BangumiId!.Value,user,ct) is not {} item)return null;
        var saved=ReadState(item,draft.BangumiId.Value);
        if((saved.Status,saved.Score,saved.Private)!=(draft.Status,draft.Score,draft.Private)||
           saved.Comment.ReplaceLineEndings("\n")!=draft.Comment.ReplaceLineEndings("\n"))return null;
        return saved;
    }
    internal async Task PatchVisibility(long subject,bool isPrivate,Func<bool> current,CancellationToken ct)
    {
        // A visibility change must never send the local status, score, comment, tags or progress.
        await Request(Bangumi+"users/-/collections/"+subject,ct,Token("bgm"),
            new{@private=isPrivate},HttpMethod.Patch,stillCurrent:current);
    }
    public async Task<Dictionary<long,int>> EpisodeState(long subjectId,CancellationToken ct)
    {
        var result=new Dictionary<long,int>();
        await foreach(var item in EpisodeRows(subjectId,true,ct)){
            var type=item.I("type",-1);
            if(type is >=0 and <=3)result.Add(item.At("episode").L("id"),type);
        }
        return result;
    }
    public async Task Push(Work w,bool episodes,CancellationToken ct,Func<bool>? stillCurrent=null)
    {
        if(!w.Confirmed||w.BangumiId==null||w.Kind!=Media.Anime)throw new InvalidOperationException("提交前请先确认 Bangumi 条目。");
        if(w.Private&&episodes)throw new InvalidOperationException("私密收藏不会提交单集动态，请取消勾选分集。");
        var body=new{type=Media.ValidateStatus(w.Status),rate=Media.ValidateScore(w.Score),comment=Media.Text(w.Comment,380),@private=w.Private};
        var token=Token("bgm");
        var url=Bangumi+"users/-/collections/"+w.BangumiId;
        var changes=episodes?EpisodeChanges(w):new Dictionary<long,int>();
        await Request(url,ct,token,body,stillCurrent:stillCurrent);
        foreach(var group in changes.GroupBy(kv=>kv.Value))
            foreach(var ids in group.Select(x=>x.Key).Chunk(50))
                await Request(url+"/episodes",ct,token,new {episode_id=ids,type=group.Key},HttpMethod.Patch,stillCurrent:stillCurrent);
    }
    // Only one-to-one episode mappings are safe in either direction.
    static Dictionary<decimal,long> EpisodeIds(Work w)
    {
        var valid=w.Episodes.Where(e=>e.Id>0).ToList();
        var repeated=valid.GroupBy(e=>e.Id).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        return valid.GroupBy(e=>e.Number).Where(g=>g.Count()==1&&!repeated.Contains(g.First().Id))
            .ToDictionary(g=>g.Key,g=>g.First().Id);
    }
    public static Dictionary<long,int> EpisodeChanges(Work w)
    {
        var changes=new Dictionary<long,int>();
        if(w.Source!="bgm"||w.SourceId!=w.BangumiId)return changes;
        var ids=EpisodeIds(w);
        foreach(var v in w.Files.Where(v=>v.ProgressDirty)){
            if(v.Number is not {} number||!ids.TryGetValue(number,out var id))continue;
            var status=v.Watched?2:0;
            if(changes.TryGetValue(id,out var existing)&&existing!=status)
                throw new InvalidOperationException("同集的多个版本观看状态不一致，请先检查。");
            changes[id]=status;
        }
        return changes;
    }
    public static bool ApplyCloud(Work w,CloudState state,string user,Dictionary<long,int>? episodeState=null,bool force=false,bool trustedMatch=false)
    {
        if(w.Status==0&&!force)return false;
        bool keepReview=!force&&trustedMatch&&w.Dirty&&w.ReviewOnly;
        if(!w.Confirmed&&!trustedMatch||w.BangumiId==null||(!force&&(w.Dirty&&!keepReview||w.PendingBangumi!=null||w.Account!=""&&w.Account!=user)))return false;
        w.PendingBangumi=null;
        if(!keepReview){
            w.Score=state.Score;w.Comment=state.Comment;w.Private=state.Private;
            w.Dirty=false;w.ReviewOnly=false;
        }
        Viewing.StatusChanging(w,state.Status);
        w.Status=state.Status;w.Account=user;w.CloudProgress=state.Progress;w.LastSync=DateTimeOffset.UtcNow;
        if(episodeState!=null&&w.Source=="bgm"&&w.SourceId==w.BangumiId){
            var ids=EpisodeIds(w);
            foreach(var f in w.Files.Where(f=>!f.ProgressDirty||force)){
                if(f.Number is {} number&&ids.TryGetValue(number,out var id)&&episodeState.TryGetValue(id,out var status)){
                    f.Watched=status==2;f.ProgressDirty=false;
                }
            }
        }
        return true;
    }
}
