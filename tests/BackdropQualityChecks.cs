using ATF;
using System.Text.Json;

public static partial class Checks
{
    static async Task BackdropQualityChecks()
    {
        const int width=1920,height=1080;
        byte[] band={30,45,75,115,160,200,220,230};
        var pixels=new byte[width*height];
        BackdropQuality Measure()=>BackdropQuality.Measure(pixels,width,height);
        Eq(Measure().State,"inconclusive","a flat field isn't evidence of blur");
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
            pixels[y*width+x]=band[Math.Clamp(x%32-9,0,7)];
        var soft=Measure();
        Ok(soft.State=="soft"&&soft.Rejected&&soft.SoftRegions>=65,"widespread softened contours");
        void Sharp(int left,int top,int right,int bottom){
            for(int y=top;y<bottom;y++)for(int x=left;x<right;x++)
                pixels[y*width+x]=(byte)(x%32<13?30:230);
        }
        Sharp(0,930,width,height);
        Ok(Measure().Rejected,"a sharp credit line cannot rescue a soft frame");
        Sharp(600,355,1320,675);
        Eq(Measure().State,"normal","keep crisp foreground over a soft background");
        Sharp(0,0,width,height);
        var clear=Measure();
        Ok(clear.State=="normal"&&clear.SharpRegions==70,"native edges");
        Eq(clear.WithAdvertisedSize(3264,1838),clear,"small size difference alone isn't blur");
        Eq(clear.WithAdvertisedSize(3360,1890).State,"undersized","large mismatch on both axes");
        Ok(!clear.WithAdvertisedSize(3840,1080).Rejected,"no penalty for cropping one dimension");
        Eq(BackdropQuality.Measure(pixels.AsSpan(1),width,height).State,"unknown","decode size mismatch");
        Ok(!BackdropQuality.CanMeasure(16384,16000)&&!BackdropQuality.CanMeasure(1024,576),"decode budget");
        var cancelled=new CancellationToken(true);
        Throws<OperationCanceledException>(()=>BackdropQuality.Measure(pixels,width,height,cancelled),"cancel CPU check");

        using var api=new GalleryHttp();
        using var net=new Providers(new MemorySecrets(),api);
        using var store=new LibraryStore(Temp("quality-db"));
        var dir=Temp("quality-art");
        using var media=new GalleryHttp{WideDownload=true};
        int runs=0;
        using var art=new ImageCache(dir,media){Inspector=(_,w,h,ct)=>new(++runs==1?"soft":"normal",w,h)};
        var c=new Catalog(store,net,art,new MemorySecrets());
        const string low="https://image.tmdb.org/t/p/w1280/tiny.jpg";
        const string high="https://image.tmdb.org/t/p/original/tiny.jpg";
        const string good="https://image.tmdb.org/t/p/original/good.jpg";
        var work=new Work{Kind=Media.Anime,Title="横图测试",Pictures=new(){
            new("backdrop",low,"",1280,720),new("backdrop",good,"",1280,720),new("poster","https://lain.bgm.tv/cover.jpg")
        }};
        store.Update(db=>db.Works.Add(work));
        var id=work.Id;
        var ct=CancellationToken.None;
        Task<object?> Cmd(string cmd,object args)=>c.Execute(cmd,JsonSerializer.SerializeToElement(args),null,ct);
        var page=await c.Artwork(id,"library",0,1,false,ct);
        var ticket=page.Ticket;
        Ok(store.ReadSettings().FilterSoftBackdrops&&page.Images[0].Url==high&&page.Images[0].Original,"filter on by default and use original");
        Ok(page.Images[0].Preview.Contains("/w780/"),"a separate high-DPI preview for the grid");
        Eq(media.Pictures,0,"opening the ticket is lazy");
        await Reject<ArgumentException>(()=>c.InspectBackdrop("other",ticket,0,ct),"foreign gallery");
        await Reject<ArgumentException>(()=>c.InspectBackdrop(id,ticket,2,ct),"poster");
        await Reject<ArgumentException>(()=>c.InspectBackdrop(id,ticket,40,ct),"invalid index");
        await Reject<ArgumentException>(()=>c.InspectBackdrop(id,"invalid",0,ct),"invalid ticket");
        await Reject<OperationCanceledException>(()=>c.InspectBackdrop(id,ticket,0,cancelled),"cancelled ticket");
        Eq((await art.CheckBackdrop("https://invalid.example/image.jpg",0,0,ct)).State,"unknown","reject arbitrary sources");
        Eq(media.Pictures,0,"no request for invalid inputs");
        var detected=(BackdropQuality)(await Cmd("backdropQuality",new{id,ticket,index=0}))!;
        Eq(detected.State,"soft","ticket-based analysis");
        Eq(media.Requests.Single().Url,high,"original inspected even for old TMDB data");
        Ok(art.Existing(high)==null&&art.CachedQuality(low)==null,"inspection stores neither full images nor a score for another size");
        var again=await c.Artwork(id,"library",0,1,false,ct);
        Eq(again.Images[0].Quality,detected,"cache hit arrives with gallery");
        Eq((await art.CheckBackdrop(high,3840,2160,ct)).State,"undersized","re-evaluate changing dimensions from cache");
        Eq((await art.CheckBackdrop(high,1280,720,ct)).State,"soft","measurement not poisoned by provider dimensions");
        using(var warm=new ImageCache(dir){Inspector=(_,_,_,_)=>throw new Exception("unexpected decoding")}){
            Eq(warm.CachedQuality(high),detected,"cached score survives restart");
        }
        Eq(runs,1,"one native inspection");
        await Cmd("choosePicture",new{id,role="backdrop",index=-1});
        Eq(store.Read().Get(id).Backdrop,art.Existing(good),"skip poor automatic default");
        Eq(art.CachedQuality(good)?.State,"normal","local cache and original share the score");
        Eq(media.Pictures,2,"no redundant download for quality when already local");
        await c.SelectArtwork(id,"backdrop",ticket,0,ct);
        var saved=store.Read().Get(id);
        Ok(saved.Locked.Contains("backdrop")&&saved.Backdrop==art.Existing(high),"explicit choice allowed and locked");
        await c.InspectBackdrop(id,ticket,0,ct);
        Eq(store.Read().Get(id).Backdrop,saved.Backdrop,"reading quality never edits active art");
        store.Update(db=>db.Get(id).Pictures.RemoveAll(p=>p.Url==good));
        await Reject<InvalidOperationException>(()=>Cmd("choosePicture",new{id,role="backdrop",index=-1}),"no automatic result");
        Eq(store.Read().Get(id).Backdrop,saved.Backdrop,"all rejected leaves current choice alone");
        await Cmd("settings",new{filterSoftBackdrops=false});
        await Cmd("choosePicture",new{id,role="backdrop",index=-1});
        Ok(!store.ReadSettings().FilterSoftBackdrops&&!store.Read().Get(id).Locked.Contains("backdrop"),"global opt-out applies to defaults");
        media.FailDownload=true;
        const string retry="https://image.tmdb.org/t/p/original/retry.jpg";
        Eq((await art.CheckBackdrop(retry,0,0,ct)).State,"unknown","transport failure isn't blur");
        Ok(art.CachedQuality(retry)==null,"transient failure is not cached");
        media.FailDownload=false;
        Eq((await art.CheckBackdrop(retry,0,0,ct)).State,"normal","failed download can recover");
        var linked=new Work{Kind=Media.Tv,Source="maze",SourceId=41,Title="关联剧集",Season=2};
        store.Update(db=>{
            db.Settings.FetchMetadata=true;
            db.Settings.FilterSoftBackdrops=true;
            db.Works.Add(linked);
        });
        var frames=await c.Artwork(linked.Id,"maze",41,2,true,ct);
        await Reject<ArgumentException>(()=>c.InspectBackdrop(linked.Id,frames.Ticket,0,ct),"episode still is independent of artwork checks");
        var group=await c.Artwork(linked.Id,"maze",41,2,false,ct);
        var at=group.Images.FindIndex(p=>p.Width==3840);
        Eq((await c.InspectBackdrop(linked.Id,group.Ticket,at,ct)).State,"undersized","1280 response for a 3840 gallery listing");
        Eq(await c.FillBackdrop(linked.Id,group.Ticket,ct),null,"undersized fill is skipped");
        Eq(store.Read().Get(linked.Id).Backdrop,"","no bad fallback if none pass");
        var web=group.Images[at].Url;
        await art.Fetch(web,ct);
        group=await c.Artwork(linked.Id,"maze",41,2,false,ct);
        Ok(art.IsStored(group.Images[at].Url)&&group.Images[at].Quality?.State=="undersized","cached local path retains original dimensions from the source");
        Eq((await c.InspectBackdrop(linked.Id,group.Ticket,at,ct)).State,"undersized","cached remote original is still measured against the listing");
        await Cmd("settings",new{filterSoftBackdrops=false});
        Ok(await c.FillBackdrop(linked.Id,group.Ticket,ct)!=null,"disabled filter permits the same asset");
        await Cmd("settings",new{filterSoftBackdrops=true});
        var priorArt=store.Read().Get(linked.Id).Backdrop;
        Eq(await c.FillBackdrop(linked.Id,group.Ticket,ct),null,"re-enabling the setting doesn't replace user data");
        Eq(store.Read().Get(linked.Id).Backdrop,priorArt,"existing background preserved");
        File.WriteAllText(Path.Combine(dir,"backdrop-checks-v1.json"),"{unfinished");
        using var repair=new ImageCache(dir,media){Inspector=(_,w,h,ct)=>new("normal",w,h)};
        Eq(repair.CachedQuality(high),null,"damaged score cache is optional");
        Eq((await repair.CheckBackdrop(high,0,0,ct)).State,"normal","rebuild from local bytes");
        Console.WriteLine($"Backdrop quality · {count}");
    }
}
