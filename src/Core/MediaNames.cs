using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ATF;

public record ParsedName(string Title, int Season, decimal? Number, int? Year, string Quality, string Language, bool Extra)
{
    public string MatchKey => MediaNames.Key(Title);
    public bool ExplicitSeason { get; init; }
    internal decimal? AbsoluteNumber { get; init; }
    internal long? SubjectId { get; init; }
}
public static class MediaNames
{
    public static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase) {
        ".mkv",".mp4",".m4v",".avi",".wmv",".mov",".ts",".m2ts",".mts",".webm",".mpg",".mpeg",".flv",".rmvb",".vob",".ogm",".asf",".3gp",".rm",".mxf" };
    public static readonly HashSet<string> Subtitles = new(StringComparer.OrdinalIgnoreCase) {
        ".ass",".srt",".ssa",".vtt",".sup",".sub",".idx",".smi",".sami",".lrc" };
    const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static Regex Rx(string pattern) => new(pattern, Options | RegexOptions.Compiled, TimeSpan.FromMilliseconds(150));
    static readonly Regex SeasonEpisode = Rx(@"(?<![a-zA-Z0-9])S(?:eason[ ._-]*)?0*(?<s>[0-9]{1,2})[ ._-]*(?:E(?:P(?:isode)?)?[ ._-]*)0*(?<n>\d{1,4}(?:\.\d)?)(?!\d)|(?<!\d)(?<s>\d{1,2})x(?<n>\d{2,3})(?!\d)");
    const string Digit = "[一二三四五六七八九两兩]";
    static readonly Regex Season = Rx($@"(?<![A-Za-z0-9])S(?:eason)?[ ._-]*(?<s>[0-9]{{1,2}})(?![A-Za-z0-9])|第\s*(?<ch>[0-9]{{1,2}}|{Digit}?十{Digit}?|{Digit})\s*[季期]");
    static readonly Regex EpisodeTag = Rx(@"(?:第\s*(?<n>\d{1,4}(?:\.\d)?)\s*(?:話|话|集|回)|(?<![A-Za-z0-9])(?:Episode|EP?|Act)[ ._-]*(?<n>\d{1,4}(?:\.\d)?)(?!\d)|[\[【]\s*(?<n>\d{1,4}(?:\.\d)?)(?:v\d+)?(?:\s*(?:END|完|话|話|集|Fin))?\s*[\]】])");
    static readonly Regex LastEpisode = Rx(@"(?:^|[\s._\-#])(?<n>\d{1,4}(?:\.\d)?)(?:v\d+)?(?:\s*[-.]?\s*(?:END|FIN|完))?\s*$");
    static readonly Regex Year = Rx(@"(?<![0-9x×])(?:19[2-9]\d|20[0-4]\d)(?!\d|[px×])");
    static readonly Regex ExtraNumber=Rx(@"\[(?<num>\d{1,3}[αβγ]|SP[0-9]{0,3}|OVA\d*|OAD\d*)\]");
    public static string ExtraCaption(string file) => ExtraNumber.Match(Path.GetFileNameWithoutExtension(file)).Groups["num"].Value;
    static readonly Regex Quality = Rx(@"(?:(?<w>\d{3,4})x)?(?<q>360|480|540|576|720|810|900|1080|1440|2160|4320)(?:[pi]|(?<=\d)(?=[\s_\]\)]|$))|(?<!\w)(?<k>[48]K)\b");
    static readonly Regex Noise = Rx(@"(?:^|[\s\[\(\._-])(?:BD[- ]?(?:Remux|Rip|Box|[0-9])?|Blu[ .-]?Ray|UHD|WEB[ ._-]?(?:DL|Rip)|HDTV|Hi10p|Ma10p|HEVC|x[ .]?26[45]|AVC|H[ .]?26[45]|AAC|FLAC|HDR10\+?|DVDRip|DTS|(?:2160|1080|720|480|1440|4320)[pi]|[1-9]\d{2,3}x\d{3,4}|10[- ]?Bit|8[- ]?Bit|4K|8K|REMUX|MULTI|简繁|简日|GB|CHS|CHT|BIG5|中字|简中|繁中)(?:$|[\s\]\)\._-]).*$");
    static readonly Regex Bracket = Rx(@"\[([^\[\]]{1,200})\]");
    static readonly Regex Tail = Rx(@"(?:[ ._-]+|\[|\()(?:zh[-._]?(?:cn|tw|hans|hant)|chs|sc|cht|tc|zho|chi|jpn|jp|ja|zh|eng|en|cn|tw|GB|BIG5|forced|SDH|简体?中文?|繁体?中文?|简日|繁日|简中|繁中|简体|繁体|双语)(?:[ &+_.\-/]*(?:eng|en|日|英|jp|jpn|chs|cht|sc|tc|简|繁|chinese|SDH|ass|srt|字幕|双语))*[\]\)]?$");
    static readonly Regex Extras = Rx(@"(?:^|[\[\(._\s/-])(?:NCOP|NCED|OP|ED|PV|BDCM|PSVCM|CM|MENU|SAMPLE|TRAILER|PREVIEW|PROMO|CREDITLESS|样片|预告片)(?:[0-9]+|[\]\) ._-]|$)");
    static readonly Regex FolderExtras = Rx(@"^(?:EXTRAS?|SPs?|Menus?|PVs?|CMs?|Sample|Trailers?|Specials|Extras? [Ff]eatures|特典|花絮|映像特典|预告片|Bonus|Disc Menu)$");
    static readonly Regex SubFolder = Rx(@"^(?:(?:external )?(?:subs?|subtitles?|captions?|字幕|外挂字幕|简中|繁中|简体|繁体|新建文件夹|chs|cht|zh(?:-cn)?|sc|tc|ass|srt)(?:[ ._-]*\d*)?)$");
    static readonly Regex Spaces = Rx(@"\s+");
    static readonly Regex KeyNoise = Rx(@"[^\p{L}\p{N}]");
    public static string Key(string value) => KeyNoise.Replace(value.Normalize(NormalizationForm.FormKC).ToLowerInvariant(),"");
    internal static string SeasonTitleKey(string title,int season)
    {
        // A filename such as "Title S02E03" has already had its season stripped.
        // Only strip a corresponding season marker from the provider's full title.
        string text=title.Normalize(NormalizationForm.FormKC);
        var marker=Season.Match(text);
        return Key(marker.Success&&SeasonNumber(marker)==season?text.Remove(marker.Index,marker.Length):title);
    }
    public static bool IsSubtitleFolder(string? dir) => SubFolder.IsMatch(dir ?? "");
    public static bool IsExtras(string dir) => FolderExtras.IsMatch(dir);
    public static string WithoutLanguage(string name)
    {
        for(var i=0;i<3;i++){
            var next = Tail.Replace(name,"");
            if(next==name) break;
            name=next;
        }
        return name.TrimEnd(' ','.','_','-');
    }
    public static string Language(string name)
    {
        var tail = Tail.Match(name);
        var text=tail.Success ? tail.Value : name;
        bool zh = Regex.IsMatch(text,@"(?:^|[^\p{L}])(?:chs|sc|zh[-._]?(?:cn|hans)|gb|cn)(?![a-z])|简|簡",Options);
        bool tw = Regex.IsMatch(text,@"(?:^|[^\p{L}])(?:cht|tc|zh[-._]?(?:tw|hant)|big5|tw)(?![a-z])|繁",Options);
        bool ja = Regex.IsMatch(text,@"(?:^|[^\p{L}])(?:jpn?|ja)(?![a-z])|日语|日文|简日|繁日",Options);
        bool en = Regex.IsMatch(text,@"(?:^|[^\p{L}])eng?(?![a-z])|英文|中英",Options);
        return (zh,tw,ja,en) switch {
            (true,_,true,_)=>"简日", (true,_,_,true)=>"简英", (true,_,_,_)=>"简中",
            (_,true,true,_)=>"繁日", (_,true,_,true)=>"繁英", (_,true,_,_)=>"繁中",
            (_,_,true,_)=>"日语", (_,_,_,true)=>"英语", _=>"外挂"
        };
    }
    internal static int SeasonFromTitle(string title) => SeasonNumber(Season.Match(title.Normalize(NormalizationForm.FormKC)));
    static int SeasonNumber(Match m)
    {
        if(!m.Success) return 1;
        var text=m.Groups["s"].Success?m.Groups["s"].Value:m.Groups["ch"].Value;
        if(int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var n))return n;
        static int Value(char ch)=>ch is '两' or '兩'?2:"零一二三四五六七八九".IndexOf(ch);
        int ten=text.IndexOf('十');
        if(ten<0)return Value(text[0]);
        return (ten==0?1:Value(text[0]))*10+(ten==text.Length-1?0:Value(text[^1]));
    }
    static bool IsYear(string s) => s.Length==4 && Year.IsMatch(s);
    static decimal? Number(Match m) => m.Success && decimal.TryParse(m.Groups["n"].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n) ? n : null;
    static string Clean(string raw)
    {
        var s=Noise.Replace(raw,"");
        s=Regex.Replace(s,@"\([A-Fa-f0-9]{8}\)|\[[A-Fa-f0-9]{8}\]|(?:^|\s)BD-BOX.*$","",Options);
        var groups=Bracket.Matches(s);
        if(groups.Count>0){
            var plain=Bracket.Replace(s," ").Trim(' ','.','-','_','[',']');
            if(plain.Length>0) s=plain;
            else s=groups[groups.Count>=2?1:0].Groups[1].Value;
        }
        s=Season.Replace(s," ");
        s=Year.Replace(s,m=>m.Index==0?m.Value:" ");
        s=s.Replace('_',' ').Replace('.',' ');
        s=Spaces.Replace(s," ").Trim(' ','-','–','—','[',']','【','】','：',':','#','·');
        s=Regex.Replace(s,@"\(\s*\)$","").TrimEnd(' ','-');
        if(s.EndsWith('('))s=s[..^1].TrimEnd();
        if(s.EndsWith(')')&&!s.Contains('('))s=s[..^1].TrimEnd();
        return s;
    }
    public static ParsedName Parse(string path, string kind)
    {
        var name = Path.GetFileNameWithoutExtension(path).Normalize(NormalizationForm.FormKC).Replace('【','[').Replace('】',']');
        var dir=Path.GetDirectoryName(path)??"";
        if(IsSubtitleFolder(Path.GetFileName(dir))) dir=Path.GetDirectoryName(dir)??"";
        var folder=Path.GetFileName(dir).Normalize(NormalizationForm.FormKC);
        var isSub=Subtitles.Contains(Path.GetExtension(path));
        var language=isSub?Language(name):"";
        if(isSub) name=WithoutLanguage(name);
        var extras = Extras.IsMatch(name) || IsExtras(folder);
        var q=Quality.Match(name);
        var quality=q.Groups["q"].Success ? q.Groups["q"].Value+"p" : q.Groups["k"].Value.ToUpperInvariant();
        var yearMatch=Year.Matches(name).Cast<Match>().FirstOrDefault(m=>m.Index>0&&Key(name[..m.Index]).Length>0)??Match.Empty;
        var folderYear=Year.Match(folder);
        int? year=yearMatch.Success && Key(name[..yearMatch.Index]).Length>0?int.Parse(yearMatch.Value):null;
        var marker=Season.Match(name);
        var seasonMarker=marker.Success?marker:Season.Match(folder);
        bool explicitSeason=seasonMarker.Success;
        var season=SeasonNumber(seasonMarker);
        decimal? number=null;
        var title=name;
        if(kind!=Media.Movie){
            var ep=SeasonEpisode.Match(name);
            if(ep.Success){season=SeasonNumber(ep);explicitSeason=true;}
            else ep=EpisodeTag.Matches(name).Cast<Match>().FirstOrDefault(x=>!IsYear(x.Groups["n"].Value)&&x.Groups["n"].Value is not ("1080" or "2160"))??Match.Empty;
            if(ep.Success){number=Number(ep); title=name[..ep.Index];}
            else{
                var simplified=Noise.Replace(name,"").TrimEnd(' ','-','.','_','[','(');
                var last=LastEpisode.Match(simplified);
                if(last.Success&&!IsYear(last.Groups["n"].Value)){
                    number=Number(last);title=simplified[..last.Index];
                } else {
                    var roman=Regex.Match(simplified,@"\s+(I{1,3}|IV|VI{0,3}|IX|X)$",Options);
                    if(roman.Success && simplified.Contains(" - ")){
                        number=Array.IndexOf(new[]{"","I","II","III","IV","V","VI","VII","VIII","IX","X"},roman.Groups[1].Value.ToUpperInvariant());
                        title=simplified[..roman.Index];
                    } else title=simplified;
                }
            }
        }
        string cleaned=Clean(title);
        if(cleaned.Length==0 || (number!=null && cleaned.All(char.IsDigit))){
            if(Season.Match(folder) is {Success:true} folderMarker&&folderMarker.Length==folder.Length){
                folder=Path.GetFileName(Path.GetDirectoryName(dir)??"");
                folderYear=Year.Match(folder);
            }
            cleaned=Clean(folder);
            if(folderYear.Success)year??=int.Parse(folderYear.Value);
        }
        if(cleaned.Length==0)cleaned=name;
        if(year==null && folderYear.Success && Key(Clean(folder))==Key(cleaned))year=int.Parse(folderYear.Value);
        return new(cleaned,Math.Clamp(season,0,99),number,year,quality,language,extras){ExplicitSeason=explicitSeason};
    }
}
