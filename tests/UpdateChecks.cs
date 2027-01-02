using ATF;
using System.Diagnostics;

public static partial class Checks
{
    static async Task LiveUpdateCheck()
    {
        using var updater=new AppUpdates(Temp("update-live"),true,current:"0.0");
        var events=new List<string>();
        updater.Changed+=s=>{if(events.LastOrDefault()!=s.Phase){events.Add(s.Phase);Console.WriteLine(s.Phase+" "+s.Latest);}};
        await updater.RunAsync(true);
        Ok(updater.Ready,"verify official asset "+updater.Status.Message);
        var version=updater.Status.Latest!;
        string name=$"ATF-v{version}-Setup-x64.exe";
        string path=Temp("update-live/updates/"+name);
        var info=FileVersionInfo.GetVersionInfo(path);
        Eq(info.ProductName,"ATF · AnimeTvFilm Manager","published product");
        Eq(info.ProductVersion,version,"published version");
        Eq(info.OriginalFilename,name,"published installer name");
        Ok(events.SequenceEqual(new[]{"checking","downloading","verifying","ready"}),"live download stages");
        Console.WriteLine($"{name} {new FileInfo(path).Length:N0} bytes · verified, never executed");
        updater.Cancel();
        Ok(!File.Exists(path),"test installer removed");
    }

