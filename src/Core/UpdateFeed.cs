using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ATF;

// Neither the web UI, local preferences nor release notes can choose a download URL.
// GitHub and the publisher of the public ATF repo are the trust boundary.
internal sealed class UpdateFeed : IDisposable
{
    const string Project="https://github.com/Rosteinn/ATF/releases/";
    const string Latest="https://api.github.com/repos/Rosteinn/ATF/releases/latest";
    const string Sums="SHA256SUMS.txt";
    const long Publisher=370238805;
    const long MaxSetup=512L*1024*1024;
    const int MaxSums=32*1024;
    readonly HttpClient client;

    internal sealed record Asset(string Url,long Size,string Sha256);
    internal sealed record Release(string Version,Asset Setup,Asset Checksums)
    {
        public string FileName=>InstallerName(Version);
    }

    internal UpdateFeed(HttpMessageHandler? transport)
    {
        client=new HttpClient(transport??new HttpClientHandler{
            AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false
        }){Timeout=TimeSpan.FromSeconds(30)};
        client.DefaultRequestHeaders.UserAgent.ParseAdd(BuildInfo.UserAgent);
    }

    internal static string InstallerName(string version)=>$"ATF-v{version}-Setup-x64.exe";
    internal static Version ParseVersion(string value)
    {
        if(value==null||!Regex.IsMatch(value,@"\A(?:0|[1-9]\d{0,3})(?:\.(?:0|[1-9]\d{0,3})){1,2}\z",RegexOptions.CultureInvariant)
            ||!Version.TryParse(value,out var v))
            throw new InvalidDataException("无法确认 ATF 的版本号。");
        return v.Build<0?new Version(v.Major,v.Minor,0):v;
    }

    // Only the first hop is GitHub itself. Its time-limited asset URLs must stay on
    // the HTTPS release CDN, without forwarding credentials or accepting HTML.
    async Task<HttpResponseMessage> Get(string url,bool asset,CancellationToken ct)
    {
        var uri=new Uri(url);
        for(int redirects=0;;redirects++){
            using var req=new HttpRequestMessage(HttpMethod.Get,uri);
            req.Headers.Accept.ParseAdd(asset?"application/octet-stream":"application/vnd.github+json");
            var res=await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
            if(res.StatusCode==HttpStatusCode.OK)return res;
            using(res){
                if(asset&&redirects<3&&res.StatusCode is HttpStatusCode.Found or HttpStatusCode.MovedPermanently
                    or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect){
                    var next=res.Headers.Location;
                    if(next?.IsAbsoluteUri!=true||next.Scheme!="https"||!next.IsDefaultPort||next.UserInfo!=""||
                        next.IdnHost is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com"))
                        throw new InvalidDataException("更新下载地址不受信任，已停止下载。");
                    uri=next;
                    continue;
                }
                throw new HttpRequestException("GitHub release unavailable",null,res.StatusCode);
            }
        }
    }

    async Task<byte[]> ReadSmall(string url,int limit,bool asset,CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(35));
        using var res=await Get(url,asset,timeout.Token).ConfigureAwait(false);
        await res.Content.LoadIntoBufferAsync(limit,timeout.Token).ConfigureAwait(false);
        return await res.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
    }

    internal async Task<Release?> CheckAsync(string installed,CancellationToken ct)
    {
        var bytes=await ReadSmall(Latest,1024*1024,false,ct).ConfigureAwait(false);
        using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=32});
        var release=doc.RootElement;
        var tag=release.S("tag_name");
        if(release.At("draft").ValueKind!=JsonValueKind.False||release.At("prerelease").ValueKind!=JsonValueKind.False||
            !tag.StartsWith('v')||release.S("html_url")!=Project+"tag/"+tag||release.At("author").L("id")!=Publisher)
            throw new InvalidDataException("无法确认正式版的发布来源，已停止更新。");
        string version=tag[1..];
        if(ParseVersion(version)<=ParseVersion(installed))return null;
        Asset Require(string name,long max)
        {
            var matches=release.At("assets").Items().Where(a=>a.S("name")==name).Take(2).ToArray();
            if(matches.Length!=1)throw new InvalidDataException("新版本的安装包或校验清单尚未就绪。");
            var item=matches[0];
            string url=Project+"download/"+tag+"/"+name;
            string digest=item.S("digest");
            long size=item.L("size");
            if(item.S("state")!="uploaded"||item.S("browser_download_url")!=url||size<1||size>max||
                !Regex.IsMatch(digest,@"\Asha256:[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("发布文件信息或 SHA-256 摘要不完整，已停止更新。");
            return new Asset(url,size,digest[7..].ToUpperInvariant());
        }
        return new Release(version,Require(InstallerName(version),MaxSetup),Require(Sums,MaxSums));
    }

    internal async Task DownloadAsync(Release release,string partial,Action<long> progress,CancellationToken ct)
    {
        var expected=release.Setup;
        var list=await ReadSmall(release.Checksums.Url,MaxSums,true,ct);
        if(list.Length!=release.Checksums.Size||Convert.ToHexString(SHA256.HashData(list))!=release.Checksums.Sha256)
            throw new InvalidDataException("更新校验清单不完整，已停止下载。");
        var sums=Encoding.UTF8.GetString(list).TrimStart('\uFEFF').Split('\n',StringSplitOptions.TrimEntries)
            .Where(line=>line.EndsWith("  "+release.FileName,StringComparison.Ordinal)).ToArray();
        if(sums.Length!=1||!sums[0].Equals(expected.Sha256+"  "+release.FileName,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("安装包与发布清单的 SHA-256 不匹配，已停止下载。");

        using var res=await Get(expected.Url,true,ct);
        if(res.Content.Headers.ContentLength is long length&&length!=expected.Size)
            throw new InvalidDataException("安装包大小与发布信息不一致。");
        await using var source=await res.Content.ReadAsStreamAsync(ct);
        await using var file=new FileStream(partial,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous);
        using var idle=CancellationTokenSource.CreateLinkedTokenSource(ct);
        byte[] buffer=new byte[128*1024];
        long total=0;
        while(true){
            idle.CancelAfter(TimeSpan.FromSeconds(40));
            int read=await source.ReadAsync(buffer.AsMemory(),idle.Token);
            if(read==0)break;
            total+=read;
            if(total>expected.Size)throw new InvalidDataException("安装包超出声明的大小。");
            await file.WriteAsync(buffer.AsMemory(0,read),ct);
            progress(total);
        }
        if(total!=expected.Size)throw new InvalidDataException("安装包下载不完整，请重新下载。");
        await file.FlushAsync(ct);
    }
    public void Dispose()=>client.Dispose();
}
