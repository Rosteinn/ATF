using System.Diagnostics;
using System.Text.Json;

namespace ATF;

public sealed record SourceCheck(string Source,string Host,string State,string Note,int Status,long Milliseconds,int Attempts=1);
public sealed record NetworkSite(string Key,string Group,string Source,string Host,string Purpose);

public sealed partial class Providers
{
    // This is also the network dialog's offline inventory. The bridge accepts only a key,
    // never a URL, a user-provided path or a selection meaning "all".
    public static IReadOnlyList<NetworkSite> NetworkSites {get;}=Array.AsReadOnly(new NetworkSite[]{
        new("bgm","Bangumi","Bangumi 接口","api.bgm.tv","发现新番、搜索、日历、同系列，以及授权后的收藏和进度同步。"),
        new("bgm-art","Bangumi","番剧封面","lain.bgm.tv","显示新番、搜索结果和作品详情里的图片。"),
        new("bgm-web","Bangumi","Bangumi 官网","bgm.tv","在浏览器中打开作品条目或查找番剧。"),
        new("bgm-login","Bangumi","账户授权页","next.bgm.tv","在浏览器中获取个人访问令牌。"),
        new("mirror","镜像","第三方镜像接口",BangumiNetwork.MirrorApi,"浏览新番、搜索动画、查看日历和同系列，仅限公开资料。"),
        new("mirror-art","镜像","镜像封面",BangumiNetwork.MirrorCovers,"在镜像模式下加载公开的番剧封面。"),
        new("tmdb","影视资料","TMDB 接口","api.themoviedb.org","匹配电影和剧集，查询分季资料与图片。使用时需配置令牌。"),
        new("tmdb-art","影视资料","TMDB 图片","image.tmdb.org","加载电影和剧集的海报、横图与标题图。"),
        new("tmdb-web","影视资料","TMDB 官网","www.themoviedb.org","在浏览器中打开作品页或申请 API 读取令牌。"),
        new("maze","影视资料","TVmaze 接口","api.tvmaze.com","查询剧集和分集信息，补充缺少的图片。"),
        new("maze-art","影视资料","TVmaze 图片","static.tvmaze.com","加载 TVmaze 的海报、横图和分集剧照。"),
        new("maze-art-alt","影视资料","TVmaze 备用图片","static2.tvmaze.com","仅加载图片地址指向此域名的剧照或海报。"),
        new("maze-web","影视资料","TVmaze 官网","www.tvmaze.com","在浏览器中打开剧集详情页。"),
        new("kitsu","影视资料","Kitsu 接口与官网","kitsu.app","查询动画条目及配图，也可在浏览器中打开网站。"),
        new("kitsu-art","影视资料","Kitsu 图片","media.kitsu.app","加载 Kitsu 提供的分季横图和封面。"),
        new("nyaa","资源搜索","Nyaa","nyaa.si","在浏览器中用所选片名搜索资源。"),
        new("dmhy","资源搜索","动漫花园","share.dmhy.org","在浏览器中用所选片名搜索中文资源。"),
        new("github-api","软件更新","GitHub 版本接口","api.github.com","获取 ATF 最新正式版的版本号、文件信息和摘要。"),
        new("github","软件更新","GitHub 项目与发布页","github.com","查看项目和数据来源，获取安装包与校验清单的下载地址。"),
        new("github-assets","软件更新","GitHub 发布文件","release-assets.githubusercontent.com","按发布页给出的地址下载安装包或校验清单。"),
        new("github-objects","软件更新","GitHub 文件存储","objects.githubusercontent.com","仅在 GitHub 将下载指向此域名时使用。"),
        new("github-legacy","软件更新","GitHub 备用下载","github-releases.githubusercontent.com","兼容 GitHub 提供的其他发布文件地址。"),
        new("cc","其他","知识共享许可","creativecommons.org","在浏览器中查看番剧索引和 TVmaze 数据的授权条款。"),
        new("webview","其他","Microsoft WebView2","developer.microsoft.com","安装时缺少界面运行环境，可手动打开下载页。")
    });

    // The UI only queues keys from the open group. A retry stays on the same host
    // and is limited to these read-only checks, never account or collection requests.
    public async Task<SourceCheck> CheckNetwork(string key,CancellationToken ct,IProgress<ProgressEvent>? progress=null)
    {
        var site=NetworkSites.FirstOrDefault(s=>s.Key==key)??throw new ArgumentException("请选择一个要检测的网站。");
        var first=await ProbeSite(site,ct);
        ct.ThrowIfCancellationRequested();
        if(first.State is not ("offline" or "failed"))return first;
        progress?.Report(new("retry",2,2,site.Host));
        await Task.Delay(600,ct);
        var next=await ProbeSite(site,ct);
        ct.ThrowIfCancellationRequested();
        return next with{Attempts=2};
    }

    async Task<SourceCheck> ProbeSite(NetworkSite site,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string key=site.Key;
        string? path=key switch{
            "bgm" or "mirror"=>"/v0/subjects/253",
            "tmdb"=>"/3/authentication",
            "maze"=>"/shows/1121",
            "kitsu"=>"/api/edge/anime/1",
            _=>null
        };
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var message=new HttpRequestMessage(path==null?HttpMethod.Head:HttpMethod.Get,
            "https://"+site.Host+(path??"/"));
        if(path!=null)message.Headers.Accept.Add(new(key=="kitsu"?"application/vnd.api+json":"application/json"));
        var watch=Stopwatch.StartNew();
        SourceCheck Result(string state,string note,int status=0)=>new(site.Source,site.Host,state,note,status,watch.ElapsedMilliseconds);
        try{
            using var response=await client.SendAsync(message,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            ct.ThrowIfCancellationRequested();
            int code=(int)response.StatusCode;
            if(code==429)return Result("busy","请求过多",code);
            if(code==408)return Result("offline","连接超时",code);
            if(code>=500)return Result("failed","服务异常",code);
            if(path==null){
                // CDNs often reject the root or HEAD. A reply confirms the connection only.
                return Result("responded",code is >=300 and <400?"已响应，未跳转":"已响应",code);
            }
            if(code==403)return Result("restricted","访问受限",code);
            if(!response.IsSuccessStatusCode&&!(key=="tmdb"&&code==401))return Result("failed","服务异常",code);
            await response.Content.LoadIntoBufferAsync(512*1024,timeout.Token);
            using var data=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            var json=data.RootElement;
            bool known=key switch{
                "bgm" or "mirror"=>json.I("id")==253,
                "maze"=>json.I("id")==1121,
                "kitsu"=>json.At("data").S("id")=="1"&&json.At("data").S("type")=="anime",
                "tmdb"=>code==401&&json.I("status_code")>0||json.B("success"),
                _=>false
            };
            return known?Result("ok",code==401?"可达，需授权":"可访问",code):Result("failed","返回数据异常",code);
        }catch(Exception e)when(!ct.IsCancellationRequested&&(e is OperationCanceledException||BangumiNetwork.TimedOut(e))){
            return Result("offline","连接超时");
        }
        catch(HttpRequestException ex){
            ct.ThrowIfCancellationRequested();
            if(BangumiNetwork.Reset(ex))return Result("offline","连接中断");
            return Result("offline",ex.HttpRequestError switch {
                HttpRequestError.NameResolutionError=>"域名解析失败",HttpRequestError.SecureConnectionError=>"安全连接失败",
                HttpRequestError.ProxyTunnelError=>"代理连接失败",_=>"无法连接"});
        }
        catch(JsonException){return Result("failed","返回数据异常");}
        catch(IOException){ct.ThrowIfCancellationRequested();return Result("offline","连接中断");}
    }
}
