using System.Text.RegularExpressions;

namespace ATF;
public sealed partial class Catalog
{
    static readonly Dictionary<long,string> EnglishAliases=new(){
        [292970]="The Journey of Elaina"
    };
    // Only use a publicly indexed alias for this optional lookup, never a user's path.
    static string Canonical(string s)=>MediaNames.Key(s.Replace("&"," and "));
    public static Meta? AlternateMatch(AnimeRow row,IEnumerable<Meta> hits)
    {
        if(row.Year<=0||row.Type!="tv")return null;
        var keys=row.Titles.Select(Canonical).ToHashSet();
        if(EnglishAliases.TryGetValue(row.Id,out var alias))keys.Add(Canonical(alias));
        var safe=hits.Where(hit=>hit.Type=="Animation"&&hit.Year==row.Year&&keys.Contains(Canonical(hit.Title))).Take(2).ToList();
        return safe.Count==1?safe[0]:null;
    }
    static List<string> Queries(AnimeRow row)
    {
        var names=row.Titles.Where(n=>n.Length>2&&Regex.IsMatch(n,@"^[\x20-\x7E]+$")).ToList();
        if(EnglishAliases.TryGetValue(row.Id,out var alias))names.Insert(0,alias);
        if(names.Count==0)return new();
        // One exact title and one shorter search term; all responses must still pass the exact checks.
        var text=names.FirstOrDefault(t=>t.Contains(':')&&!t.Contains(" the ",StringComparison.OrdinalIgnoreCase))??names[0];
        return new[]{text,text.Split(':')[0]}.Where(q=>q.Length>=3).Distinct().ToList();
    }
    async Task<Meta?> Alternate(Work w,CancellationToken ct)
    {
        if(w.BangumiId is not long id||w.Season!=1)return null;
        var row=AnimeIndex.Get(id);
        if(row==null||row.Type!="tv"||w.Year.HasValue&&w.Year!=row.Year)return null;
        foreach(var q in Queries(row)){
            var match=AlternateMatch(row,await Online.Search("maze",q,1,ct));
            if(match==null)continue;
            var details=await Online.Details("maze",match.Id,1,ct);
            if(AlternateMatch(row,new[]{details})==null||
                details.Total>0&&w.Files.Any(f=>f.Number>details.Total))return null;
            return details;
        }
        return null;
    }
    public async Task<bool> FillAlternate(Work before,bool primaryOffline,CancellationToken ct)
    {
        if(before.Source!="bgm"||before.BangumiId==null||before.Locked.Contains("all")||before.IgnoredArtSources.Contains("maze")||
           before.ArtLinks.Any(x=>x.Target.Source=="maze"))return false;
        var settings=Store.ReadSettings();
        if(!settings.FetchMetadata)return false;
        var alternate=await Alternate(before,ct);
        if(alternate==null)return false;
        var m=await Cache(alternate,settings.FilterSoftBackdrops,ct);
        ct.ThrowIfCancellationRequested();
        return Store.Change(db=>{
            var w=db.Works.Find(x=>x.Id==before.Id);
            if(!db.Settings.FetchMetadata||db.Settings.FilterSoftBackdrops!=settings.FilterSoftBackdrops||
                w==null||!SameAnchor(before,w)||w.Locked.Contains("all")||w.IgnoredArtSources.Contains("maze")||
               w.ArtLinks.Any(x=>x.Target.Source=="maze"))return false;
            w.AlternateTvId=m.Id;
            foreach(var p in m.Pictures){
                if(w.Pictures.All(pic=>pic.Url!=p.Url))w.Pictures.Add(p);
                if(!w.CanUpdate(p.Role))continue;
                if(p.Role=="backdrop"&&(w.Backdrop==""||ImageCache.Trusted(w.Backdrop)&&p.Url.StartsWith(ImageCache.LocalUrl,StringComparison.Ordinal))||
                    p.Role=="poster"&&(w.Poster==""||ImageCache.Trusted(w.Poster)&&p.Url.StartsWith(ImageCache.LocalUrl,StringComparison.Ordinal)))
                    LibraryActions.SetImage(w,p.Role,p.Url,false);
            }
            if(primaryOffline&&w.Fetched==null){
                if(w.CanUpdate("summary")&&w.Summary=="")w.Summary=m.Summary;
                if(w.CanUpdate("total")&&w.Total==0){w.Total=m.Total;w.ProvisionalTotal=m.ProvisionalTotal;}
                if(w.CanUpdate("tags")&&w.Tags=="")w.Tags=m.Tags;
                // TVmaze IDs must never be sent to Bangumi.
                if(w.Episodes.Count==0)w.Episodes=m.Episodes.Select(e=>e with{Id=0}).ToList();
                w.UsesTvFallback=true;w.LastAttempt=DateTimeOffset.UtcNow;
                w.MatchNote="暂用 TVmaze 资料，Bangumi 恢复后重试";
            }
            return true;
        });
    }
}
