using System.Security.Cryptography;
using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace ATF;

public sealed partial class ImageCache : IDisposable
{
    public string DirectoryPath { get; }
    public const string LocalHost="art.atf.invalid";
    public const string LocalUrl="https://"+LocalHost+"/";
    const string FilePattern=@"[a-fA-F0-9]{64}\.(?:jpg|png|webp|avif)";
    internal static readonly Regex ImageName=new(@"\A"+FilePattern+@"\z");
    static readonly Regex StoredReference=new(@"\Ahttps://art\.[a-z0-9-]{1,63}\.invalid/("+FilePattern+@")\z");
    // Only for persisted references. No former host is mapped or accepted for network requests.
    internal static string RebaseStoredUrl(string url)
    {
        if(!url.StartsWith("https://art.",StringComparison.Ordinal)||url.StartsWith(LocalUrl,StringComparison.Ordinal))return url;
        var match=StoredReference.Match(url);
        return match.Success?LocalUrl+match.Groups[1].Value:url;
    }
    readonly HttpClient client;
    internal BangumiNetwork? Network {get;set;}
    const int Max=20*1024*1024;
    public ImageCache(string directory,HttpMessageHandler? handler=null)
    {
        DirectoryPath=Path.GetFullPath(directory);
        Directory.CreateDirectory(DirectoryPath);
        client=new HttpClient(handler??new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
            Timeout=TimeSpan.FromSeconds(15),MaxResponseContentBufferSize=Max
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",BuildInfo.UserAgent);
    }
    public static bool Trusted(string? input)=>Uri.TryCreate(input,UriKind.Absolute,out var url)
        &&url.Scheme=="https" && url.IsDefaultPort&&url.UserInfo.Length==0&&url.Host is
        "lain.bgm.tv" or "image.tmdb.org" or "static.tvmaze.com" or "static2.tvmaze.com" or "media.kitsu.app";
    public static string PictureType(byte[] bytes)
    {
        if(bytes.Length<12||bytes.Length>Max)throw new InvalidDataException("图片无效或大于 20 MB。");
        if(bytes[0]==0xff&&bytes[1]==0xd8&&bytes[2]==0xff)return ".jpg";
        if(bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))return ".png";
        if(Encoding.ASCII.GetString(bytes,0,4)=="RIFF"&&Encoding.ASCII.GetString(bytes,8,4)=="WEBP")return ".webp";
        if(Encoding.ASCII.GetString(bytes,4,8)=="ftypavif")return ".avif";
        throw new InvalidDataException("请使用 JPG、PNG、WebP 或 AVIF 图片。");
    }
    string Save(string id,byte[] bytes)
    {
        var filename=id+PictureType(bytes);
        var dest=Path.Combine(DirectoryPath,filename);
        if(!File.Exists(dest)){
            var part=Path.Combine(DirectoryPath,Media.Id()+".part");
            try{File.WriteAllBytes(part,bytes);File.Move(part,dest,true);}
            finally{if(File.Exists(part))File.Delete(part);}
        }
        return LocalUrl+filename;
    }
    public string Import(string path)
    {
        if(new FileInfo(path).Length>Max)throw new InvalidDataException("图片大于 20 MB。");
        var bytes=File.ReadAllBytes(path);
        return Save(Convert.ToHexString(SHA256.HashData(bytes)),bytes);
    }
    internal string Restore(byte[] bytes)=>Save(Convert.ToHexString(SHA256.HashData(bytes)),bytes);
    public static string Identity(string url)
    {
        if(url.StartsWith(LocalUrl,StringComparison.Ordinal))return Path.GetFileNameWithoutExtension(url[LocalUrl.Length..]);
        if(url.StartsWith("https://image.tmdb.org/t/p/",StringComparison.Ordinal))return "tmdb:"+Path.GetFileName(url);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
    }
    // A cached display copy uses a URL hash, while the image endpoint
    // returns the original size. Reconcile existing libraries by filename
    // without touching the disk or reading the full image.
    internal static string GalleryIdentity(string url,string resolved,HashSet<string> local)
    {
        const string prefix="https://image.tmdb.org/t/p/";
        if(!url.StartsWith(prefix,StringComparison.Ordinal))return Identity(resolved);
        var name=Path.GetFileName(url);
        foreach(var size in new[]{"original","w1280","w500","w300"}){
            var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(prefix+size+"/"+name)));
            if(local.Contains(hash))return hash;
        }
        return Identity(url);
    }
    public bool IsStored(string url)
    {
        if(!url.StartsWith(LocalUrl,StringComparison.Ordinal))return false;
        var filename=url[LocalUrl.Length..];
        return ImageName.IsMatch(filename)&&File.Exists(Path.Combine(DirectoryPath,filename));
    }
    public string? Existing(string url)
    {
        string key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
        foreach(var ext in new[]{".jpg",".png",".webp",".avif"})
            if(File.Exists(Path.Combine(DirectoryPath,key+ext)))return LocalUrl+key+ext;
        return null;
    }
    // Bangumi supplies a single key visual in several sizes, with no aspect
    // ratio. Read a bounded header from the cache, without decoding a bitmap
    // or assuming that all subject images are portrait posters.
    internal static bool WideEnough(int width,int height)=>height>0&&width*100L>=height*128L;
    public (int Width,int Height) Dimensions(string url)
    {
        if(!IsStored(url))return default;
        try{
            using var input=File.OpenRead(Path.Combine(DirectoryPath,url[LocalUrl.Length..]));
            var head=new byte[(int)Math.Min(input.Length,65536)];
            input.ReadExactly(head);
            return HeaderSize(head);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){return default;}
    }
    internal static (int Width,int Height) HeaderSize(ReadOnlySpan<byte> head)
    {
        if(head.Length<12)return default;
        if(head.Length>=24&&head[..8].SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})&&Encoding.ASCII.GetString(head[12..16])=="IHDR"){
            var w=BinaryPrimitives.ReadInt32BigEndian(head[16..]);
            var h=BinaryPrimitives.ReadInt32BigEndian(head[20..]);
            return w>0&&h>0?(w,h):default;
        }
        if(head.Length>=25&&head[0]=='R'&&Encoding.ASCII.GetString(head[..4])=="RIFF"&&Encoding.ASCII.GetString(head[8..12])=="WEBP"){
            var kind=Encoding.ASCII.GetString(head[12..16]);
            if(kind=="VP8L"&&head[20]==47){
                var bits=BinaryPrimitives.ReadUInt32LittleEndian(head[21..]);
                return ((int)(bits&0x3fff)+1,(int)((bits>>14)&0x3fff)+1);
            }
            if(head.Length>=30){
                if(kind=="VP8X")
                    return (1+head[24]+(head[25]<<8)+(head[26]<<16),1+head[27]+(head[28]<<8)+(head[29]<<16));
                if(kind=="VP8 "&&head[23]==0x9d&&head[24]==1&&head[25]==0x2a)
                    return (BinaryPrimitives.ReadUInt16LittleEndian(head[26..])&0x3fff,BinaryPrimitives.ReadUInt16LittleEndian(head[28..])&0x3fff);
            }
            return default;
        }
        if(head[0]!=255||head[1]!=216)return default;
        int pos=2;
        while(pos+3<head.Length&&head[pos++]==255){
            while(pos<head.Length&&head[pos]==255)pos++;
            if(pos+3>head.Length)break;
            var marker=head[pos++];
            if(marker is 0xda or 0xd9)break;
            var length=BinaryPrimitives.ReadUInt16BigEndian(head[pos..]);
            if(length<2||pos+length>head.Length)break;
            if(length>=8&&marker is >=0xc0 and <=0xcf and not (0xc4 or 0xc8 or 0xcc))
                return (BinaryPrimitives.ReadUInt16BigEndian(head[(pos+5)..]),BinaryPrimitives.ReadUInt16BigEndian(head[(pos+3)..]));
            pos+=length;
        }
        return default;
    }
    public async Task<string> Fetch(string url,CancellationToken ct)
    {
        if(!Trusted(url))throw new InvalidDataException("只能下载指定资料源的图片。");
        string key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
        if(Existing(url) is {} cached)return cached;
        return Save(key,await Download(url,ct));
    }
    // Browser requests never carry the WebView's cookies, referrer or headers to the mirror.
    // Reuse local art, but don't put every thumbnail from infinite scrolling into the library.
    public async Task<byte[]> ReadMirrorCover(string url,CancellationToken ct)
    {
        var route=Network?.Current;
        if(route?.Mirror!=true)throw new InvalidOperationException("未启用镜像。");
        var target=BangumiNetwork.MirrorImage(new Uri(url));
        if(Existing(url) is {} local&&IsStored(local)){
            var file=Path.Combine(DirectoryPath,local[LocalUrl.Length..]);
            if(new FileInfo(file).Length<=Max)return await File.ReadAllBytesAsync(file,ct);
        }
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(ct,route.Changed);
        return await ReadImage(target,cancel.Token);
    }
    async Task<byte[]> Download(string url,CancellationToken ct)
    {
        if(!Trusted(url))throw new InvalidDataException("只能下载指定资料源的图片。");
        var target=new Uri(url);
        var route=target.Host=="lain.bgm.tv"?Network?.Current:null;
        using var cancel=route==null?null:CancellationTokenSource.CreateLinkedTokenSource(ct,route.Changed);
        return await ReadImage(route?.Mirror==true?BangumiNetwork.MirrorImage(target):target,cancel?.Token??ct);
    }
    async Task<byte[]> ReadImage(Uri target,CancellationToken ct)
    {
        using var r=await client.GetAsync(target,ct);
        if(!r.IsSuccessStatusCode)throw new IOException("图片服务暂不可用。");
        var bytes=await r.Content.ReadAsByteArrayAsync(ct);
        ct.ThrowIfCancellationRequested();
        PictureType(bytes);
        return bytes;
    }
    public async Task<string> PreferLocal(string url,CancellationToken ct)
    {
        if(!Trusted(url))return "";
        for(int attempt=1;attempt<=2;attempt++){
            try{return await Fetch(url,ct);}
            catch(HttpRequestException) when(attempt==1&&!ct.IsCancellationRequested){await Task.Delay(450,ct);}
            catch(Exception ex)when(!ct.IsCancellationRequested && ex is IOException or InvalidDataException or HttpRequestException or TaskCanceledException or UnauthorizedAccessException){return url;}
        }
        return url;
    }
    public void Dispose()=>client.Dispose();
}
