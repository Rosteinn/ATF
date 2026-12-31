using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ATF;

public sealed record AnimeRow(long Id, string Original, string[] Titles,int Year,string Type,string Tmdb,int Mal)
{
    public string[] English { get; init; }=Array.Empty<string>();
    public string[] Keys { get; }=Titles.Select(MediaNames.Key).Where(k=>k.Length>0).Distinct().ToArray();
    public Meta Metadata()=>new() {Source="bgm",Id=Id,Title=Titles[0],Original=Original,Type=Type,Year=Year>0?Year:null};
}
public static class AnimeIndex
{
    static readonly Lazy<AnimeRow[]> Rows=new(Load);
    static readonly Lazy<Dictionary<long,AnimeRow>> ById=new(()=>Rows.Value.GroupBy(s=>s.Id).ToDictionary(s=>s.Key,s=>s.First()));
    // One TMDB season can contain several Bangumi entries. Only use explicit split
    // points in the bundled index, never a guessed number of episodes per cour.
    internal sealed record EpisodeRange(long Show,int Season,int First,int? Last);
    static readonly Lazy<Dictionary<long,EpisodeRange>> Parts=new(LoadParts);
    internal static EpisodeRange? TmdbPart(long id)=>Parts.Value.GetValueOrDefault(id);
    static Dictionary<long,EpisodeRange> LoadParts()
    {
        var entries=new List<(long Id,long Show,int Season,int First)>();
        foreach(var row in ById.Value.Values.Where(x=>x.Type is "tv" or "web")){
            var path=row.Tmdb.Split('/');
            if(path.Length is not (2 or 4 or 6)||path[0]!="tv"||!long.TryParse(path[1],out var show)||show<=0)continue;
            int season=1,first=1;
            if(path.Length>=4&&(path[2]!="season"||!int.TryParse(path[3],out season)||season<1))continue;
            if(path.Length==6&&(path[4]!="episode"||!int.TryParse(path[5],out first)||first<1))continue;
            entries.Add((row.Id,show,season,first));
        }
        var result=new Dictionary<long,EpisodeRange>();
        foreach(var group in entries.GroupBy(x=>(x.Show,x.Season))){
            var parts=group.OrderBy(x=>x.First).ToArray();
            if(parts[^1].First==1||parts.DistinctBy(x=>x.First).Count()!=parts.Length)continue;
            for(int n=0;n<parts.Length;n++){
                var part=parts[n];
                result[part.Id]=new(part.Show,part.Season,part.First,n+1<parts.Length?parts[n+1].First-1:null);
            }
        }
        return result;
    }
    // A small editable set of common spellings which are absent in some editions of the schedule.
    static readonly Dictionary<string,string> Aliases=new(){
        ["sousounofrieren"]="葬送的芙莉莲",["majonotabitabi"]="魔女之旅",["makeheroinegaoosugiru"]="败犬女主太多了",
        ["makeine"]="败犬女主太多了",["chichikyuunoundounitsuite"]="地关于地球的运动",["orbitonthemovementsoftheearth"]="地关于地球的运动",
        ["orbonthemovementsoftheearth"]="地关于地球的运动", ["kimetsunoyaiba"]="鬼灭之刃", ["shingekinokyojin"]="进击的巨人",
        ["bocchitherock"]="孤独摇滚",["kusuriyanohitorigoto"]="药屋少女的呢喃",["shigatsuwakiminouso"]="四月是你的谎言",
        ["chuunibyoudemokoigashitai"]="中二病也要谈恋爱",["rezerokarahajimeruisekaiseikatsu"]="re从零开始的异世界生活",
        ["kiminonawa"]="你的名字",["tenkinoko"]="天气之子",["suzumenotojimari"]="铃芽之旅",["konnosuba"]="为美好的世界献上祝福",
        ["haganenorenkinjutsushi"]="钢之炼金术师",["jujutsukaisen"]="咒术回战",["mushokutensei"]="无职转生到了异世界就拿出真本事",
        ["vinlandsaga"]="海盗战记",["gnosia"]="古诺希亚",["onepiece"]="航海王",["naruto"]="火影忍者",["steinsgate"]="命运石之门"
    };
    static AnimeRow[] Load()
    {
        var a=typeof(AnimeIndex).Assembly;
        var name=a.GetManifestResourceNames().Single(x=>x.EndsWith("anime-index.json.gz"));
        using var s=a.GetManifestResourceStream(name)!;
        using var stream=new GZipStream(s,CompressionMode.Decompress);
        using var doc=JsonDocument.Parse(stream);
        return doc.RootElement.EnumerateArray().Select(t=>new AnimeRow(t[0].GetInt64(),t[1].GetString()!,
            t[2].GetString()!.Split('|'),t[3].GetInt32(),t[4].GetString()!,t[5].GetString()!,t[6].GetInt32()){
                English=t.GetArrayLength()>7?t[7].GetString()!.Split('|',StringSplitOptions.RemoveEmptyEntries):Array.Empty<string>()
            }).ToArray();
    }
    public static int Count=>Rows.Value.Length;
    public static AnimeRow? Get(long id)=>ById.Value.GetValueOrDefault(id);
    internal static string AliasKey(string title){
        var key=MediaNames.Key(title);
        return Aliases.TryGetValue(key,out var alias)?MediaNames.Key(alias):key;
    }
    static HashSet<string> Keys(string q){
        var key=MediaNames.Key(q);
        var result=new HashSet<string>{key};
        if(Aliases.TryGetValue(key,out var alias))result.Add(MediaNames.Key(alias));
        return result;
    }
    public static List<Meta> Search(string q,int limit=10)
    {
        var keys=Keys(q);
        if(keys.Contains(""))return new();
        return Rows.Value.Select(r=>(row:r,rank:r.Keys.Max(n=>keys.Max(k=>n==k?3:n.StartsWith(k,StringComparison.Ordinal)?2:n.Contains(k,StringComparison.Ordinal)?1:0))))
            .Where(m=>m.rank>0).OrderByDescending(m=>m.rank).ThenByDescending(m=>m.row.Year)
            .DistinctBy(m=>m.row.Id).Take(limit).Select(m=>m.row.Metadata()).ToList();
    }
    public static AnimeRow? Exact(Work work)
    {
        if(work.Kind!=Media.Anime)return null;
        var keys=Keys(work.Query);
        if(work.Season>1)keys=keys.SelectMany(k=>new[]{k+"season"+work.Season,k+"s"+work.Season,
            k+"第"+work.Season+"季",k+"第"+(work.Season<=9?"一二三四五六七八九"[work.Season-1].ToString():work.Season.ToString())+"季"}).ToHashSet();
        var matches=Rows.Value.Where(r=>(work.Year==null||work.Year==r.Year)&&r.Keys.Any(keys.Contains)).DistinctBy(r=>r.Id).ToList();
        // Prefer a direct native/English match over translated aliases shared by a sequel.
        var exact=matches.Where(r=>r.Keys.Contains(MediaNames.Key(work.Query))).ToList();
        var found=exact.Count==1?exact:matches;
        return found.Count==1?found[0]:null;
    }
    public static int Link(Library data)
    {
        int count=0;
        foreach(var w in data.Works.Where(w=>w.Kind==Media.Anime&&w.SourceId==0&&!w.Manual&&w.CanUpdate("all"))){
            AbsoluteEpisodes.Repair(w);
            if(w.Files.Any(v=>v.Number>50)&&w.Season<=1) {w.MatchNote="连续集号可能跨季，请确认条目";continue;}
            var m=Exact(w);
            if(m==null)continue;
            w.Source="bgm";w.SourceId=m.Id;w.BangumiId=m.Id;w.BangumiMatched=true;
            if(w.CanUpdate("title"))w.Title=m.Titles[0];
            if(w.CanUpdate("original"))w.Original=m.Original;
            if(w.CanUpdate("year")&&m.Year>0)w.Year=m.Year;
            w.MatchNote="已用本地索引匹配，待补全资料";count++;
        }
        // Only fold newly identified releases; preserve manual edits and independent watch histories.
        var groups=data.Works.Where(w=>w.BangumiId!=null&&w.Kind==Media.Anime)
            .GroupBy(w=>(w.BangumiId,w.Season)).Where(g=>g.Count()>1).ToList();
        static bool Preserve(Work w)=>w.Manual||w.Confirmed||w.Locked.Count!=0||w.Dirty||w.PendingBangumi!=null||w.LastPlay!=null||
            w.Status!=1||w.Score!=0||w.Comment!=""||w.Account!=""||w.LastSync!=null||w.PendingFinish!=""||
            w.Files.Any(f=>f.Overridden||f.Watched||f.ProgressDirty||f.PositionMs>0||f.SelectedSub!="");
        foreach(var group in groups){
            var retained=group.Where(Preserve).ToList();
            if(retained.Count>1)continue;
            var target=retained.Count==1?retained[0]:group.OrderBy(w=>w.Added).First();
            foreach(var source in group.Where(w=>w!=target&&!Preserve(w)).ToList()){
                target.MatchKeys.Add(source.Key);target.MatchKeys.AddRange(source.MatchKeys);
                target.Files.AddRange(source.Files);
                data.Works.Remove(source);
            }
            target.MatchKeys=target.MatchKeys.Distinct().ToList();
            target.Files=target.Files.OrderBy(v=>v.Number??decimal.MaxValue).ThenBy(v=>v.Path,StringComparer.OrdinalIgnoreCase).ToList();
        }
        return count;
    }
}
