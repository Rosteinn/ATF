using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.RegularExpressions;

namespace ATF.Desktop;

// Disposable display sizes only. Originals, choices and backup references
// continue to use the content-addressed images in the parent directory.
internal sealed class RenderCache
{
    const long Budget=128L*1024*1024;
    const int MaxImages=1200;
    static readonly Regex OutputName=new(@"^[pb]-[0-9A-Fa-f]{64}\.jpg\z",RegexOptions.CultureInvariant);
    readonly ImageCache art;
    readonly string directory;
    readonly SemaphoreSlim gate=new(1,1);
    volatile string[] files=Array.Empty<string>();
    public string[] Files=>files;
    public RenderCache(ImageCache art)
    {
        this.art=art;directory=Path.Combine(art.DirectoryPath,"display-v1");
    }
    static bool Unusable(Exception ex)=>ex is IOException or UnauthorizedAccessException or ArgumentException
        or System.Runtime.InteropServices.ExternalException or OutOfMemoryException or NotSupportedException;
    bool SafeFolder()=>Directory.Exists(directory)&&!File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint);
    IEnumerable<FileInfo> Existing()=>SafeFolder()?new DirectoryInfo(directory).EnumerateFiles("*.jpg")
        .Where(f=>OutputName.IsMatch(f.Name)&&f.Length>0&&!f.Attributes.HasFlag(FileAttributes.ReparsePoint)):Enumerable.Empty<FileInfo>();
    public void ReadIndex()
    {
        try{files=Existing().Take(MaxImages).Select(f=>f.Name).ToArray();}
        catch(Exception e)when(Unusable(e)){files=Array.Empty<string>();}
    }
    static bool Visible(Work w,Settings s)=>!s.SpoilerGuard||w.Status==2||w.ApprovedBackdrop==w.Backdrop||
        w.Locked.Contains("backdrop")&&w.ApprovedBackdrop!="hidden";
    IEnumerable<(string Original,string Name,bool Wide)> Plan(Library db)
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var w in db.Works.OrderByDescending(w=>w.LastPlay).ThenByDescending(w=>w.Status==3).ThenByDescending(w=>w.Added)){
            foreach(bool wide in new[]{true,false}){
                if(wide&&!Visible(w,db.Settings))continue;
                string url=wide?w.Backdrop:w.Poster;
                if(!url.StartsWith(ImageCache.LocalUrl,StringComparison.Ordinal)||
                   !(url.EndsWith(".jpg",StringComparison.Ordinal)||url.EndsWith(".png",StringComparison.Ordinal)))continue;
                string name=(wide?"b-":"p-")+ImageCache.Identity(url)+".jpg";
                if(!OutputName.IsMatch(name)||!seen.Add(name)||!art.IsStored(url))continue;
                yield return (url,name,wide);
            }
        }
    }
    public async Task<string[]> Prepare(Library db,CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try{
            var plan=Plan(db).Take(MaxImages).ToList();
            if(plan.Count==0&&!Directory.Exists(directory))return files;
            Directory.CreateDirectory(directory);
            if(!SafeFolder())return Array.Empty<string>();
            long remaining=Budget;
            var wanted=plan.Select(i=>i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var present=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var f in Existing()){
                ct.ThrowIfCancellationRequested();
                if(!wanted.Contains(f.Name)||f.Length>remaining){
                    try{f.Delete();}catch(Exception e)when(Unusable(e)){}
                }else{present.Add(f.Name);remaining-=f.Length;}
            }
            foreach(var item in plan){
                ct.ThrowIfCancellationRequested();
                if(remaining<16384||present.Contains(item.Name))continue;
                try{
                    long bytes=Generate(item.Original,item.Name,item.Wide,remaining,ct);
                    if(bytes<=0)continue;
                    remaining-=bytes;present.Add(item.Name);
                    // Do not compete with rendering for a burst of decodes on launch.
                    await Task.Delay(24,ct).ConfigureAwait(false);
                }catch(Exception e)when(Unusable(e)){/* The original remains the fallback. */}
            }
            files=present.ToArray();
        }
        catch(Exception e)when(Unusable(e)){ReadIndex();}
        finally{gate.Release();}
        return files;
    }
    long Generate(string url,string name,bool wide,long remaining,CancellationToken ct)
    {
        var (width,height)=art.Dimensions(url);
        if(width<=0||height<=0||width>16384||height>16384||(long)width*height>24000000)return 0;
        double scale=Math.Min((wide?960d:520d)/width,(wide?640d:800d)/height);
        if(scale>=.94)return 0;
        string source=Path.Combine(art.DirectoryPath,url[ImageCache.LocalUrl.Length..]);
        var info=new FileInfo(source);
        if(info.Length>20L*1024*1024||info.Attributes.HasFlag(FileAttributes.ReparsePoint))return 0;
        using var input=File.OpenRead(source);
        using var image=Image.FromStream(input,false,false);
        if(image.Width!=width||image.Height!=height)return 0;
        if(image.PropertyIdList.Contains(0x0112)){
            // EXIF 1 is the normal orientation. Leave all rotated/flipped
            // originals to the browser rather than creating a mismatched copy.
            var orientation=image.GetPropertyItem(0x0112)?.Value;
            if(orientation is not {Length:>=2}||BitConverter.ToUInt16(orientation)!=1)return 0;
        }
        int w=Math.Max(1,(int)Math.Round(width*scale)),h=Math.Max(1,(int)Math.Round(height*scale));
        using var result=new Bitmap(w,h,PixelFormat.Format24bppRgb);
        using(var g=Graphics.FromImage(result)){
            g.Clear(Color.FromArgb(243,243,243));
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            using var attr=new ImageAttributes();
            attr.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(image,new Rectangle(0,0,w,h),0,0,width,height,GraphicsUnit.Pixel,attr);
        }
        ct.ThrowIfCancellationRequested();
        using var output=new MemoryStream();
        using var opts=new EncoderParameters(1);
        opts.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,89L);
        result.Save(output,ImageCodecInfo.GetImageEncoders().Single(c=>c.FormatID==ImageFormat.Jpeg.Guid),opts);
        if(output.Length>remaining)return 0;
        string temp=Path.Combine(directory,Media.Id()+".part");
        try{
            File.WriteAllBytes(temp,output.ToArray());
            ct.ThrowIfCancellationRequested();
            File.Move(temp,Path.Combine(directory,name),true);
            return output.Length;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
