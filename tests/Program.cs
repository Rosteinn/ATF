using ATF;
using System.Text;
using System.Security.Cryptography;

public static partial class Checks
{
    static int count;
    static string output="";
    static string Temp(string s)=>Path.Combine(output,s);
    static void Ok(bool value,string name)
    {
        if(!value)throw new Exception("FAIL: "+name);
        count++;
    }
    static void Eq<T>(T actual,T expected,string name)
        =>Ok(EqualityComparer<T>.Default.Equals(actual,expected),$"{name}: expected <{expected}>, got <{actual}>");
    static void Throws<T>(Action act,string name) where T:Exception
    {
        try{act();}catch(T){count++;return;}
        throw new Exception("FAIL (exception missing): "+name);
    }
    static string Fixture(string path,string payload="fixture")
    {
        string full=Temp("fixtures/"+path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full,payload);
        return full;
    }
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding=Encoding.UTF8;
        string Option(string key,string fallback="") => Array.IndexOf(args,key) is int n &&n>=0&&n+1<args.Length?args[n+1]:fallback;
        output=Path.GetFullPath(Path.Combine(Option("--out",Path.Combine(Path.GetTempPath(),"ATF.Checks")),DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+"-"+Media.Id()[..5]));
        Directory.CreateDirectory(output);
        try{
            if(args.Contains("--integration-only")){
                if(Option("--real")==""&&!args.Contains("--network")&&!args.Contains("--discovery"))
                    throw new ArgumentException("Specify --real, --network or --discovery.");
                if(Option("--real")!="")await Real(Option("--real"),args.Contains("--probe"));
                if(args.Contains("--network"))await NetworkChecks();
                if(args.Contains("--discovery"))await DiscoveryChecks(true);
                Console.WriteLine($"Integration checks finished · {count} assertions");return 0;
            }
            if(args.Contains("--files-only")){
                ParseNames();AbsoluteEpisodeChecks();TestLibrary();ManualOrder();ViewingChecks();BackupChecks();await DownloadChecks();
                Console.WriteLine($"PASS · {count} local library assertions");return 0;
            }
            if(args.Contains("--mirror-only")){
                await BangumiNetworkChecks();
                await NetworkSitesChecks();
                Console.WriteLine($"PASS · {count} mirror assertions");return 0;
            }
            if(args.Contains("--sync-only")){
                await BangumiChecks();
                Console.WriteLine($"PASS · {count} Bangumi assertions");return 0;
            }
            if(args.Contains("--metadata-only")){
                await MetadataGapChecks();
                await DiscoveryChecks(false);
                Console.WriteLine($"PASS · {count} metadata assertions");return 0;
            }
            if(args.Contains("--quality-only")){
                await BackdropQualityChecks();
                Console.WriteLine($"PASS · {count} backdrop checks · {output}");return 0;
            }
            if(args.Contains("--artwork-only")){
                await PictureSources();
                await ArtworkChecks();
                await ArtworkMatchingChecks();
                await BackdropQualityChecks();
                Console.WriteLine($"PASS · {count} artwork assertions");return 0;
            }
            if(args.Contains("--artwork-matching-only")){
                await ArtworkMatchingChecks();
                Console.WriteLine($"PASS · {count} cross-provider assertions");return 0;
            }
            if(args.Contains("--update-live")){
                await LiveUpdateCheck();
                Console.WriteLine($"PASS · {count} live update checks");return 0;
            }
            if(!args.Contains("--search-only"))await UpdateChecks();
            if(args.Contains("--update-only")){
                Console.WriteLine($"PASS · {count} update checks");return 0;
            }
            await BangumiSearchChecks();
            if(args.Contains("--search-only")){
                Console.WriteLine($"PASS · {count} Bangumi search assertions");return 0;
            }
            await BangumiNetworkChecks();
            await NetworkSitesChecks();
            await PremiereChecks(args.Contains("--premieres"));
            if(args.Contains("--premieres-only")){
                Console.WriteLine($"PASS · {count} premiere assertions · {output}");return 0;
            }
            ParseNames();
            AbsoluteEpisodeChecks();
            TestLibrary();
            ManualOrder();
            await OtherChecks();
            await MetadataGapChecks();
            await BackdropQualityChecks();
            await ArtworkChecks();
            await ArtworkMatchingChecks();
            await PictureSources();
            await BangumiChecks();
            ViewingChecks();
            BackupChecks();
            await DownloadChecks();
            await DiscoveryChecks(args.Contains("--discovery"));
            if(Option("--real")!="")await Real(Option("--real"),args.Contains("--probe"));
            if(args.Contains("--network"))await NetworkChecks();
            Console.WriteLine($"PASS · {count} assertions · {output}");
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }

