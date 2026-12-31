using ATF;
using System.Net;
using System.Text;

public static partial class Checks
{
    sealed class DiscoverHttp:HttpMessageHandler
    {
        public bool Offline,EpisodeFailure;
        public string EpisodePaging="";
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)
        {
            Calls++;
            var uri=r.RequestUri!;
            if(r.Method!=HttpMethod.Get||uri.Host!="api.themoviedb.org"&&r.Headers.Authorization!=null)
                throw new Exception("Unexpected write or credential on public request");
            if(Offline||EpisodeFailure&&uri.AbsolutePath=="/v0/episodes")throw new HttpRequestException();
            object Link(long id,string relation,int type=2)=>new{id,type,relation,name="Test "+id,name_cn="系列 "+id,date=(2000+id%10)+"-01-01"};
            object value=uri.AbsolutePath switch{
                "/calendar"=>new[]{new{weekday=new{id=4},items=new[]{new{id=820001,air_date="2026-12-17",air_weekday=4},new{id=820002,air_date="tba",air_weekday=0}}}},
                "/v0/subjects/820001/subjects"=>new[]{Link(820002,"续集"),Link(820003,"原声集",3),Link(820004,"书籍",1),Link(820005,"角色出演")},
                "/v0/subjects/820002/subjects"=>new[]{Link(820001,"前传"),Link(820006,"番外篇"),Link(820007,"续集")},
                "/v0/subjects/820006/subjects"=>new[]{Link(820007,"续集")},
                "/v0/subjects/820007/subjects"=>new[]{Link(820002,"前传")},
                "/v0/subjects/820007"=>new{id=820007,type=2,name="Series VII",date="2026-12-17",summary="Description",eps=3,total_episodes=5},
                "/v0/subjects/820008"=>new{id=820008,type=2,name="Ongoing",eps=0,total_episodes=11},
                "/v0/episodes" when EpisodePaging!=""&&uri.Query.EndsWith("offset=0")=>
                    new{total=2,data=new[]{new{id=1,sort=1,airdate="2027-01-01"}}},
                "/v0/episodes" when EpisodePaging=="empty"=>new{total=2,data=Array.Empty<object>()},
                "/v0/episodes" when EpisodePaging=="repeat"=>new{total=2,data=new[]{new{id=1,sort=1}}},
                "/v0/episodes" when EpisodePaging=="split"&&uri.Query.EndsWith("offset=1")=>
                    new{total=2,data=new[]{new{id=2,sort=2,airdate="2027-01-08"}}},
                "/v0/episodes"=>new{total=2,data=new[]{new{id=1,sort=1,airdate="2026-12-17"},new{id=2,sort=2,airdate="TBA"}}},
                "/3/movie/26"=>new{belongs_to_collection=new{id=42}},
                "/3/collection/42"=>new{parts=new[]{new{id=26,title="A",release_date="1980-02-02"},new{id=28,title="B",release_date="1981-02-02"}}},
                "/3/tv/57"=>new{name="Sea",seasons=new[]{new{season_number=0},new{season_number=1},new{season_number=2}}},
                "/shows/66"=>new{name="River"},
                "/shows/66/seasons"=>new[]{new{number=1},new{number=2}},
                _=>throw new Exception("Unexpected discovery request "+uri.AbsolutePath)
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Json.Write(value),Encoding.UTF8,"application/json")});
        }
    }
    static async Task DiscoveryChecks(bool network)
    {
        using var store=new LibraryStore(Temp("series"));
        var fake=new DiscoverHttp();
        var keys=new MemorySecrets();
        keys.Set("tmdb","fixture");
        using var net=new Providers(keys,fake);
        using var art=new ImageCache(Temp("series/art"));
        var service=new Catalog(store,net,art,keys);
        var ct=CancellationToken.None;
        Work Seed(string source,long id,string kind,int status=1)=>new(){Source=source,Kind=kind,Title="Test "+id,
            SourceId=id,BangumiId=source=="bgm"?id:null,Status=status,Comment="test",Score=8,Confirmed=true};
        var first=Seed("bgm",820001,"anime",3);var second=Seed("bgm",820002,"anime",2);
        var tv=Seed("tmdbTv",57,"tv");var movie=Seed("tmdbMovie",26,"movie");var maze=Seed("maze",66,"tv");
        store.Update(db=>{
            db.Works.AddRange(new[]{first,second,tv,movie,maze});
            db.Settings.BangumiSync=true;db.Settings.BangumiUser="test";
        });
        var cal=await service.Calendar(false,ct);
        Eq(cal.Items.Count,2,"weekly slots");Eq(cal.Items[1].Weekday,4,"day fallback");
        Eq(cal.Items[1].Premiere,null,"no fake premiere");
        Eq(cal.Items[0].Premiere,new DateOnly(2026,12,17),"premiere");
        await service.Calendar(false,ct);Eq(fake.Calls,1,"calendar throttled");
        fake.Offline=true;
        try{await service.Calendar(true,ct);throw new Exception("offline request succeeded");}catch(ProviderException){}
        Eq(store.Read().Calendar.Items.Count,2,"keep old calendar offline");fake.Offline=false;
        var series=await service.Series(first.Id,true,ct);
        Ok(!series.More&&series.Message=="","complete series");
        Eq(series.Members.Count,4,"graph cycle, non-anime and unrelated titles excluded");
        Eq(series.Members.Last().Id,820007L,"multi-hop member");
        var calls=fake.Calls;fake.Offline=true;
        Eq((await service.Series(second.Id,true,ct)).Members.Count,4,"offline cached series available from sequel");
        Eq(fake.Calls,calls,"reuse relation cache");
        fake.Offline=false;
        var preview=await service.SeriesDetails(first.Id,series.Members.Last().Key,ct);
        Eq(preview.Summary,"Description","preview");
        Eq(fake.Calls,calls+1,"preview does not wait for an entire episode listing");
        var details=await net.Details("bgm",820007,1,ct);
        Eq(details.Episodes[0].AirDate,new DateOnly(2026,12,17),"episode date");
        Eq(details.Episodes[1].AirDate,null,"unknown episode date");
        Eq(details.Total,3,"chapter count including extras cannot override the announced total");
        fake.EpisodeFailure=true;
        var incomplete=await net.Details("bgm",820007,1,ct);
        var work=Seed("bgm",820007,"anime");
        Catalog.Apply(work,details,false);
        Catalog.Apply(work,incomplete,false);
        Ok(incomplete.EpisodesIncomplete&&work.Fetched==null&&work.LastAttempt!=null,"partial read eligible for retry");
        Eq(work.Episodes.Count,2,"do not discard dates if the episodes endpoint is unavailable");
        fake.EpisodeFailure=false;
        foreach(var mode in new[]{"empty","repeat"}){
            fake.EpisodePaging=mode;
            var partial=await net.Details("bgm",820008,1,ct);
            var known=Seed("bgm",820008,"anime");
            known.Total=8;known.Episodes=details.Episodes;
            Catalog.Apply(known,partial,false);
            Ok(partial.EpisodesIncomplete&&known.Fetched==null,"incomplete episode pagination "+mode);
            Eq(known.Episodes.Count,2,"do not replace known episodes with one page");
            Eq(known.Episodes[0].AirDate,new DateOnly(2026,12,17),"preserve prior dates until complete");
            Ok(known.Total==8&&!known.ProvisionalTotal,"failed episode page must not change the final episode");
        }
        fake.EpisodePaging="split";
        var split=await net.Details("bgm",820008,1,ct);
        Ok(!split.EpisodesIncomplete&&split.Episodes.Count==2&&split.Episodes[1].AirDate==new DateOnly(2027,1,8),
            "advance episode pages by the received count");
        fake.EpisodePaging="";
        fake.Offline=true;
        var offline=await service.Series(first.Id,true,ct);
        Eq(offline.Members.Single(m=>m.Id==820007).Summary,"Description","a previously opened series preview remains readable offline");
        fake.Offline=false;
        var current=await net.Details("bgm",820008,1,ct);
        Eq(current.Total,2,"only count known regular entries");
        Ok(current.ProvisionalTotal,"no finale inferred from a database chapter count");
        Eq(store.Read().Works.Count,5,"preview not added");
        Throws<ArgumentException>(()=>service.AddSeries(first.Id,"bgm-820003",false),"unrelated item rejected");
        var added=service.AddSeries(first.Id,"",true);
        Eq(added.Added.Count,2,"bulk adds only missing");Eq(added.Skipped,2,"skipped existing");
        Eq(service.AddSeries(first.Id,"",true).Added.Count,0,"idempotent");
        var saved=store.Read();
        Eq(saved.Get(first.Id).Status,3,"keep watching");Eq(saved.Get(second.Id).Status,2,"keep finished");
        Eq(saved.Get(second.Id).Score,8,"keep reviews");
        Ok(added.Added.All(id=>saved.Get(id).PendingBangumi is {CreateOnly:true,Status:1,Private:true}),"queue new unwatched items only");
        foreach(var root in new[]{tv,maze,movie}){
            var set=await service.Series(root.Id,true,ct);
            Eq(set.Members.Count,2,"collection "+root.Source);
            var result=service.AddSeries(root.Id,set.Members.Last().Key,false);
            Eq(result.Added.Count,1,"add collection member "+root.Source);
            var member=store.Read().Get(result.Added[0]);
            Eq(member.Kind,root.Kind,"keep kind "+root.Source);
            Eq(member.Season,root.Kind=="movie"?1:2,"match season "+root.Source);
        }
        if(network){
            using var live=new Providers(new MemorySecrets());
            var week=await live.Broadcasts(ct);
            Ok(week.Items.Count>0&&week.Items.All(x=>x.Weekday is >=1 and <=7),"public Bangumi weekly list");
            var anime=Seed("bgm",240386,"anime");
            store.Update(db=>db.Works.Add(anime));
            var visitor=new Catalog(store,live,art,new MemorySecrets());
            var relations=await visitor.Series(anime.Id,true,ct);
            Ok(relations.Members.Any(m=>m.Id==296739)&&relations.Members.All(m=>m.Source=="bgm"),"real sequel");
            var card=await visitor.SeriesDetails(anime.Id,"bgm-296739",ct);
            Ok(card.Summary!=""&&card.Episodes.Count==0,"public subject preview only");
            var sequel=await live.Details("bgm",card.Id,2,ct);
            Console.WriteLine($"Public broadcast list {week.Items.Count}, graph {relations.Members.Count}, episodes {sequel.Episodes.Count}, dated {sequel.Episodes.Count(e=>e.AirDate!=null)}");
            Ok(sequel.Episodes.Any(e=>e.AirDate!=null),"public episode dates");
        }
        Console.WriteLine($"Calendar and series · {count}");
    }
}
