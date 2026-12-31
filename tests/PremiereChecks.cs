using ATF;
using System.Net;
using System.Text;
using System.Text.Json;

public static partial class Checks
{
    sealed class ImmediateProgress:IProgress<ProgressEvent>
    {
        readonly Action<ProgressEvent> callback;
        public ImmediateProgress(Action<ProgressEvent> callback)=>this.callback=callback;
        public void Report(ProgressEvent item)=>callback(item);
    }
    sealed class MonthHttp:HttpMessageHandler
    {
        public string Mode="";
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            var uri=request.RequestUri!;
            if(request.Method!=HttpMethod.Get||request.Headers.Authorization!=null||uri.Host!="api.bgm.tv"||
               uri.AbsolutePath!="/v0/subjects"||!uri.Query.Contains("type=2&year=2026&")||uri.Query.Contains("month=0")||!uri.Query.Contains("&sort=date"))
                throw new InvalidOperationException("Unexpected request for a public month");
            var q=System.Web.HttpUtility.ParseQueryString(uri.Query);
            int offset=int.Parse(q["offset"]!),month=int.Parse(q["month"]??"0");
            if(Mode=="offline"||offset>0&&Mode=="partial")throw new HttpRequestException();
            string prefix="2026-"+(month==0?"01":month.ToString("00"));
            object Show(int id,string title,string? date,int type=2,bool nsfw=false,int wish=40)=>new{
                id,type,nsfw,name=id==840001?"あさの手紙":"原名 "+id,name_cn=title,date,
                platform="TV",eps=12,summary="这是新番的简介。",rating=new{score=8.2},
                images=new{common="https://lain.bgm.tv/pic/cover/c/test.jpg",
                    large=id==840002?"https://example.invalid/injected":"https://lain.bgm.tv/pic/cover/l/test.jpg"},
                collection=new{wish,doing=300,collect=160,on_hold=5,dropped=1},
                infobox=new object[]{
                    new{key="别名",value=new[]{new{k="英语",v="Letters of Dawn"},new{k="罗马字",v="Asa no Tegami"},
                        new{k="",v="Asa no Tegami"},new{k="",v="https://example.invalid/"}}},
                    new{key="导演",value="导演名字"}
                }
            };
            object[] first={Show(840001,"晨光来信",prefix+"-04"),Show(840002,"未定动画",null),
                Show(840003,"书籍",prefix+"-03",1),Show(840004,"隐藏",prefix+"-07",nsfw:true)};
            object[] second={Show(840001,"重复数据",prefix+"-04"),Show(840005,"晨光来信 第二季",month==0?"2026-12-19":prefix+"-19",wish:101),
                Show(840006,"跨月","2025-05-01"),new{id=840007,type=2,name="海港第二十一季",platform="WEB",date=prefix+"-27"}};
            object payload=Mode switch{
                "bad"=>new{data="oops"},
                "empty"=>new{total=0,offset,data=Array.Empty<object>()},
                "repeat"=>new{total=8,offset,data=first},
                "short" when offset>0=>new{total=8,offset,data=Array.Empty<object>()},
                _=>new{total=8,offset,data=offset==0?first:second}
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){
                Content=new StringContent(Json.Write(payload),Encoding.UTF8,"application/json")});
        }
    }

    static async Task PremiereChecks(bool network)
    {
        var keys=new MemorySecrets();
        keys.Set("bgm","must-not-be-sent");keys.Set("tmdb","must-not-be-sent");
        var http=new MonthHttp();
        using var net=new Providers(keys,http);
        using var art=new ImageCache(Temp("months/art"));
        using var db=new LibraryStore(Temp("months"));
        var catalog=new Catalog(db,net,art,keys);
        var ct=CancellationToken.None;
        async Task Fails<T>(Task task,string why)where T:Exception{
            try{await task;}catch(T){Ok(true,why);return;}
            throw new Exception("Expected "+typeof(T).Name+" · "+why);
        }
        await Fails<ArgumentException>(catalog.Premieres(2026,13,false,ct),"invalid month");
        await Fails<ArgumentException>(catalog.Premieres(0,1,false,ct),"invalid year");
        await Fails<OperationCanceledException>(catalog.Premieres(2026,2,false,new CancellationToken(true)),"cancellation");
        Eq(http.Calls,0,"no unwanted traffic");
        var months=await Task.WhenAll(Enumerable.Range(0,3).Select(_=>catalog.Premieres(2026,1,false,ct)));
        Eq(http.Calls,2,"read all pages only once");var page=months[0];
        Eq(page.Items.Count,4,"exclude duplicates, adult, date mismatch and books");
        Eq(db.Read().Works.Count,0,"browsing does not collect");
        Ok(page.Complete&&page.Warning==""&&!page.Cached,"initial month");
        var first=page.Items[0];
        Eq(first.Heat,506L,"popularity is all five collection states");
        Eq(first.Wishes,40,"wish count");Eq(first.Watching,300,"watch count");
        Eq(first.Subject.Premiere,new DateOnly(2026,1,4),"premiere day");
        Eq(first.Subject.Summary,"这是新番的简介。","description");
        Eq(first.Subject.Rating,8.2m,"rating");
        Ok(first.Subject.Poster.Contains("/l/")&&first.Thumbnail.Contains("/c/"),"separate image sizes");
        Ok(first.Subject.SearchNames.Any(x=>x.Language=="en"&&x.Text=="Letters of Dawn"),"labeled English");
        Eq(first.Subject.SearchNames.Count(x=>x.Text=="Asa no Tegami"),1,"duplicate aliases");
        Ok(first.Subject.SearchNames.All(x=>!x.Text.Contains("://")),"ignore links");
        Ok(page.Items[1].Subject.Premiere==null,"no guesses about opening dates");
        Eq(page.Items[1].Subject.Poster,"","unapproved artwork rejected");
        Eq(page.Items[2].Season,2,"season number");
        Eq(page.Items[3].Season,21,"large Chinese season in provider title");
        Eq(page.Items[2].Wishes,101,"higher wish title on page two");
        Ok(page.Items[3].Heat==null&&page.Items[3].Wishes==null,"missing counters stay unknown");
        Ok(AnimeIndex.Get(240386)!.English.Contains("VINLAND SAGA"),"offline index language label");
        await Fails<ArgumentException>(catalog.AddPremiere(2026,1,840003,ct),"cannot invent members");
        await Fails<ArgumentException>(catalog.AddPremiere(2026,2,840001,ct),"cannot substitute another month");
        var added=await Task.WhenAll(Enumerable.Range(0,3).Select(_=>catalog.AddPremiere(2026,1,840001,ct)));
        Eq(added.Count(x=>x.Created),1,"concurrent add only once");
        Eq(added.Select(x=>x.Id).Distinct().Count(),1,"same identity");
        var saved=db.Read().Works.Single();
        Ok(saved.Status==1&&saved.BangumiId==840001&&saved.Confirmed&&saved.Manual&&saved.Fetched==null,"pending metadata");
        Ok(saved.PendingBangumi==null&&saved.Private,"default offline and private");
        Eq(saved.SearchNames.Count,first.Subject.SearchNames.Count,"store search names");
        var edited=Json.Clone(saved);
        LibraryActions.Edit(edited,Json.Read<JsonElement>("{\"season\":3}"));
        Ok(edited.SearchNames.Count==0&&edited.Premiere==null,"reassignment drops prior aliases and premiere");
        db.Update(lib=>{
            var w=lib.Works.Single();w.Status=3;w.Score=9;w.TrialMs=700123;w.Comment="保留";
            lib.Settings.BangumiUser="demo";lib.Settings.BangumiSync=true;
            lib.Settings.FetchMetadata=false;
        });
        var other=await catalog.AddPremiere(2026,1,840005,ct);
        Ok(db.Read().Get(other.Id).PendingBangumi is {CreateOnly:true,Private:true,Subject:840005,Status:1},"private opt-in queue");
        db.Update(lib=>{
            var w=lib.Get(other.Id);
            w.PendingFinish="old";
            Catalog.SetStatus(lib,w,0);
            LibraryActions.Rate(w,0,8,"只保留在本机");
        });
        Ok(db.Read().Get(other.Id) is {Status:0,Score:8,PendingBangumi:null,PendingFinish:""},"unmark drops pending work, not local review");
        var reactivate=await Task.WhenAll(Enumerable.Range(0,2).Select(_=>catalog.AddPremiere(2026,1,840005,ct)));
        Ok(reactivate.All(x=>x.Id==other.Id)&&reactivate.Count(x=>x.Created)==1&&db.Read().Works.Count==2,"re-add once without duplicating");
        Ok(db.Read().Get(other.Id) is {Status:1,Score:8,Comment:"只保留在本机",PendingBangumi:{CreateOnly:true,Status:1}},"re-add reuses record and respects cloud");
        var copy=await catalog.AddPremiere(2026,1,840001,ct);
        Ok(!copy.Created&&db.Read().Get(copy.Id) is {Status:3,Score:9,TrialMs:700123,Comment:"保留"},"existing state preserved");
        var f=Fixture("month-files/Letters of Dawn - 01.mkv");
        Fixture("month-files/Letters of Dawn - 01.zh-Hans.ass");
        Fixture("month-files/晨光来信 第二季 - 02.mkv");
        var root=new MediaRoot{Kind=Media.Anime,Path=Path.GetDirectoryName(f)!};
        var scan=catalog.Scan(new[]{root},ct);
        Eq(scan.Created,0,"both release languages attach to existing wishes");
        Eq(scan.Videos,2,"file attachment count");
        Eq(db.Read().Get(saved.Id).Files.Single().Subs.Count,1,"subtitle attachment");
        Eq(db.Read().Get(other.Id).Files.Single().Number,2m,"separate season");
        Eq(catalog.Scan(null,ct).Created,0,"second scan doesn't duplicate");
        Eq(db.Read().Get(saved.Id).Status,3,"no status reset");
        db.Update(l=>l.Works.Add(new Work{Kind="anime",Title="同名译作",Source="bgm",BangumiId=890000,SourceId=890000,
            SearchNames=new(){new("Asa no Tegami","roman")}}));
        Fixture("month-files/Asa no Tegami - 03.mkv");
        Eq(catalog.Scan(null,ct).Created,1,"ambiguous alias never merged");
        Eq(db.Read().Get(saved.Id).Files.Count,1,"unrelated file not bound");
        Fixture("month-files/Letters of Dawn (2020) - 04.mkv");
        Eq(catalog.Scan(null,ct).Created,1,"wrong year not attached");
        http.Mode="partial";
        var partial=await catalog.Premieres(2026,2,true,ct);
        Ok(!partial.Complete&&partial.Items.Count==2&&partial.Warning!="","partly loaded month flagged");
        var persisted=await catalog.Premieres(2026,1,true,ct);
        Ok(persisted.Cached&&persisted.Complete&&persisted.Items.Count==4&&persisted.Warning!="","preserve complete cache when second page fails");
        http.Mode="offline";
        var reader=new Catalog(db,net,art,keys);
        int before=http.Calls;
        var cache=await reader.Premieres(2026,1,false,ct);
        Eq(http.Calls,before,"warm cache on next session");
        Eq(cache.Items[0].Subject.Premiere,first.Subject.Premiere,"cache date");
        Ok(cache.Cached&&cache.Complete,"warm cache");
        await Fails<ProviderException>(reader.Premieres(2026,2,false,ct),"don't persist partial data");
        Ok((await reader.Premieres(2026,1,true,ct)).Warning!="","offline cache warning");
        http.Mode="bad";await Fails<ProviderException>(reader.Premieres(2026,3,true,ct),"malformed response");
        http.Mode="short";Ok(!(await reader.Premieres(2026,3,true,ct)).Complete,"unexpected empty page");
        http.Mode="repeat";Ok(!(await reader.Premieres(2026,3,true,ct)).Complete,"repeated page");
        http.Mode="empty";Eq((await reader.Premieres(2026,4,false,ct)).Items.Count,0,"empty month");
        http.Mode="";
        using(var pause=new CancellationTokenSource()){
            var cancelAfterPreview=new ImmediateProgress(evt=>{
                if(evt.Preview is {Complete:false,Month:0} partial&&partial.Items.Count>0)pause.Cancel();
            });
            await Fails<OperationCanceledException>(catalog.Premieres(2026,0,false,pause.Token,cancelAfterPreview),"cancel year after first nonempty page");
        }
        var slices=new List<ProgressEvent>();
        var year=await catalog.Premieres(2026,0,false,ct,new ImmediateProgress(slices.Add));
        var preview=slices.Single(x=>x.Preview!=null);
        Ok(preview.Preview is {Complete:false,Month:0,Year:2026}&&preview.Preview.Items.Count>0&&
            preview.Preview.Items.Count<year.Items.Count&&preview.Total>preview.Current&&preview.Current>0,
            "first pageable slice is separate from the finished annual directory");
        Ok(year.Month==0&&year.Items.Count==4&&year.Complete&&!year.Cached,"full year, all pages, no duplicates or foreign dates");
        Ok(year.Items.Select(x=>x.Subject.Premiere?.Month).ToHashSet().SetEquals(new int?[]{1,12,null}),"year includes undated premieres and both ends of year");
        http.Mode="offline";
        var offlineYear=await new Catalog(db,net,art,keys).Premieres(2026,0,false,ct);
        Ok(offlineYear.Cached&&offlineYear.Items.Count==year.Items.Count,"annual directory reopens offline");
        slices.Clear();
        Ok((await catalog.Premieres(2026,0,true,ct,new ImmediateProgress(slices.Add))).Warning!="","annual refresh keeps complete cache on failure");
        Ok(slices.First().Preview is {Complete:true,Cached:true,Month:0},"show annual cache before revalidation");
        var yearAdded=await catalog.AddPremiere(2026,0,840007,ct);
        Ok(db.Read().Get(yearAdded.Id).BangumiId==840007,"yearly preview adds exact subject");
        await Fails<ArgumentException>(catalog.Premieres(2026,-1,false,ct),"negative period");
        Eq(db.Check(),"ok","cache integrity");
        var query="A & B + 晨光来信 #03";
        Eq(LibraryActions.SearchUrl("nyaa",query),"https://nyaa.si/?f=0&c=0_0&q="+Uri.EscapeDataString(query),"encoded Nyaa");
        Eq(LibraryActions.SearchUrl("dmhy",query),"https://share.dmhy.org/topics/list?keyword="+Uri.EscapeDataString(query),"encoded DMHY");
        Throws<ArgumentException>(()=>LibraryActions.SearchUrl("unknown",query),"site allowlist");
        Console.WriteLine($"Monthly catalogue · {count}");
        if(network){
            var empty=new MemorySecrets();
            using var live=new Providers(empty);
            using var data=new LibraryStore(Temp("public-month"));
            var service=new Catalog(data,live,art,empty);
            foreach(var month in new[]{1,12}){
                var actual=await service.Premieres(2026,month,true,ct);
                Ok(actual.Complete&&actual.Items.Count>0,"complete public catalogue "+actual.Warning);
                Ok(actual.Items.All(x=>x.Subject.Premiere==null||x.Subject.Premiere.Value.Month==month),"live dates");
                Ok(actual.Items.Any(x=>x.Subject.Summary!=""&&x.Subject.Poster!=""&&x.Wishes>0&&x.Heat>=x.Wishes),"usable live metadata");
                Eq(actual.Items.Select(x=>x.Subject.Id).Distinct().Count(),actual.Items.Count,"unique IDs");
                Console.WriteLine($"Bangumi · 2026-{month:00} · {actual.Items.Count} titles, {actual.Items.Count(e=>e.Subject.Type is "TV" or "WEB")} TV/WEB, {actual.Items.Count(x=>x.Subject.Premiere==null)} undated");
            }
            Eq(data.Read().Works.Count,0,"online browse did not add entries");
        }
    }
}
