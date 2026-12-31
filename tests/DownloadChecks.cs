using ATF;
public static partial class Checks
{
    static async Task DownloadChecks()
    {
        var media=Fixture("downloads/Comet - 01.mkv");
        var dir=Path.GetDirectoryName(media)!;
        var root=new MediaRoot{Kind=Media.Anime,Path=dir};
        using var store=new LibraryStore(Temp("download-db"));
        var keys=new MemorySecrets();
        using var network=new Providers(keys,new FakeHttp());
        using var art=new ImageCache(Temp("download-art"));
        var catalog=new Catalog(store,network,art,keys);
        var signal=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher=new DownloadWatcher(dir,()=>signal.TrySetResult(),()=>signal.TrySetException(new IOException()),250);
        store.Update(db=>{db.Roots.Add(root);db.Settings.WatchFolders=true;db.Settings.FetchMetadata=false;});
        CheckResult Scan()=>catalog.Scan(null,CancellationToken.None,watchRoot:root.Id,quiet:true);
        Eq(Scan().Videos,1,"first download");
        var marked=Fixture("downloads/Comet - 02.mkv");
        Fixture("downloads/Comet - 02.mkv.aria2");
        Ok(!DownloadWatcher.Ready(marked),"aria2 marker");
        Eq(Scan().Videos,1,"skip temporary marker");
        Eq(catalog.Scan(null,default).Videos,1,"manual scan also ignores incomplete media");
        Eq(new Scanner().Scan(new MediaRoot{Path=marked,Kind=Media.Anime,SingleFile=true}).Videos.Count,0,
            "single file import respects an active download marker");
        var next=Path.Combine(dir,"Comet - 03.mkv");
        await using(var writing=new FileStream(next,FileMode.CreateNew,FileAccess.Write,FileShare.ReadWrite)){
            await writing.WriteAsync(new byte[100]);await writing.FlushAsync();
            Ok(!DownloadWatcher.Ready(next),"active writer not ready");
            Eq(Scan().Videos,1,"skip active writer during scan");
            await Task.Delay(600);
            Ok(!signal.Task.IsCompleted,"no early completion");
        }
        await signal.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Ok(DownloadWatcher.Ready(next),"released writer detected");
        Eq(Scan().Videos,2,"ready import");
        Eq(Scan().Created,0,"stable import");
        // Keep a different unfinished download in this folder during removal and reappearance.
        var previous=store.Read().Works.Single().Files.Single(v=>v.Path==Path.GetFullPath(media));
        store.Update(db=>db.Works.Single().Files.Single(v=>v.Id==previous.Id).Watched=true);
        signal=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        File.Move(media,media+".outside");
        await signal.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Eq(Scan().Missing,1,"offline file detected even with another download in progress");
        signal=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        File.Move(media+".outside",media);
        await signal.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Eq(Scan().Videos,2,"restored download");
        var restored=store.Read().Works.Single().FileById(previous.Id);
        Ok(restored.Watched&&!restored.Missing,"restored file keeps local state");
        signal=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        File.Move(marked+".aria2",marked+".complete");
        await signal.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Eq(Scan().Videos,3,"renaming away a completion marker activates the file");
        Eq(store.WatchedRoots().Single().Id,root.Id,"only active directory watches are returned");
        var single=Fixture("single-watch/Solo - 01.mkv");
        var fileRoot=new MediaRoot{Path=single,Kind=Media.Anime,SingleFile=true};
        catalog.Scan(new[]{fileRoot},default);
        Eq(store.WatchedRoots().Count,1,"single-file sources do not create directory watches");
        Video Visible(){
            var snapshot=Json.Read<System.Text.Json.JsonElement>(Json.Write(catalog.Snapshot()));
            return Json.Read<Library>(snapshot.GetProperty("db").GetRawText()).Works.SelectMany(w=>w.Files).Single(v=>v.Root==fileRoot.Id);
        }
        var solo=Visible();
        File.Move(single,single+".offline");
        catalog.Scan(null,default,quiet:true);
        Ok(Visible().Missing,"offline media location has no playable file in the UI");
        Ok(!store.Read().Works.SelectMany(w=>w.Files).Single(v=>v.Id==solo.Id).Missing,"transient disconnect preserves stored scan");
        File.Move(single+".offline",single);
        catalog.Scan(null,default,quiet:true);
        Ok(!Visible().Missing&&Visible().Id==solo.Id,"reconnected file is playable again");
        store.Update(db=>LibraryActions.DropRoot(db,fileRoot.Id));
        store.Update(db=>db.Settings.WatchFolders=false);
        Eq(store.WatchedRoots().Count,0,"no directory watches while disabled");
        Fixture("downloads/Comet - 04.mkv");
        Eq(Scan().Videos,0,"disabled setting honored by queued callback");
        Eq(store.Read().Works.Single().Files.Count,3,"unapproved scan ignored");
        var selected=store.Read().Works.Single();
        File.WriteAllBytes(Path.Combine(dir,"poster.PNG"),Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        var during=new ImmediateProgress(p=>{
            Eq((p.Step,p.Current,p.Total),("scan",1,1),"per-location progress");
            var edit=Task.Run(()=>store.Update(db=>LibraryActions.Rate(db.Get(selected.Id),3,8,"扫描中写入")));
            Ok(edit.Wait(TimeSpan.FromSeconds(3)),"scan does not block an independent library writer");
        });
        Eq(catalog.Scan(null,default,progress:during).Videos,4,"scan merges files with latest edits");
        var edited=store.FindWork(selected.Id)!;
        Ok(edited.Score==8&&edited.Comment=="扫描中写入"&&edited.Dirty,"no edit lost during discovery");
        Ok(art.IsStored(edited.Poster)&&edited.Locked.Contains("poster"),"local artwork found alongside media");
        using var cancel=new CancellationTokenSource();
        var extra=new MediaRoot{Path=Path.GetDirectoryName(Fixture("other/River - 01.mkv"))!,Kind=Media.Anime};
        Throws<OperationCanceledException>(()=>catalog.Scan(new[]{extra},cancel.Token,
            progress:new ImmediateProgress(_=>cancel.Cancel())),"cancel during folder enumeration");
        Eq(store.Read().Roots.Count,1,"cancelled import cannot add a half-scanned folder");
        store.Update(db=>db.Settings.WatchFolders=true);
        var removed=new ImmediateProgress(_=>store.Update(db=>LibraryActions.DropRoot(db,root.Id)));
        Eq(catalog.Scan(null,default,watchRoot:root.Id,quiet:true,progress:removed).Videos,0,
            "removed location invalidates outstanding watcher scan");
        Ok(store.Read().Roots.Count==0&&store.FindWork(selected.Id)?.Files.Count==0,"no removed files resurrected");
        var pack=Path.GetDirectoryName(Fixture("packages/TV.S02/Coast S02E01.mp4"))!;
        var elsewhere=Temp("moved-out");
        var folderChanged=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var folderWatcher=new DownloadWatcher(Path.GetDirectoryName(pack)!,
            ()=>folderChanged.TrySetResult(),()=>folderChanged.TrySetException(new IOException()),200);
        Directory.Move(pack,elsewhere);
        await folderChanged.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Ok(!Directory.Exists(pack),"moving a complete season folder out triggers a scan");
        folderChanged=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Directory.Move(elsewhere,pack);
        await folderChanged.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Ok(Directory.Exists(pack),"moving a complete season folder back triggers a scan");
        Console.WriteLine($"Download readiness · {count}");
    }
}
