#if DEBUG
namespace ATF.Desktop;

internal sealed partial class MainForm
{
    async Task CheckUpdatesWindow(Func<string,Task> click,Func<string,Task> wait,Func<string,Task<string>> eval)
    {
        RequireFrame(test&&updates.Status.Installed&&!updates.Status.Enabled,"automatic checks require opt-in");
        SetWebColors("light");
        Size=new Size(1254,944);
        RequireFrame(await eval("!document.querySelector('#commands [data-act=openUpdates]')")=="true","updates are only in settings");
        await click("#side [data-go=settings]");
        await wait("document.querySelector('#autoUpdate')?.checked===false&&!document.documentElement.dataset.moving");
        async Task Phase(string phase)=>await wait("document.querySelector('#updateDetails [data-phase=\""+phase+"\"]')");
        async Task Action(string action)=>await click("#updateDetails [data-value='"+action+"']");
        async Task Focus(){
            await eval("document.querySelector('.backup-panel .path').textContent='默认备份目录'");
            await eval("document.querySelector('#updatesTitle').scrollIntoView({block:'center'})");
            await Task.Delay(250);
        }
        await Focus();
        await Action("check");await Phase("available");
        RequireFrame(!updates.Status.Enabled,"a manual check does not enable automatic updates");
        await Action("download");await Phase("downloading");
        await wait("document.querySelector('#updateDetails progress').value>0");
        await Action("cancel");
        await Phase("available");
        RequireFrame(!File.Exists(Path.Combine(data,"updates","ATF-Setup.part")),"cancelled download removed");
        await click("#autoUpdate");
        await Phase("downloading");
        await click("#side [data-go=home]");
        await wait("document.documentElement.dataset.page==='home'&&!document.querySelector('#updateLink').hidden&&!document.documentElement.dataset.moving");
        await click("#updateLink");
        await wait("document.querySelector('#updateDetails progress')&&!document.documentElement.dataset.moving");
        await Focus();
        await wait("document.querySelector('#updateDetails progress').position>=0.38");
        await CaptureFrame("downloading");
        await Phase("ready");
        await Task.Delay(250);await CaptureFrame("ready");
        RequireFrame(updates.Ready&&updates.Status.Received==updates.Status.Size,"download completed");
        await Action("restart");
        RequireFrame(!closing,"debug fixture never executes setup");
        SetWebColors("dark");Size=MinimumSize;
        await wait("matchMedia('(prefers-color-scheme:dark)').matches");
        await Focus();await CaptureFrame("ready-small-dark");
        await Action("cancel");await Phase("available");
        RequireFrame(!updates.Ready&&!Directory.GetFiles(Path.Combine(data,"updates"),"*.exe").Any(),"cancelled scheduled update");
        RequireFrame(await eval("window.smokeErrors.length")=="0","no WebView errors");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · update preferences, progress, background navigation, cancel and restart guard");
        Close();
    }
}
#endif
