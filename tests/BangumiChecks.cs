using System.Net;
using System.Text;
using System.Text.Json;
using ATF;

public static partial class Checks
{
    sealed class CollectionService:HttpMessageHandler
    {
        public string Login="tester";
        public readonly Dictionary<long,CloudState> Data=new();
        public readonly List<(long Id,string Method,JsonElement Body)> Writes=new();
        public int Reads,EpisodeWrites,EpisodeType=2;
        public List<int> CollectionOffsets=new();
        public bool Offline,RejectPrivate,RejectWrite,FailAck,MissingVisibility,RepeatEpisode;
        public Action? AfterGet,AfterWrite;
        public int Code;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            var uri=req.RequestUri!;
            if(uri.GetLeftPart(UriPartial.Authority)!="https://api.bgm.tv"||req.Headers.Authorization?.Scheme!="Bearer")
                throw new Exception("unexpected origin or credentials");
            HttpResponseMessage Response(object json)=>new(HttpStatusCode.OK){
                Content=new StringContent(Json.Write(json),Encoding.UTF8,"application/json")};
            if(Offline)throw new HttpRequestException();
            if(Code!=0)return new((HttpStatusCode)Code);
            var parts=uri.AbsolutePath.Split('/');
            if(uri.AbsolutePath=="/v0/me"&&req.Method==HttpMethod.Get)return Response(new{username=Login,nickname="Test"});
            if(uri.AbsolutePath=="/v0/users/tester/collections"&&req.Method==HttpMethod.Get){
                int offset=int.Parse(uri.Query.Split("offset=")[1]);
                CollectionOffsets.Add(offset);
                var page=Enumerable.Range(0,52).Skip(offset).Take(50).Select(n=>new{
                    type=1,rate=0,ep_status=0,@private=true,subject_id=770000+n,
                    subject=n==0?null:new{id=770000+n,name="Import "+n}
                }).ToArray();
                return Response(new{total=52,data=page});
            }
            if(parts.Length<6||parts[2]!="users"||parts[4]!="collections")throw new Exception("Unexpected API "+uri.AbsolutePath);
            long id=long.Parse(parts[5]);
            if(parts.Length>6&&parts[6]=="episodes"){
                if(req.Method==HttpMethod.Get)return Response(new{total=RepeatEpisode?2:1,data=new[]{new{episode=new{id=701},type=EpisodeType}}});
                EpisodeWrites++;return new(HttpStatusCode.NoContent);
            }
            if(req.Method==HttpMethod.Get){
                Reads++;
                if(req.Headers.CacheControl?.NoCache!=true)throw new Exception("stale collection read permitted");
                if(parts[3]!=Login)throw new Exception("unexpected read identity");
                var callback=AfterGet;AfterGet=null;callback?.Invoke();
                if(!Data.TryGetValue(id,out var entry))return new(HttpStatusCode.NotFound);
                if(MissingVisibility)return Response(new{type=entry.Status,subject_id=id});
                return Response(new{type=entry.Status,@private=entry.Private,rate=entry.Score,comment=entry.Comment,ep_status=entry.Progress,subject_id=id});
            }
            if((req.Method!=HttpMethod.Patch&&req.Method!=HttpMethod.Post)||parts[3]!="-")throw new Exception("Unexpected request");
            if(req.Content?.Headers.ContentType?.ToString()!="application/json")return new(HttpStatusCode.UnsupportedMediaType);
            var body=Json.Read<JsonElement>(await req.Content!.ReadAsStringAsync(ct));
            bool visibilityOnly=req.Method==HttpMethod.Patch&&body.EnumerateObject().Select(p=>p.Name).SequenceEqual(new[]{"private"});
            if(!visibilityOnly&&body.I("type") is <1 or >5)throw new Exception("Local-only status sent to Bangumi");
            if(RejectWrite)return new(HttpStatusCode.TooManyRequests);
            if(!Data.ContainsKey(id)&&req.Method==HttpMethod.Patch)return new(HttpStatusCode.NotFound);
            var before=Data.GetValueOrDefault(id)??new(1,0,"",false,0);
            Data[id]=new(body.I("type",before.Status),body.I("rate",before.Score),body.At("comment").ValueKind==JsonValueKind.String?body.At("comment").GetString()!:before.Comment,
                !RejectPrivate&&body.B("private",before.Private),before.Progress);
            Writes.Add((id,req.Method.Method,body));
            var after=AfterWrite;AfterWrite=null;after?.Invoke();
            if(FailAck){FailAck=false;throw new HttpRequestException();}
            return new(HttpStatusCode.NoContent);
        }
    }
    static async Task BangumiChecks()
    {
        var ct=CancellationToken.None;
        var server=new CollectionService();
        var keys=new MemorySecrets();
        using var net=new Providers(keys,server);
        using var images=new ImageCache(Temp("status-art"));
        using var store=new LibraryStore(Temp("status-db"));
        var c=new Catalog(store,net,images,keys);
        Task<object?> Command(string name,object args)=>c.Execute(name,JsonSerializer.SerializeToElement(args),null,ct);
        Settings Preferences()=>store.Read().Settings;
        Work WorkById(string id)=>store.Read().Get(id);
        async Task<BangumiReport> Flush(string id="")=>await c.SyncBangumi(id,null,ct);
        async Task Login()=>await Command("credential",new{provider="bgm",token="local-only-placeholder"});
        Ok(!Preferences().BangumiSync&&!Preferences().PullOnOpen&&Preferences().BangumiPrivate,"opt in and private on fresh library");
        var old=Json.Read<Settings>("{\"bangumiUser\":\"tester\",\"pullOnOpen\":true}");
        Ok(old.BangumiPrivate&&!old.BangumiSync&&old.PullOnOpen&&!old.BangumiPrompted,"migrate without opting in");
        try{await Command("settings",new{bangumiSync=true});throw new Exception("enabled without account");}
        catch(InvalidOperationException){count++;}
        await Login();
        Ok(!Preferences().BangumiPrompted&&!Preferences().BangumiSync,"offer after login only");
        await Command("settings",new{bangumiPrompted=true,user="tester"});
        Ok(Preferences().BangumiPrompted&&!Preferences().BangumiSync,"dismiss has no side effects");
        string oldPath=Fixture("before/Cowboy Bebop - 01.mkv");
        c.Scan(new[]{new MediaRoot{Path=Path.GetDirectoryName(oldPath)!,Kind=Media.Anime}},ct);
        var oldWork=store.Read().Works.Single();
        Eq(oldWork.PendingBangumi,null,"off saves locally");
        Eq((await Flush()).Written,0,"off disables uploads");
        Eq(server.Reads,0,"off by default also avoids collection queries");
        await Command("settings",new{bangumiSync=true});
        Eq((await Flush()).Written,0,"enable does not bulk upload");
        var folder=Path.GetDirectoryName(Fixture("status/葬送的芙莉莲 - 01.mkv"))!;
        var series=Fixture("statusTV/Example.S01E01.mp4");var movie=Fixture("statusMovies/Grey (2006).mkv");
        c.Scan(new[]{new MediaRoot{Path=folder,Kind=Media.Anime},new MediaRoot{Path=series,Kind=Media.Tv,SingleFile=true},
            new MediaRoot{Path=movie,Kind=Media.Movie,SingleFile=true}},ct);
        var work=store.Read().Works.Single(w=>w.BangumiId==400602);
        var id=work.Id;
        Ok(!work.Confirmed&&work.Status==1&&work.PendingBangumi is {CreateOnly:true,Private:true},"queue only a new match");
        Eq(store.Read().Works.Count(w=>w.PendingBangumi!=null),1,"exclude live action and legacy");
        await Command("settings",new{fetchMetadata=false,scanOnOpen=false});
        var startup=await c.Refresh(false,null,ct);
        Eq(startup.Synced,1,"startup sync independent of metadata and disk scan");
        Eq(server.Writes.Count,1,"one new item");
        var first=server.Writes.Single();
        Ok(first.Method=="POST"&&first.Body.I("type")==1&&first.Body.B("private")&&first.Id==400602,"new as private wish");
        Eq(WorkById(id).PendingBangumi,null,"verified completion");
        Eq(WorkById(id).Account,"tester","bound account");
        await Command("status",new{id,status=3});
        Eq(WorkById(id).PendingBangumi?.Status,3,"queue new local state");
        Eq((await Flush(id)).Written,1,"immediate update");
        Eq(server.Data[400602].Status,3,"watching");
        Eq(server.Writes.Last().Method,"PATCH","update partial fields");
        Ok(store.Read().SyncLog.Any(x=>x.WorkId==id&&x.Note.Contains("待看 → 正在看")&&x.State=="ok"),"sync journal status");
        Ok(!Json.Write(store.Read().SyncLog).Contains("local-only-placeholder"),"no token in journal");
        Fixture("status/葬送的芙莉莲 - 02.mkv");
        c.Scan(null,ct);c.Scan(null,ct);
        Eq(WorkById(id).Status,3,"new episode does not reset status");
        Eq((await Flush()).Written,0,"repeated scans do not republish");
        server.Data[400602]=new(2,8,"云端短评",true,2);
        store.Update(db=>db.Get(id).Episodes.Add(new(701,1,"A","")));
        await c.Refresh(false,null,ct);
        var cloud=WorkById(id);
        Ok(cloud.Status==2&&cloud.Score==8&&cloud.Comment=="云端短评"&&cloud.CloudProgress==2&&cloud.Files[0].Watched,"download remote status and episodes");
        Ok(!Json.Write(store.Read().SyncLog).Contains("云端短评"),"no review in journal");
        await Command("clearJournal",new{});Eq(store.Read().SyncLog.Count,0,"clear history only");
        Eq(WorkById(id).Score,8,"journal does not touch reviews");
        var file=cloud.Files[0].Id;
        await Command("watched",new{id,file,value=false});
        Eq(WorkById(id).PendingBangumi?.Status,3,"unwatch rolls back to watching");
        await Flush(id);
        Eq(server.EpisodeWrites,0,"private mode never posts episodes");
        var beforeDraft=server.Writes.Count;
        await Command("status",new{id,status=5});
        await Command("rate",new{id,status=4,score=9,comment="本机草稿",@private=false});
        var draft=WorkById(id);
        Ok(draft.Dirty&&!draft.ReviewOnly&&draft.Private&&draft.PendingBangumi==null,"explicit local save replaces pending status without changing privacy");
        await Flush(id);await Flush();
        Eq(server.Writes.Count,beforeDraft,"no automatic upload after a local-only save");
        Eq(WorkById(id).Status,4,"new local status remains after sync");
        Eq(server.Data[400602].Status,3,"local-only status left the remote untouched");
        await Command("status",new{id,status=2});
        await Flush(id);
        Ok(WorkById(id).Dirty&&WorkById(id).Comment=="本机草稿"&&WorkById(id).Score==9,"preserve draft");
        Ok(server.Data[400602].Comment=="云端短评"&&server.Data[400602].Score==8&&server.Data[400602].Status==2,"a later status-only change does not overwrite the remote review");
        server.Data[400602]=server.Data[400602] with{Status=3,Progress=1};
        await c.Refresh(false,null,ct);
        var merged=WorkById(id);
        Ok(merged.Status==3&&merged.Dirty&&merged.Comment=="本机草稿"&&merged.Score==9&&merged.CloudProgress==1,"ongoing sync keeps independent draft");
        Ok(!merged.Files[0].Watched&&merged.Files[0].ProgressDirty,"explicit local episode edit retained across sync");
        Ok(server.Writes.All(x=>x.Body.EnumerateObject().All(p=>p.Name is "type" or "private")),"status operations send no other data");
        await Command("confirm",new{id});
        {
            var target=new{id,user="tester",subjectId=400602,@private=false,confirmed=true};
            var written=server.Writes.Count;
            var saved=server.Data[400602];
            Eq(await Command("cloudVisibility",target),"private","read actual private collection");
            Ok(WorkById(id).Dirty&&WorkById(id).Comment=="本机草稿","opening the dialog cannot import the cloud review");
            try{await Command("setVisibility",target);throw new Exception("global privacy overridden");}
            catch(InvalidOperationException){count++;}
            await Command("settings",new{bangumiPrivate=false});
            try{await Command("pull",new{id,user="another",subjectId=400602});throw new Exception("pulled a different account");}
            catch(InvalidOperationException){count++;}
            try{await Command("pull",new{id,user="tester",subjectId=999});throw new Exception("pulled a different anime");}
            catch(InvalidOperationException){count++;}
            server.AfterGet=()=>store.Update(db=>db.Get(id).Comment="读取期间新写的短评");
            try{await Command("pull",target);throw new Exception("overwrote concurrent review");}
            catch(InvalidOperationException){count++;}
            Eq(WorkById(id).Comment,"读取期间新写的短评","pull preserves edits made while waiting");
            store.Update(db=>db.Get(id).Comment="本机草稿");
            server.RepeatEpisode=true;
            try{await Command("pull",target);throw new Exception("accepted repeated progress page");}
            catch(ProviderException){count++;}
            Eq(WorkById(id).Comment,"本机草稿","failed page keeps local draft");
            server.RepeatEpisode=false;
            server.EpisodeType=0;
            server.AfterGet=()=>store.Update(db=>LibraryActions.Watched(db.Get(id),db.Get(id).Files[0],true));
            try{await Command("pull",target);throw new Exception("overwrote a concurrent episode edit");}
            catch(InvalidOperationException){count++;}
            Ok(WorkById(id).Files[0] is {Watched:true,ProgressDirty:true}&&WorkById(id).Comment=="本机草稿","pull kept concurrent episode edit and draft");
            server.EpisodeType=2;
            store.Update(db=>db.Get(id).Files[0].Watched=false);
            try{await Command("push",new{id,user="tester",subjectId=400602,confirmed=true,@private=false,
                review=new{status=3,score=9,comment="已过期的草稿"}});throw new Exception("stale review was sent");}
            catch(InvalidOperationException){count++;}
            try{await Command("setVisibility",target with{confirmed=false});throw new Exception("unconfirmed publication");}
            catch(InvalidOperationException){count++;}
            try{await Command("setVisibility",target with{user="another"});throw new Exception("wrong account");}
            catch(InvalidOperationException){count++;}
            try{await Command("push",target with{subjectId=100});throw new Exception("stale confirmation");}
            catch(InvalidOperationException){count++;}
            server.Data.Remove(400602);
            Eq(await Command("cloudVisibility",target),"none","404 is an absent collection");
            try{await Command("setVisibility",target);throw new Exception("visibility-only cannot create a collection");}
            catch(ProviderException e)when(e.Status==404){count++;}
            server.Data[400602]=saved;server.MissingVisibility=true;
            try{await Command("cloudVisibility",target);throw new Exception("missing privacy was inferred");}
            catch(ProviderException){count++;}
        try{await Command("pull",target);throw new Exception("incomplete collection overwrote a draft");}
        catch(ProviderException){count++;}
        Eq(WorkById(id).Comment,"本机草稿","malformed collection cannot clear a review");
            server.MissingVisibility=false;
            server.AfterGet=()=>store.Update(db=>db.Settings.BangumiPrivate=true);
            try{await Command("setVisibility",target);throw new Exception("stale privacy change");}
            catch(ProviderException e)when(e.Status==409){count++;}
            await Command("settings",new{bangumiPrivate=false});
            Eq(server.Writes.Count,written,"preflight safeguards did not write");
            Eq(await Command("setVisibility",target),"public","read back public collection");
            Eq(server.Data[400602],saved with{Private=false},"patch preserved remote progress and review");
            var patch=server.Writes.Last();
            Ok(patch.Method=="PATCH"&&patch.Body.GetRawText()=="{\"private\":false}","only privacy is sent");
            var local=WorkById(id);
            Ok(!local.Private&&local.Dirty&&local.ReviewOnly&&local.Comment=="本机草稿"&&local.Score==9&&local.Files[0].ProgressDirty,
                "visibility-only preserves local drafts and episode edits");
            Eq(await Command("setVisibility",target),"public","already public");
            Eq(server.Writes.Count,written+1,"idempotent if acknowledged already");
            server.RejectPrivate=true;
            try{await Command("setVisibility",target with{@private=true});throw new Exception("unverified change");}
            catch(ProviderException e)when(e.Status==409){count++;}
            Ok(!WorkById(id).Private&&WorkById(id).Dirty,"failed acknowledgement cannot update local privacy");
            server.RejectPrivate=false;
            Eq(await Command("setVisibility",target with{@private=true}),"private","return to private");
            await Command("settings",new{bangumiPrivate=true});
        }
        try{await Command("push",new{id,episodes=true,confirmed=true});throw new Exception("unsafe episodes posted");}
        catch(InvalidOperationException){count++;}
        store.Update(db=>db.Get(id).Private=false);
        await Command("push",new{id,episodes=false,confirmed=true});
        Ok(server.Writes.Last().Body.B("private")&&server.Data[400602].Comment=="本机草稿"&&WorkById(id).Private,"force manual review private");
        Eq(server.EpisodeWrites,0,"server-side privacy guard");
        {
            var review=new{status=3,score=10,comment="第一行\n第二行"};
            var submit=new{id,user="tester",subjectId=400602,confirmed=true,@private=true,review};
            await Command("rate",new{id,review.status,review.score,review.comment});
            server.AfterWrite=()=>server.Data[400602]=server.Data[400602] with{Score=9};
            try{await Command("push",submit);throw new Exception("acknowledged a different review");}
            catch(ProviderException e)when(e.Status==409){count++;}
            Ok(WorkById(id).Dirty&&WorkById(id).Score==10,"read-back mismatch retains local draft");
            server.AfterWrite=()=>server.Data[400602]=server.Data[400602] with{Comment="第一行\r\n第二行",Progress=7};
            await Command("push",submit);
            Ok(!WorkById(id).Dirty&&server.Data[400602].Score==10,"full review saved and line endings compared");
            Eq(WorkById(id).CloudProgress,7,"sync strip uses fresh progress from verified upload");
        }
        server.Offline=true;
        await Command("status",new{id,status=1});
        var retry=await Flush(id);
        Ok(retry.Messages.Length>0&&retry.Pending==1,"offline retains request");
        using(var other=new LibraryStore(Temp("status-db")))Eq(other.Read().Get(id).PendingBangumi?.Status,1,"request survives reopening");
        await Command("status",new{id,status=5});
        server.Offline=false;
        await c.Refresh(false,null,ct);
        Eq(server.Data[400602].Status,5,"last edit wins on retry");
        server.FailAck=true;
        await Command("status",new{id,status=2});
        Eq((await Flush(id)).Pending,1,"unknown outcome persisted");
        var countAfterLostAck=server.Writes.Count;
        Eq((await Flush(id)).Pending,0,"ack by reading postcondition");
        Eq(server.Writes.Count,countAfterLostAck,"no double write on lost response");
        await Command("status",new{id,status=3});
        server.AfterWrite=()=>store.Update(db=>Catalog.SetStatus(db,db.Get(id),1));
        Eq((await Flush(id)).Pending,1,"old response cannot consume new edit");
        Eq(WorkById(id).PendingBangumi?.Status,1,"newer edit won");
        await Task.WhenAll(Flush(id),Flush(id));
        Eq(server.Data[400602].Status,1,"serialized flushes preserve latest state");
        await Command("status",new{id,status=3});
        server.RejectWrite=true;
        Eq((await Flush(id)).Pending,1,"rate limiting leaves queue intact");
        server.RejectWrite=false;
        server.RejectPrivate=true;
        Eq((await Flush(id)).Pending,1,"missing privacy acknowledgement is not success");
        server.RejectPrivate=false;
        Eq((await Flush(id)).Pending,0,"privacy correction confirmed");
        await Command("settings",new{bangumiPrivate=false});
        {
            // A public type=1 collection is the event source for Bangumi's timeline.
            // Exercise discovery through the same saved catalogue used by the UI.
            using var listings=new Providers(keys,new MonthHttp());
            var discovery=new Catalog(store,listings,images,keys);
            var firstBatch=await discovery.Premieres(2026,1,false,ct);
            await discovery.Premieres(2026,1,false,ct,offset:firstBatch.NextOffset);
            var wish=await c.AddPremiere(2026,1,840001,ct);
            Ok(Preferences().ConfirmPublicWish,"unchecked public wish keeps confirmation enabled");
            var writes=server.Writes.Count;
            Ok(wish.Created&&WorkById(wish.Id).PendingBangumi is {Status:1,Private:false,CreateOnly:true},
                "new discovery wish follows public preference");
            Eq((await Flush(wish.Id)).Written,1,"immediate public wish");
            var post=server.Writes.Last();
            Ok(post.Id==840001&&post.Method=="POST"&&post.Body.I("type")==1&&
                post.Body.At("private").ValueKind==JsonValueKind.False&&post.Body.EnumerateObject().Count()==2,
                "public wish sends only collection type and explicit visibility");
            Ok(!WorkById(wish.Id).Private&&WorkById(wish.Id).PendingBangumi==null,"public visibility read back");
            Ok(!(await c.AddPremiere(2026,1,840001,ct)).Created,"a second click reuses the wish");
            await Flush();
            server.Data[840005]=new(1,0,"",true,0);
            var prior=await c.AddPremiere(2026,1,840005,ct);
            await Flush(prior.Id);
            Ok(WorkById(prior.Id).Private&&server.Data[840005].Private,"existing private wish remains private");
            Eq(server.Writes.Count,writes+1,"no duplicate or retrospective timeline submission");
            // A download can arrive after the public wish was already synced.
            // Dismissing the single-title prompt must not suppress later status updates.
            await Command("settings",new{confirmPublicWish=false});
            var download=Fixture("wish-download/Letters of Dawn - 01.mkv");
            var wishFolder=new MediaRoot{Kind=Media.Anime,Path=Path.GetDirectoryName(download)!};
            Eq(c.Scan(new[]{wishFolder},ct).Created,0,"late download attaches to the synced work");
            Ok(WorkById(wish.Id) is {Status:1,PendingBangumi:null,Files.Count:1},"download alone keeps the wish");
            var clock=new ViewingClock();
            ViewingResult RecordTrial()=>store.Change(db=>{
                var work=db.Get(wish.Id);
                return Viewing.Record(db,work,work.Files.Single(),clock.Take(),DateTimeOffset.Now);
            });
            for(int t=0;t<=600_000;t+=500)clock.Observe(new(t,t,1_440_000,true));
            Ok(!RecordTrial().Promoted&&WorkById(wish.Id).Status==1&&WorkById(wish.Id).PendingBangumi==null,
                "ten minutes exactly does not send an update");
            clock.Observe(new(600_500,600_500,1_440_000,true));
            Ok(RecordTrial().Promoted&&WorkById(wish.Id).PendingBangumi is {Status:3,Subject:840001,CreateOnly:false},
                "one more playback sample queues watching on the same subject");
            Eq((await Flush(wish.Id)).Written,1,"submit watching once");
            Ok(server.Data[840001].Status==3&&server.Writes.Last() is {Id:840001,Method:"PATCH"}&&
                server.Writes.Count==writes+2&&WorkById(wish.Id) is {Status:3,PendingBangumi:null},
                "same public wish becomes watching without another collection");
            await Command("settings",new{confirmPublicWish=true});
        }
        await Command("status",new{id,status=4});
        await Flush(id);
        Ok(server.Data[400602].Private,"disabling global option does not expose existing private record");
        server.Data[400602]=server.Data[400602] with{Private=false};
        await Command("status",new{id,status=3});await Flush(id);
        Ok(!server.Data[400602].Private&&server.Writes.Last().Body.At("private").ValueKind==JsonValueKind.Undefined,"leave existing public visibility when opted out");
        await Command("settings",new{bangumiPrivate=true});
        await Flush();
        Ok(!server.Data[400602].Private,"switch alone does not mutate public data");
        await Command("status",new{id,status=2});await Flush(id);
        Ok(server.Data[400602].Private,"next edit becomes private");
        {
            var written=server.Writes.Count;
            var original=WorkById(id);
            await Command("status",new{id,status=1});
            server.AfterGet=()=>store.Update(db=>Catalog.SetStatus(db,db.Get(id),0));
            await Flush(id);
            var neutral=WorkById(id);
            Ok(neutral.Status==0&&neutral.PendingBangumi==null&&neutral.Score==original.Score&&
                neutral.Comment==original.Comment&&neutral.Files.Count==original.Files.Count,"clear status while checking remote keeps media and cancels submission");
            var reads=server.Reads;
            await Flush(id);
            Eq(server.Reads,reads,"unmarked ignored by automatic collection pulls");
            Eq(server.Writes.Count,written,"unmarked never uploaded");
            Eq(await Command("cloudVisibility",new{id,user="tester",subjectId=400602}),server.Data[400602].Private?"private":"public","can check visibility before choosing a status");
            Ok(!Providers.ApplyCloud(neutral,server.Data[400602],"tester",trustedMatch:true)&&neutral.Status==0,"remote status cannot undo unmark");
            Throws<ArgumentException>(()=>Media.ValidateStatus(0),"cloud status zero remains invalid");
            Throws<ArgumentException>(()=>Media.ValidateLocalStatus(6),"invalid local status rejected");
            try{await Command("status",new{id});throw new Exception("missing status accepted");}
            catch(ArgumentException){count++;}
            try{await c.Push(id,false,ct);throw new Exception("unmarked push accepted");}
            catch(InvalidOperationException){count++;}
            Eq(server.Writes.Count,written,"explicit push cannot submit zero");
        }
        await Command("status",new{id,status=1});
        server.AfterGet=()=>store.Update(db=>db.Settings.BangumiSync=false);
        var before=server.Writes.Count;
        await Flush(id);
        Eq(server.Writes.Count,before,"disable while reading prevents pending send");
        await Command("settings",new{bangumiSync=false});
        Ok(WorkById(id).Dirty&&WorkById(id).PendingBangumi==null,"disabling retains local edit but cancels submission");
        await Command("settings",new{bangumiSync=true,fetchMetadata=true});
        await Flush(id);
        Eq(server.Writes.Count,before,"reenabling is not permission to upload stale edits");
        var remote=Path.GetFullPath(Fixture("statusExisting/Vinland Saga - 01.mkv"));
        c.Scan(new[]{new MediaRoot{Path=Path.GetDirectoryName(remote)!,Kind=Media.Anime}},ct);
        var linked=store.Read().Works.Single(x=>x.Files.Exists(f=>f.Path==remote));
        var subject=linked.BangumiId!.Value;
        server.Data[subject]=new(3,10,"原有公开收藏",false,7);
        await Flush(linked.Id);
        Ok(WorkById(linked.Id).Status==3&&WorkById(linked.Id).CloudProgress==7&&!server.Data[subject].Private,"new file respects prior cloud status");
        Eq(server.Writes.Count,before,"cloud record untouched");
        var unknown=Path.GetFullPath(Fixture("statusAmbiguous/Unknown Demo Title - 65.mkv"));
        c.Scan(new[]{new MediaRoot{Path=Path.GetDirectoryName(unknown)!,Kind=Media.Anime}},ct);
        var manual=store.Read().Works.Single(x=>x.Files.Exists(f=>f.Path==unknown));
        Eq((await Flush(manual.Id)).Pending,1,"ambiguous episodes wait");
        store.Update(db=>Catalog.Apply(db.Get(manual.Id),new Meta{Source="bgm",Id=444,Title="确认作品"},true));
        Eq((await Flush(manual.Id)).Written,1,"confirmed match resumes");
        await Command("status",new{id=manual.Id,status=3});
        store.Update(db=>Catalog.Apply(db.Get(manual.Id),new Meta{Source="bgm",Id=445,Title="其他作品"},true));
        Eq(WorkById(manual.Id).PendingBangumi,null,"no stale writes to rematched subject");
        await Command("status",new{id=manual.Id,status=4});
        await Command("edit",new{id=manual.Id,kind="movie"});
        Eq(WorkById(manual.Id).PendingBangumi,null,"category change drops pending subject");
        var race=new Work{Title="Episode edits",Kind=Media.Anime,Source="bgm",SourceId=8811,BangumiId=8811,
            Confirmed=true,Private=false,Status=3,Total=12,Files={new(){Path=Fixture("edits/First - 01.mkv"),
            Number=1,Watched=true,ProgressDirty=true}},Episodes={new(71,1,"First")}};
        store.Update(db=>{db.Settings.BangumiPrivate=false;db.Works.Add(race);});
        server.AfterWrite=()=>store.Update(db=>{
            var live=db.Get(race.Id);
            LibraryActions.Watched(live,live.Files[0],false);
        });
        int previousEpisodes=server.EpisodeWrites;
        try{await c.Push(race.Id,true,ct);throw new Exception("sent stale episode progress");}
        catch(ProviderException e)when(e.Status==409){count++;}
        Eq(server.EpisodeWrites,previousEpisodes,"a newer mark cancels queued episode writes");
        Ok(WorkById(race.Id).Files[0] is {Watched:false,ProgressDirty:true},"new mark remains pending");
        race.Episodes.Add(new(72,1,"Alternative"));
        Providers.ApplyCloud(race,new(3,0,"",false,0),"tester",new(){{71,0},{72,2}},force:true);
        Ok(race.Files[0] is {Watched:true,ProgressDirty:true},"ambiguous cloud numbering cannot clear edits");
        Eq(Providers.EpisodeChanges(race).Count,0,"ambiguous episode number skipped on upload");
        race.Episodes[1]=new(71,2,"Repeated identifier");
        Eq(Providers.EpisodeChanges(race).Count,0,"duplicate remote id skipped on upload");
        store.Update(db=>{db.Works.RemoveAll(w=>w.Id==race.Id);db.Settings.BangumiPrivate=true;});
        Eq(await c.ImportCollection(ct,null),51,"one unavailable subject cannot suppress the next page");
        Ok(server.CollectionOffsets.SequenceEqual(new[]{0,50}),"use raw page size for offsets");
        Ok(store.Read().Works.Any(w=>w.BangumiId==770051),"last collection entry imported");
        await Command("status",new{id,status=3});
        before=server.Writes.Count;
        server.Code=401;
        Eq((await Flush(id)).Pending,1,"expired token retains edits");
        Eq(net.Connection("bgm").State,"expired","login alert signal");
        server.Code=0;server.Login="someone-else";
        await c.VerifyConnections("bgm",ct);
        Eq(net.Connection("bgm").State,"changed","different identity refused");
        await Flush(id);
        Eq(server.Writes.Count,before,"no cross-account write");
        await Login();
        Ok(!Preferences().BangumiSync&&Preferences().BangumiPrivate&&!Preferences().BangumiPrompted,"new account must opt in again");
        await Command("settings",new{bangumiSync=true});
        await Command("status",new{id,status=5});
        Eq(WorkById(id).PendingBangumi,null,"old account records not queued");
        await Command("disconnect",new{provider="bgm"});
        Ok(!Preferences().BangumiSync&&!net.Has("bgm"),"disconnect suspends sync and removes session");
        Console.WriteLine($"Bangumi opt-in / private / retry / race · {count}");
    }
}
