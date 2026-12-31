using System.Text.Json;
using System.Text.RegularExpressions;

namespace ATF;

// Kitsu is an image source only. An image lookup never changes the work or its account binding.
public sealed partial class Providers
{
    public const string Kitsu="https://kitsu.app/api/edge/";
    static long KitsuId(JsonElement entry)=>long.TryParse(entry.S("id"),out long n)&&n>0?n:0;
    static Meta? AnimeArt(JsonElement entry)
    {
        var a=entry.At("attributes");var titles=a.At("titles");
        var id=KitsuId(entry);
        if(entry.S("type")!="anime"||id<=0||a.B("nsfw")||a.S("ageRating")=="R18")return null;
        var title=a.S("canonicalTitle",titles.S("en",titles.S("en_jp")));
        if(title=="")return null;
        var meta=new Meta{Source="kitsu",Id=id,Title=title,Original=titles.S("ja_jp"),
            Type=a.S("subtype"),Animation=true,Year=a.Year("startDate"),Premiere=a.Date("startDate"),Total=a.I("episodeCount")};
        meta.SearchNames=ArtTitles.Clean(new TitleName[]{new(titles.S("en"),"en"),new(titles.S("ja_jp"),"original"),
            new(titles.S("en_jp"),"roman"),new(titles.S("zh_cn"),"zh"),new(titles.S("zh_tw"),"zh")}
            .Concat(a.At("abbreviatedTitles").Items().Where(x=>x.ValueKind==JsonValueKind.String)
                .Select(x=>new TitleName(x.GetString()??"","alias"))));
        foreach(var (field,role) in new[]{("posterImage","poster"),("coverImage","backdrop")}){
            var res=a.At(field);
            var url=res.S("original",res.S("large",res.S("small")));
            if(KitsuImage(url))AddPicture(meta,role,url);
        }
        return meta;
    }
    static bool KitsuImage(string url)=>ImageCache.Trusted(url)&&new Uri(url).Host=="media.kitsu.app";
    static List<ArtOption> KitsuOptions(JsonElement entry)
    {
        var meta=AnimeArt(entry)??throw new ProviderException("Kitsu 没有可用的公开动漫条目。");
        return meta.Pictures.Select(p=>{
            var field=p.Role=="poster"?"posterImage":"coverImage";
            var size=p.Role=="poster"?"small":"tiny";
            string preview=entry.At("attributes").At(field).S(size);
            return new ArtOption(p.Role,p.Url,KitsuImage(preview)?preview:p.Url,"kitsu",meta.Type);
        }).ToList();
    }
    async Task<JsonElement> KitsuById(long id,CancellationToken ct)
    {
        if(id<1)throw new ArgumentException("无效的 Kitsu 编号。");
        var entry=(await Request(Kitsu+"anime/"+id,ct)).At("data");
        if(KitsuId(entry)!=id)throw new ProviderException("Kitsu 条目编号不一致。");
        return entry;
    }
    public async Task<List<Meta>> SearchKitsu(string text,CancellationToken ct)
    {
        var query=Media.Required(text);
        string filter="text";
        if(Uri.TryCreate(query,UriKind.Absolute,out var uri)&&uri.Scheme is "http" or "https"){
            var parts=uri.AbsolutePath.Trim('/').Split('/');
            if(uri.Host is not ("kitsu.app" or "kitsu.io" or "www.kitsu.app" or "www.kitsu.io")||
               uri.UserInfo!=""||!uri.IsDefaultPort||parts.Length!=2||parts[0]!="anime"||!Regex.IsMatch(parts[1],"^[A-Za-z0-9_-]+$"))
                throw new ArgumentException("请填写 Kitsu 动漫链接、条目编号或片名。");
            query=parts[1];filter="slug";
        }
        if(long.TryParse(query,out long id)){
            var one=AnimeArt(await KitsuById(id,ct));
            return one==null?new():new(){one};
        }
        var docs=await Request(Kitsu+"anime?filter%5B"+filter+"%5D="+Escape(query)+"&page%5Blimit%5D=12",ct);
        return docs.At("data").Items().Select(AnimeArt).OfType<Meta>().DistinctBy(m=>m.Id).Take(12).ToList();
    }
    public async Task<(long Id,List<ArtOption> Options,Meta Entry)?> KitsuByIndex(AnimeRow index,CancellationToken ct,DateOnly? premiere=null)
    {
        if(index.Mal<=0)return null;
        var doc=await Request(Kitsu+"mappings?filter%5BexternalSite%5D=myanimelist%2Fanime&filter%5BexternalId%5D="+index.Mal+"&include=item",ct);
        if(doc.At("meta").I("count",1)!=1||doc.At("links").S("next")!="")return null;
        var matches=doc.At("data").Items().Where(e=>e.S("type")=="mappings"&&
            e.At("attributes").S("externalSite")=="myanimelist/anime"&&
            e.At("attributes").S("externalId")==index.Mal.ToString())
            .Select(e=>e.At("relationships").At("item").At("data")).Where(m=>m.S("type")=="anime").ToList();
        if(matches.Count!=1||KitsuId(matches[0])<1)return null;
        var id=KitsuId(matches[0]);
        var items=doc.At("included").Items().Where(x=>x.S("type")=="anime"&&KitsuId(x)==id).ToList();
        if(items.Count!=1||AnimeArt(items[0]) is not Meta candidate)return null;
        if(index.Year>0&&candidate.Year!=index.Year||
           index.Type is "tv" or "movie" or "web"&&ArtTitles.Format(candidate)!=index.Type||
           premiere is {} day&&candidate.Premiere is {} date&&Math.Abs(date.DayNumber-day.DayNumber)>45)return null;
        return (id,KitsuOptions(items[0]),candidate);
    }
}

