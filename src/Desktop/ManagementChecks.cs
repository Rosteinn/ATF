#if DEBUG
namespace ATF.Desktop;

internal sealed partial class MainForm
{
    // No player or personal profile. The files exercise real scanner ownership,
    // selection and exclusion across a sequence of edits in a single window.
    void SeedManagement()
    {
        string folder=Directory.CreateDirectory(Path.Combine(data,"示例 媒体 "+Media.Id())).FullName;
        foreach(var name in new[]{"Harbor - 01.mkv","Harbor - 01.SC.ass","Harbor - 01.TC.ass","Harbor - 02.mkv"})
            File.WriteAllText(Path.Combine(folder,name),"ATF "+name);
        catalog.Scan(new[]{new MediaRoot{Path=folder,Kind=Media.Anime}},default);
        catalog.Store.Update(db=>{
            db.Works.Single().Total=2;
            LibraryActions.Create(db,Media.Anime,"目标作品",1);
        });
    }

    async Task CheckManagement(Func<string,Task> click,Func<string,Task> wait,Func<string,Task<string>> eval)
    {
        var db=catalog.Store.Read();
        var source=db.Works.Single(w=>w.Files.Count==2);
        var target=db.Works.Single(w=>w.Files.Count==0);
        string path=db.Roots.Single().Path;
        var one=source.Files.Single(f=>f.Number==1);
        var two=source.Files.Single(f=>f.Number==2);
        RequireFrame(one.Subs.Count==2,"subtitle pair found");
        await click("#side [data-go=anime]");
        await click($".tile[data-open='{source.Id}']");
        await click($".episode[data-file='{one.Id}']");
        await wait("document.querySelectorAll('#subtitle option').length===4");
        foreach(var choice in new[]{"-2","-1","1"}){
            await eval("window.oldSelect=document.querySelector('#subtitle');oldSelect.value='"+choice+
                "';oldSelect.dispatchEvent(new Event('change',{bubbles:true}))");
            await wait("!oldSelect.isConnected&&document.querySelector('#subtitle')?.value==='"+choice+"'");
        }
        Video Current()=>catalog.Store.Read().Get(source.Id).FileById(one.Id);
        RequireFrame(Current().SelectedSub==one.Subs[1].Path,"selected subtitle persisted");
        await click("[data-act=episode]");
        await eval("document.querySelector('#episodeNumber').value='1.5';document.querySelector('#caption').value='番外 <&> 测试'");
        await click("#modal [data-act=saveEpisode]");
        await wait("document.querySelector('.file-intro')?.innerText.includes('番外 <&> 测试')");
        RequireFrame(Current() is {Number:1.5m,Overridden:true},"fractional correction");
        await click("[data-act=episode]");
        await click("#modal [data-act=autoEpisode]");
        await wait("!document.querySelector('#modal').open&&!document.querySelector('.file-intro').innerText.includes('番外')");
        RequireFrame(Current() is {Number:1m,Overridden:false},"automatic episode restored");
        await click("[data-act=watched]");
        await wait("document.querySelector('.episode.current.seen')");
        await click($".episode[data-file='{two.Id}']");
        await click("[data-act=watched]");
        await wait("document.querySelector('#status').value==='2'");
        RequireFrame(catalog.Store.Read().Get(source.Id).Status==2,"all local episodes completed");
        await click("[data-act=watched]");
        await wait("document.querySelector('#status').value==='3'");
        await click($".episode[data-file='{one.Id}']");

        async Task MoveToTarget(bool all){
            await click("[data-act=move]");
            await eval("document.querySelector('#targetWork').value='"+target.Id+"'");
            if(all)await click("#moveAll");
            await click("#modal [data-act=saveMove]");
            await wait("document.querySelector('.detail-text h1')?.innerText==='目标作品'");
            await wait("document.querySelectorAll('.episodes .episode').length==="+(all?2:1));
        }
        await MoveToTarget(false);
        db=catalog.Store.Read();
        RequireFrame(db.Get(source.Id).Files.Single().Id==two.Id&&db.Get(target.Id).FileById(one.Id).Watched&&
            db.Get(target.Id).FileById(one.Id).SelectedSub==one.Subs[1].Path,"move retains selection and watch history");
        await click("#back");
        await wait("document.querySelector('.episode.current')?.dataset.file==='"+two.Id+"'");
        await MoveToTarget(true);
        await click("#back");
        await wait("document.querySelector('.detail-actions [data-act=play]:disabled')?.textContent.trim()==='无本地资源'");
        await click("#side [data-go=anime]");
        await click($".tile[data-open='{target.Id}']");
        await click("[data-act=remove]");
        await click("#modal [data-act=close]");
        RequireFrame(catalog.Store.Read().Get(target.Id).Files.Count==2,"cancel keeps files");
        await click("[data-act=remove]");
        await click("#modal [data-act=removeWork]");
        await wait("document.querySelectorAll('.tile').length===1&&!document.querySelector('dialog[open]')");
        db=catalog.Store.Read();
        RequireFrame(db.Excluded.Count==2&&db.Works.All(w=>w.Id!=target.Id),"remove excludes both paths");
        await click("#side [data-go=settings]");
        await click("[data-act=restoreExcluded]");
        await wait("!document.querySelector('[data-act=restoreExcluded]')&&document.querySelector('[data-act=rootDrop]')");
        db=catalog.Store.Read();
        RequireFrame(db.Excluded.Count==0&&db.Works.SelectMany(w=>w.Files).Count()==2,"restore rescans once");
        await click("[data-act=rootDrop]");
        await click("#modal [data-act=dropRoot]");
        await wait("!document.querySelector('#modal').open&&!document.querySelector('[data-act=rootDrop]')");
        db=catalog.Store.Read();
        RequireFrame(db.Roots.Count==0&&!db.Works.Any(w=>w.Files.Count>0),"remove root");
        var originals=Directory.GetFiles(path);
        RequireFrame(originals.Length==4&&originals.All(p=>File.ReadAllText(p)=="ATF "+Path.GetFileName(p)),
            "source video and subtitle files unchanged");
        RequireFrame(await eval("window.smokeErrors.length")=="0","no script errors");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · subtitles, episode edits, watch, move, remove, restore, original files");
        Close();
    }
}
#endif
