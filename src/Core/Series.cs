using System.Text.Json;

namespace ATF;

public sealed record SeriesMember(string Source,long Id,int Season,string Title,string Original,string Poster,
    string Relation,int? Year,DateOnly? Premiere,int Total,string Summary="",int Distance=0,bool ProvisionalTotal=false)
{
    public string Type {get;init;}="";
    public string Credits {get;init;}="";
    public string Tags {get;init;}="";
    public decimal? Rating {get;init;}
    public List<TitleName> SearchNames {get;init;}=new();
    public string Key=>Source=="bgm"?"bgm-"+Id:Source+"-"+Id+"-"+Season;
    public string Kind=>Source=="bgm"?Media.Anime:Source=="tmdbMovie"?Media.Movie:Media.Tv;
    public Meta Metadata()=>new(){Id=Id,Source=Source,Title=Title,Original=Original,Year=Year,Premiere=Premiere,Total=Total,
        Type=Type,Rating=Rating,Credits=Credits,Tags=Tags,SearchNames=SearchNames,
        Summary=Summary,ProvisionalTotal=ProvisionalTotal,Pictures=ImageCache.Trusted(Poster)?new(){new("poster",Poster)}:new()};
}
public sealed record RelationList(DateTimeOffset Updated,List<SeriesMember> Items);
public sealed record SeriesPage(List<SeriesMember> Members,bool More,string Message);
public sealed record SeriesAdd(List<string> Added,int Skipped);

public sealed partial class Providers
{
    static readonly string[] AnimeRelations={"前传","续集","续篇","前篇","后篇","番外篇","主线故事","总集篇","不同演绎","系列","衍生","衍生作品","外传","重制版","剧场版"};
    internal async Task<RelationList> Related(string source,long id,CancellationToken ct)
    {
        var rows=new List<SeriesMember>();
        if(id<=0)throw new ArgumentException("请先匹配作品。");
        if(source=="bgm"){
            var json=await Request(Bangumi+$"subjects/{id}/subjects",ct);
            if(json.ValueKind!=JsonValueKind.Array)throw new ProviderException("无法读取 Bangumi 关联作品。");
            foreach(var item in json.Items()){
                var relation=item.S("relation");var target=item.L("id");
                if(target<=0||target==id||item.I("type")!=2||item.B("nsfw")||!AnimeRelations.Contains(relation))continue;
                var index=AnimeIndex.Get(target);
                var original=item.S("name",index?.Original??"");
                var title=item.S("name_cn",index?.Titles.FirstOrDefault()??original);
                var picture=item.At("images");
                rows.Add(new(source,target,MediaNames.SeasonFromTitle(title+" "+original),title,original,
                    BangumiNetwork.Cover(picture.S("large",picture.S("common",picture.S("medium")))),relation,
                    item.Year("date")??(index is {Year:>0}?index.Year:null),item.Date("date"),0));
            }
        }else if(source=="tmdbMovie"){
            var token=Token("tmdb");
            var movie=await Request(Tmdb+$"movie/{id}?language=zh-CN",ct,token);
            var collection=movie.At("belongs_to_collection").L("id");
            if(collection>0){
                var json=await Request(Tmdb+$"collection/{collection}?language=zh-CN",ct,token);
                foreach(var item in json.At("parts").Items().Where(x=>!x.B("adult"))){
                    var m=TmdbMeta(item,source);
                    rows.Add(new(source,m.Id,1,m.Title,m.Original,m.Poster,"同系列",m.Year,m.Premiere,1,m.Summary));
                }
            }
        }else if(source=="tmdbTv"){
            var show=await Request(Tmdb+$"tv/{id}?language=zh-CN",ct,Token("tmdb"));
            foreach(var item in show.At("seasons").Items()){
                int season=item.I("season_number",-1);
                if(season is <1 or >99)continue;
                var image=TImage("poster",item.S("poster_path",show.S("poster_path")));
                rows.Add(new(source,id,season,show.S("name",show.S("original_name")),show.S("original_name"),image,
                    $"第 {season} 季",item.Year("air_date"),item.Date("air_date"),item.I("episode_count"),item.S("overview")));
            }
        }else if(source=="maze"){
            var show=await Request(Maze+"shows/"+id,ct);
            var seasons=await Request(Maze+"shows/"+id+"/seasons",ct);
            foreach(var item in seasons.Items()){
                int season=item.I("number",-1);
                if(season is <1 or >99)continue;
                var image=item.At("image");
                rows.Add(new(source,id,season,show.S("name"),show.S("name"),
                    image.S("original",image.S("medium",show.At("image").S("medium"))),
                    $"第 {season} 季",item.Year("premiereDate"),item.Date("premiereDate"),item.I("episodeOrder"),Strip(item.S("summary"))));
            }
        }else throw new ArgumentException("未关联支持系列的资料源。");
        return new(DateTimeOffset.UtcNow,rows.Where(x=>x.Id>0&&x.Title.Length>0).DistinctBy(x=>x.Key)
            .Select(x=>x with{Poster=ImageCache.Trusted(x.Poster)?x.Poster:""}).ToList());
    }
}

