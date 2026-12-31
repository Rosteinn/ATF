using ATF;
public static partial class Checks
{
    static void ViewingChecks()
    {
        var clock=new ViewingClock();
        const long duration=1_450_000;
        void Sample(long time,long pos,bool playing=true)=>clock.Observe(new(time,pos,duration,playing));
        Sample(0,0);Sample(500,500);Sample(1000,750_000);
        Eq(clock.PendingMs,500L,"skip over threshold is not viewing");
        Sample(1500,750_002,false);Sample(2000,750_120,false);Sample(2500,750_130);
        Sample(3000,750_130);Sample(3500,20);Sample(30000,32000);
        Eq(clock.PendingMs,500L,"pause drift, stalls, rewind and suspension ignored");
        Sample(30500,33000);Sample(31000,34000);Sample(31500,34250);
        Eq(clock.PendingMs,2000L,"different speeds use wall time");
        var batch=clock.Take();
        Eq(batch.PositionMs,34250L,"media time is separate");
        Eq(batch.Ranges.Sum(r=>r.End-r.Start),2750L,"only covered media intervals");
        Eq(clock.PendingMs,0L,"flush cannot duplicate time");
        var now=new DateTimeOffset(2026,12,28,17,0,0,TimeSpan.FromHours(8));
        Work New()=>new(){Kind=Media.Anime,Title="Sample",Total=2,Confirmed=true,BangumiId=42,SourceId=42,Source="bgm",
            Files=new(){new(){Path="1.mkv",Number=1},new(){Path="2.mkv",Number=2}}};
        ViewingBatch Play(int ms,int begin=0,int length=1_450_000,bool end=false){
            var timer=new ViewingClock();
            timer.Observe(new(0,begin,length,true));
            for(long t=0;t<ms;){
                t=Math.Min(ms,t+500);timer.Observe(new(t,t+begin,length,true));
            }
            return timer.Take(end);
        }
        var directory=Temp("trial-history");
        var entry=New();
        using(var store=new LibraryStore(directory)){
            store.Update(db=>{
                db.Settings.BangumiSync=true;db.Settings.BangumiUser="fixture";db.Works.Add(entry);
                Viewing.Record(db,entry,entry.Files[0],Play(340000),now);
                Eq(entry.Status,1,"first episode trial");Ok(entry.PendingBangumi==null,"no push on open");
            });
        }
        using(var store=new LibraryStore(directory)){
            var item=store.Read().Get(entry.Id);
            Eq(item.TrialMs,340000L,"trial persists after restart");
            Eq(item.Files[0].PositionMs,340000L,"resume persists");
            var exe=Fixture("trial/PotPlayerMini64.exe");
            var video=Json.Clone(item.Files[0]);video.Path=Fixture("trial/sample.mkv");
            Ok(Playback.Command(exe,video,"off").Arguments.Contains("/seek=00:05:40.000"),"resume command");
            Ok(Playback.Command(exe,video,"off",false).Arguments.Contains("/seek=00:00:00.001"),"manual start over");
            store.Update(db=>{
                var w=db.Get(entry.Id);
                ViewingResult Add(int ms)=>Viewing.Record(db,w,w.Files[1],Play(ms),now);
                Add(259999);Eq(w.TrialMs,599999L,"sum across episodes");Eq(w.Status,1,"9:59.999 remains wish");
                Add(1);Eq(w.Status,1,"exactly 10 min remains wish");Ok(w.PendingBangumi==null,"no status queued yet");
                var update=Add(1);Eq(w.Status,3,"10 min plus one ms promotes");Ok(update.Promoted,"notification to UI");
                Ok(w.PendingBangumi is {Status:3,Private:true,CreateOnly:false},"sync only after promotion");
                var rev=w.PendingBangumi!.Revision;
                Add(1000);Eq(w.PendingBangumi!.Revision,rev,"promotes once");
                Catalog.SetStatus(db,w,1);Eq(w.TrialMs,0L,"explicitly reset to wish restarts trial");
            });
            var db=store.Read();Eq(db.Viewing.Single().PlayedMs,601001L,"daily actual time persisted");
        }
        var library=new Library();var work=New();library.Works.Add(work);
        var final=work.Files[1];
        ViewingResult Record(ViewingBatch v)=>Viewing.Record(library,work,final,v,now);
        Record(Play(8000,92000,100000,true));
        Ok(!final.Watched&&work.PendingFinish=="","skip to credits cannot complete");
        Record(Play(50000,0,100000));Record(Play(50000,0,100000));
        Ok(!final.Watched,"replays do not inflate coverage");Eq(work.TrialMs,108000L,"replay does count as real time");
        Record(Play(35000,50000,100000));Ok(final.Watched&&work.PendingFinish=="","90% of unique content, no early prompt");
        var finalTick=Record(Play(15000,85000,100000,true));
        Ok(finalTick.Prompt&&work.PendingFinish==final.Id&&work.Status==1,"end asks without changing wish");
        Eq(final.PositionMs,0L,"natural finish clears resume");
        Eq(library.Viewing.Single().Completed,1,"avoid counting episode twice");
        Viewing.Answer(library,work,final.Id,false);Eq(work.Status,1,"decline retains status");
        Record(Play(5000,95000,100000,true));Viewing.Answer(library,work,final.Id,true);
        Eq(work.Status,2,"explicit finish confirmation");
        Eq(work.Score,0,"no automatic review");
        var unknown=New();unknown.Total=0;
        Viewing.Record(library,unknown,unknown.Files[1],Play(30000,0,30000,true),now);
        Eq(unknown.PendingFinish,"","do not infer finale from downloaded files");
        var inSeason=New();inSeason.ProvisionalTotal=true;
        Viewing.Record(library,inSeason,inSeason.Files[1],Play(30000,0,30000,true),now);
        Eq(inSeason.PendingFinish,"","ongoing show does not trigger a completion reminder");
        LibraryActions.Watched(inSeason,inSeason.Files[0],true);
        Eq(inSeason.Status,3,"manual check of last available file is not whole series completion");
        LibraryActions.Edit(inSeason,Json.Read<System.Text.Json.JsonElement>("{\"total\":2,\"confirmTotal\":true}"));
        Ok(inSeason.Locked.Contains("total")&&Viewing.IsFinal(inSeason,inSeason.Files[1]),"user can confirm an unchanged total");
        var split=New();split.Episodes.Add(new(101,13,""));split.Episodes.Add(new(102,14,""));
        Ok(Viewing.IsFinal(split,split.Files[1]),"local numbering restarts at 1");
        split.Files[1].Number=14;
        Ok(Viewing.IsFinal(split,split.Files[1]),"finale can use absolute numbering");
        split.Files[0].Number=2;
        Ok(!Viewing.IsFinal(split,split.Files[0]),"avoid conflicting numbering in the same season");
        var mixed=New();
        mixed.Episodes.AddRange(split.Episodes);
        mixed.Files.Add(new Video{Number=14});
        LibraryActions.Watched(mixed,mixed.Files[0],true);
        LibraryActions.Watched(mixed,mixed.Files[1],true);
        Eq(mixed.Status,3,"local numbers do not prove completion when an absolute finale is present");
        mixed.Files.Add(new Video{Number=13});
        LibraryActions.Watched(mixed,mixed.Files[2],true);
        LibraryActions.Watched(mixed,mixed.Files[3],true);
        Eq(mixed.Status,2,"all verified absolute episodes watched despite duplicate local numbering");
        var extra=New();
        extra.Episodes.AddRange(split.Episodes);
        extra.Files.Add(new Video{Number=2.5m});
        LibraryActions.Watched(extra,extra.Files[0],true);
        LibraryActions.Watched(extra,extra.Files[1],true);
        Ok(extra.Status==2&&Viewing.IsFinal(extra,extra.Files[1]),"specials outside the provider run do not override complete local numbering");
        var continued=New();
        continued.Episodes.AddRange(split.Episodes);
        continued.Files[0].Number=13;
        continued.Files[1].Number=14;
        LibraryActions.Watched(continued,continued.Files[1],true);
        Eq(continued.Status,3,"a finale alone cannot complete the season");
        LibraryActions.Watched(continued,continued.Files[0],true);
        Eq(continued.Status,2,"completion with a verified contiguous 13-14 season");
        LibraryActions.Watched(continued,continued.Files[0],false);
        Eq(continued.Status,3,"removing a continued episode reopens the season");
        continued.Episodes[0]=new(101,12,"");
        LibraryActions.Watched(continued,continued.Files[0],true);
        Eq(continued.Status,3,"a gap in provider numbering is not proof of completion");
        var versions=New();
        versions.Files[1].Number=1;
        LibraryActions.Watched(versions,versions.Files[0],true);
        Eq(versions.Status,3,"two versions are not two episodes");
        var single=New();
        single.Total=1;single.Files.RemoveAt(1);single.Files[0].Number=null;
        LibraryActions.Watched(single,single.Files[0],true);
        Eq(single.Status,2,"a standalone anime can complete without numbering");
        var scratch=new Library();scratch.Works.Add(split);
        Viewing.Record(scratch,split,split.Files[0],Play(10000),now);
        scratch.SyncLog.Add(new(now,"test","ok","",split.Title,split.Id));
        LibraryActions.Remove(scratch,split);
        Ok(scratch.Viewing.Count==0&&scratch.SyncLog.Count==0,"removal also clears this work's statistics and sync history");
        var movie=New();movie.Kind=Media.Movie;
        Viewing.Record(library,movie,movie.Files[0],Play(30000,0,30000,true),now);
        Eq(movie.PendingFinish,movie.Files[0].Id,"movie prompt");
        var late=New();late.Status=4;
        Viewing.Record(library,late,late.Files[1],Play(610000),new DateTimeOffset(2027,1,1,0,0,2,TimeSpan.FromHours(8)));
        Eq(late.Status,4,"keep explicit on-hold status");
        Eq(library.Viewing.Single(d=>d.Day.Year==2027).PlayedMs,2000L,"local midnight boundary");
        var toggle=New();library.Settings.AutoWatched=false;library.Settings.AskOnFinish=false;
        Viewing.Record(library,toggle,toggle.Files[1],Play(30000,0,30000,true),now);
        Ok(!toggle.Files[1].Watched&&toggle.PendingFinish=="","independent preferences");
        Console.WriteLine($"Playback · {count}");
    }
}
