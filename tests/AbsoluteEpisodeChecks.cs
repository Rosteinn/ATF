using ATF;

public static partial class Checks
{
    static void AbsoluteEpisodeChecks()
    {
        var root=Path.GetDirectoryName(Fixture("absolute/[Team] Kimetsu no Yaiba - 62 [WebRip 1080p HEVC-10bit AAC ASSx2].mkv"))!;
        Fixture("absolute/Kimetsu no Yaiba - 62.zh-Hans.ass");
        foreach(int no in new[]{1,26,27,33,34,44,45,55,56,63})
            Fixture($"absolute/Kimetsu no Yaiba - {no:00}.mkv");
        var db=new Library{Roots=new(){new(){Kind=Media.Anime,Path=root}}};
        var scan=new Scanner();
        var result=scan.Refresh(db);
        Eq(result.Videos,11,"continuous episode set");
        Eq(AnimeIndex.Link(db),5,"TV releases partitioned into five arcs");
        Work Part(long id)=>db.Works.Single(w=>w.BangumiId==id);
        foreach(var (id,last) in new[]{(245665,26),(350764,7),(328195,11),(369768,11),(441939,8)}){
            var part=Part(id);
            Eq(part.Files.First().Number,1m,"first in arc "+id);
            Eq(part.Files.Last().Number,(decimal)last,"last in arc "+id);
        }
        var seventh=Part(441939).Files.Single(v=>v.Number==7);
        Eq(seventh.AbsoluteNumber,62m,"original number available");
        Eq(seventh.Subs.Count,1,"subtitle attached using raw number");
        seventh.PositionMs=8000;
        scan.Refresh(db);AnimeIndex.Link(db);
        Eq(db.Works.Count,5,"repeat scan does not merge arcs");
        Eq(Part(441939).FileById(seventh.Id).PositionMs,8000L,"position survives scan");
        LibraryActions.CorrectEpisode(Part(441939),seventh.Id,2,"手动",false);
        scan.Refresh(db);
        Ok(seventh.Overridden&&seventh.AbsoluteNumber==null&&seventh.Number==2,"manual number preserved");
        LibraryActions.CorrectEpisode(Part(441939),seventh.Id,null,"",true);
        Eq(seventh.Number,7m,"reset to normalized episode");
        Work Old(string name,decimal n)=>new(){Kind=Media.Anime,Title="Kimetsu no Yaiba",Query="Kimetsu no Yaiba",
            Key="anime:kimetsunoyaiba:1:",Files=new(){new(){Path=Path.Combine(root,name+".mkv"),Number=n,PositionMs=9222}},Status=3,Dirty=true};
        var old=Old("Kimetsu no Yaiba - 62",62);
        var oldDb=new Library{Works=new(){old}};
        AnimeIndex.Link(oldDb);
        Ok(old.BangumiId==441939&&old.Files.Single().Number==7&&old.Dirty&&old.Status==3&&
           old.Files.Single().PositionMs==9222&&old.PendingBangumi==null,"legacy repair retains local history");
        var explicitSeason=Old("Kimetsu no Yaiba S01E62",62);
        var unknown=Old("Kimetsu no Yaiba - 64",64);
        var locked=Old("Kimetsu no Yaiba - 62",62);locked.Manual=true;
        var mixed=Old("Kimetsu no Yaiba - 62",62);mixed.Files.Add(new(){Path=Path.Combine(root,"Kimetsu no Yaiba - 01.mkv"),Number=1});
        foreach(var entry in new[]{explicitSeason,unknown,locked,mixed}){
            AnimeIndex.Link(new Library{Works=new(){entry}});
            Ok(entry.SourceId==0&&entry.Files[0].Number>=62,"never remap ambiguous or manual release");
        }
    }
}