public sealed partial class Catalog
{
    static AnimeRow? KitsuIndex(Work w)
    {
        if(w.Kind!=Media.Anime||w.BangumiId is not long id||AnimeIndex.Get(id) is not {Mal:>0} row)return null;
        if(w.Year.HasValue&&row.Year>0&&row.Year!=w.Year)return null;
        return row;
    }
    static bool SeriesDefault(Work w)=>w.Kind==Media.Anime&&w.BangumiId is >0&&w.Backdrop!=""&&
        w.ApprovedBackdrop==""&&w.CanUpdate("backdrop")&&
        w.Pictures.Any(p=>p.Role=="backdrop"&&p.Url==w.Backdrop&&p.Source is "tmdbTv" or "maze");
    public async Task<bool> FillKitsu(Work w,CancellationToken ct)
    {
        if(KitsuIndex(w) is not {} row||w.Locked.Contains("all")||w.IgnoredArtSources.Contains("kitsu")||
            w.ArtLinks.Any(x=>x.Target.Source=="kitsu"))return false;
        bool CanFill(Work work,string role)=>work.CanUpdate(role)&&
            (ActiveImage(work,role)==""||role=="backdrop"&&SeriesDefault(work));
        if(!CanFill(w,"poster")&&!CanFill(w,"backdrop"))return false;
        var settings=Store.ReadSettings();
        if(!settings.FetchMetadata||!settings.KitsuArtwork)return false;
        var lookup=await Online.KitsuByIndex(row,ct,w.Premiere);
        if(lookup==null)return false;
        var available=new List<Picture>();
        foreach(var option in lookup.Value.Options.Where(p=>CanFill(w,p.Role))){
            var cached=await Art.PreferLocal(option.Url,ct);
            if(!Art.IsStored(cached))continue;
            var (width,height)=Art.Dimensions(cached);
            if(option.Role=="backdrop"&&(!SuitableBackdrop("kitsu",width,height)||
               settings.FilterSoftBackdrops&&Art.Inspector!=null&&(await Art.CheckBackdrop(cached,0,0,ct)).State!="normal"))continue;
            available.Add(new(option.Role,cached,"",width,height){Source="kitsu"});
        }
        ct.ThrowIfCancellationRequested();
        if(available.Count==0)return false;
        return Store.Change(db=>{
            var current=db.Works.Find(x=>x.Id==w.Id);
            if(current==null||!SameAnchor(w,current)||current.IgnoredArtSources.Contains("kitsu")||
               current.ArtLinks.Any(x=>x.Target.Source=="kitsu")||
               !db.Settings.FetchMetadata||!db.Settings.KitsuArtwork||KitsuIndex(current)!=row||
               db.Settings.FilterSoftBackdrops!=settings.FilterSoftBackdrops||current.Premiere!=w.Premiere)return false;
            bool applied=false;
            foreach(var p in available.Where(p=>CanFill(current,p.Role)&&ActiveImage(w,p.Role)==ActiveImage(current,p.Role))){
                if(!current.Pictures.Contains(p))current.Pictures.Insert(0,p);
                LibraryActions.SetImage(current,p.Role,p.Url,false);applied=true;
            }
            if(applied)current.ArtLinks.Add(LinkOf(lookup.Value.Entry,current.Season));
            return applied;
        });
    }
}
