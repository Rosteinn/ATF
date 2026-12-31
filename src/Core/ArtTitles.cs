using System.Text.Json;
using System.Text.RegularExpressions;

namespace ATF;

// A secondary ID is scoped to the work that owns it. This is deliberately
// separate from SourceId / BangumiId, which control editing and progress.
public sealed record ArtworkLink(ArtSource Target,string Title,List<TitleName> Names,bool Manual=false);
public sealed record ArtworkMatches(List<ArtSource> Sources,List<ArtworkLink> Links,List<TitleName> Names,
    List<Meta> Candidates,List<string> Notes,string Platform);

internal static class ArtTitles
{
    static bool Japanese(string s)=>s.Any(c=>c is >= 'ぁ' and <= 'ヿ');
    static bool Han(string s)=>s.Any(c=>c is >= '一' and <= '鿿');
    static bool Latin(string s)=>!Japanese(s)&&!Han(s)&&s.Any(c=>c is >= 'a' and <= 'z' or >= 'A' and <= 'Z');
    public static bool Safe(string? s)=>s is {Length:>0 and <=210}&&!s.Any(char.IsControl)&&!s.Contains('\\')&&
        !s.Contains("://")&&!s.StartsWith('/')&&!(s.Length>=3&&s[1]==':'&&s[2]=='/')&&!string.IsNullOrWhiteSpace(s);
    public static List<TitleName> Clean(IEnumerable<TitleName> input)=>input.Where(x=>Safe(x.Text))
        .Select(x=>x with{Text=x.Text.Trim()}).GroupBy(x=>x.Text,StringComparer.OrdinalIgnoreCase)
        .Select(g=>g.OrderBy(n=>n.Language switch {"zh" or "en"=>0,"original" or "roman"=>1,_=>2}).First())
        .Take(32).ToList();
    public static List<TitleName> From(Meta m)=>Clean(new[]{new TitleName(m.Original,"original"),new TitleName(m.Title,"alias")}.Concat(m.SearchNames));
    public static string Format(Meta m)=>m.Source switch {
        "tmdbMovie"=>"movie","tmdbTv" or "maze"=>"tv",_=>m.Type.Trim().ToLowerInvariant() switch {
            "剧场版" or "劇場版" or "电影" or "movie" or "film"=>"movie",
            "tv" or "电视" or "电视动画" or "电视系列"=>"tv",
            "其他" when m.Source=="bgm"&&m.Total==1=>"special",
            "web" or "ona"=>"web","ova" or "oad"=>"ova","special" or "tv special" or "sp"=>"special",
            _=>m.Title.StartsWith("剧场版")||m.Original.StartsWith("劇場版")?"movie":""
        }};
    static string Key(string title,bool movie)
    {
        // Strip only the redundant format prefix, never number, part, season or subtitle.
        var key=MediaNames.Key(title);
        return movie&&(key.StartsWith("劇場版")||key.StartsWith("剧场版"))?key[3..]:key;
    }
    public static IEnumerable<string> Queries(IEnumerable<TitleName> input,string source)
    {
        var names=Clean(input).Where(n=>!long.TryParse(n.Text,out _)&&MediaNames.Key(n.Text).Length>=2).ToArray();
        var japanese=names.FirstOrDefault(n=>Japanese(n.Text));
        var en=names.FirstOrDefault(n=>n.Language=="en")??names.FirstOrDefault(n=>Latin(n.Text)&&n.Language!="roman")??names.FirstOrDefault(n=>Latin(n.Text));
        var zh=names.FirstOrDefault(n=>n.Language=="zh")??names.FirstOrDefault(n=>Han(n.Text)&&!Japanese(n.Text));
        var priority=(source is "maze" or "kitsu"?new[]{en,japanese,zh}:new[]{japanese,en,zh})
            .OfType<TitleName>().Select(x=>x.Text).ToList();
        // Some catalogues only tokenize the subtitle. Fragments are search
        // hints, never identity evidence in Strong().
        var translations=names.Where(n=>n.Language is "en" or "zh" or "roman").Select(n=>n.Text)
            .Except(priority,StringComparer.OrdinalIgnoreCase).Take(2);
        var fragments=priority.SelectMany(Subtitles);
        return priority.Concat(translations).Concat(fragments).Concat(names.Select(n=>n.Text))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(8);
    }
    static IEnumerable<string> Subtitles(string text)
    {
        foreach(Match m in Regex.Matches(text,@"(?:[〈《「【\[](?<part>[^〉》」】\]]{3,100})[〉》」】\]]|\s[-–—~～](?<part>[^–—~～]{4,100})[-–—~～]$)")){
            var part=Regex.Replace(m.Groups["part"].Value,@"[^\p{L}\p{N}]+"," ").Trim();
            if(!long.TryParse(part,out _)&&part.Length>=3&&(!Latin(part)||part.Length>=7))yield return part;
        }
    }
    public static bool Compatible(Meta anchor,Meta hit,bool anime)
    {
        var form=Format(anchor);
        // A single screening can be filed as a Bangumi special and a TMDB film.
        // A translation, year, or franchise title alone is never enough to bridge formats.
        if(form=="special"&&hit.Source=="tmdbMovie"&&anchor.Source=="bgm"&&anime&&anchor.Total==1)
            return hit.Id>0&&hit.Animation==true&&anchor.Year!=null&&hit.Year==anchor.Year&&
                anchor.Premiere is {} day&&hit.Premiere is {} release&&Math.Abs(day.DayNumber-release.DayNumber)<=7&&
                MediaNames.Key(anchor.Original).Length>=5&&MediaNames.Key(anchor.Original)==MediaNames.Key(hit.Original);
        return hit.Id>0&&form!=""&&form==Format(hit)&&(!anime||hit.Animation!=false)
            &&(anchor.Year==null||hit.Year==null||anchor.Year==hit.Year);
    }
    public static bool Strong(Meta anchor,List<TitleName> names,Meta hit,bool anime)
    {
        if(!Compatible(anchor,hit,anime)||anchor.Year==null||hit.Year!=anchor.Year)return false;
        if(anchor.Animation!=null&&hit.Animation!=null&&anchor.Animation!=hit.Animation)return false;
        if(anchor.Premiere is {} date&&hit.Premiere is {} day&&Math.Abs(date.DayNumber-day.DayNumber)>45)return false;
        var movie=Format(anchor)=="movie";
        var keys=names.Select(n=>Key(n.Text,movie)).Where(k=>k.Length>=2).ToHashSet();
        var matches=From(hit).Select(n=>Key(n.Text,movie)).Where(keys.Contains).Distinct().ToList();
        if(matches.Count==0)return false;
        var sameDate=anchor.Premiere!=null&&anchor.Premiere==hit.Premiere;
        var sameOriginal=anchor.Original!=""&&Key(anchor.Original,movie)==Key(hit.Original,movie);
        if(!sameOriginal&&Japanese(anchor.Original)&&Japanese(hit.Original)&&!keys.Contains(Key(hit.Original,movie)))return false;
        if(!sameDate&&matches.All(k=>k.Length<4))return false;
        // Transliteration alone is weak evidence unless independently corroborated.
        return sameDate||sameOriginal||matches.Count>=2;
    }
}
public sealed partial class Providers
{
    static List<TitleName> TmdbNames(JsonElement o,bool tv)
    {
        var names=new List<TitleName>();
        foreach(var item in o.At("translations").At("translations").Items()){
            var language=item.S("iso_639_1");
            if(language is "zh" or "en" or "ja")names.Add(new(item.At("data").S(tv?"name":"title"),language=="ja"?"original":language));
        }
        var alternatives=o.At("alternative_titles").At(tv?"results":"titles");
        foreach(var item in alternatives.Items()){
            var country=item.S("iso_3166_1");
            if(country is "CN" or "HK" or "TW" or "JP" or "GB" or "US")names.Add(new(item.S("title"),"alias"));
        }
        return ArtTitles.Clean(names);
    }
    // Public, lightweight identity only. No episode pages or account requests.
    internal async Task<Meta> ArtIdentity(string source,long id,CancellationToken ct)
    {
        if(id<1)throw new ArgumentException("条目编号无效。");
        Meta? m;
        switch(source){
            case "bgm":{
                var o=await Request(Bangumi+"subjects/"+id,ct);
                if(o.I("type")!=2||o.B("nsfw"))throw new ProviderException("请选择公开的动漫条目。");
                m=BgmMeta(o);break;
            }
            case "kitsu":m=AnimeArt(await KitsuById(id,ct));break;
            case "tmdbMovie":case "tmdbTv":{
                var path=Tmdb+(source=="tmdbMovie"?"movie/":"tv/")+id;
                var o=await Request(path+"?language=zh-CN&append_to_response=translations,alternative_titles",ct,Token("tmdb"));
                if(o.B("adult"))throw new ProviderException("请选择公开的影视条目。");
                m=TmdbMeta(o,source);break;
            }
            case "maze":{
                m=MazeMeta(await Request(Maze+"shows/"+id,ct));
                try{
                    var list=await Request(Maze+"shows/"+id+"/akas",ct);
                    m.SearchNames=ArtTitles.Clean(list.Items().Select(x=>new TitleName(x.S("name"),"alias")));
                }catch(ProviderException){/* Alternate names are optional. */}
                break;
            }
            default:throw new ArgumentException("不支持这个图片来源。");
        }
        if(m==null||m.Id!=id||!ArtTitles.Safe(m.Title))throw new ProviderException("图片来源没有返回对应的条目。");
        return m;
    }
}
