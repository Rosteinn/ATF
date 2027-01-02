using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ATF;

public interface ISecrets
{
    string Get(string key);
    void Set(string key,string value);
    bool Present(string key)=>Get(key)!="";
}
public static class Fields
{
    public static JsonElement At(this JsonElement o,string k)=>o.ValueKind==JsonValueKind.Object&&o.TryGetProperty(k,out var v)?v:default;
    public static string S(this JsonElement o,string k,string fallback="")=>o.At(k).ValueKind==JsonValueKind.String && !string.IsNullOrWhiteSpace(o.At(k).GetString())?o.At(k).GetString()!:fallback;
    public static long L(this JsonElement o,string k)=>o.At(k).ValueKind==JsonValueKind.Number&&o.At(k).TryGetInt64(out var n)?n:0;
    public static int I(this JsonElement o,string k,int fallback=0)=>o.At(k).ValueKind==JsonValueKind.Number&&o.At(k).TryGetInt32(out var n)?n:fallback;
    public static bool B(this JsonElement o,string k,bool fallback=false)=>o.At(k).ValueKind switch {JsonValueKind.True=>true,JsonValueKind.False=>false,_=>fallback};
    public static decimal D(this JsonElement o,string k)=>o.At(k).ValueKind==JsonValueKind.Number&&o.At(k).TryGetDecimal(out var n)?n:0;
    public static IEnumerable<JsonElement> Items(this JsonElement o)=>o.ValueKind==JsonValueKind.Array?o.EnumerateArray():Array.Empty<JsonElement>();
    public static int? Year(this JsonElement o,string k)=>int.TryParse(o.S(k).Take(4).ToArray(),out var value)&&value>0?value:null;
    public static DateOnly? Date(this JsonElement o,string k)=>DateOnly.TryParseExact(o.S(k),"yyyy-MM-dd",
        System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var date)?date:null;
}
public sealed class ProviderException: Exception
{
    public int Status {get;}
    public ProviderException(string message,int status=0,Exception? inner=null):base(message,inner){Status=status;}
}
public sealed partial class Providers : IDisposable
{
    public const string Bangumi="https://api.bgm.tv/v0/", Tmdb="https://api.themoviedb.org/3/", Maze="https://api.tvmaze.com/";
    readonly HttpClient client;
    readonly ISecrets secrets;
    readonly SemaphoreSlim rate=new(1,1);
    DateTimeOffset next;
    public Providers(ISecrets keys,HttpMessageHandler? handler=null)
    {
        secrets=keys;
        client=new HttpClient(handler??new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.All})
            { Timeout=Timeout.InfiniteTimeSpan,MaxResponseContentBufferSize=12*1024*1024 };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",BuildInfo.UserAgent);
    }
    public bool Has(string service)=>Connection(service).Usable;
    public void Dispose(){client.Dispose();rate.Dispose();}
    static string Escape(string value)=>Uri.EscapeDataString(value);
    public static string Label(string provider)=>provider switch {"bgm"=>"Bangumi","tmdbTv" or "tmdbMovie"=>"TMDB","maze"=>"TVmaze","kitsu"=>"Kitsu",_=>"资料源"};
    async Task<JsonElement> Request(string url,CancellationToken ct,string token="",object? body=null,HttpMethod? method=null,bool observe=true,Func<bool>? stillCurrent=null,string? animeKeyword=null)
    {
        var site=new Uri(url).Host switch{"api.bgm.tv"=>"Bangumi","api.themoviedb.org"=>"TMDB","api.tvmaze.com"=>"TVmaze","kitsu.app"=>"Kitsu", _=>throw new InvalidOperationException("未知资料源。")};
        var route=site=="Bangumi"?Network.Current:null;
        using var selection=route==null?null:CancellationTokenSource.CreateLinkedTokenSource(ct,route.Changed);
        ct=selection?.Token??ct;
        if(route?.Mirror==true){
            if(token!=""||method!=null||body!=null||stillCurrent!=null)throw new ProviderException(BangumiNetwork.Paused);
            url=BangumiNetwork.PublicApi(new Uri(url),animeKeyword!=null).AbsoluteUri;
            site="Bangumi 镜像网站";
        }
        if(animeKeyword!=null){
            if(route?.Mirror==true)ValidateSearchTerm(animeKeyword);
            body=new{keyword=animeKeyword,filter=new{type=new[]{2},nsfw=false}};
        }
        var key=token==""||!observe?"":site=="Bangumi"?"bgm":site=="TMDB"?"tmdb":"";
        if(token!=""&&site is not ("Bangumi" or "TMDB"))throw new InvalidOperationException("禁止向公开图片源发送令牌。");
        long requestVersion=Interlocked.Increment(ref sequence);
        await rate.WaitAsync(ct);
        try{
            var wait=next-DateTimeOffset.UtcNow;
            if(wait>TimeSpan.Zero)await Task.Delay(wait,ct);
            next=DateTimeOffset.UtcNow.AddMilliseconds(site=="TVmaze"?530:250);
        }finally{rate.Release();}
        using var request=new HttpRequestMessage(method??(body==null?HttpMethod.Get:HttpMethod.Post),url);
        if(!string.IsNullOrWhiteSpace(token))request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        // Revalidate the owner's collection, especially immediately after a visibility change.
        if(site=="Bangumi"&&token!=""&&request.Method==HttpMethod.Get&&url.Contains("/collections/"))
            request.Headers.CacheControl=new(){NoCache=true};
        request.Headers.Accept.Add(new(site=="Kitsu"?"application/vnd.api+json":"application/json"));
        if(body!=null){
            request.Content=new StringContent(Json.Write(body),Encoding.UTF8,"application/json");
            // Keep authenticated collection writes at the exact JSON media type.
            if(site=="Bangumi"&&token!="")request.Content.Headers.ContentType!.CharSet=null;
        }
        try{
            if(stillCurrent!=null&&!stillCurrent())throw new ProviderException("账号、同步设置或作品已变更，已停止本次提交。",409);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(route?.Mirror==true?25:14));
            using var response=await client.SendAsync(request,timeout.Token);
            ct.ThrowIfCancellationRequested();
            int code=(int)response.StatusCode;
            ResponseStatus(key,token,requestVersion,code);
            if(!response.IsSuccessStatusCode)throw new ProviderException(code switch {
                401 when route?.Mirror==true=>"镜像网站暂不接受公开访问，请切换至 Bangumi 官方网站或稍后重试。",
                401=>$"{site} 令牌无效或已过期，请在设置中重新连接。",
                403=>$"{site} 拒绝访问，请检查权限或网络。",
                404=>$"{site} 没有找到该条目。",
                415=>$"{site} 不支持这次请求的数据格式（HTTP 415）。",
                429=>$"{site} 请求过多，请稍后再试。",
                _=>$"{site} 暂不可用（HTTP {code}）。"
            },code);
            if(code==204||response.Content.Headers.ContentLength==0)return default;
            var json=await response.Content.ReadAsByteArrayAsync(ct);
            if(json.Length==0)return default;
            using var doc=JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }catch(Exception e)when(!ct.IsCancellationRequested&&(e is OperationCanceledException||BangumiNetwork.TimedOut(e))){
            ResponseStatus(key,token,requestVersion,0);
            NotifyInterruption(route,BangumiInterruption.Timeout);
            throw new ProviderException($"{site} 连接超时，请稍后再试。");
        }
        catch(HttpRequestException error){
            ct.ThrowIfCancellationRequested();ResponseStatus(key,token,requestVersion,0);
            if(route!=null&&BangumiNetwork.Reset(error)){
                NotifyInterruption(route,BangumiInterruption.Reset);
                throw new ProviderException($"{site} 连接中断，请稍后再试。");
            }
            throw new ProviderException($"暂时无法连接 {site}，本地资料仍可使用。",inner:error);
        }
        catch(JsonException){throw new ProviderException($"{site} 返回了无法读取的资料。");}
    }
    static decimal? Score(decimal n)=>n is >0 and <=10?Math.Round(n,1):null;
    static string Strip(string raw)=>WebUtility.HtmlDecode(Regex.Replace(raw,@"<[^>]*>","",RegexOptions.None,TimeSpan.FromSeconds(1))).Trim();
    static void AddPicture(Meta m,string role,string url,string language="",int width=0,int height=0)
    {
        if(!ImageCache.Trusted(url))return;
        int index=m.Pictures.FindIndex(p=>p.Url==url);
        if(index>=0){
            // The TMDB primary path precedes the gallery entry for that same
            // file. Keep its original dimensions for the size comparison.
            var p=m.Pictures[index];
            if(role=="backdrop"&&p.Role==role&&p.Width==0&&width>0&&height>0)
                m.Pictures[index]=p with {Width=width,Height=height,Language=language};
            return;
        }
        if(m.Pictures.Count(x=>x.Role==role)>=16)return;
        m.Pictures.Add(new(role,url,language,width,height));
    }
    public static (string Source,long Id)? ParseLink(string q,string preferred)
    {
        if(long.TryParse(q.Trim(),out var n)&&n>0 && preferred is "bgm" or "maze" or "tmdbTv" or "tmdbMovie")return (preferred,n);
        if(!Uri.TryCreate(q.Trim(),UriKind.Absolute,out var uri)||uri.Scheme is not ("https" or "http"))return null;
        var parts=uri.AbsolutePath.Trim('/').Split('/');
        if(parts.Length<2||!long.TryParse(parts[1].Split('-')[0],out n)||n<=0)return null;
        return (uri.Host,parts[0]) switch{
            ("bgm.tv" or "bangumi.tv" or "chii.in" or "www.bangumi.tv","subject")=>("bgm",n),
            ("www.themoviedb.org" or "themoviedb.org","tv")=>("tmdbTv",n),
            ("www.themoviedb.org" or "themoviedb.org","movie")=>("tmdbMovie",n),
            ("www.tvmaze.com" or "tvmaze.com","shows")=>("maze",n),
            _=>null
        };
    }
    public async Task<List<Meta>> Search(string source,string q,int season,CancellationToken ct,bool allowLink=true)
    {
        q=Media.Required(q);
        if(allowLink&&ParseLink(q,source) is {} link){
            try{return new(){await Details(link.Source,link.Id,season,ct)};}
            catch(ProviderException)when(link.Source=="bgm"&&AnimeIndex.Get(link.Id)!=null){return new(){AnimeIndex.Get(link.Id)!.Metadata()};}
        }
        if(Uri.TryCreate(q,UriKind.Absolute,out var u)&&u.Scheme is "http" or "https")throw new ArgumentException("请粘贴 Bangumi、TMDB 或 TVmaze 的作品链接。");
        if(source=="local")return AnimeIndex.Search(q,20);
        if(source=="bgm"){
            if(!allowLink&&UsingMirror)return AnimeIndex.Search(q,20);
            var json=await SearchAnimeSubjects(q,12,null,ct);
            return json.At("data").Items().Where(o=>!o.B("nsfw")).Select(BgmMeta).Where(m=>m.Id>0).ToList();
        }
        if(source=="maze"){
            var json=await Request(Maze+"search/shows?q="+Escape(q),ct);
            return json.Items().Select(o=>MazeMeta(o.At("show"))).Where(m=>m.Id>0).Take(12).ToList();
        }
        if(source is "tmdbTv" or "tmdbMovie"){
            var type=source=="tmdbTv"?"tv":"movie";
            var json=await Request(Tmdb+"search/"+type+"?language=zh-CN&include_adult=false&query="+Escape(q),ct,Token("tmdb"));
            return json.At("results").Items().Where(o=>!o.B("adult")).Select(o=>TmdbMeta(o,source)).Where(m=>m.Id>0).Take(12).ToList();
        }
        throw new ArgumentException("未选择资料来源。");
    }
    public async Task<Meta> Details(string source,long id,int season,CancellationToken ct,bool preview=false)
    {
        if(id<=0||season is <0 or >99)throw new ArgumentException("无效的条目编号或季号。");
        var meta=source switch {
            "bgm"=>await BgmDetails(id,ct,preview),
            "maze"=>await MazeDetails(id,season,ct),
            "tmdbTv" or "tmdbMovie"=>await TmdbDetails(id,source,season,ct),
            _=>throw new ArgumentException("未选择资料来源。")
        };
        if(meta.Id!=id||string.IsNullOrWhiteSpace(meta.Title))throw new ProviderException("资料源没有返回对应的作品信息。");
        return meta;
    }
    string Token(string key)
    {
        if(key=="bgm"&&UsingMirror)throw new ProviderException(BangumiNetwork.Paused);
        var status=Connection(key);
        if(status.Saved&&!status.Usable)throw new ProviderException(status.Message,401);
        var t=secrets.Get(key);
        if(string.IsNullOrWhiteSpace(t))throw new ProviderException(key=="tmdb"?"请先在设置里填写 TMDB API Read Access Token。":"请先在设置里连接 Bangumi。",401);
        return t;
    }
    static Meta BgmMeta(JsonElement o)
    {
        var m=new Meta {Source="bgm",Id=o.L("id"),Title=o.S("name_cn",o.S("name")),Original=o.S("name"),
            Type=o.S("platform"),Animation=true,Year=o.Year("date"),Premiere=o.Date("date"),Summary=o.S("summary"),
            // total_episodes counts database chapters, including specials. It cannot establish a finale.
            Total=Math.Max(0,o.I("eps")),ProvisionalTotal=o.I("eps")<=0,Rating=Score(o.At("rating").D("score"))??Score(o.D("score")),
            Tags=string.Join(" · ",o.At("tags").Items().Select(t=>t.S("name")).Where(t=>t.Length>0).Take(6)) };
        m.SearchNames=BangumiNames(o,m.Id);
        var images=o.At("images");AddPicture(m,"poster",BangumiNetwork.Cover(images.S("large",images.S("common",images.S("medium")))));
        m.Credits=string.Join("  /  ",o.At("infobox").Items().Where(a=>a.S("key") is "导演" or "动画制作" or "原作")
            .Where(d=>d.S("value")!="").Select(a=>a.S("key")+" "+a.S("value")).Take(3));
        return m;
    }
    // A short page can still have successors. Public metadata and personal progress
    // must both stop on a gap, an unexpected subject or a repeating page.
    async IAsyncEnumerable<JsonElement> EpisodeRows(long subject,bool collection,[EnumeratorCancellation] CancellationToken ct)
    {
        var prefix=collection?$"users/-/collections/{subject}/episodes?episode_type=0":$"episodes?subject_id={subject}&type=0";
        string token=collection?Token("bgm"):"";
        var seen=new HashSet<long>();
        int offset=0,expected=-1;
        const string incomplete="Bangumi 分集列表不完整，已保留原有记录，请稍后重试。";
        for(int page=0;page<30;page++){
            var json=await Request(Bangumi+prefix+$"&limit=100&offset={offset}",ct,token);
            var rows=json.At("data");
            int total=json.I("total",-1);
            if(rows.ValueKind!=JsonValueKind.Array||json.I("offset",offset)!=offset||total<0||
                (expected>=0&&total!=expected)||offset+rows.GetArrayLength()>total)
                throw new ProviderException(incomplete);
            expected=total;
            foreach(var row in rows.EnumerateArray()){
                var ep=collection?row.At("episode"):row;
                if(ep.L("id")<=0||!seen.Add(ep.L("id"))||
                    (ep.At("subject_id").ValueKind!=JsonValueKind.Undefined&&ep.L("subject_id")!=subject))
                    throw new ProviderException(incomplete);
                yield return row;
            }
            offset+=rows.GetArrayLength();
            if(offset==total)yield break;
            if(rows.GetArrayLength()==0)break;
        }
        throw new ProviderException(incomplete);
    }
    async Task<Meta> BgmDetails(long id,CancellationToken ct,bool preview)
    {
        var o=await Request(Bangumi+"subjects/"+id,ct);
        if(o.I("type")!=2||o.L("id")!=id)throw new ProviderException("这个 Bangumi 条目不是动画，请另选。");
        var m=BgmMeta(o);
        if(preview)return m;
        try{
            await foreach(var e in EpisodeRows(id,false,ct)){
                if(e.I("type")!=0)continue;
                var n=e.At("sort").ValueKind==JsonValueKind.Number?e.D("sort"):e.D("ep");
                m.Episodes.Add(new(e.L("id"),n,e.S("name_cn",e.S("name")),e.S("desc"),AirDate:e.Date("airdate")));
            }
        }catch(ProviderException){m.EpisodesIncomplete=true;}
        if(m.Total<=0){m.Total=m.Episodes.Count;m.ProvisionalTotal=true;}
        return m;
    }
    static string TImage(string role,string path)
    {
        if(!Regex.IsMatch(path,@"^/[0-9a-zA-Z_-]+\.(?:png|jpg|webp)$"))return "";
        return "https://image.tmdb.org/t/p/"+(role switch {"original" or "backdrop"=>"original","gallery"=>"w780","still" or "thumb"=>"w300",_=>"w500"})+path;
    }
    static Meta TmdbMeta(JsonElement o,string source)
    {
        bool tv=source=="tmdbTv";
        var m=new Meta {Source=source,Id=o.L("id"),Title=o.S(tv?"name":"title"),Original=o.S(tv?"original_name":"original_title"),
            Type=tv?"TV":"电影",Year=o.Year(tv?"first_air_date":"release_date"),Premiere=o.Date(tv?"first_air_date":"release_date"),Summary=o.S("overview"),Total=tv?0:1,Rating=Score(o.D("vote_average")),
            Tags=string.Join(" · ",o.At("genres").Items().Select(g=>g.S("name"))),Credits=string.Join(" / ",o.At("credits").At("cast").Items().Select(c=>c.S("name")).Take(5))};
        var genres=o.At("genres").Items().Select(g=>g.I("id")).Concat(o.At("genre_ids").Items()
            .Where(x=>x.ValueKind==JsonValueKind.Number).Select(x=>x.TryGetInt32(out var n)?n:0)).Where(n=>n>0).ToList();
        if(genres.Count>0)m.Animation=genres.Contains(16);
        m.SearchNames=TmdbNames(o,tv);
        AddPicture(m,"poster",TImage("poster",o.S("poster_path")));
        AddPicture(m,"backdrop",TImage("backdrop",o.S("backdrop_path")));
        AddTmdbImages(m,o.At("images"));
        return m;
    }
    static void AddTmdbImages(Meta m,JsonElement art)
    {
        foreach(string role in new[]{"poster","backdrop","logo"}){
            foreach(var image in art.At(role+"s").Items().OrderByDescending(p=>p.I("width")))
                AddPicture(m,role,TImage(role,image.S("file_path")),image.S("iso_639_1"),image.I("width"),image.I("height"));
        }
    }
    async Task<Meta> TmdbDetails(long id,string source,int season,CancellationToken ct)
    {
        var token=Token("tmdb");
        bool tv=source=="tmdbTv";
        var path=Tmdb+(tv?"tv/":"movie/")+id;
        var o=await Request(path+"?language=zh-CN&append_to_response=images,credits&include_image_language=zh,ja,en,null",ct,token);
        var m=TmdbMeta(o,source);
        if(tv){
            var s=await Request(path+"/season/"+season+"?language=zh-CN&append_to_response=images&include_image_language=zh,ja,en,null",ct,token);
            if(s.S("overview")!="")m.Summary=s.S("overview");
            var url=TImage("poster",s.S("poster_path"));
            if(url!=""){m.Pictures.RemoveAll(p=>p.Url==url);m.Pictures.Insert(0,new("poster",url));}
            AddTmdbImages(m,s.At("images"));
            m.Premiere=s.Date("air_date")??m.Premiere;
            foreach(var e in s.At("episodes").Items())m.Episodes.Add(new(e.L("id"),e.I("episode_number"),e.S("name"),e.S("overview"),TImage("still",e.S("still_path")),e.Date("air_date")));
            m.Total=m.Episodes.Count;
            var next=o.At("next_episode_to_air");
            m.ProvisionalTotal=o.B("in_production")&&o.I("number_of_seasons")==season&&
                (next.I("episode_number")>m.Total||next.I("season_number")==season&&next.I("episode_number")==m.Total);
        }
        return m;
    }
    static Meta MazeMeta(JsonElement o)
    {
        var m=new Meta{Source="maze",Id=o.L("id"),Title=o.S("name"),Original=o.S("name"),Type=o.S("type","TV"),
            Summary=Strip(o.S("summary")),Year=o.Year("premiered"),Premiere=o.Date("premiered"),Rating=Score(o.At("rating").D("average")),
            Tags=string.Join(" · ",o.At("genres").Items().Select(t=>t.GetString()))};
        if(o.S("type")!="")m.Animation=o.S("type")=="Animation";
        var pic=o.At("image");AddPicture(m,"poster",pic.S("original",pic.S("medium")));
        return m;
    }
    async Task<Meta> MazeDetails(long id,int season,CancellationToken ct)
    {
        var show=await Request(Maze+"shows/"+id+"?embed=episodes",ct);
        var m=MazeMeta(show);
        m.ProvisionalTotal=show.S("status")=="Running";
        try{
            var seasons=await Request(Maze+"shows/"+id+"/seasons",ct);
            var current=seasons.Items().FirstOrDefault(s=>s.I("number",-1)==season);
            m.Premiere=current.Date("premiereDate")??m.Premiere;
            m.Total=current.I("episodeOrder");
            m.ProvisionalTotal=m.Total<=0&&current.Date("endDate")==null&&show.S("status")=="Running";
            var art=current.At("image");
            var url=art.S("original",art.S("medium"));
            if(ImageCache.Trusted(url)){
                m.Pictures.RemoveAll(p=>p.Url==url);
                m.Pictures.Insert(0,new("poster",url,"S"+season));
            }
            if(current.S("summary")!="")m.Summary=Strip(current.S("summary"));
        }catch(ProviderException){}
        foreach(var e in show.At("_embedded").At("episodes").Items().Where(e=>e.I("season")==season)){
            if(e.I("number", -1)<0)continue;
            m.Episodes.Add(new(e.L("id"),e.I("number"),e.S("name"),Strip(e.S("summary")),e.At("image").S("medium"),e.Date("airdate")));
        }
        m.Total=Math.Max(m.Total,m.Episodes.Count);
        try{
            var pics=await Request(Maze+"shows/"+id+"/images",ct);
            foreach(var p in pics.Items()){
                var img=p.At("resolutions").At("original");
                string role=p.S("type") switch{"background"=>"backdrop","poster"=>"poster",_=>""};
                if(role!="")AddPicture(m,role,img.S("url"),"",img.I("width"),img.I("height"));
            }
        }catch(ProviderException){}
        return m;
    }
}
