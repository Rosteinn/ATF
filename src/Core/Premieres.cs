using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace ATF;

public sealed record Premiere(Meta Subject,string Thumbnail,int Season,int? Wishes,int? Watching,long? Heat);
public sealed record PremiereMonth(int Year,int Month,DateTimeOffset Updated,List<Premiere> Items,
    bool Complete=true,string Warning="",bool Cached=false,int NextOffset=0,int Total=0);
public sealed record PremiereAdded(string Id,bool Created);

public sealed partial class Providers
{
    // Keep the distinction between an explicitly tagged translation and an unlabelled alias.
    // A romanization is useful for releases but must not be advertised as an English translation.
    static List<TitleName> BangumiNames(JsonElement subject,long id)
    {
        var results=new List<TitleName>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string text,string language)
        {
            text=text.Trim();
            if(text.Length is <1 or >210 || results.Count>=32 || text.Any(char.IsControl) ||
               text.Contains("://",StringComparison.Ordinal)||text.Contains('\\')||!seen.Add(text))return;
            results.Add(new(text,language));
        }
        var row=AnimeIndex.Get(id);
        Add(subject.S("name_cn"),"zh");
        if(row!=null)foreach(var name in row.English)Add(name,"en");
        var other=new List<string>();
        foreach(var box in subject.At("infobox").Items()){
            var key=box.S("key");
            if(key is not ("别名" or "英文名" or "英语名" or "英文标题" or "英文名称" or "中文名" or "罗马字"))continue;
            void Alias(string value,string label){
                if(label.Contains("英文")||label.Contains("英语")||label.Equals("en",StringComparison.OrdinalIgnoreCase)||
                    label.Contains("English",StringComparison.OrdinalIgnoreCase))Add(value,"en");
                else if(label.Contains("中文")||label.Contains("简体"))Add(value,"zh");
                else if(label.Contains("罗马"))Add(value,"roman");
                else if(other.Count<32)other.Add(value);
            }
            Alias(box.S("value"),key);
            foreach(var field in box.At("value").Items().Take(32)){
                if(field.ValueKind==JsonValueKind.String)Alias(field.GetString()??"",key);
                else Alias(field.S("v"),field.S("k",key));
            }
        }
        Add(subject.S("name"),"original");
        foreach(var value in other)Add(value,"alias");
        if(row!=null)foreach(var value in row.Titles)Add(value,"alias");
        return results;
    }
    static Premiere? ParsePremiere(JsonElement row,int? year=null,int month=0)
    {
        if(row.I("type")!=2||row.B("nsfw")||row.L("id") is <=0 or >9007199254740991)return null;
        var meta=BgmMeta(row);
        if(meta.Title.Length==0)return null;
        // Only a dated catalogue can supply a missing year. Keyword searches span all seasons.
        if(year!=null){
            if(meta.Premiere is {} date&&(date.Year!=year||month!=0&&date.Month!=month))return null;
            if(meta.Year!=null&&meta.Year!=year)return null;
            var raw=row.S("date");
            if(month!=0&&meta.Premiere==null&&raw.Length>=7&&DateTime.TryParseExact(raw[..7],"yyyy-MM",
               CultureInfo.InvariantCulture,DateTimeStyles.None,out var target)&&target.Month!=month)return null;
            meta.Year=year;
        }
        var image=row.At("images");
        string thumbnail=BangumiNetwork.Cover(image.S("common",image.S("medium",meta.Poster)));
        if(!ImageCache.Trusted(thumbnail))thumbnail=meta.Poster;
        var counts=row.At("collection");
        int? Count(string name){
            int value=counts.I(name,-1);
            return value>=0?value:null;
        }
        int? wishes=Count("wish"),watching=Count("doing");
        long? heat=(long?)wishes+watching+Count("collect")+Count("on_hold")+Count("dropped");
        int season=Math.Clamp(MediaNames.SeasonFromTitle(meta.Title+" "+meta.Original),1,99);
        return new(meta,thumbnail,season,wishes,watching,heat);
    }
    // Fetch one batch per user action. Offsets refer to the raw response, before
    // removing hidden, duplicate or out-of-period subjects.
    internal async Task<PremiereMonth> FetchPremieres(int year,int month,int offset,CancellationToken ct)
    {
        const int limit=100;
        var period=month==0?"":FormattableString.Invariant($"&month={month}");
        var url=FormattableString.Invariant($"{Bangumi}subjects?type=2&year={year}{period}&limit={limit}&offset={offset}&sort=date");
        var result=await Request(url,ct);
        var data=result.At("data");
        int total=result.I("total",-1);
        if(data.ValueKind!=JsonValueKind.Array||total<0||result.I("offset",offset)!=offset||data.GetArrayLength()>limit)
            throw new ProviderException("Bangumi 返回的新番列表不完整。");
        int next=offset+data.GetArrayLength();
        if(next<total&&(next==offset||next>=(month==0?6000:2000)))
            throw new ProviderException("新番目录暂时无法继续加载。");
        var items=new List<Premiere>();
        var seen=new HashSet<long>();
        foreach(var row in data.Items()){
            ct.ThrowIfCancellationRequested();
            if(row.L("id")>0&&seen.Add(row.L("id"))&&ParsePremiere(row,year,month) is {} item)items.Add(item);
        }
        return new(year,month,DateTimeOffset.UtcNow,items,Complete:next>=total,NextOffset:next>=total?0:next,Total:total);
    }
}

