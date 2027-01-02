#if DEBUG
namespace ATF.Desktop;

internal sealed partial class MainForm
{
    // Optional integration check. Only public IDs in an isolated profile, no account or player.
    async Task CheckSources(Func<string,Task> click,Func<string,Task> wait,Func<string,Task> capture)
    {
        var web=view.CoreWebView2;
        Task<string> Eval(string code)=>web.ExecuteScriptAsync(code);
        void Note(string msg)=>File.AppendAllText(Path.Combine(data,"source-check.txt"),msg+"\n");
        if(catalog.Secrets.Present("bgm")||catalog.Secrets.Present("tmdb"))throw new InvalidOperationException("Use a clean profile");
        await click("#accounts");await wait("document.querySelector('#accountHeading')");
        await Task.Delay(100);await capture("accounts");
        await click("[data-act=network]");
        await wait("document.querySelector('#netResults [data-probe=bgm]')");
        await click("#netResults [data-probe=bgm]");
        await wait("document.querySelector('#netResults [data-probe=bgm]')?.getAttribute('aria-busy')==='false'");
        Note(await Eval("document.querySelector('#netResults').innerText"));
        await capture("network");
        await click("#modal [data-act=close]");
        await click("#side [data-go=anime]");
        var tile=".tile[data-open='"+catalog.Store.Read().Works.Single(w=>w.BangumiId==240386).Id+"']";
        await click(tile);
        await wait("document.querySelector('.detail-art img')?.naturalWidth>0&&document.querySelector('.portrait img')?.naturalWidth>0");
        await capture("detail");
        var before=catalog.Store.Read().Works.Single(w=>w.BangumiId==240386);
        await click("[data-act=art][data-role=backdrop]");
        await wait("document.querySelector('#artProvider')&&document.querySelector('#pictureList .picture-option')");
        await Eval("document.querySelector('#artProvider').value='kitsu';document.querySelector('#artQuery').value='海盗战记'");
        await click("#modal [data-act=artFind]");
        await wait("document.querySelector('#artCandidates [data-source-id=\"41084\"]')");
        await capture("kitsu-search");
        await click("#artCandidates [data-source-id='41084']");
        await wait("document.querySelector('#pictureList .picture-option img')?.naturalWidth>0&&document.querySelector('.picture-option')?.innerText.includes('Kitsu')");
        await click("#pictureList .picture-option");
        await wait("document.querySelector('.large-image img')?.naturalWidth>0&&document.querySelector('#modal [data-act=applyArtwork]:not([disabled])')");
        Note("Kitsu backdrop "+await Eval("document.querySelector('.large-image img').naturalWidth+'x'+document.querySelector('.large-image img').naturalHeight"));
        await capture("kitsu-wide");
        await click("#modal [data-act=applyArtwork]");await wait("!document.querySelector('dialog[open]')");
        await click(".portrait[data-act=art]");
        await wait("document.querySelector('#pictureList .picture-option')");
        await Eval("document.querySelector('#artProvider').value='kitsu';document.querySelector('#artQuery').value='41084'");
        await click("#modal [data-act=artFind]");await wait("document.querySelector('#artCandidates [data-source-id=\"41084\"]')");
        await click("#artCandidates [data-source-id='41084']");
        await wait("document.querySelector('#pictureList .picture-option img')?.naturalWidth>0&&document.querySelector('.picture-option')?.innerText.includes('Kitsu')");
        await click("#pictureList .picture-option");
        await wait("document.querySelector('.large-image img')?.naturalWidth>0&&document.querySelector('#modal [data-act=applyArtwork]:not([disabled])')");
        Note("Kitsu poster "+await Eval("document.querySelector('.large-image img').naturalWidth+'x'+document.querySelector('.large-image img').naturalHeight"));
        await capture("kitsu-poster");
        await click("#modal [data-act=applyArtwork]");await wait("!document.querySelector('dialog[open]')");
        var after=catalog.Store.Read().Get(before.Id);
        if(!after.Locked.Contains("poster")||!after.Locked.Contains("backdrop")||!catalog.Art.IsStored(after.Poster)||!catalog.Art.IsStored(after.Backdrop)||
           after.BangumiId!=before.BangumiId||before.Source!=after.Source||after.SourceId!=before.SourceId||after.LastPlay!=before.LastPlay||after.Score!=before.Score||
           before.Comment!=after.Comment||Json.Write(before.Files)!=Json.Write(after.Files))throw new InvalidOperationException("Unexpected image side effect");
        web.Reload();await wait("document.documentElement.dataset.ready==='true'&&document.querySelector('#side [data-go=anime]')");
        await click("#side [data-go=anime]");
        await click(tile);
        await wait("document.querySelector('.detail-art img')?.naturalWidth>0&&document.querySelector('.portrait img')?.naturalWidth>0");
        await capture("kitsu-after");
        catalog.Store.Update(db=>{db.Settings.FetchMetadata=true;db.Settings.KitsuArtwork=true;});
        var other=catalog.Store.Read().Works.Single(w=>w.BangumiId==464376);
        var fill=await catalog.FillKitsu(other,CancellationToken.None);
        var saved=catalog.Store.Read().Get(other.Id);
        Note("Exact cross-reference kept prior cover "+(other.Poster==saved.Poster)+" / horizontal "+catalog.Art.IsStored(saved.Backdrop)+" / added "+fill);
        if(other.Poster!=saved.Poster||!catalog.Art.IsStored(saved.Backdrop))throw new InvalidOperationException("Fallback art missing");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS network / public Kitsu search / full backdrop / poster / reload / exact MAL mapping");
        Close();
    }
}
#endif