public sealed partial class Catalog
{
    readonly SemaphoreSlim seriesGate=new(1,1);
    static string SeriesKey(string source,long id)=>source+"-"+id;
    static SeriesMember AsMember(Work w)=>new(w.Source,w.SourceId,w.Season,w.Title,w.Original,w.Poster,"当前作品",
        w.Year,w.Premiere,w.Total,w.Summary);
    // Discovery has a Bangumi subject, not a library ID. Never insert a placeholder work.
    readonly record struct SeriesOrigin(string WorkId,SeriesMember? Preview=null)
    {
        public SeriesMember Resolve(Library db)=>Preview??AsMember(db.Get(WorkId));
        public Library Read(LibraryStore store)=>Preview==null?store.Read():new(){Relations=store.ReadRelations()};
    }
    async Task<SeriesOrigin> SeriesOriginFor(JsonElement args,CancellationToken ct)
    {
        var id=args.S("id");
        if(id!="")return new(id);
        var entry=await KnownPremiere(args.I("year"),args.I("month",-1),args.L("subjectId"),ct,args.B("fromSearch"));
        ct.ThrowIfCancellationRequested();
        var m=entry.Subject;
        return new("",new("bgm",m.Id,entry.Season,m.Title,m.Original,m.Poster,"当前作品",m.Year,m.Premiere,m.Total,m.Summary,
            ProvisionalTotal:m.ProvisionalTotal){
            Rating=m.Rating,Type=m.Type,Tags=m.Tags,Credits=m.Credits,SearchNames=m.SearchNames
        });
    }
    static Work? Owned(Library db,SeriesMember m)=>db.Works.Find(w=>
        m.Source=="bgm"?w.BangumiId==m.Id||w.Source=="bgm"&&w.SourceId==m.Id:
        w.Source==m.Source&&w.SourceId==m.Id&&w.Season==m.Season);
    // Walk the graph, including multi-hop sequels. A cycle or a second path cannot duplicate a work.
    static (List<SeriesMember> Members,List<long> Missing) Walk(Library db,SeriesMember root)
    {
        var queue=new Queue<SeriesMember>();queue.Enqueue(root);
        var seen=new Dictionary<string,SeriesMember>{{root.Key,root}};
        var missing=new List<long>();
        if(root.Source is "tmdbTv" or "maze"){
            foreach(var season in db.Works.Where(w=>w.Source==root.Source&&w.SourceId==root.Id&&w.Season!=root.Season)){
                var member=AsMember(season) with{Relation="第 "+season.Season+" 季"};
                seen.TryAdd(member.Key,member);
            }
        }
        while(queue.TryDequeue(out var current)){
            if(!db.Relations.TryGetValue(SeriesKey(current.Source,current.Id),out var list)||
               list.Updated<DateTimeOffset.UtcNow.AddDays(-7))missing.Add(current.Id);
            if(list==null)continue;
            foreach(var child in list.Items){
                if(child.Source!=root.Source)continue;
                if(seen.TryGetValue(child.Key,out var existing)){
                    seen[child.Key]=existing with{Year=existing.Year??child.Year,Premiere=existing.Premiere??child.Premiere};
                    continue;
                }
                int distance=current.Distance+(child.Relation is "前传" or "前篇"?-1:1);
                var member=child with{Distance=distance};
                seen.Add(member.Key,member);
                if(member.Source=="bgm")queue.Enqueue(member);
            }
        }
        var anchorYear=seen[root.Key].Year??seen.Values.Where(m=>m.Distance>0).Min(m=>m.Year)??int.MaxValue;
        var ordered=seen.Values.OrderBy(m=>m.Source is "tmdbTv" or "maze"?m.Season:m.Year??anchorYear)
            .ThenBy(m=>m.Source=="bgm"?m.Distance:0).ThenBy(m=>m.Premiere?.DayOfYear??180).ThenBy(m=>m.Id).ToList();
        return (ordered,missing);
    }
    public Task<SeriesPage> Series(string id,bool online,CancellationToken ct)=>Series(new SeriesOrigin(id),online,ct);
    async Task<SeriesPage> Series(SeriesOrigin origin,bool online,CancellationToken ct,bool initial=false)
    {
        await seriesGate.WaitAsync(ct);
        try{
            var db=origin.Read(Store);var w=origin.Resolve(db);
            if(w.Id<=0||w.Source is not ("bgm" or "tmdbTv" or "tmdbMovie" or "maze"))return new(new(),false,"");
            var graph=Walk(db,w);
            string warning="";
            var fresh=new Dictionary<string,RelationList>();
            if(online){
                // Use cached relations or the current title only. Further hops require "继续加载".
                int limit=initial?(graph.Members.Count>1?0:1):8;
                for(int i=0;graph.Missing.Count>0&&i<limit;i++){
                    long next=graph.Missing[0];
                    var key=SeriesKey(w.Source,next);
                    try{
                        var data=await Online.Related(w.Source,next,ct);
                        fresh[key]=db.Relations[key]=data;
                        graph=Walk(db,w);
                    }catch(ProviderException ex){warning=ex.Message;break;}
                }
                ct.ThrowIfCancellationRequested();
                if(fresh.Count>0){
                    void Merge(Dictionary<string,RelationList> relations){
                        foreach(var pair in fresh)relations[pair.Key]=pair.Value;
                    }
                    if(origin.Preview!=null)Store.UpdateRelations(Merge);
                    else Store.Update(current=>{
                        var live=origin.Resolve(current);
                        if(live.Source!=w.Source||live.Id!=w.Id||live.Season!=w.Season)
                            throw new InvalidOperationException("关联条目已变化，请重新加载系列。");
                        Merge(current.Relations);
                    });
                }
            }
            return new(graph.Members,graph.Missing.Count>0,warning);
        }finally{seriesGate.Release();}
    }
    static SeriesMember Member(Library db,SeriesMember anchor,string key)=>
        Walk(db,anchor).Members.Find(x=>x.Key==key)??throw new ArgumentException("作品未在这个系列中，请更新系列。");
    public Task<Meta> SeriesDetails(string id,string key,CancellationToken ct)=>SeriesDetails(new SeriesOrigin(id),key,ct);
    async Task<Meta> SeriesDetails(SeriesOrigin origin,string key,CancellationToken ct)
    {
        var db=origin.Read(Store);var entry=Member(db,origin.Resolve(db),key);
        var details=await Online.Details(entry.Source,entry.Id,entry.Season,ct,preview:true);
        ct.ThrowIfCancellationRequested();
        // Keep only the fields shown by a series tile and its preview. Preserve each edge's
        // relationship and expiry. Merely viewing a title must never create a collection entry.
        if(details.Source==entry.Source&&details.Id==entry.Id)Store.UpdateRelations(relations=>{
            foreach(var edges in relations.Values){
                int index=edges.Items.FindIndex(x=>x.Key==key);
                if(index<0)continue;
                var old=edges.Items[index];
                edges.Items[index]=old with{
                    Rating=details.Rating??old.Rating,Type=details.Type!=""?details.Type:old.Type,
                    Credits=details.Credits!=""?details.Credits:old.Credits,Tags=details.Tags!=""?details.Tags:old.Tags,
                    SearchNames=details.SearchNames.Count>0?ArtTitles.Clean(details.SearchNames):old.SearchNames,
                    Year=details.Year??old.Year,Premiere=details.Premiere??old.Premiere,
                    Summary=string.IsNullOrWhiteSpace(details.Summary)?old.Summary:details.Summary,
                    Poster=ImageCache.Trusted(details.Poster)?details.Poster:old.Poster,
                    Total=details.Total>0?details.Total:old.Total,
                    ProvisionalTotal=details.Total>0?details.ProvisionalTotal:old.ProvisionalTotal
                };
            }
        });
        return details;
    }
    public SeriesAdd AddSeries(string id,string key,bool all)=>AddSeries(new SeriesOrigin(id),key,all);
    SeriesAdd AddSeries(SeriesOrigin origin,string key,bool all,string skipWishPromptFor="")
    {
        return Store.Change(db=>{
            var anchor=origin.Resolve(db);
            var members=all?Walk(db,anchor).Members:new List<SeriesMember>{Member(db,anchor,key)};
            var ids=new List<string>();int skipped=0;
            foreach(var m in members){
                if(Owned(db,m)!=null){skipped++;continue;}
                if(m.Id<=0||m.Source!=anchor.Source||m.Season is <1 or >99)continue;
                var kind=m.Source is "tmdbTv" or "maze"?db.Get(origin.WorkId).Kind:m.Kind;
                var entry=new Work{Kind=kind,Key="series:"+m.Key,Season=m.Season,Title=m.Title,
                    Query=m.Original.Length==0?m.Title:m.Original,Manual=true};
                Apply(entry,m.Metadata(),true);
                // Relation results are summaries. A normal refresh will fetch the full metadata and cache images.
                entry.Fetched=null;entry.LastAttempt=null;
                db.Works.Add(entry);ids.Add(entry.Id);
                QueueNewAnime(db,entry);
            }
            if(!all&&anchor.Source=="bgm"&&ids.Count==1)RememberPublicWishChoice(db.Settings,skipWishPromptFor);
            return new SeriesAdd(ids,skipped);
        });
    }
}
