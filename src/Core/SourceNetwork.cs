using System.Diagnostics;
using System.Text.Json;

namespace ATF;

public sealed record SourceCheck(string Source,string Host,string State,string Note,int Status,long Milliseconds);
public sealed partial class Providers
{
    // Fixed, public probes. Never attach stored credentials, library titles, account information or local paths.
    public Task<SourceCheck[]> CheckNetwork(CancellationToken ct)=>Task.WhenAll(
        Probe("Bangumi",Bangumi+"subjects/253",ct),
        Probe("TMDB",Tmdb+"authentication",ct),
        Probe("TVmaze",Maze+"shows/1121",ct),
        Probe("Kitsu",Kitsu+"anime/1",ct));
    async Task<SourceCheck> Probe(string name,string url,CancellationToken ct)
    {
        var target=new Uri(url);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var message=new HttpRequestMessage(HttpMethod.Get,target);
        message.Headers.Accept.Add(new(name=="Kitsu"?"application/vnd.api+json":"application/json"));
        var watch=Stopwatch.StartNew();
        SourceCheck Result(string state,string note,int status=0)=>new(name,target.Host,state,note,status,watch.ElapsedMilliseconds);
        try{
            using var response=await client.SendAsync(message,timeout.Token);
            int code=(int)response.StatusCode;
            if(code==403)return Result("restricted","访问受限",code);
            if(code==429)return Result("busy","请求过多",code);
            if(!response.IsSuccessStatusCode&&!(name=="TMDB"&&code==401))return Result("failed","服务异常",code);
            using var data=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            var json=data.RootElement;
            bool known=name switch{
                "Bangumi"=>json.I("id")==253,
                "TVmaze"=>json.I("id")==1121,
                "Kitsu"=>json.At("data").S("id")=="1"&&json.At("data").S("type")=="anime",
                "TMDB"=>code==401&&json.I("status_code")>0||json.B("success"),
                _=>false
            };
            return known?Result("ok","可访问",code):Result("failed","返回数据异常",code);
        }catch(OperationCanceledException)when(!ct.IsCancellationRequested){return Result("offline","连接超时");}
        catch(HttpRequestException ex){return Result("offline",ex.HttpRequestError switch {
            HttpRequestError.NameResolutionError=>"域名解析失败",HttpRequestError.SecureConnectionError=>"安全连接失败",
            HttpRequestError.ProxyTunnelError=>"代理连接失败",_=>"无法连接"});}
        catch(JsonException){return Result("failed","返回数据异常");}
        catch(IOException){return Result("offline","连接中断");}
    }
}
