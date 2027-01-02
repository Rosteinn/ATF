using ATF;
using Microsoft.Data.Sqlite;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

public static partial class Checks
{
    const string PriorArt="https://art.previous.invalid/";

    static void StoredArtworkChecks()
    {
        var directory=Temp("upgrade-art");
        Directory.CreateDirectory(directory);
        string file=new string('A',64)+".webp",old=PriorArt+file,current=ImageCache.LocalUrl+file;
        const string remote="https://image.tmdb.org/t/p/original/sample.jpg";
        var invalid=new[]{PriorArt+"../"+file,PriorArt+file+"?preview",PriorArt+"display-v1/"+file,
            "https://art.previous.invalid.example.org/"+file,"https://art.previous.invalid:443/"+file,
            "http://art.previous.invalid/"+file,PriorArt+"test.png",PriorArt+file+"\n"};
        var cs=new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"library.sqlite3"),Pooling=false}.ConnectionString;
        using(var connection=new SqliteConnection(cs)){
            connection.Open();
            using var cmd=connection.CreateCommand();
            cmd.CommandText=@"CREATE TABLE works(id TEXT PRIMARY KEY,body TEXT NOT NULL);
                INSERT INTO works VALUES('test',$json);
                PRAGMA user_version=1;";
            cmd.Parameters.AddWithValue("$json",Json.Write(new{
                id="test",title="带原图的条目",comment=old,extra=old,locked=new[]{"backdrop"},approvedBackdrop=old,
                poster=old,backdrop=old,logo=old,pictures=new[]{new Picture("poster",old),new Picture("backdrop",remote)},
                episodes=new[]{new Episode(1,1,"第一集",Image:old)},
                artHistory=invalid.Prepend(old).Select(s=>new Picture("backdrop",s))
            }));
            cmd.ExecuteNonQuery();
            cmd.CommandText=@"CREATE TRIGGER stop_upgrade AFTER UPDATE ON works
                BEGIN SELECT RAISE(ABORT,'test upgrade failure'); END;";
            cmd.ExecuteNonQuery();
        }
        Throws<SqliteException>(()=>new LibraryStore(directory).Dispose(),"reject interrupted upgrade");
        using(var connection=new SqliteConnection(cs)){
            connection.Open();
            using var cmd=connection.CreateCommand();
            cmd.CommandText="PRAGMA user_version";
            Eq(Convert.ToInt32(cmd.ExecuteScalar()),1,"rollback version on migration failure");
            cmd.CommandText="SELECT json_extract(body,'$.poster') FROM works WHERE id='test'";
            Eq(cmd.ExecuteScalar() as string,old,"rollback image on migration failure");
            cmd.CommandText="DROP TRIGGER stop_upgrade";
            cmd.ExecuteNonQuery();
        }
        using(var store=new LibraryStore(directory)){
            var w=store.Read().Get("test");
            Ok(w.Poster==current&&w.Logo==current&&w.Backdrop==current,"upgrade all active image roles");
            Ok(w.Locked.Contains("backdrop")&&w.ApprovedBackdrop==current,"retain approved and locked image");
            Ok(w.Pictures[0].Url==current&&w.ArtHistory[0].Url==current&&w.Episodes.Single().Image==current,"upgrade nested image references");
            Ok(w.ArtHistory.Skip(1).Select(p=>p.Url).SequenceEqual(invalid),"do not reinterpret unsafe or unrelated URLs");
            Ok(w.Comment==old&&w.Pictures[1].Url==remote,"preserve comments and remote pictures");
            Ok(!ImageCache.Trusted(old)&&!ImageCache.Trusted(current),"local artwork is never a remote source");
        }
        using(var connection=new SqliteConnection(cs)){
            connection.Open();
            using var cmd=connection.CreateCommand();
            cmd.CommandText="PRAGMA user_version";
            Eq(Convert.ToInt32(cmd.ExecuteScalar()),2,"commit database upgrade");
            cmd.CommandText="SELECT body FROM works WHERE id='test'";
            var saved=JsonNode.Parse((string)cmd.ExecuteScalar()!)!;
            Ok((string?)saved["extra"]==old&&(string?)saved["poster"]==current,"persist new URLs without replacing unknown fields");
        }
        using var reopened=new LibraryStore(directory);
        Eq(reopened.Read().Get("test").Backdrop,current,"reopen upgraded library");
    }

    static void BackupChecks()
    {
        StoredArtworkChecks();
        using var store=new LibraryStore(Temp("backup-data"));
        using var art=new ImageCache(Temp("backup-data/artwork"));
        var backup=new LibraryBackups(store,art);
        var file=Fixture("backup-source/test.mkv","media-file-content");
        var poster=Temp("image.png");
        File.WriteAllBytes(poster,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        var src=art.Import(poster);
        var fakeSecretDir=Directory.CreateDirectory(Temp("backup-data/secrets"));
        File.WriteAllText(Path.Combine(fakeSecretDir.FullName,"tmdb.bin"),"never-include-this");
        var entry=new Work{Kind="anime",Title="晨光",Private=false,Poster=src,Backdrop=src,ApprovedBackdrop=src,TrialMs=81000,
            Comment="本地短评",Score=9,Account="user-not-exported",BangumiId=500,Source="bgm",SourceId=500,Confirmed=true,
            LastSync=DateTimeOffset.UtcNow,CloudProgress=8,
            Files=new(){new(){Path=file,Number=2,DurationMs=920000,PositionMs=85000,Coverage=new(){new(0,76000)}}}};
        store.Update(db=>{
            db.Works.Add(entry);db.Roots.Add(new(){Path=file,SingleFile=true,Kind="anime"});
            db.Settings.BangumiUser="user-not-exported";db.Settings.BangumiDisplay="user-not-exported";
            db.Settings.ConfirmPublicWish=false;
            db.Settings.BangumiSync=true;db.Settings.Player="untrusted-player";
            db.Settings.BackupFolder=Temp("backup-selected");db.Settings.SpoilerGuard=true;
            db.Viewing.Add(new(){WorkId=entry.Id,Kind="anime",Day=new(2026,10,2),PlayedMs=71000});
            Catalog.SetStatus(db,entry,3);
        });
        var ct=CancellationToken.None;
        Eq(backup.Save(true,ct),null,"automatic backup opt-in");
        var manual=backup.Save(false,ct)!;
        Ok(File.Exists(manual.Path),"manual backup written");
        Eq(manual.Images,1,"images deduplicated");
        var meta=backup.Inspect(manual.Path);
        Eq(meta.Works,1,"inspect backup before restore");
        using(var zip=ZipFile.OpenRead(manual.Path)){
            Eq(zip.Entries.Count,3,"only catalog manifest and image");
            using var reader=new StreamReader(zip.GetEntry("library.json")!.Open());
            var json=reader.ReadToEnd();
            foreach(var marker in new[]{"user-not-exported","never-include-this","untrusted-player","media-file-content","backup-selected"})
                Ok(!json.Contains(marker),"credential-free logical snapshot");
        }
        Eq(store.Read().Settings.BangumiUser,"user-not-exported","backup does not edit active settings");
        Eq(store.Read().Get(entry.Id).CloudProgress,8,"the active account keeps its own episode count");
        Ok(!store.Read().Get(entry.Id).Private,"backup cannot change active account visibility");
        store.Update(db=>db.Settings.AutoBackup=true);
        Ok(backup.Save(true,ct)!=null,"daily backup");
        Eq(backup.Save(true,ct),null,"once per local day");
        using var otherStore=new LibraryStore(Temp("restore-data"));
        using var otherArt=new ImageCache(Temp("restore-data/artwork"));
        var other=new LibraryBackups(otherStore,otherArt);
        otherStore.Update(db=>{
            LibraryActions.Create(db,"movie","原有片库",1);
            db.Settings.BangumiUser="local-user";db.Settings.BangumiSync=true;db.Settings.Player="only-local";
        });
        string Alter(string name,Action<ZipArchive> change){
            var path=Temp(name+".zip");File.Copy(manual.Path,path);using var zip=ZipFile.Open(path,ZipArchiveMode.Update);
            change(zip);return path;
        }
        var pathZip=Alter("unsafe",z=>z.CreateEntry("../outside.txt"));
        Throws<InvalidDataException>(()=>other.Inspect(pathZip),"path traversal entry");
        var altered=Alter("damaged",z=>{
            var picture=z.Entries.First(x=>x.FullName.StartsWith("art/"));
            using var stream=picture.Open();stream.WriteByte(0);
        });
        Throws<InvalidDataException>(()=>other.Restore(altered,meta.Fingerprint,ct),"reject changed image");
        Throws<InvalidDataException>(()=>other.Restore(manual.Path,"unconfirmed",ct),"verify manifest chosen by user");
        Eq(otherStore.Read().Works.Single().Title,"原有片库","failure preserves previous library");
        var safety=other.Restore(manual.Path,meta.Fingerprint,ct);
        var saved=otherStore.Read();
        Ok(File.Exists(safety.Path)&&safety.Path.StartsWith(other.LocalDirectory),"local recovery point");
        var w=saved.Get(entry.Id);
        Ok(w.Score==9&&w.Comment==entry.Comment&&w.Status==3,"restore collection and review");
        Ok(w.CloudProgress==0&&w.Private&&w.Account=="","do not apply another account's cloud state on restore");
        Ok(otherArt.IsStored(w.Poster)&&w.ApprovedBackdrop==w.Backdrop,"restore approved artwork");
        Ok(w.Files[0].PositionMs==85000&&w.TrialMs==81000&&saved.Viewing.Single().PlayedMs==71000,"restore resume and times");
        Eq(saved.Settings.BangumiUser,"local-user","keep local account");
        Ok(saved.Settings.ConfirmPublicWish,"backup does not import a different account's public wish opt-out");
        Eq(saved.Settings.Player,"only-local","do not execute backed-up player");
        Ok(saved.Settings.SpoilerGuard,"preserve explicitly enabled spoiler mode in backup");
        Ok(!saved.Settings.BangumiSync&&!saved.Settings.PullOnOpen&&saved.Settings.BangumiPrivate&&w.PendingBangumi==null&&w.Account==""&&w.Dirty,
            "no stale writes after restore");
        other.Restore(safety.Path,other.Inspect(safety.Path).Fingerprint,ct);
        Eq(otherStore.Read().Works.Single().Title,"原有片库","undo restore");
        Ok(!otherStore.Read().Settings.SpoilerGuard,"restore prior disabled spoiler mode");
        var priorBackup=Alter("prior-art",zip=>{
            // Simulate an intact v1 archive with a different virtual host and a valid manifest.
            byte[] Read(string name){
                using var input=zip.GetEntry(name)!.Open();using var data=new MemoryStream();
                input.CopyTo(data);return data.ToArray();
            }
            void Write(string name,byte[] bytes){
                using var stream=zip.GetEntry(name)!.Open();stream.SetLength(0);stream.Write(bytes);
            }
            var state=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Read("library.json")).Replace(ImageCache.LocalUrl,PriorArt));
            var manifest=JsonNode.Parse(Read("manifest.json"))!;
            manifest["libraryHash"]=Convert.ToHexString(SHA256.HashData(state));
            Write("library.json",state);Write("manifest.json",Encoding.UTF8.GetBytes(manifest.ToJsonString()));
        });
        var prior=other.Inspect(priorBackup);
        Eq(prior.Images,1,"old archive still verifies the image manifest");
        other.Restore(priorBackup,prior.Fingerprint,ct);
        var upgraded=otherStore.Read().Get(entry.Id);
        Ok(otherArt.IsStored(upgraded.Poster)&&upgraded.Poster==src&&upgraded.ApprovedBackdrop==src,"restore old host to current artwork cache");
        store.Update(db=>{
            var neutral=db.Get(entry.Id);
            Catalog.SetStatus(db,neutral,0);
            neutral.Total=1;
            neutral.Files[0].Number=1;
            LibraryActions.Watched(neutral,neutral.Files[0],true);
        });
        var unmarked=backup.Save(false,ct)!;
        other.Restore(unmarked.Path,other.Inspect(unmarked.Path).Fingerprint,ct);
        var restored=otherStore.Read().Get(entry.Id);
        Ok(restored.Status==0&&restored.Files[0].Watched&&restored.Score==9&&restored.PendingBangumi==null,"unmarked survives episode marking, backup and restore");
        Eq(File.ReadAllText(file),"media-file-content","never write to videos");
        Console.WriteLine($"Library backups · {count}");
    }
}
