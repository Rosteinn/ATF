using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace ATF;

public sealed record Premiere(Meta Subject,string Thumbnail,int Season,int? Wishes,int? Watching,long? Heat);
public sealed record PremiereMonth(int Year,int Month,DateTimeOffset Updated,List<Premiere> Items,
    bool Complete=true,string Warning="",bool Cached=false);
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
    static Premiere? ParsePremiere(JsonElement row,int year,int month)
    {
        if(row.I("type")!=2||row.B("nsfw")||row.L("id") is <=0 or >9007199254740991)return null;
        var meta=BgmMeta(row);
        if(meta.Title.Length==0)return null;
        // Bangumi also lists announcements with a month but no exact date. Never assume day 1.
        if(meta.Premiere is {} date&&(date.Year!=year||month!=0&&date.Month!=month))return null;
        if(meta.Year!=null&&meta.Year!=year)return null;
        var raw=row.S("date");
        if(month!=0&&meta.Premiere==null&&raw.Length>=7&&DateTime.TryParseExact(raw[..7],"yyyy-MM",
           CultureInfo.InvariantCulture,DateTimeStyles.None,out var target)&&target.Month!=month)return null;
        meta.Year=year;
        var image=row.At("images");
        string thumbnail=image.S("common",image.S("medium",meta.Poster));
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
    internal async Task<PremiereMonth> FetchPremieres(int year,int month,CancellationToken ct,Action<List<Premiere>,int,int>? loaded=null)
    {
        var items=new List<Premiere>();
        var seen=new HashSet<long>();
        int offset=0;
        // Zero selects the annual catalogue. Omit the month parameter so it also
        // includes releases with a year but no exact air date. Never send month=0.
        var period=month==0?"":FormattableString.Invariant($"&month={month}");
        // Year queries can span many pages. Overlap at most two more public
        // reads, subject to the usual provider limiter. Consume in offset order,
        // abandoning lookahead on a short page, cancellation or provider error.
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pending=new Dictionary<int,Task<JsonElement>>();
        Task<JsonElement> Read(int at)=>Request(FormattableString.Invariant($"{Bangumi}subjects?type=2&year={year}{period}&limit=100&offset={at}&sort=date"),stop.Token);
        try{
            for(int page=0;page<(month==0?60:20);page++){
                var result=await (pending.Remove(offset,out var fetching)?fetching:Read(offset));
                int total=result.I("total",-1);
                if(result.At("data").ValueKind!=JsonValueKind.Array||total<0||result.I("offset",offset)!=offset)
                    throw new ProviderException("Bangumi 返回的新番列表不完整。");
                int count=0,unique=0;
                foreach(var row in result.At("data").Items()){
                    ct.ThrowIfCancellationRequested();
                    count++;
                    if(row.L("id")<=0||!seen.Add(row.L("id")))continue;
                    unique++;
                    if(ParsePremiere(row,year,month) is {} item)items.Add(item);
                }
                offset+=count;
                if(count>0&&unique==0)throw new ProviderException("新番分页内容重复，稍后可以再试。");
                if(offset>=total)return new(year,month,DateTimeOffset.UtcNow,items);
                if(count==0)break;
                if(month==0){
                    loaded?.Invoke(items,offset,total);
                    if(count==100)for(int at=offset;at<total&&at<offset+300&&pending.Count<3;at+=100)
                        if(!pending.ContainsKey(at))pending[at]=Read(at);
                }
            }
            throw new ProviderException("新番目录没有全部加载。");
        }catch(ProviderException ex)when(items.Count>0&&!ct.IsCancellationRequested){
            return new(year,month,DateTimeOffset.UtcNow,items,false,ex.Message);
        }finally{
            stop.Cancel();
            foreach(var task in pending.Values){
                try{await task;}catch(Exception e)when(e is OperationCanceledException or ProviderException){}
            }
        }
    }
}

