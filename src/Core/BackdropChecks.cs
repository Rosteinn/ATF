using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ATF;

public sealed partial class ImageCache
{
    // The desktop host supplies a native decoder. The library and the
    // renderer never pass raw file names or arbitrary URLs over the bridge.
    public Func<byte[],int,int,CancellationToken,BackdropQuality>? Inspector {get;init;}
    readonly SemaphoreSlim inspectionSlots=new(2,2);
    const int MaxChecks=4096;
    readonly Dictionary<string,BackdropQuality> checks=new();
    bool checksLoaded;
    string ChecksPath=>Path.Combine(DirectoryPath,"backdrop-checks-v1.json");
    static bool CacheError(Exception e)=>e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException;

    public static string FullBackdrop(string url)
    {
        const string prefix="https://image.tmdb.org/t/p/w1280/";
        return url.StartsWith(prefix,StringComparison.Ordinal)?
            "https://image.tmdb.org/t/p/original/"+url[prefix.Length..]:url;
    }
    // Fetch() names its cached originals after the hash of the full URL.
    // Never share a measurement with a w300/w1280 or display-v1 preview.
    internal static string CheckKey(string url)=>url.StartsWith(LocalUrl,StringComparison.Ordinal)?Identity(url):
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));

    public BackdropQuality? CachedQuality(string url,int width=0,int height=0)
    {
        if(Inspector==null)return null;
        var key=CheckKey(url);
        lock(checks){
            if(!checksLoaded){
                checksLoaded=true;
                try{
                    var file=new FileInfo(ChecksPath);
                    if(file.Exists&&!file.Attributes.HasFlag(FileAttributes.ReparsePoint)&&file.Length<=2*1024*1024){
                        var saved=Json.Read<Dictionary<string,BackdropQuality>>(File.ReadAllText(ChecksPath));
                        foreach(var p in saved.TakeLast(MaxChecks))
                            if(p.Key.Length==64&&p.Value?.State is "normal" or "soft" or "inconclusive" or "small")
                                checks[p.Key]=p.Value;
                    }
                }catch(Exception e)when(CacheError(e)){/* A missing index is rebuilt as images are viewed. */}
            }
            return checks.TryGetValue(key,out var result)?result.WithAdvertisedSize(width,height):null;
        }
    }
    void RememberQuality(string url,BackdropQuality result)
    {
        if(result.State=="unknown")return;
        lock(checks){
            checks[CheckKey(url)]=result;
            if(checks.Count>MaxChecks)checks.Remove(checks.Keys.First());
            try{
                // Save scores, not gallery originals. An interrupted write must
                // not damage a previous run's results or the library.
                var temp=Path.Combine(DirectoryPath,Media.Id()+".part");
                try{
                    File.WriteAllText(temp,Json.Write(checks));
                    File.Move(temp,ChecksPath,true);
                }finally{if(File.Exists(temp))File.Delete(temp);}
            }catch(Exception e)when(CacheError(e)){/* An in-memory result still works on a read-only volume. */}
        }
    }
    public async Task<BackdropQuality> CheckBackdrop(string url,int width,int height,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var inspect=Inspector;
        if(inspect==null||!Trusted(url)&&!IsStored(url))return BackdropQuality.Unknown;
        if(CachedQuality(url,width,height) is {} cached)return cached;
        await inspectionSlots.WaitAsync(ct).ConfigureAwait(false);
        try{
            if(CachedQuality(url,width,height) is {} found)return found;
            var local=Trusted(url)?Existing(url):url;
            byte[] bytes;
            if(local!=null){
                if(!IsStored(local))return BackdropQuality.Unknown;
                var path=Path.Combine(DirectoryPath,local[LocalUrl.Length..]);
                var file=new FileInfo(path);
                if(file.Length>Max||file.Attributes.HasFlag(FileAttributes.ReparsePoint))return BackdropQuality.Unknown;
                bytes=await File.ReadAllBytesAsync(path,ct).ConfigureAwait(false);
            }else bytes=await Download(url,ct).ConfigureAwait(false);
            var (w,h)=HeaderSize(bytes);
            if(w<=0||h<=0||!WideEnough(w,h))return BackdropQuality.Unknown;
            var result=BackdropQuality.CanMeasure(w,h)?
                await Task.Run(()=>inspect(bytes,w,h,ct),ct).ConfigureAwait(false):
                w<1280||h<320?new BackdropQuality("small",w,h):BackdropQuality.Unknown;
            ct.ThrowIfCancellationRequested();
            RememberQuality(url,result);
            return result.WithAdvertisedSize(width,height);
        }catch(Exception e)when(!ct.IsCancellationRequested&&(CacheError(e)||e is HttpRequestException or TaskCanceledException)){
            return BackdropQuality.Unknown;
        }finally{inspectionSlots.Release();}
    }
}