    static void ParseNames()
    {
        void Parse(string name,string expected,decimal? n,int season=1,int? year=null,string kind=Media.Anime){
            var p=MediaNames.Parse(name,kind);
            if((p.Title,p.Number,p.Season,p.Year)!=(expected,n,season,year))Console.WriteLine($"> mismatch {name} => {p}");
            Eq(p.Title,expected,name);Eq(p.Number,n,name+" episode");Eq(p.Season,season,name+" season");Eq(p.Year,year,name+" year");
        }
        Parse("[Group][Show A][01][BDRip 1080p HEVC-10bit FLAC ASS].mkv","Show A",1);
        Parse("[Studio] Blue Lights - 62 [WebRip 1080p HEVC-10bit AAC ASSx2].mkv","Blue Lights",62);
        Parse("Example.Show.S02E08.1080p.WEB.H264-GGEZ.mkv","Example Show",8,2,null,Media.Tv);
        Parse("Show A/Season 02/03.mp4","Show A",3,2,null,Media.Tv);
        Parse("剧名 第三季 第12集 1080p.mp4","剧名",12,3);
        Parse("海港 第二十一季 - 03.mkv","海港",3,21);
        Parse("海港第二十季 第2集.mkv","海港",2,20);
        Parse("海港 第十二期 [04].mkv","海港",4,12);
        Parse("海港/第 ２１ 季/03.mp4","海港",3,21);
        Parse("海港/第二期/第05集.mp4","海港",5,2);
        Parse("第三类接触 - 01.mkv","第三类接触",1);
        Parse("[小组] 银色时光 - 00 [BD 1080p].mkv","银色时光",0);
        Parse("Star.Path.2014.2160p.BluRay.REMUX.HEVC.mkv","Star Path",null,1,2014,Media.Movie);
        Parse("山海之间 (2022).mp4","山海之间",null,1,2022,Media.Movie);
        Parse("[Studio] Orbital Days - Episode 01 - A day in May.mkv","Orbital Days",1);
        Parse("Alpha S03 - 04 [1080p].mkv","Alpha",4,3);
        Parse("Alpha [12.5][1080p].mkv","Alpha",12.5m);
        Parse("[Team] Made Up (2001) - 11 [WebRip 1080p].mkv","Made Up",11,1,2001);
        Parse("2001.A.Space.Odyssey.1968.2160p.mkv","2001 A Space Odyssey",null,1,1968,Media.Movie);
        Parse("The Movie 2 (2020).mkv","The Movie 2",null,1,2020,Media.Movie);
        Parse("[Fansub] Example (Arc) 2014 - 00 (BDrip 1920X1080 HEVC).mkv","Example (Arc)",0,1,2014);
        Eq(MediaNames.ExtraCaption("Blue [23β][1080p].mkv"),"23β","special episode label");
        Parse("終わりの雨 01 [BD 1920x1080 HEVC ASSx2].mkv","終わりの雨",1);
        Parse("[字幕组][Film_Name][01][BDRip][x264_flac].sc.ass","Film Name",1);
        Parse("The Aurora - The Dawn III (BD 10-bit 1280x720 x264 AC3)[021FAA1B].mkv","The Aurora - The Dawn",3);
        Parse("3.Body.Problem.2024.S01E01.2160p.mkv","3 Body Problem",1,1,2024,Media.Tv);
        Eq(MediaNames.Language("Name 01.CHS&Eng"),"简英","bilingual");
        Eq(MediaNames.Language("Show 02.chs_jp"),"简日","bilingual JP");
        Eq(MediaNames.Language("Name.tc"),"繁中","traditional");
        Ok(MediaNames.Parse("sample-release.mkv","movie").Extra,"sample");
        Ok(MediaNames.Parse("Show - NCOP01.mkv","anime").Extra,"opening");
        Console.WriteLine($"Names · {count}");
    }
    static void ManualOrder()
    {
        string dir=Temp("queue");
        using var store=new LibraryStore(dir);
        var day=new DateTimeOffset(2026,3,15,12,0,0,TimeSpan.Zero);
        var rows=Enumerable.Range(0,6).Select(i=>new Work{
            Id=i.ToString(),Title="Show "+i,Status=i%2==0?3:1,Kind=i==3?"movie":"anime",
            Score=i,Comment="Note "+i,Dirty=i%2==1,Added=day.AddDays(-i)
        }).ToList();
        store.Update(db=>db.Works.AddRange(rows));
        var original=Json.Write(store.Read().Works);
        void Move(string id,string target,bool after=false)=>store.Update(db=>LibraryActions.MoveInOrder(db,id,target,after));
        string Order()=>string.Join("",store.Read().Settings.ManualOrder);
        Throws<ArgumentException>(()=>Move("0","2"),"requires manual order");
        store.Update(db=>db.Settings.LibraryOrder="manual");
        Throws<ArgumentException>(()=>Move("0","1"),"protect priority on manual reorder");
        Move("0","2",true);Eq(Order(),"120345","insert after target, do not reorder other works");
        Move("5","1");Eq(Order(),"512034","insert before target");
        store.Update(db=>db.Settings.StatusPriority="wish");
        Throws<ArgumentException>(()=>Move("2","3"),"wish priority also protects group");
        Move("2","2");Eq(Order(),"512034","dropping on itself is a no-op");
        Throws<ArgumentException>(()=>Move("2","missing"),"invalid move rejected transactionally");
        store.Update(db=>db.Settings.StatusPriority="custom");
        Move("3","2");Eq(Order(),"513204","custom sort can cross statuses");
        Eq(Json.Write(store.Read().Works),original,"manual order leaves every personal field intact");
        store.Update(db=>db.Works.RemoveAt(2));
        Eq(Order(),"51304","removed works discarded from manual list");
        store.Update(db=>db.Works.Add(new Work{Id="6",Title="new",Added=day.AddDays(2),Status=3}));
        Move("6","0");Eq(Order(),"513604","new works can be positioned");
        using var reopened=new LibraryStore(dir);
        Eq(string.Join("",reopened.Read().Settings.ManualOrder),Order(),"order survives reopening the database");
        Eq(reopened.Read().Settings.StatusPriority,"custom","priority persisted");
    }
    static void TestLibrary()
    {
        var root=Path.GetDirectoryName(Fixture("Anime/[Group] Blue - 01 [1080p].mkv"))!;
        Fixture("Anime/[Group] Blue - 01 [1080p].SC.ass");
        Fixture("Anime/[Group] Blue - 01 [1080p].TC.ass");
        Fixture("Anime/Blue - 02.mkv");
        Fixture("Anime/Subs/Blue - 02.chs_jp.srt");
        Fixture("Anime/Blue - 03.mkv.torrent");
        Fixture("Anime/Blue - 03.mkv","");
        Fixture("Anime/Other - 01.mkv");
        Fixture("Anime/01.ass");
        Fixture("Anime/Another - 01.ass");
        Fixture("Anime/Blue S2 - 01.mp4");
        Fixture("Anime/Blue S2 - 01.tc.ass");
        Fixture("Anime/Sample.mkv");
        Fixture("Anime/EXTRA/Hidden - 01.mkv");
        Fixture("Anime/OnlySubs/Show - 01.ass");
        Fixture("Anime/Title/[Group] North Star - 01 (BD 1920x1080 HEVC Flac).mkv");
        Fixture("Anime/Title/[ABC][Nortth Star][01][BDRIP x264 1080p].sc.ass");
        var scan=new Scanner();
        var dbFolder=Temp("db");
        using(var store=new LibraryStore(dbFolder)){
            var r=new MediaRoot {Path=root,Kind="anime"};
            var result=store.Change(db=>{Scanner.EnsureRoot(db,r);return scan.Refresh(db);});
            Eq(result.Created,4,"four works"); Eq(result.Videos,5,"five real files"); Eq(result.Subs,5,"no subtitle-only, unbound, or trailer items");
            Eq(store.Read().Works.Single(w=>w.Title=="Other").Files[0].Subs.Count,0,"no wrong track");
            Eq(store.Read().Works.Single(w=>w.Title=="North Star").Files[0].Subs[0].Match,"近似片名和集号","one typo");
            var blue=store.Read().Works.Single(w=>w.Title=="Blue"&&w.Season==1);
            Eq(blue.Files.Count,2,"two episodes");Eq(blue.Files[0].Subs.Count,2,"dual subtitles");
            Eq(blue.Files[1].Subs.Count,1,"subs folder");
            Ok(Playback.ChooseSubtitle(blue.Files[0],"sc")?.EndsWith(".SC.ass")==true,"SC preferred");
            Ok(Playback.ChooseSubtitle(blue.Files[0],"tc")?.EndsWith(".TC.ass")==true,"TC preferred");
            var exe=Playback.FindPlayer();
            if(exe!=""){
                var cmd=Playback.Command(exe,blue.Files[0],"tc");
                Ok(!cmd.UseShellExecute&&cmd.Arguments.Contains(" /sub=\"")&&cmd.Arguments.EndsWith(".TC.ass\""),"potplayer exact quoting");
            }
            var state=store.Read();
            Throws<ArgumentException>(()=>Scanner.EnsureRoot(state,new MediaRoot{Path=root,Kind="tv"}),"duplicate root");
            Throws<ArgumentException>(()=>Scanner.EnsureRoot(state,new MediaRoot{Path=Path.Combine(root,"Title"),Kind="movie"}),"nested root");
            Throws<ArgumentException>(()=>Scanner.EnsureRoot(state,new MediaRoot{Path=Directory.GetParent(root)!.FullName,Kind="movie"}),"parent root");
            var initialOrder=state.Works.Select(w=>w.Id).ToArray();
            store.Update(db=>{var w=db.Get(blue.Id);w.Title="自定义";w.Locked.Add("title");w.Score=8;w.Files[0].Watched=true;w.Files[0].SelectedSub=w.Files[0].Subs[1].Path;});
            Ok(store.Read().Works.Select(w=>w.Id).SequenceEqual(initialOrder),"ordinary edits keep the stored order");
            Eq(store.FindWork(blue.Id)?.Title,"自定义","single work lookup sees latest edit");
            Eq(store.FindWork("absent"),null,"deleted or missing work");
            for(var i=0;i<3;i++){
                result=store.Change(db=>scan.Refresh(db));
                Eq(result.Created,0,"idempotent");Eq(result.Videos,5,"stable files");
                var read=store.Read().Get(blue.Id);
                Eq(read.Title,"自定义","custom name");Eq(read.Score,8,"rating");Ok(read.Files[0].Watched&&read.Files[0].SelectedSub!="","preferences");
            }
            Fixture("Anime/Blue - 04.mkv");
            Eq(store.Change(db=>scan.Refresh(db)).Created,0,"new episode merges into locked work");
            Eq(store.Read().Get(blue.Id).Files.Count,3,"new episode retained");
            var offline=store.Read();offline.Roots[0].Path=Temp("not-mounted");
            Ok(scan.Refresh(offline).Warnings.Count>0&&offline.Works.All(w=>w.Files.All(v=>!v.Missing)),"disconnected drive");
            var token=new CancellationToken(true);
            Throws<OperationCanceledException>(()=>store.Update(db=>scan.Refresh(db,null,token)),"cancel scan");
            Throws<InvalidOperationException>(()=>store.Update(db=>{db.Works.Clear();throw new InvalidOperationException();}),"rollback");
            Eq(store.Read().Works.Count,4,"transaction rolled back");Eq(store.Check(),"ok","database integrity");
            var oneFile=scan.Scan(new MediaRoot{Path=blue.Files[0].Path,Kind="anime",SingleFile=true});
            Eq(oneFile.Videos.Count,1,"single file");Eq(oneFile.Videos.Single().Subs.Count,2,"single file subtitle");
        }
        using(var next=new LibraryStore(dbFolder))Eq(next.Read().Works.Count,4,"persistence");
        LibraryEditChecks();
        Console.WriteLine($"Storage + scan · {count}");
    }
    static void LibraryEditChecks()
    {
        var path=Fixture("edit-cases/Harbor - 01.mkv");
        var root=new MediaRoot{Kind=Media.Anime,Path=Path.GetDirectoryName(path)!};
        var db=new Library{Roots={root}};
        var scan=new Scanner();scan.Refresh(db);
        var source=db.Works.Single();var video=source.Files[0];
        video.ProgressDirty=true;video.Watched=true;
        source.PendingFinish=video.Id;
        LibraryActions.CorrectEpisode(source,video.Id,1,"片名修正",false);
        Ok(video.ProgressDirty&&source.PendingFinish==video.Id,"caption-only correction retains watch and finish edits");
        LibraryActions.CorrectEpisode(source,video.Id,2,"重新编号",false);
        Ok(!video.ProgressDirty&&source.PendingFinish=="","renumber invalidates old episode request");
        source.Rating=8.4m;source.Score=9;source.Comment="我的短评";source.LastAttempt=source.LastDetailCheck=DateTimeOffset.UtcNow;
        source.MatchKeys.Add(Scanner.WorkKey(Media.Anime,"Harbor alt",1,null));
        source.Pictures.Add(new("poster","old-candidate"));
        source.Poster="chosen";source.Locked.Add("poster");
        var oldKey=source.Key;
        LibraryActions.Edit(source,Json.Read<System.Text.Json.JsonElement>("{\"season\":2}"));
        Ok(source.Key!=oldKey&&source.MatchKeys.Count==0&&source.Rating==null&&source.Pictures.Count==0&&
            source.LastAttempt==null&&source.LastDetailCheck==null,"detach old season metadata and file aliases");
        Ok(source.Score==9&&source.Comment=="我的短评"&&source.Poster=="chosen"&&source.Files[0].Id==video.Id,
            "season correction preserves local review, chosen artwork and video");
        Fixture("edit-cases/Harbor - 02.mkv");Fixture("edit-cases/Harbor S2 - 03.mkv");
        scan.Refresh(db);
        Ok(db.Works.Count==2&&source.Files.Count==2&&source.Files[1].Number==3,
            "old season episodes stay separate after a correction");
        var first=db.Works.Single(w=>w.Season==1);
        first.Account="tester";first.LastSync=DateTimeOffset.UtcNow;first.Status=3;
        first.LastVideo=first.Files[0].Id;
        LibraryActions.Move(db,first,source,"");
        Ok(db.Works.Contains(first)&&first.Files.Count==0&&first.LastVideo=="","moving last video retains synced source");
        var marked=new Work{Kind=Media.Anime,Status=0,Files={new(){Root=root.Id}}};
        var disposable=new Work{Kind=Media.Anime,Files={new(){Root=root.Id}}};
        db.Works.Add(marked);db.Works.Add(disposable);
        LibraryActions.DropRoot(db,root.Id);
        Ok(db.Works.Contains(marked)&&!db.Works.Contains(disposable),"preserve deliberate unmark but remove empty scan entries");
    }
    static async Task Real(string config,bool probe)
    {
        var roots=Json.Read<List<MediaRoot>>(File.ReadAllText(config));
        static string Stamp(IEnumerable<MediaRoot> roots)
        {
            var files=roots.SelectMany(r=>r.SingleFile?new[]{r.Path}:Directory.EnumerateFiles(r.Path,"*",new EnumerationOptions{
                RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System
            })).Where(f=>MediaNames.Videos.Contains(Path.GetExtension(f))||MediaNames.Subtitles.Contains(Path.GetExtension(f))).OrderBy(s=>s,StringComparer.OrdinalIgnoreCase)
              .Select(f=>{var info=new FileInfo(f);return $"{f}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";});
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",files))));
        }
        string initial=Stamp(roots);
        using var store=new LibraryStore(Temp("real"));
        var keys=new MemorySecrets();
        using var mock=new FakeHttp();
        using var net=new Providers(keys,mock);
        using var art=new ImageCache(Temp("real-art"),mock);
        var catalog=new Catalog(store,net,art,keys);
        store.Update(db=>{foreach(var r in roots)Scanner.EnsureRoot(db,r);});
        string Stable() => Json.Write(store.Read().Works.OrderBy(w=>w.Key));
        var history=new List<CheckResult>();string? marker=null;
        for(int i=0;i<3;i++){
            var info=catalog.Scan(null,default);
            history.Add(info);Console.WriteLine($"Real pass {i+1} · {Json.Write(info)}");
            Ok(info.Videos>0&&info.Warnings.Count==0,"accessible roots");
            if(i>0){Eq(info.Created,0,"real rescan");Ok(Stable()==marker,"real identity stable");}
            marker=Stable();
        }
        var library=store.Read();
        Eq(mock.Calls.Count,0,"disk-only tests did not use network");
        Ok(library.Works.GroupBy(w=>w.Id).All(g=>g.Count()==1),"real unique work records");
        Ok(library.Works.SelectMany(w=>w.Files).Select(f=>f.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count()==history[0].Videos,"all real files retained");
        Console.WriteLine("Indexed works "+library.Works.Count(w=>w.BangumiId!=null));
        var player=Playback.FindPlayer();int commands=0,subCommands=0,valid=0;
        foreach(var w in library.Works){
            Console.WriteLine($" {w.Kind} {w.Title} · S{w.Season} [{string.Join(",",w.Files.Select(f=>f.Number))}] +{w.Files.Sum(v=>v.Subs.Count)}");
            foreach(var video in w.Files){
                if(player!=""){
                    var cmd=Playback.Command(player,video,"sc");commands++;if(cmd.Arguments.Contains(" /sub="))subCommands++;
                    Ok(cmd.Arguments.StartsWith("\""+video.Path+"\""),"path preserved");
                }
            }
            if(probe){
                var file=w.Files.FirstOrDefault(x=>x.Subs.Count>0)??w.Files[0];
                try{var track=await Playback.Inspect(file,default);file.Tracks=track.Tracks;file.Duration=track.Duration;Console.WriteLine($"  {file.Duration} · {file.Tracks.Split(" · ")[0]}");valid++;}
                catch(Exception e){Console.WriteLine("  Probe skipped: "+e.Message);}
            }
        }
        Eq(Stamp(roots),initial,"media and subtitle paths, lengths and mtimes unchanged");
        Eq(store.Check(),"ok","real db integrity");
        if(probe&&Playback.FindProbe() is {} exe){
            string? prior=Environment.GetEnvironmentVariable("PATH");
            try{
                Environment.SetEnvironmentVariable("PATH"," \""+Path.GetDirectoryName(exe)+"\" ");
                Eq(Playback.FindProbe(),exe,"quoted FFprobe directory");
            }finally{Environment.SetEnvironmentVariable("PATH",prior);}
            try{await Playback.Inspect(new Video(),new CancellationToken(true));throw new Exception("media probe ignored cancellation");}
            catch(OperationCanceledException){count++;}
        }
        Console.WriteLine($"PotPlayer plans {commands}, with subtitles {subCommands}; probed {valid}; disk stamp unchanged");
        File.WriteAllText(Temp("real-check.json"),Json.Write(new{history,commands,subCommands,valid,library,initial}));
    }
}
