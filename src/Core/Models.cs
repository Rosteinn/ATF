using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ATF;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 48
    };
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Read<T>(string data) => JsonSerializer.Deserialize<T>(data, Options)
        ?? throw new InvalidDataException("无法读取媒体库数据。");
    public static T Clone<T>(T value) => Read<T>(Write(value));
}
public static class Media
{
    public const string Anime = "anime", Tv = "tv", Movie = "movie";
    public static string CheckKind(string kind) => kind is Anime or Tv or Movie ? kind : throw new ArgumentException("请选择动漫、电视剧或电影。");
    public static string Id() => Guid.NewGuid().ToString("N");
    public static string Text(string? value, int limit = 250)
    {
        value = (value ?? "").Trim();
        if(value.Length > limit) throw new ArgumentException($"文本过长，最多 {limit} 字。");
        return value;
    }
    public static string Required(string? value)
    {
        var s = Text(value);
        return s.Length > 0 ? s : throw new ArgumentException("片名不能为空。");
    }
    public static int ValidateStatus(int status) => status is >= 1 and <= 5 ? status : throw new ArgumentException("无效的观看状态。");
    // Zero is local only. Bangumi collection types remain strictly 1–5.
    public static int ValidateLocalStatus(int status) => status==0?0:ValidateStatus(status);
    public static int ValidateScore(int score) => score is >= 0 and <= 10 ? score : throw new ArgumentException("评分范围为 0 到 10。");
}
public sealed class Settings
{
    public string Player { get; set; } = "";
    public bool ShowSpotlight { get; set; } = true;
    public bool AutoRotate { get; set; } = true;
    public bool ScanOnOpen { get; set; } = true;
    public bool WatchFolders { get; set; }
    public bool FetchMetadata { get; set; } = true;
    public bool KitsuArtwork { get; set; } = true;
    public bool FilterSoftBackdrops { get; set; } = true;
    public bool PullOnOpen { get; set; }
    public bool BangumiMirror { get; set; }
    public bool BangumiSync { get; set; }
    public bool BangumiPrivate { get; set; } = true;
    public bool ConfirmPublicWish { get; set; } = true;
    public bool BangumiPrompted { get; set; }
    public bool Motion { get; set; } = true;
    public string ColorMode { get; set; } = "system";
    public string HomeCoverSize { get; set; } = "small";
    public string MotionStyle { get; set; } = "soft";
    public string StatusPriority { get; set; } = "watching";
    public string LibraryOrder { get; set; } = "added";
    public bool ReverseOrder { get; set; }
    public List<string> ManualOrder { get; set; } = new();
    public bool HardwareAcceleration { get; set; } = true;
    public string SubLanguage { get; set; } = "sc";
    public bool HideExtras { get; set; } = true;
    public bool ResumePlayback { get; set; } = true;
    public bool TrackOnClose { get; set; } = true;
    public bool AutoWatched { get; set; } = true;
    public bool AskOnFinish { get; set; } = true;
    public bool SpoilerGuard { get; set; }
    public bool FilterPremiereScores { get; set; } = true;
    public bool RecordSync { get; set; } = true;
    public bool AutoBackup { get; set; }
    public string BackupFolder { get; set; } = "";
    public string BackupProfile { get; set; } = Media.Id();
    public DateTimeOffset? LastBackup { get; set; }
    public DateTimeOffset? LastAutoBackup { get; set; }
    public string BangumiUser { get; set; } = "";
    public string BangumiDisplay { get; set; } = "";
}
public sealed class MediaRoot
{
    public string Id { get; set; } = Media.Id();
    public string Path { get; set; } = "";
    public string Kind { get; set; } = "";
    public bool SingleFile { get; set; }
    public bool Unavailable { get; set; }
    public DateTimeOffset? LastScan { get; set; }
    public int VideoCount { get; set; }
    public int SubCount { get; set; }
    public int Skipped { get; set; }
    public string Error { get; set; } = "";
}
public sealed class Library
{
    public Settings Settings { get; set; } = new();
    public List<MediaRoot> Roots { get; set; } = new();
    public List<Work> Works { get; set; } = new();
    public List<string> Excluded { get; set; } = new();
    public List<ViewingDay> Viewing { get; set; } = new();
    public BroadcastWeek Calendar { get; set; } = new();
    public Dictionary<string,RelationList> Relations { get; set; } = new();
    public List<SyncEntry> SyncLog { get; set; } = new();
    public Work Get(string id) => Works.FirstOrDefault(w => w.Id == id) ?? throw new ArgumentException("未找到这部作品，请刷新片库。");
}
public sealed class Work
{
    public string Id { get; set; } = Media.Id();
    public string Key { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Original { get; set; } = "";
    public string Query { get; set; } = "";
    public List<TitleName> SearchNames { get; set; } = new();
    // Picture matches never grant a provider authority over collection state.
    public List<ArtworkLink> ArtLinks { get; set; } = new();
    public List<string> IgnoredArtSources { get; set; } = new();
    public string Platform { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Tags { get; set; } = "";
    public string Credits { get; set; } = "";
    public int? Year { get; set; }
    public int Season { get; set; } = 1;
    public int Total { get; set; }
    public string Poster { get; set; } = "";
    public string Backdrop { get; set; } = "";
    public string Logo { get; set; } = "";
    public int Focus { get; set; } = 50;
    public decimal? Rating { get; set; }
    public string Source { get; set; } = "";
    public long SourceId { get; set; }
    public long? BangumiId { get; set; }
    public long? AlternateTvId { get; set; }
    public bool UsesTvFallback { get; set; }
    public List<string> MatchKeys { get; set; } = new();
    public bool Confirmed { get; set; }
    public bool Manual { get; set; }
    public string MatchNote { get; set; } = "";
    public DateTimeOffset? Fetched { get; set; }
    public DateTimeOffset? LastAttempt { get; set; }
    // Collection summaries and the public subject/details endpoint have different coverage.
    public DateTimeOffset? LastDetailCheck { get; set; }
    public HashSet<string> Locked { get; set; } = new();
    public List<Episode> Episodes { get; set; } = new();
    public List<Video> Files { get; set; } = new();
    public List<Picture> Pictures { get; set; } = new();
    public List<Picture> ArtHistory { get; set; } = new();
    public int Status { get; set; } = 1;
    public int Score { get; set; }
    public string Comment { get; set; } = "";
    public bool Private { get; set; } = true;
    public bool Dirty { get; set; }
    public bool ReviewOnly { get; set; }
    // A status change is independent of unsent ratings, comments and per-episode edits.
    public BangumiChange? PendingBangumi { get; set; }
    public bool BangumiMatched { get; set; }
    public string Account { get; set; } = "";
    public int CloudProgress { get; set; }
    public DateTimeOffset? LastSync { get; set; }
    public DateTimeOffset Added { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastPlay { get; set; }
    public string LastVideo { get; set; } = "";
    public long TrialMs { get; set; }
    public string PendingFinish { get; set; } = "";
    public string ApprovedBackdrop { get; set; } = "";
    public DateOnly? Premiere { get; set; }
    public bool ProvisionalTotal { get; set; }
    public bool CanUpdate(string field) => !Locked.Contains("all") && !Locked.Contains(field);
    public Video FileById(string id) => Files.Find(f => f.Id == id) ?? throw new ArgumentException("未找到视频。");
}
public sealed class Video
{
    public string Id { get; set; } = Media.Id();
    public string Root { get; set; } = "";
    public string Path { get; set; } = "";
    public long Size { get; set; }
    public long Modified { get; set; }
    public string FileName => System.IO.Path.GetFileName(Path);
    public string Quality { get; set; } = "";
    public decimal? Number { get; set; }
    public decimal? AbsoluteNumber { get; set; }
    public string Caption { get; set; } = "";
    public bool Overridden { get; set; }
    public bool Watched { get; set; }
    public bool ProgressDirty { get; set; }
    public bool Missing { get; set; }
    public List<Sub> Subs { get; set; } = new();
    public string SelectedSub { get; set; } = "";
    public string Duration { get; set; } = "";
    public string Tracks { get; set; } = "";
    public long PositionMs { get; set; }
    public long DurationMs { get; set; }
    public List<MediaRange> Coverage { get; set; } = new();
}
public record Sub(string Path, string Language, string Match) {
    public string Name => System.IO.Path.GetFileName(Path);
}
public record Episode(long Id, decimal Number, string Title, string Summary = "", string Image = "", DateOnly? AirDate = null);
public record Picture(string Role, string Url, string Language = "", int Width = 0, int Height = 0)
{
    // The local cache name alone does not identify a provider.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Source {get;init;}
}
public record TitleName(string Text,string Language);
public sealed class Meta
{
    public List<TitleName> SearchNames { get; set; } = new();
    public bool? Animation { get; set; }
    public bool EpisodesIncomplete { get; set; }
    public string Source { get; set; } = "";
    public long Id { get; set; }
    public string Title { get; set; } = "";
    public string Original { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Tags { get; set; } = "";
    public string Credits { get; set; } = "";
    public int? Year { get; set; }
    public string Type { get; set; } = "";
    public DateOnly? Premiere { get; set; }
    public bool ProvisionalTotal { get; set; }
    public int Total { get; set; }
    public decimal? Rating { get; set; }
    public List<Picture> Pictures { get; set; } = new();
    public List<Episode> Episodes { get; set; } = new();
    public string Poster => Pictures.FirstOrDefault(p => p.Role=="poster")?.Url ?? "";
    public string Backdrop => Pictures.FirstOrDefault(p => p.Role=="backdrop")?.Url ?? "";
}
public record Account(string Username, string Display);
public record CloudState(int Status, int Score, string Comment, bool Private, int Progress);
public record CheckResult(int Created, int Videos, int Subs, int Missing, int Skipped, List<string> Warnings);
