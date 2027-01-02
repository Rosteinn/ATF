using ATF;
using System.Net;
using System.Text;
using System.Text.Json;

public static partial class Checks
{
    sealed class SearchHttp:HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            var uri=request.RequestUri!;
            if(request.Headers.Authorization!=null||uri.Host!="api.bgm.tv")throw new Exception("Expected anonymous Bangumi search");
            HttpResponseMessage Result(object v)=>new(HttpStatusCode.OK){Content=new StringContent(Json.Write(v),Encoding.UTF8,"application/json")};
            if(uri.AbsolutePath=="/v0/subjects/840011/subjects"&&request.Method==HttpMethod.Get)
                return Result(new[]{new{id=840012,type=2,relation="前传",name="前篇"}});
            if(request.Method!=HttpMethod.Post||uri.AbsolutePath!="/v0/search/subjects")throw new Exception("Unexpected endpoint");
            var body=Json.Read<JsonElement>(await request.Content!.ReadAsStringAsync(ct));
            var filter=body.At("filter");
            Eq(filter.At("type").Items().Single().GetInt32(),2,"animation filter");
            Ok(!filter.B("nsfw",true)&&body.EnumerateObject().Count()==2,"only keyword and filter");
            var offset=int.Parse(System.Web.HttpUtility.ParseQueryString(uri.Query)["offset"]!);
            object Entry(int id,string title,string? date=null,int type=2,bool nsfw=false)=>new{id,type,nsfw,
                name="アニメ",name_cn=title,date,platform="TV",eps=12,rating=new{score=7.8},images=new{large="https://lain.bgm.tv/pic/cover/l/test.jpg"}};
            object[] rows={Entry(840011,"动画 第二季","2022-07-05"),Entry(840011,"重复"),Entry(840013,"未定"),
                Entry(840014,"书籍",type:1),Entry(840015,"不展示",nsfw:true)};
            return body.S("keyword") switch{
                "无结果"=>Result(new{total=0,offset,data=Array.Empty<object>()}),
                "离线"=>throw new HttpRequestException(),
                "损坏"=>Result(new{total=1,offset,data="?"}),
                "错页"=>Result(new{total=5,offset=10,data=rows}),
                "动画" when offset==0=>Result(new{total=6,offset,data=rows}),
                "动画" when offset==5=>Result(new{total=6,offset,data=new[]{Entry(840012,"前篇","2018-03-31")}}),
                _=>throw new InvalidOperationException("Unexpected query or offset")
            };
        }
    }

    static async Task BangumiSearchChecks()
    {
        var keys=new MemorySecrets();keys.Set("bgm","must-not-be-sent");
        var handler=new SearchHttp();
        using var net=new Providers(keys,handler);
        using var art=new ImageCache(Temp("search/art"));
        using var db=new LibraryStore(Temp("search"));
        var catalog=new Catalog(db,net,art,keys);
        Task<object?> Run(string name,object input,CancellationToken ct=default)=>
            catalog.Execute(name,Json.Read<JsonElement>(Json.Write(input)),null,ct);
        async Task Fails<T>(Task task)where T:Exception{
            try{await task;}catch(T){count++;return;}
            throw new Exception("Expected "+typeof(T).Name);
        }
        foreach(var q in new[]{"  ",@"C:\Private\show.mkv","https://example.invalid/secret",new string('x',181)})
            await Fails<ArgumentException>(Run("searchBangumi",new{query=q}));
        await Fails<ArgumentException>(Run("searchBangumi",new{query="动画",offset=-1}));
        await Fails<OperationCanceledException>(Run("searchBangumi",new{query="动画"},new CancellationToken(true)));
        Eq(handler.Calls,0,"do not send invalid queries");
        var first=(BangumiSearchPage)(await Run("searchBangumi",new{query=" 动画 "}))!;
        Eq(first.NextOffset,5,"advance past filtered rows");
        Eq(first.Items.Count,2,"unique animation subjects");
        var item=first.Items[0];
        Ok(item.Subject is {Title:"动画 第二季",Rating:7.8m,Total:12,Year:2022}&&item.Season==2,"preserve season and rating");
        Eq(first.Items[1].Subject.Year,null,"unknown year stays unknown");
        var second=(BangumiSearchPage)(await Run("searchBangumi",new{query="动画",offset=5}))!;
        Ok(second.NextOffset==null&&second.Items.Single().Subject.Year==2018,"cross-year result");
        foreach(var query in new[]{"损坏","错页","离线"})await Fails<ProviderException>(Run("searchBangumi",new{query}));
        Eq(((BangumiSearchPage)(await Run("searchBangumi",new{query="无结果"}))!).Items.Count,0,"empty result");
        await Fails<ArgumentException>(Run("addPremiere",new{fromSearch=true,subjectId=840015}));
        await Fails<ArgumentException>(Run("series",new{fromSearch=true,subjectId=840014}));
        await Fails<ArgumentException>(Run("addPremiere",new{year=2022,month=7,subjectId=840011}));
        var source=new{fromSearch=true,subjectId=840011,initial=true,online=true};
        var series=(SeriesPage)(await Run("series",source))!;
        Ok(series.Members.Any(m=>m.Id==840012),"open related titles from search");
        Eq(db.Read().Works.Count,0,"browsing never creates a library entry");
        Ok(db.ReadSettings().ConfirmPublicWish,"single-title confirmation on by default");
        db.Update(x=>{x.Settings.BangumiUser="wish-test";x.Settings.BangumiSync=true;x.Settings.BangumiPrivate=false;});
        var accept=new{fromSearch=true,subjectId=840011,skipWishPromptFor="wish-test"};
        await Fails<ArgumentException>(Run("addPremiere",new{fromSearch=true,subjectId=840015,skipWishPromptFor="wish-test"}));
        Ok(db.ReadSettings().ConfirmPublicWish,"failed wish cannot opt out");
        var wish=(PremiereAdded)(await Run("addPremiere",accept))!;
        Ok(!db.ReadSettings().ConfirmPublicWish,"successful checked search wish saves opt-out");
        using(var reopened=new LibraryStore(Path.GetDirectoryName(db.Location)!))
            Ok(!reopened.ReadSettings().ConfirmPublicWish,"choice survives reopening the local library");
        await Run("settings",new{motion=false});
        Ok(!db.ReadSettings().ConfirmPublicWish,"unrelated preference keeps opt-out");
        await Run("settings",new{confirmPublicWish=true});
        Ok(db.ReadSettings().ConfirmPublicWish,"settings restore the prompt");
        var work=db.Read().Get(wish.Id);
        Ok(wish.Created&&work.BangumiId==840011&&work.Status==1&&work.Season==2,"add exact search subject");
        db.Update(x=>{x.Get(wish.Id).Status=3;x.Get(wish.Id).Score=9;});
        var again=(PremiereAdded)(await Run("addPremiere",accept))!;
        Ok(db.ReadSettings().ConfirmPublicWish,"existing collection does not suppress prompts");
        Ok(!again.Created&&db.Read().Works.Single() is {Status:3,Score:9},"existing collection stays unchanged");
        db.Update(x=>x.Get(wish.Id).Status=0);
        await Run("addPremiere",new{fromSearch=true,subjectId=840011,skipWishPromptFor="other-user"});
        Ok(db.ReadSettings().ConfirmPublicWish,"stale prompt from another account cannot opt out");
        await Run("settings",new{confirmPublicWish=false});
        await Run("settings",new{bangumiPrivate=true});
        await Run("settings",new{bangumiPrivate=false});
        Ok(db.ReadSettings().ConfirmPublicWish,"switching visibility restores confirmation");
        await Run("settings",new{confirmPublicWish=false});
        await Run("settings",new{bangumiSync=false});
        Ok(db.ReadSettings().ConfirmPublicWish,"disabling sync restores confirmation");
        catalog=new Catalog(db,net,art,keys);
        await Fails<ArgumentException>(Run("addPremiere",new{fromSearch=true,subjectId=840012}));
        Console.WriteLine("Bangumi search · public requests, validation, paging, series and explicit add");
    }
}
