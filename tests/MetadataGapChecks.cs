using ATF;

public static partial class Checks
{
    static async Task MetadataGapChecks()
    {
        var ct=CancellationToken.None;
        var keys=new MemorySecrets();
        keys.Set("bgm","local-test");
        using var db=new LibraryStore(Temp("gap-db"));
        using var api=new FakeHttp();
        using var net=new Providers(keys,api);
        using var images=new ImageCache(Temp("gap-cache"),new FakeHttp());
        var app=new Catalog(db,net,images,keys);
        db.Update(d=>{
            d.Settings.BangumiUser="tester";d.Settings.FetchMetadata=true;
            d.Settings.KitsuArtwork=false;d.Settings.BangumiSync=true;
        });
        api.CollectionList=new{total=1,data=new[]{new{type=3,rate=9,comment="个人短评",@private=true,ep_status=0,subject_id=400602,
            subject=new{type=2,id=400602,name="Example",score=7.5}}}};
        Eq(await app.ImportCollection(ct,null),1,"import without subject details");
        var copy=db.Read().Works.Single();
        Ok(copy.Score==9&&copy.Rating==7.5m&&copy.Fetched==null&&copy.LastAttempt==null,"subject score and collection score have independent fields");
        api.Calls.Clear();api.CollectionList=null;
        db.Update(d=>{
            var w=d.Works.Single();
            w.Backdrop="locked";w.Locked.Add("backdrop");
            w.Dirty=true;
        });
        var refreshed=await app.Refresh(false,null,ct,gapsOnly:true);
        var saved=db.Read().Get(copy.Id);
        Ok(refreshed.Updated==1&&refreshed.Synced==0&&saved.Episodes.Count==2&&saved.Rating==8.6m&&images.IsStored(saved.Poster),"hydrate partial collection and cache its cover");
        Ok(saved.Score==9&&saved.Comment=="个人短评"&&saved.Status==3&&saved.Dirty&&saved.Backdrop=="locked","public hydration preserves local review, status, lock and dirty flag");
        Ok(api.Calls.All(c=>c.Method=="GET"&&!c.Auth&&!c.Url.Contains("/users/")),"no account calls during gap fill");
        db.Update(d=>{
            var w=d.Get(copy.Id);w.Rating=null;w.LastDetailCheck=null;
            w.LastAttempt=w.Fetched=DateTimeOffset.UtcNow;
        });
        Eq((await app.Refresh(false,null,ct,gapsOnly:true)).Updated,1,"legacy import with a recent timestamp also gets details");
        db.Update(d=>{
            var w=d.Get(copy.Id);
            Catalog.Apply(w,new Meta{Id=400602,Source="bgm"},false);
            Eq(w.Rating,8.6m,"sparse response keeps existing public rating");
            w.Rating=null;
        });
        int before=api.Calls.Count;
        Eq((await app.Refresh(false,null,ct,gapsOnly:true)).Updated,0,"throttle incomplete subjects");
        Eq(api.Calls.Count,before,"no repeated requests within retry delay");
        db.Update(d=>d.Settings.FetchMetadata=false);
        Eq((await app.Refresh(true,null,ct,gapsOnly:true)).Updated,0,"metadata opt-out");

        using var changing=new LibraryStore(Temp("changing-match"));
        var background=new Catalog(changing,net,images,keys);
        var entry=new Work{Kind=Media.Anime,Title="Example",Query="Example"};
        changing.Update(d=>{d.Settings.KitsuArtwork=false;d.Works.Add(entry);});
        api.OnRequest=path=>{
            if(path=="/v0/search/subjects")
                changing.Update(d=>LibraryActions.Edit(d.Get(entry.Id),Json.Read<System.Text.Json.JsonElement>("{\"season\":2}")));
        };
        Eq((await background.Refresh(true,null,ct)).Updated,0,"old search cannot match a new season");
        Ok(changing.Read().Get(entry.Id) is {Season:2,SourceId:0,Manual:true},"manual correction wins over an in-flight search");
        changing.Update(d=>{var w=d.Get(entry.Id);w.SourceId=400602;w.Source="bgm";w.BangumiId=400602;});
        api.OnRequest=path=>{
            if(path=="/v0/subjects/400602")changing.Update(d=>d.Settings.FetchMetadata=false);
        };
        Eq((await background.Refresh(true,null,ct)).Updated,0,"disable while fetching stops automatic updates");
        Eq(changing.Read().Get(entry.Id).Fetched,null,"late results are not committed after disabling metadata");
        api.OnRequest=null;

        using var galleryDb=new LibraryStore(Temp("fill-db"));
        using var galleryNet=new Providers(new MemorySecrets(),new GalleryHttp());
        using var media=new ImageCache(Temp("fill-cache"),new GalleryHttp());
        var g=new Catalog(galleryDb,galleryNet,media,new MemorySecrets());
        var work=new Work{Kind="anime",Source="bgm",SourceId=316007,BangumiId=316007,Title="Landscape",Key="bgm:316007"};
        galleryDb.Update(d=>d.Works.Add(work));
        var page=await g.Artwork(work.Id,"bgm",316007,1,false,ct);
        async Task<bool> Fill()=>await g.FillBackdrop(work.Id,page.Ticket,ct)!=null;
        Ok(await g.FillBackdrop(work.Id,"obsolete-ticket",ct)==null,"reject unknown artwork batch");
        var manual=await g.Artwork(work.Id,"bgm",91,1,false,ct);
        Ok(await g.FillBackdrop(work.Id,manual.Ticket,ct)==null,"unverified manual results cannot auto-fill");
        galleryDb.Update(d=>d.Get(work.Id).Locked.Add("backdrop"));
        Ok(!await Fill(),"lock applied after gallery opens");
        galleryDb.Update(d=>{d.Get(work.Id).Locked.Clear();d.Get(work.Id).Season=2;});
        Ok(!await Fill(),"changed season invalidates old batch");
        galleryDb.Update(d=>{d.Get(work.Id).Season=1;d.Settings.FetchMetadata=false;});
        Ok(!await Fill(),"automatic images follow fetch setting");
        galleryDb.Update(d=>d.Settings.FetchMetadata=true);
        Ok(await Fill()&&media.IsStored(galleryDb.Read().Get(work.Id).Backdrop),"verified wide cover automatically fills an empty slot");
        Ok(!await Fill()&&galleryDb.Read().Get(work.Id).Locked.Count==0,"automatic fill is idempotent and leaves the choice editable");

        keys.Set("tmdb","offline");
        using var imageNet=new Providers(keys,new GalleryHttp());
        var slow=new GalleryHttp{WideDownload=true,Pause=new(TaskCreationOptions.RunContinuationsAsynchronously)};
        using var galleryImages=new ImageCache(Temp("background-race"),slow);
        var race=new Catalog(galleryDb,imageNet,galleryImages,keys);
        var film=new Work{Kind=Media.Movie,Source="tmdbMovie",SourceId=66,Title="Film",Key="movie:66"};
        galleryDb.Update(d=>d.Works.Add(film));
        var result=await race.Artwork(film.Id,"tmdbMovie",66,1,false,ct);
        var filling=race.FillBackdrop(film.Id,result.Ticket,ct);
        await slow.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        string manualImage=galleryDb.Read().Get(work.Id).Backdrop;
        galleryDb.Update(d=>LibraryActions.SetImage(d.Get(film.Id),"backdrop",manualImage,true));
        slow.Pause.SetResult(true);
        Ok(await filling==null&&galleryDb.Read().Get(film.Id).Backdrop==manualImage,"manual selection wins a race with an outstanding auto-fill");
    }
}
