#if DEBUG
namespace ATF.Desktop;

internal sealed partial class MainForm
{
    // Stand in only for the native file chooser. The archive is created by
    // the app itself in this test's empty profile, never supplied by the page.
    string? restoreFixture;
    async Task CheckRestore(Func<string,Task> click,Func<string,Task> wait,Func<string,Task<string>> eval,Func<string,Task> capture)
    {
        await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia",
            Json.Write(new{features=new[]{new{name="prefers-reduced-motion",value="no-preference"}}}));
        const string toggle="document.querySelector('[data-act=toggleSlides]')";
        await wait("document.querySelectorAll('.shot:not([hidden])').length>=2");
        await click("[data-act=toggleSlides]");
        RequireFrame(await eval(toggle+".title==='暂停轮播'")=="true","user started playback for this session");
        await click("#side [data-go=settings]");
        await wait("document.querySelector('[data-act=backup]')&&!document.documentElement.dataset.moving");
        catalog.Store.Update(db=>{
            var entry=db.Works[0];
            entry.Account=db.Settings.BangumiUser="first";
            entry.LastSync=DateTimeOffset.UtcNow;
            entry.Private=false;entry.CloudProgress=6;entry.Score=7;
        });
        var source=catalog.Store.Read().Works[0];
        await click("[data-act=backup]");
        await wait("document.querySelector('#modal[open][data-name=backupDone]')");
        await click("#modal [data-act=close]");
        string folder=catalog.Backups.LocalDirectory;
        restoreFixture=Directory.GetFiles(folder,"*.zip").Single();
        var details=catalog.Backups.Inspect(restoreFixture);
        RequireFrame(details.Works==27&&details.Videos>0&&details.Images>=2,"archive includes works, video records and art");
        catalog.Store.Update(db=>{
            db.Settings.BangumiUser="second";
            db.Settings.BangumiSync=db.Settings.PullOnOpen=true;
            var entry=db.Get(source.Id);entry.Score=3;entry.Title="恢复前的本机数据";
        });
        await click("[data-act=chooseRestore]");
        await wait("document.querySelector('#modal[open] [data-act=restoreBackup]')");
        await capture("restore-preview");
        await click("#modal [data-act=close]");
        RequireFrame(catalog.Store.Read().Get(source.Id).Score==3,"cancel leaves current library intact");
        await click("[data-act=chooseRestore]");
        await click("#modal [data-act=restoreBackup]");
        await wait("document.querySelector('#modal[open][data-name=restored]')");
        var restored=catalog.Store.Read();
        var entry=restored.Get(source.Id);
        RequireFrame(entry.Title==source.Title&&entry.Score==7&&catalog.Art.IsStored(entry.Poster),"restore title, local score and artwork");
        RequireFrame(restored.Settings.BangumiUser=="second"&&!restored.Settings.BangumiSync&&!restored.Settings.PullOnOpen&&
            entry.Account==""&&entry.Private&&entry.CloudProgress==0,"restore isolates previous account and progress");
        var safety=Directory.GetFiles(folder,"ATF-Recovery-*.zip").Single();
        RequireFrame(catalog.Backups.Inspect(safety).Works==27,"verified recovery archive");
        await click("#modal [data-act=close]");
        await wait("!document.querySelector('dialog[open]')&&document.querySelectorAll('.shot:not([hidden])').length>=2");
        RequireFrame(await eval("document.documentElement.dataset.page==='home'&&document.querySelector('#back').disabled")=="true","restored library has no old navigation history");
        RequireFrame(await eval(toggle+".title==='开始轮播'")=="true","restore respects the saved rotation preference");
        RequireFrame(await eval("window.smokeErrors.length")=="0","no script error during restore");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS backup, cancel, restore, recovery copy, account isolation and UI reset");
        Close();
    }
}
#endif