    static async Task UpdateChecks()
    {
        string home=Temp("update-test"),cache=Path.Combine(home,"updates");
        Directory.CreateDirectory(cache);
        string partial=Path.Combine(cache,"ATF-Setup.part");
        string package=Path.Combine(cache,"ATF-v1.1-Setup-x64.exe");
        var entry=new Work{Kind=Media.Anime,Title="升级测试",Score=8,Comment="本地短评",
            Files=new(){new(){Path=Path.Combine(home,"episode.mkv"),Number=1,PositionMs=83000,DurationMs=920000}}};
        using(var store=new LibraryStore(home)){
            store.Update(db=>{
                db.Settings.SpoilerGuard=true;
                db.Settings.ColorMode="dark";
                db.Settings.BangumiUser="test-profile";
                db.Works.Add(entry);
            });
        }
        string[] keep={"secrets/account","artwork/cover.jpg","Backups/keep.zip","updates/notes.txt","updates/private.exe","updates/ATF-vx-Setup-x64.exe"};
        foreach(string name in keep){
            var path=Path.Combine(home,name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path,"keep");
        }
        File.WriteAllText(partial,"old partial");
        File.WriteAllText(package,"old package");
        var response=new UpdateTestHttp();
        using(var app=new AppUpdates(home,true,response,"1.0")){
            Ok(!File.Exists(partial)&&!File.Exists(package),"stale update cleanup");
            Ok(!app.Due&&!app.Status.Enabled,"fresh install does not contact GitHub by default");
            await app.RunAsync(true,true);
            Eq(response.Calls,0,"disabled means no scheduled network");
            await app.RunAsync(false);
            Eq(app.Status.Phase,"available","check only");
            Eq(response.Packages,0,"check does not download");
            var states=new List<UpdateStatus>();
            app.Changed+=states.Add;
            await app.RunAsync(true);
            Ok(app.Ready&&File.Exists(package)&&!File.Exists(partial),"verified atomic ready");
            Ok(states.Any(s=>s.Phase=="downloading"&&s.Received>0&&s.Size==response.Length),"byte progress");
            Ok(states.Any(s=>s.Phase=="verifying"),"verification state");
            int calls=response.Calls;
            await app.RunAsync(true);
            Eq(response.Calls,calls,"no duplicate when ready");
            var changed=File.ReadAllBytes(package);changed[^1]^=1;File.WriteAllBytes(package,changed);
            bool ran=false;
            Throws<InvalidDataException>(()=>app.Install(_=>ran=true),"package modified after download");
            Ok(!ran&&!File.Exists(package),"never start modified package");
            await app.RunAsync(true);
            app.Cancel();
            Ok(!app.Ready&&!File.Exists(package),"cancel after completion");
            Throws<InvalidOperationException>(()=>app.Install(_=>ran=true),"never start cancelled package");
        }
        using(var app=new AppUpdates(home,true,new UpdateTestHttp(),"1.0")){
            Ok(!app.Status.Enabled,"preference survives restarts");
            app.SetAutomatic(true);
            await app.RunAsync(true,true);
            Ok(app.Ready&&!app.Due,"automatic update staged");
            app.SetAutomatic(false);
            Ok(!app.Ready&&!File.Exists(package),"disabling automatic mode removes scheduled package");
            app.SetAutomatic(true);
            await app.RunAsync(true,true);
            app.Install(file=>Eq(file,package,"only approved package passed to launcher"));
        }
        using(var upgraded=new AppUpdates(home,true,new UpdateTestHttp(),"1.1")){
            Ok(!File.Exists(package)&&!upgraded.Due,"package cleaned and no check loop");
            Eq(upgraded.Status.Phase,"updated","successful restart");
            Ok(upgraded.Status.Enabled,"preference retained");
        }
        foreach(var file in keep)Eq(File.ReadAllText(Path.Combine(home,file)),"keep","untouched "+file);
        using(var store=new LibraryStore(home)){
            var db=store.Read();
            var item=db.Get(entry.Id);
            Eq(db.Settings.ColorMode,"dark","theme retained");
            Ok(db.Settings.SpoilerGuard,"spoiler preference retained");
            Eq(db.Settings.BangumiUser,"test-profile","local account identity retained");
            Eq(item.Score,8,"score retained");
            Eq(item.Comment,"本地短评","review retained");
            Eq(item.Files.Single().PositionMs,83000L,"resume position retained");
        }
        using(var app=new AppUpdates(home,true,new UpdateTestHttp(),"1.0")){
            await app.RunAsync(true);
            app.Install(_=>{});
        }
        using(var old=new AppUpdates(home,true,new UpdateTestHttp(),"1.0")){
            Eq(old.Status.Phase,"error","same version after failed installation");
            Ok(!old.Due&&!old.Ready&&!File.Exists(package),"no silent retry loop");
        }
        var slow=new UpdateTestHttp{Delay=150};
        foreach(bool automatic in new[]{false,true})
        foreach(bool closing in new[]{false,true}){
            var profile=Temp($"update-cancel-{automatic}-{closing}");
            using(var background=new AppUpdates(profile,true,new UpdateTestHttp{Delay=150},"1.0")){
                background.SetAutomatic(true);
                var task=background.RunAsync(true,automatic);
                background.Cancel(exiting:closing);
                await task;
                Eq(background.Due,closing,"respect explicit download cancellation");
            }
            using var next=new AppUpdates(profile,true,new UpdateTestHttp(),"1.0");
            Eq(next.Due,closing,"respect cancellation after restart");
        }
        using(var app=new AppUpdates(home,true,slow,"1.0")){
            var task=app.RunAsync(true);
            await app.RunAsync(true);
            app.Cancel();
            await task;
            Eq(slow.Packages,1,"only one concurrent transfer");
            Ok(!app.Busy&&!app.Ready&&!File.Exists(partial)&&!File.Exists(package),"cancel removes partial");
        }
        foreach(string mode in new[]{"invalid","rate","wrong-url","other","preview","draft","duplicate","missing",
                "no-hash","too-large","sums","bad-list","tamper","short","redirect-host","redirect-http"}){
            var http=new UpdateTestHttp{Mode=mode};
            using var app=new AppUpdates(home,true,http,"1.0");
            await app.RunAsync(true);
            Eq(app.Status.Phase,"error","reject "+mode);
            Ok(!app.Ready&&!File.Exists(partial)&&!File.Exists(package),"clean "+mode);
            if(mode!="tamper"&&mode!="short")Eq(http.Packages,0,"no installer requested for "+mode);
        }
        using(var app=new AppUpdates(home,true,new UpdateTestHttp{Mode="redirect",Version="1.10"},"1.9")){
            await app.RunAsync(true);
            Ok(app.Ready,"numeric ordering and approved HTTPS CDN");
            app.Cancel();
        }
        foreach(string v in new[]{"0.9","1.0","1.0.0","1.0.1-beta","1.0.0.2","1/2"}){
            var http=new UpdateTestHttp{Version=v};
            using var app=new AppUpdates(home,true,http,"1.0");
            await app.RunAsync(true);
            Eq(http.Packages,0,"not a newer stable version "+v);
            Ok(!app.Ready,"no downgrade "+v);
        }
        var portable=new UpdateTestHttp();
        using(var app=new AppUpdates(Temp("portable"),false,portable,"1.0")){
            await app.RunAsync(true,true);
            Eq(portable.Calls,0,"portable never auto-updates");
            await app.RunAsync(true);
            Ok(!app.Ready&&!app.Status.Enabled&&portable.Packages==0&&!Directory.Exists(Temp("portable")),"manual version check only");
        }
        Console.WriteLine($"ATF updates · {count}");
    }
}
