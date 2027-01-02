namespace ATF;

// The UI sees status and timestamps only. Verifying a saved session never writes to the remote account.
public sealed record ConnectionState(string State,bool Saved,DateTimeOffset? CheckedAt,string Message)
{
    public bool Usable=>Saved && State is not ("expired" or "unreadable" or "changed" or "paused");
}
public sealed partial class Providers
{
    readonly object statusLock=new();
    readonly Dictionary<string,ConnectionState> status=new();
    readonly Dictionary<string,long> seen=new();
    long sequence;
    public ConnectionState Connection(string key)
    {
        if(key is not ("tmdb" or "bgm"))throw new ArgumentException("无效的资料源。");
        lock(statusLock){
            if(key=="bgm"&&UsingMirror)return new("paused",secrets.Present(key),null,BangumiNetwork.Paused);
            if(status.TryGetValue(key,out var c))return c;
            if(secrets.Get(key)!="")return new("pending",true,null,"已保存，等待验证");
            if(secrets.Present(key))return new("unreadable",true,null,"当前 Windows 用户无法读取令牌，请重新连接。");
            return new("none",false,null,"未连接");
        }
    }
    public object Connections()=>new {bgm=Connection("bgm"),tmdb=Connection("tmdb")};
    public void ReplaceToken(string key,string token)
    {
        lock(statusLock){
            if(key=="bgm"&&UsingMirror)throw new ProviderException(BangumiNetwork.Paused);
            secrets.Set(key,token);
            seen[key]=Interlocked.Increment(ref sequence);
            if(string.IsNullOrEmpty(token))status.Remove(key);
            else status[key]=new("active",true,DateTimeOffset.UtcNow,"验证通过");
        }
    }
    void Report(string key,string token,long version,string kind,string message)
    {
        if(key==""||token=="")return;
        lock(statusLock){
            // A late response for a replaced credential must never sign out a newer session.
            if(seen.GetValueOrDefault(key)>version||secrets.Get(key)!=token)return;
            seen[key]=version;
            if(kind=="offline"&&status.TryGetValue(key,out var prev)&&!prev.Usable)return;
            status[key]=new(kind,true,DateTimeOffset.UtcNow,message);
        }
    }
    void ResponseStatus(string key,string token,long version,int code)
    {
        if(token=="")return;
        if(code==401)Report(key,token,version,"expired","访问令牌已失效，请重新连接。");
        else if(code==403)Report(key,token,version,"restricted","服务拒绝访问，请检查权限或网络后重试。");
        else if(code==429)Report(key,token,version,"offline","请求过于频繁，稍后重试。已保留令牌。");
        else if(code==0||code>=500)Report(key,token,version,"offline","暂时无法连接，已保留令牌。");
        else if(code>=200&&code<300)Report(key,token,version,"active","验证通过");
    }
    public async Task<Account?> CheckSession(string key,string expectedUser,CancellationToken ct)
    {
        if(key is not ("bgm" or "tmdb"))throw new ArgumentException("无效的资料源。");
        if(key=="bgm"&&UsingMirror)return null;
        var token=secrets.Get(key);
        if(token==""){
            lock(statusLock){
                if(secrets.Get(key)==""&&status.TryGetValue(key,out var last)&&last.Saved)
                    status[key]=new("unreadable",true,DateTimeOffset.UtcNow,"无法读取已保存的令牌，请重新连接。");
            }
            return null;
        }
        long version=Interlocked.Increment(ref sequence);
        try{
            if(key=="tmdb"){await VerifyTmdb(token,ct);ResponseStatus(key,token,version,200);return null;}
            var me=await Me(token,ct);
            if(expectedUser.Length>0&&!string.Equals(me.Username,expectedUser,StringComparison.OrdinalIgnoreCase)){
                Report(key,token,version,"changed","账号与片库不一致，请重新连接后核对收藏。");
                return null;
            }
            ResponseStatus(key,token,version,200);
            return me;
        }catch(ProviderException ex){
            ResponseStatus(key,token,version,ex.Status);
            return null;
        }
    }
}
public sealed partial class Catalog
{
    public async Task<object> VerifyConnections(string only,CancellationToken ct)
    {
        if(only is not ("" or "bgm" or "tmdb"))throw new ArgumentException("无效的资料源。");
        var current=Store.Read().Settings.BangumiUser;
        async Task Verify(string key)
        {
            var me=await Online.CheckSession(key,current,ct);
            if(me==null||!Online.Has("bgm"))return;
            Store.Update(db=>{
                if(db.Settings.BangumiMirror||db.Settings.BangumiUser!=current)return;
                if(current!=me.Username)db.Settings.ConfirmPublicWish=true;
                db.Settings.BangumiUser=me.Username;db.Settings.BangumiDisplay=me.Display;
            });
        }
        await Task.WhenAll(new[]{"bgm","tmdb"}.Where(k=>only==""||k==only).Select(Verify));
        return Online.Connections();
    }
}
