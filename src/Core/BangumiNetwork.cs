using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace ATF;

// One selection per local profile. Never turn a failed official request into an automatic retry
// on another host. A switch cancels in-flight Bangumi work, including queued authenticated calls.
internal sealed class BangumiNetwork
{
    internal const string Paused="镜像网站仅提供公开资料。请在「设置 → 网络设置」切换到 Bangumi 官方网站。";
    internal const string MirrorApi="api.agm.lat", MirrorCovers="lain.agm.lat";
    internal sealed record Selection(bool Mirror,CancellationToken Changed);
    CancellationTokenSource lifetime=new();
    volatile Selection current;
    internal Selection Current=>current;
    internal BangumiNetwork()=>current=new(false,lifetime.Token);
    internal void Select(bool mirror)
    {
        if(current.Mirror==mirror)return;
        var previous=lifetime;
        lifetime=new();
        current=new(mirror,lifetime.Token);
        previous.Cancel();
        previous.Dispose();
    }
    // A typed search below is the only permitted POST. URLs are built by ATF, not supplied by the view.
    static readonly Regex PublicGet=new(@"\A(?:/calendar|/v0/subjects/[1-9][0-9]*(?:/subjects)?|/v0/subjects\?type=2&year=[0-9]{4}(?:&month=(?:[1-9]|1[0-2]))?&limit=100&offset=[0-9]+&sort=date|/v0/episodes\?subject_id=[1-9][0-9]*&type=0&limit=100&offset=[0-9]+)\z");
    static readonly Regex PublicSearch=new(@"\A/v0/search/subjects\?limit=(?:12|25)(?:&offset=[0-9]+)?\z");
    static readonly Regex PublicCover=new(@"\A/(?:r/[0-9]{1,4}/)?pic/cover/[a-z]/[0-9a-f]{2}/[0-9a-f]{2}/[0-9]+(?:_[a-zA-Z0-9_-]+)?\.(?:jpg|jpeg|png|webp|avif)(?:\?[0-9]+)?\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    static bool Safe(Uri url)=>url.Scheme=="https"&&url.IsDefaultPort&&url.UserInfo==""&&url.Fragment=="";
    internal static Uri PublicApi(Uri url,bool search)
    {
        if(!Safe(url)||url.Host!="api.bgm.tv"||!(search?PublicSearch:PublicGet).IsMatch(url.PathAndQuery))
            throw new ProviderException(Paused);
        return new Uri("https://"+MirrorApi+url.PathAndQuery);
    }
    // Store the original public cover identity. The mirror is selected only at download time.
    internal static string Cover(string value)
    {
        if(!Uri.TryCreate(value,UriKind.Absolute,out var url)||url.Host!=MirrorCovers)return value;
        return Safe(url)&&PublicCover.IsMatch(url.PathAndQuery)?"https://lain.bgm.tv"+url.PathAndQuery:"";
    }
    internal static Uri MirrorImage(Uri url)
    {
        if(!Safe(url)||url.Host!="lain.bgm.tv"||!PublicCover.IsMatch(url.PathAndQuery))
            throw new InvalidDataException("镜像站仅可读取公开封面。");
        return new Uri("https://"+MirrorCovers+url.PathAndQuery);
    }
    internal static bool TimedOut(Exception? failure)
    {
        for(var e=failure;e!=null;e=e.InnerException)
            if(e is TimeoutException or SocketException{SocketErrorCode:SocketError.TimedOut})return true;
        return false;
    }
    internal static bool Reset(HttpRequestException error)
    {
        // Some networks close the socket before a timeout is possible. An HTTP status,
        // invalid certificate or caller cancellation alone must never suggest a switch.
        if(error.StatusCode!=null)return false;
        for(Exception? e=error;e!=null;e=e.InnerException)
            if(e is SocketException{SocketErrorCode:SocketError.ConnectionReset})return true;
        return false;
    }
}

public enum BangumiInterruption { Timeout,Reset }
public sealed partial class Providers
{
    internal BangumiNetwork Network {get;}=new();
    public bool UsingMirror=>Network.Current.Mirror;
    public event Action<BangumiInterruption>? BangumiInterrupted;
    void NotifyInterruption(BangumiNetwork.Selection? route,BangumiInterruption reason)
    {
        if(route is {Mirror:false}&&!route.Changed.IsCancellationRequested)BangumiInterrupted?.Invoke(reason);
    }
}

public sealed partial class Catalog
{
    readonly object networkLock=new();
    void SetNetwork(string mode,bool confirmed)
    {
        if(mode is not ("official" or "mirror")||mode=="mirror"&&!confirmed)
            throw new ArgumentException("请确认是否切换至第三方镜像网站。");
        lock(networkLock){
            bool mirror=mode=="mirror";
            Store.Update(db=>db.Settings.BangumiMirror=mirror);
            Online.Network.Select(mirror);
        }
    }
}