public sealed partial class LibraryStore
{
    // Public, expendable cache. It is neither a watchlist nor part of a personal backup.
    // Negative cache keys are reserved for public mirror data. Existing official entries
    // retain their original keys and both sources share the same twelve-entry limit.
    internal PremiereMonth? ReadPremieres(int period)
    {
        lock(gate){
            using var cmd=connection.CreateCommand();
            cmd.CommandText="SELECT body FROM premieres WHERE period=$period";
            cmd.Parameters.AddWithValue("$period",period);
            if(cmd.ExecuteScalar() is not string data)return null;
            try{
                var value=Json.Read<PremiereMonth>(data);
                return value.Year==Math.Abs(period)/100&&value.Month==Math.Abs(period)%100&&value.Complete&&value.Items!=null
                    &&value.Items.All(x=>x?.Subject is {Id:>0,Source:"bgm"}&&x.Season is >=1 and <=99)?value:null;
            }catch(Exception ex)when(ex is JsonException or InvalidDataException){return null;}
        }
    }
    internal void SavePremieres(PremiereMonth page,bool mirror=false)
    {
        lock(gate){
            using var tx=connection.BeginTransaction();
            using var cmd=connection.CreateCommand();
            cmd.Transaction=tx;
            cmd.CommandText=@"INSERT OR REPLACE INTO premieres(period,updated,body) VALUES ($period,$updated,$body);
                DELETE FROM premieres WHERE period IN
                    (SELECT period FROM premieres ORDER BY updated DESC, period DESC LIMIT -1 OFFSET 12)";
            cmd.Parameters.AddWithValue("$period",(page.Year*100+page.Month)*(mirror?-1:1));
            cmd.Parameters.AddWithValue("$updated",page.Updated.UtcTicks);
            cmd.Parameters.AddWithValue("$body",Json.Write(page));
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }
}

public sealed partial class Catalog
{
    readonly SemaphoreSlim premiereGate=new(1,1);
    readonly Dictionary<int,PremiereMonth> openMonths=new();
    static int Period(int year,int month)
    {
        if(year<1900||year>DateTime.Today.Year+5||month is <0 or >12)
            throw new ArgumentException("请选择有效的新番年月。");
        return year*100+month;
    }
    void RememberMonth(int period,PremiereMonth page)
    {
        openMonths.Remove(period);
        if(openMonths.Count>=12)openMonths.Remove(openMonths.MinBy(k=>k.Value.Updated).Key);
        openMonths[period]=page;
    }
    public async Task<PremiereMonth> Premieres(int year,int month,bool force,CancellationToken ct,
        IProgress<ProgressEvent>? progress=null,int offset=0)
    {
        var route=Online.Network.Current;
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,route.Changed);
        ct=linked.Token;
        int period=Period(year,month)*(route.Mirror?-1:1);
        await premiereGate.WaitAsync(ct);
        try{
            var saved=openMonths.GetValueOrDefault(period)??Store.ReadPremieres(period);
            if(offset!=0&&(offset<0||force||saved==null||saved.Complete||saved.NextOffset!=offset))
                throw new ArgumentException("新番列表已更新，请刷新后重试。");
            if(offset==0&&saved!=null&&!force){
                var age=DateTimeOffset.UtcNow-saved.Updated;
                if(age>=TimeSpan.Zero&&age<TimeSpan.FromHours(saved.Items.Count==0?1:6)){
                    RememberMonth(period,saved);
                    return saved with{Cached=true};
                }
            }
            if(offset==0&&month==0&&saved?.Complete==true)
                progress?.Report(new ProgressEvent("catalogue",0,0,""){Preview=saved with{Cached=true}});
            PremiereMonth batch;
            try{batch=await Online.FetchPremieres(year,month,offset,ct);}
            catch(ProviderException ex)when(offset==0&&saved!=null&&!ct.IsCancellationRequested){
                return saved with{Cached=true,Warning=ex.Message};
            }
            ct.ThrowIfCancellationRequested();
            // Only send the new rows over the bridge. Keep the whole prefix for
            // opening details, adding earlier entries and caching the final page.
            var page=batch;
            if(offset>0){
                var known=saved!.Items.Select(x=>x.Subject.Id).ToHashSet();
                var additions=batch.Items.Where(x=>!known.Contains(x.Subject.Id)).ToList();
                if(batch.Items.Count>0&&additions.Count==0)
                    throw new ProviderException("新番分页内容重复，稍后可以再试。");
                batch=batch with{Items=additions};
                page=batch with{Items=saved.Items.Concat(additions).ToList()};
            }
            if(page.Complete){
                try{Store.SavePremieres(page,route.Mirror);}
                catch(SqliteException){batch=batch with{Warning="本次结果未能写入本地缓存。"};}
            }
            RememberMonth(period,page);
            return batch;
        }finally{premiereGate.Release();}
    }
    // Both discovery previews and deliberate additions must refer to a real catalogue entry.
    // Hold the catalogue lock only for lookup, never while following links to other seasons.
    async Task<Premiere> KnownPremiere(int year,int month,long subjectId,CancellationToken ct,bool fromSearch=false)
    {
        ct.ThrowIfCancellationRequested();
        if(fromSearch)return KnownSearchResult(subjectId);
        int period=Period(year,month)*(Online.UsingMirror?-1:1);
        await premiereGate.WaitAsync(ct);
        try{
            if(!openMonths.TryGetValue(period,out var page)){
                page=Store.ReadPremieres(period);
                if(page!=null)RememberMonth(period,page);
            }
            // The user may have switched while a preview was already open. Keep that
            // in-session public card usable without mixing the two sources' page offsets.
            return page?.Items.Find(x=>x.Subject.Id==subjectId)
                ??openMonths.GetValueOrDefault(-period)?.Items.Find(x=>x.Subject.Id==subjectId)
                ??throw new ArgumentException("新番列表已更新，请刷新后重试。");
        }finally{premiereGate.Release();}
    }
    public async Task<PremiereAdded> AddPremiere(int year,int month,long subjectId,CancellationToken ct,
        bool fromSearch=false,string skipWishPromptFor="")
    {
        var entry=await KnownPremiere(year,month,subjectId,ct,fromSearch);
        var meta=entry.Subject;
        ct.ThrowIfCancellationRequested();
        return Store.Change(db=>{
            var existing=db.Works.Find(w=>w.Kind==Media.Anime&&(w.BangumiId==subjectId||
                (w.Source=="bgm"&&w.SourceId==subjectId)));
            if(existing!=null&&existing.Status!=0)return new PremiereAdded(existing.Id,false);
            RememberPublicWishChoice(db.Settings,skipWishPromptFor);
            if(existing!=null){
                // Reuse the local record and protect any existing remote collection.
                SetStatus(db,existing,1,createOnly:true);
                return new PremiereAdded(existing.Id,true);
            }
            var work=new Work{Kind=Media.Anime,Season=entry.Season,Manual=true,Status=1,
                Key="premiere:"+subjectId,Query=meta.Original==""?meta.Title:meta.Original};
            Apply(work,meta,true);
            // The catalogue endpoint has subject metadata but no episode list.
            work.Fetched=null;work.LastAttempt=null;
            db.Works.Add(work);
            QueueNewAnime(db,work);
            return new PremiereAdded(work.Id,true);
        });
    }
}