public sealed partial class LibraryStore
{
    // Public, expendable cache. It is neither a watchlist nor part of a personal backup.
    internal PremiereMonth? ReadPremieres(int period)
    {
        lock(gate){
            using var cmd=connection.CreateCommand();
            cmd.CommandText="SELECT body FROM premieres WHERE period=$period";
            cmd.Parameters.AddWithValue("$period",period);
            if(cmd.ExecuteScalar() is not string data)return null;
            try{
                var value=Json.Read<PremiereMonth>(data);
                return value.Year==period/100&&value.Month==period%100&&value.Complete&&value.Items!=null
                    &&value.Items.All(x=>x?.Subject is {Id:>0,Source:"bgm"}&&x.Season is >=1 and <=99)?value:null;
            }catch(Exception ex)when(ex is JsonException or InvalidDataException){return null;}
        }
    }
    internal void SavePremieres(PremiereMonth page)
    {
        lock(gate){
            using var tx=connection.BeginTransaction();
            using var cmd=connection.CreateCommand();
            cmd.Transaction=tx;
            cmd.CommandText=@"INSERT OR REPLACE INTO premieres(period,updated,body) VALUES ($period,$updated,$body);
                DELETE FROM premieres WHERE period IN
                    (SELECT period FROM premieres ORDER BY updated DESC, period DESC LIMIT -1 OFFSET 12)";
            cmd.Parameters.AddWithValue("$period",page.Year*100+page.Month);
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
    public async Task<PremiereMonth> Premieres(int year,int month,bool force,CancellationToken ct,IProgress<ProgressEvent>? progress=null)
    {
        int period=Period(year,month);
        await premiereGate.WaitAsync(ct);
        try{
            var saved=openMonths.GetValueOrDefault(period)??Store.ReadPremieres(period);
            if(saved!=null&&saved.Complete&&!force){
                var age=DateTimeOffset.UtcNow-saved.Updated;
                if(age>=TimeSpan.Zero&&age<TimeSpan.FromHours(saved.Items.Count==0?1:6))
                    return saved with{Cached=true};
            }
            PremiereMonth page;
            bool previewed=false;
            if(month==0&&saved?.Complete==true){
                progress?.Report(new ProgressEvent("catalogue",0,0,""){Preview=saved with{Cached=true}});
                previewed=true;
            }
            void Loaded(List<Premiere> items,int current,int total){
                PremiereMonth? first=null;
                if(!previewed&&items.Count>0){
                    // Only the initial slice is displayed before the global
                    // ranking is ready. It remains valid for opening or adding
                    // a preview if navigation cancels the remaining downloads.
                    first=new(year,month,DateTimeOffset.UtcNow,items.ToList(),Complete:false);
                    RememberMonth(period,first);
                    previewed=true;
                }
                progress?.Report(new ProgressEvent("catalogue",current,total,""){Preview=first});
            }
            try{page=await Online.FetchPremieres(year,month,ct,Loaded);}
            catch(ProviderException ex)when(saved!=null&&!ct.IsCancellationRequested){
                return saved with{Cached=true,Warning=ex.Message};
            }
            ct.ThrowIfCancellationRequested();
            if(!page.Complete&&saved?.Complete==true&&saved.Items.Count!=0)
                return saved with{Cached=true,Warning=page.Warning};
            if(page.Complete){
                try{Store.SavePremieres(page);}
                catch(SqliteException){page=page with{Warning="本次结果未能写入本地缓存。"};}
            }
            RememberMonth(period,page);
            return page;
        }finally{premiereGate.Release();}
    }
    public async Task<PremiereAdded> AddPremiere(int year,int month,long subjectId,CancellationToken ct)
    {
        int period=Period(year,month);
        await premiereGate.WaitAsync(ct);
        try{
            // The UI may request a known subject ID. It cannot supply replacement metadata or URLs.
            var page=openMonths.GetValueOrDefault(period)??Store.ReadPremieres(period);
            var entry=page?.Items.Find(x=>x.Subject.Id==subjectId)
                ??throw new ArgumentException("新番列表已更新，请刷新后再添加。");
            var meta=entry.Subject;
            ct.ThrowIfCancellationRequested();
            return Store.Change(db=>{
                var existing=db.Works.Find(w=>w.Kind==Media.Anime&&(w.BangumiId==subjectId||
                    (w.Source=="bgm"&&w.SourceId==subjectId)));
                if(existing!=null){
                    if(existing.Status!=0)return new PremiereAdded(existing.Id,false);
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
        }finally{premiereGate.Release();}
    }
}
