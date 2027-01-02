using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ATF;

public sealed record BackupInfo(string Name,DateTimeOffset Created,int Works,int Videos,int Images,string Fingerprint);
public sealed record BackupResult(string Path,int Works,int Images,DateTimeOffset Created);

/// <summary>Logical SQLite snapshot plus referenced images only. No raw database, player or key files.</summary>
public sealed class LibraryBackups
{
    readonly LibraryStore store;
    readonly ImageCache art;
    readonly object gate=new();
    const int MetadataLimit=128*1024*1024,PictureLimit=20*1024*1024,ManifestLimit=8*1024*1024;
    const long TotalLimit=4L*1024*1024*1024;
    static readonly Regex Identifier=new(@"\A[a-zA-Z0-9_-]{1,96}\z");
    sealed record Manifest(string App,int Format,DateTimeOffset Created,string LibraryHash,Dictionary<string,string> Images);
    public string LocalDirectory=>Path.Combine(Path.GetDirectoryName(store.Location)!,"Backups");
    public string Target(Settings s)=>s.BackupFolder==""?LocalDirectory:s.BackupFolder;
    public LibraryBackups(LibraryStore store,ImageCache art){this.store=store;this.art=art;}
    static string Hash(byte[] data)=>Convert.ToHexString(SHA256.HashData(data));
    static void Require([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)]bool ok)
    {if(!ok)throw new InvalidDataException("备份格式不受支持、内容超限或校验失败。原片库未替换。");}
    static void Scrub(Library library)
    {
        var p=library.Settings;
        p.Player=p.BangumiDisplay=p.BangumiUser=p.BackupFolder=p.BackupProfile="";
        p.WatchFolders=p.AutoBackup=p.PullOnOpen=p.BangumiSync=p.BangumiMirror=false;p.BangumiPrivate=true;p.BangumiPrompted=false;
        p.ConfirmPublicWish=true;
        p.LastAutoBackup=p.LastBackup=null;
        library.Relations.Clear(); // Untrusted network cache can be fetched again.
        foreach(var root in library.Roots)root.Error="";
        foreach(var w in library.Works){
            // LastSync also prevents a restored title from being treated as a
            // new wish. Its owner's visibility and cloud progress do not travel.
            w.Account="";w.CloudProgress=0;w.Private=true;
            if(w.PendingBangumi is {CreateOnly:false}){w.Dirty=true;w.ReviewOnly=false;}
            w.PendingBangumi=null;
        }
    }
    // Apply the same allowlist both on export and on restore. Never accept raw paths from a zip.
    static void Images(Library library,Func<string,string> map)
    {
        foreach(var w in library.Works){
            w.Poster=map(w.Poster);w.Backdrop=map(w.Backdrop);w.Logo=map(w.Logo);
            if(w.ApprovedBackdrop!="hidden")w.ApprovedBackdrop=map(w.ApprovedBackdrop);
            w.Pictures=w.Pictures.Select(p=>p with{Url=map(p.Url)}).ToList();
            w.ArtHistory=w.ArtHistory.Select(p=>p with{Url=map(p.Url)}).ToList();
            w.Episodes=w.Episodes.Select(e=>e with{Image=map(e.Image)}).ToList();
        }
    }
    static void Validate(Library library)
    {
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids=new HashSet<string>();
        static bool SafePath(string path)=>Path.IsPathFullyQualified(path)&&!path.Contains('"')&&!path.Contains('\0');
        Require(library.Works.Count<=100000&&library.SyncLog.Count<=200);
        foreach(var r in library.Roots){
            Media.CheckKind(r.Kind);Require(Identifier.IsMatch(r.Id)&&SafePath(r.Path));
        }
        foreach(var w in library.Works){
            Require(Identifier.IsMatch(w.Id)&&ids.Add(w.Id)&&!string.IsNullOrWhiteSpace(w.Title));
            Media.CheckKind(w.Kind);Media.ValidateLocalStatus(w.Status);Media.ValidateScore(w.Score);
            Require(w.Season is >=0 and <=99&&w.Total>=0&&w.TrialMs>=0&&w.Source is "" or "bgm" or "tmdbMovie" or "tmdbTv" or "maze");
            Require(w.Locked!=null&&w.MatchKeys!=null&&w.Title.Length<4096&&w.Summary!=null&&w.Original!=null&&w.Comment!=null);
            Require(w.SearchNames is {Count:<=32}&&w.SearchNames.All(n=>n is {Text.Length:>0 and <=210,
                Language:"zh" or "en" or "roman" or "original" or "alias"}&&!n.Text.Any(char.IsControl)));
            Require(w.IgnoredArtSources is {Count:<=4}&&w.IgnoredArtSources.All(x=>x is "bgm" or "tmdb" or "maze" or "kitsu"));
            Require(w.Platform is {Length:<=128}&&w.ArtLinks is {Count:<=5}&&w.ArtLinks.All(x=>
                x is {Target:{Source:"bgm" or "tmdbMovie" or "tmdbTv" or "maze" or "kitsu",SourceId:>0,Season:>=0 and <=99},
                      Title.Length:>0 and <=250,Names.Count:<=32}&&x.Names.All(n=>n is not null&&ArtTitles.Safe(n.Text)&&
                          n.Language is "zh" or "en" or "roman" or "original" or "alias")));
            foreach(var v in w.Files){
                Require(Identifier.IsMatch(v.Id)&&ids.Add(v.Id)&&SafePath(v.Path)&&paths.Add(v.Path)&&MediaNames.Videos.Contains(Path.GetExtension(v.Path)));
                Require(v.PositionMs>=0&&v.PositionMs<=v.DurationMs&&v.DurationMs<=TimeSpan.MaxValue.TotalMilliseconds&&v.Coverage.Count<=512);
                foreach(var sub in v.Subs)Require(SafePath(sub.Path)&&MediaNames.Subtitles.Contains(Path.GetExtension(sub.Path)));
            }
            if(!w.Files.Any(f=>f.Id==w.PendingFinish))w.PendingFinish="";
        }
        foreach(var row in library.Viewing){
            Require(row.PlayedMs>=0&&row.Completed>=0);Media.CheckKind(row.Kind);
        }
        Require(library.Settings.ManualOrder!=null&&library.Calendar.Items!=null);
        foreach(var e in library.Calendar.Items)Require(e.Weekday is >=1 and <=7&&e.Id>0);
    }
    static void Add(ZipArchive zip,string name,byte[] bytes,bool image=false)
    {
        using var stream=zip.CreateEntry(name,image?CompressionLevel.NoCompression:CompressionLevel.Optimal).Open();
        stream.Write(bytes);
    }
    BackupResult Export(Library snapshot,string folder,string name,bool overwrite,CancellationToken ct)
    {
        var target=Path.Combine(Path.GetFullPath(folder),name);
        Directory.CreateDirectory(folder);
        var part=target+"."+Media.Id()+".part";
        var created=DateTimeOffset.Now;
        var images=new Dictionary<string,string>(StringComparer.Ordinal);
        Scrub(snapshot);Validate(snapshot);
        try{
            using(var stream=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true)){
                    long size=0;
                    Images(snapshot,url=>{
                        ct.ThrowIfCancellationRequested();
                        if(!art.IsStored(url))return url;
                        var filename=url[ImageCache.LocalUrl.Length..];
                        if(images.ContainsKey(filename))return url;
                        var info=new FileInfo(Path.Combine(art.DirectoryPath,filename));
                        Require(ImageCache.ImageName.IsMatch(filename)&&info.Length<=PictureLimit&&!info.Attributes.HasFlag(FileAttributes.ReparsePoint));
                        size+=info.Length;Require(size<=TotalLimit&&images.Count<40000);
                        var bytes=File.ReadAllBytes(info.FullName);
                        Require(ImageCache.PictureType(bytes)==info.Extension);
                        images.Add(filename,Hash(bytes));Add(zip,"art/"+filename,bytes,true);return url;
                    });
                    var json=JsonSerializer.SerializeToUtf8Bytes(snapshot,Json.Options);
                    Require(json.Length<=MetadataLimit);Add(zip,"library.json",json);
                    var manifest=JsonSerializer.SerializeToUtf8Bytes(new Manifest("ATF",1,created,Hash(json),images),Json.Options);
                    Require(manifest.Length<=ManifestLimit);Add(zip,"manifest.json",manifest);
                }
                stream.Flush(true);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(part,target,overwrite);
            return new(target,snapshot.Works.Count,images.Count,created);
        }finally{if(File.Exists(part))File.Delete(part);}
    }

    public BackupResult? Save(bool automatic,CancellationToken ct)
    {
        lock(gate){
            var snapshot=store.Read();var p=snapshot.Settings;
            if(automatic&&(!p.AutoBackup||p.LastAutoBackup?.LocalDateTime.Date==DateTime.Today))return null;
            var location=Target(p);
            Require(Guid.TryParseExact(p.BackupProfile,"N",out _));
            var name=automatic?$"ATF-Auto-{p.BackupProfile}-{(int)DateTime.Now.DayOfWeek}.zip":
                $"ATF-{DateTime.Now:yyyyMMdd-HHmmss}-{Media.Id()[..6]}.zip";
            var result=Export(snapshot,location,name,automatic,ct);
            store.Update(db=>{
                if(Target(db.Settings)!=location)return;
                db.Settings.LastBackup=result.Created;
                if(automatic)db.Settings.LastAutoBackup=result.Created;
            });
            return result;
        }
    }
    static byte[] ReadEntry(ZipArchive zip,string name,int limit)
    {
        var entry=zip.GetEntry(name)??throw new InvalidDataException("备份缺少必要文件。");
        Require(entry.Length>0&&entry.Length<=limit);
        var bytes=new byte[(int)entry.Length];
        using var stream=entry.Open();stream.ReadExactly(bytes);Require(stream.ReadByte()==-1);return bytes;
    }
    static (BackupInfo Info,Library Library,Manifest Manifest) Parse(ZipArchive zip,string path)
    {
        try{
            var header=ReadEntry(zip,"manifest.json",ManifestLimit);
            var manifest=Json.Read<Manifest>(Encoding.UTF8.GetString(header));
            Require(manifest.App=="ATF"&&manifest.Format==1&&manifest.Images.Count<=40000&&zip.Entries.Count==manifest.Images.Count+2);
            var expected=manifest.Images.Keys.Select(name=>"art/"+name).Append("library.json").Append("manifest.json").ToHashSet(StringComparer.Ordinal);
            long total=0;
            foreach(var entry in zip.Entries){
                Require(expected.Remove(entry.FullName)&&entry.Length>0&&entry.Length<=MetadataLimit);
                total+=entry.Length;Require(total<=TotalLimit+MetadataLimit+ManifestLimit);
            }
            foreach(var name in manifest.Images.Keys)Require(ImageCache.ImageName.IsMatch(name));
            var state=ReadEntry(zip,"library.json",MetadataLimit);
            Require(Hash(state)==manifest.LibraryHash);
            var db=Json.Read<Library>(Encoding.UTF8.GetString(state));
            Scrub(db);Validate(db);
            var refs=new HashSet<string>();
            Images(db,url=>{
                url=ImageCache.RebaseStoredUrl(url);
                if(url.StartsWith(ImageCache.LocalUrl,StringComparison.Ordinal)){
                    var name=url[ImageCache.LocalUrl.Length..];Require(ImageCache.ImageName.IsMatch(name));refs.Add(name);return url;
                }
                return ImageCache.Trusted(url)?url:"";
            });
            Require(manifest.Images.Keys.All(refs.Contains));
            var info=new BackupInfo(Path.GetFileName(path),manifest.Created,db.Works.Count,db.Works.Sum(w=>w.Files.Count),manifest.Images.Count,Hash(header));
            return (info,db,manifest);
        }catch(Exception e)when(e is JsonException or ArgumentException or NullReferenceException or OverflowException or InvalidOperationException){
            throw new InvalidDataException("无法识别这份 ATF 备份。原片库未替换。");
        }
    }
    public BackupInfo Inspect(string path)
    {
        using var zip=ZipFile.OpenRead(path);
        return Parse(zip,path).Info;
    }
    public BackupResult Restore(string path,string fingerprint,CancellationToken ct)
    {
        lock(gate){
            using var zip=ZipFile.OpenRead(path);
            var (info,library,manifest)=Parse(zip,path);
            Require(info.Fingerprint==fingerprint);
            var lookup=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var (name,digest) in manifest.Images){
                ct.ThrowIfCancellationRequested();
                var bytes=ReadEntry(zip,"art/"+name,PictureLimit);
                Require(Hash(bytes)==digest&&ImageCache.PictureType(bytes)==Path.GetExtension(name));
                // Re-key by content. Never overwrite an unrelated image at a name supplied by the archive.
                lookup.Add(ImageCache.LocalUrl+name,art.Restore(bytes));
            }
            Images(library,url=>lookup.GetValueOrDefault(url,url));
            ct.ThrowIfCancellationRequested();
            BackupResult? safety=null;
            store.Replace(library,old=>{
                var s=library.Settings;var prior=old.Settings;
                s.Player=prior.Player;s.BangumiUser=prior.BangumiUser;s.BangumiDisplay=prior.BangumiDisplay;
                s.BangumiPrompted=prior.BangumiPrompted;
                s.BangumiMirror=prior.BangumiMirror; // Never import another device's consent to a third party.
                s.BackupProfile=prior.BackupProfile;s.BackupFolder=prior.BackupFolder;s.AutoBackup=prior.AutoBackup;
                s.LastAutoBackup=prior.LastAutoBackup;s.LastBackup=prior.LastBackup;
                safety=Export(old,LocalDirectory,$"ATF-Recovery-{DateTime.Now:yyyyMMdd-HHmmss}-{Media.Id()[..6]}.zip",false,ct);
            });
            return safety!;
        }
    }
}
