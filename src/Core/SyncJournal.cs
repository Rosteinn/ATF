namespace ATF;

public sealed record SyncEntry(DateTimeOffset At,string Action,string State,string Note,string Title="",string WorkId="",long? Subject=null);

public sealed partial class Catalog
{
    const int LogLimit=200;
    static readonly string[] States={"","待看","已看完","正在看","搁置","弃看"};
    static string StatusText(int n)=>n is >=1 and <=5?States[n]:"未知状态";
    // Only operation names, catalog titles, status transitions and fixed diagnostics.
    // Do not persist API payloads, HTTP details, account identifiers or reviews here.
    static void RecordSync(Library db,string action,string state,string note,Work? w=null)
    {
        if(!db.Settings.RecordSync)return;
        db.SyncLog.Insert(0,new(DateTimeOffset.UtcNow,action,state,note,w?.Title??"",w?.Id??"",w?.BangumiId));
        if(db.SyncLog.Count>LogLimit)db.SyncLog.RemoveRange(LogLimit,db.SyncLog.Count-LogLimit);
    }
    void LogSync(string id,string action,string state,string note)
        =>Store.Update(db=>RecordSync(db,action,state,note,db.Works.Find(w=>id!=""&&w.Id==id)));
    static string Failure(Exception e)=>e switch{
        OperationCanceledException=>"已取消，已完成的操作仍保留。",
        ProviderException {Status:401 or 403}=>"请检查 Bangumi 账户连接和权限。",
        ProviderException {Status:429}=>"访问过于频繁，请稍后再试。",
        ProviderException {Status:409}=>"条目或账户已更改，请先核对状态。",
        ProviderException {Status:404}=>"未找到对应条目或收藏。",
        ProviderException=>"服务暂时不可用，请检查网络后重试。",
        _=>"操作未完成，请检查条目和同步设置。"
    };
    async Task<T> Journal<T>(string id,string action,Func<Task<T>> run,Func<T,string> describe)
    {
        try{
            var result=await run();
            LogSync(id,action,result is false?"skipped":"ok",describe(result));
            return result;
        }catch(Exception e)when(e is ProviderException or OperationCanceledException or InvalidOperationException or ArgumentException){
            LogSync(id,action,e is OperationCanceledException?"skipped":"failed",Failure(e));
            throw;
        }
    }
}
