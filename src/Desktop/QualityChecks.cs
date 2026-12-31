#if DEBUG
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ATF.Desktop;

internal sealed partial class MainForm
{
    // No provider, user credentials or network access are required for this fixture.
    void SeedQuality()
    {
        string Bands(string name,bool soft){
            using var bitmap=new Bitmap(1920,1080,PixelFormat.Format24bppRgb);
            var info=bitmap.LockBits(new Rectangle(0,0,1920,1080),ImageLockMode.WriteOnly,PixelFormat.Format24bppRgb);
            try{
                byte[] ramp={30,45,75,115,160,200,220,230};
                byte[] row=new byte[1920*3];
                for(int x=0;x<1920;x++){
                    var value=soft?ramp[Math.Clamp(x%32-9,0,7)]:(byte)(x%32<13?30:230);
                    row[x*3]=row[x*3+1]=row[x*3+2]=value;
                }
                for(int y=0;y<1080;y++)Marshal.Copy(row,0,info.Scan0+y*info.Stride,row.Length);
            }finally{bitmap.UnlockBits(info);}
            var file=Path.Combine(data,name+".png");
            bitmap.Save(file,ImageFormat.Png);
            return catalog.Art.Import(file);
        }
        var soft=Bands("soft",true);
        var sharp=Bands("sharp",false);
        catalog.Store.Update(db=>{
            var w=LibraryActions.Create(db,Media.Anime,"横图检测",1);
            w.Pictures.Add(new("backdrop",soft,"es",1920,1080){Source="tmdbTv"});
            w.Pictures.Add(new("backdrop",sharp,"",1920,1080){Source="kitsu"});
            w.Pictures.Add(new("poster",soft));
            w.Status=3;
            LibraryActions.SetImage(w,"backdrop",soft,true);
        });
    }

    async Task CheckQuality(Func<string,Task> click,Func<string,Task> wait,Func<string,Task<string>> eval,Func<string,Task> capture)
    {
        var before=catalog.Store.Read().Works.Single();
        int total=before.Pictures.Count(p=>p.Role=="backdrop");
        int hidden=int.TryParse(File.ReadAllText(Path.Combine(data,"quality.flag")),out var n)?n:1;
        bool guarded=catalog.Store.ReadSettings().SpoilerGuard;
        async Task Open(){
            await click("#side [data-go=anime]");
            await click(".tile[data-open='"+before.Id+"']");
            await click("[data-act=art]");
            await wait("document.querySelector('#artQuality')");
            if(guarded)await click("[data-act=revealArt]");
        }
        await Open();
        async Task Settled(){
            await wait("!document.querySelector('#pictureList .checking')&&document.querySelector('#pictureList .picture-option img')");
            await eval("Promise.all([...document.querySelectorAll('#pictureList img')].map(img=>img.decode())).then(()=>true)");
            await wait("[...document.querySelectorAll('#pictureList img')].every(img=>img.complete&&img.naturalWidth>0)");
            await Task.Delay(400);
        }
        // With an empty index only the active page is measured. Page through
        // the entire fixture and return to the first page before checking totals.
        await Settled();
        if(total>9){
            // Visit an unchecked page with the large-image arrows. Never
            // display a rejected candidate on the way, even on a cold start.
            await click("#pictureList [data-act=preview]:last-child");
            await wait("document.querySelector('#previewCount').innerText.startsWith('9 /')");
            await click("[data-act=previewNext]");
            await wait("document.querySelector('#previewCount').innerText.startsWith('10 /')&&!document.querySelector('.preview-foot').innerText.includes('疑似模糊')");
            await click("[data-act=previewPrev]");
            await wait("document.querySelector('#previewCount').innerText.startsWith('9 /')");
            await click("[data-act=artBack]");
        }
        int pages=0;
        while(await eval("!!document.querySelector('#imagePager:not([hidden]) [data-act=artNext]:enabled')")=="true"){
            if(++pages>total)throw new InvalidOperationException("Pager did not advance");
            await click("[data-act=artNext]");await Settled();
        }
        while(pages-->0)await click("[data-act=artPrev]");
        await Settled();
        await wait("document.querySelector('#artQuality:checked')&&document.querySelector('.image-tools').innerText.includes('已过滤 "+hidden+" 张')&&!document.querySelector('#pictureList .checking')");
        await wait("document.querySelector('.image-tools').innerText.includes('当前横图已隐藏')&&!document.querySelector('#pictureList .is-current')");
        await wait("document.querySelectorAll('#pictureList [data-act=preview]').length==="+Math.Min(total-hidden,9));
        await capture("quality-filtered");
        await click("#artQuality");
        await wait("document.querySelector('.picture-option.is-current')?.title.includes('疑似模糊')&&document.querySelector('.image-tools').innerText.includes('"+total+" 张')");
        await Settled();
        await capture("quality-all");
        if(total==2){
            await wait("document.querySelector('#pictureList .picture-option')?.title.includes('本条目')&&document.querySelector('.picture-option.is-current')?.title.includes('系列共用')");
            await eval("(()=>{let t=document.querySelector('#artFilter');t.value='entry';t.dispatchEvent(new Event('change',{bubbles:true}))})()");
            await wait("document.querySelectorAll('#pictureList .picture-option').length===1&&document.querySelector('.picture-option').title.includes('本条目')");
            await eval("(()=>{let t=document.querySelector('#artFilter');t.value='';t.dispatchEvent(new Event('change',{bubbles:true}))})()");
            await wait("document.querySelector('.picture-option.is-current')");
        }
        await click(".picture-option.is-current");
        await wait("document.querySelector('.preview-foot').innerText.includes('疑似模糊')&&!document.querySelector('[data-act=applyArtwork]').disabled");
        await click("[data-act=artBack]");
        await click("#artQuality");
        if(total>9){
            await eval("(()=>{let t=document.querySelector('#artLanguage');t.value='es';t.dispatchEvent(new Event('change',{bubbles:true}))})()");
            await wait("document.querySelector('#pictureList .art-empty')?.innerText.includes('查看全部')");
            await capture("quality-none");
            await click("#artQuality");
            await wait("document.querySelector('#pictureList .is-current')");
            await click("#artQuality");
        }
        await click("[data-act=artTab][data-role=poster]");
        await wait("!document.querySelector('#artQuality')&&document.querySelector('#pictureList .picture-option')");
        await click("#modal .dialog-head [data-act=close]");
        var after=catalog.Store.Read().Get(before.Id);
        RequireFrame(after.Backdrop==before.Backdrop&&after.Locked.Contains("backdrop")&&
            after.ApprovedBackdrop==before.ApprovedBackdrop&&after.Pictures.Count==before.Pictures.Count,"untouched manual backdrop");
        RequireFrame(catalog.Store.ReadSettings().FilterSoftBackdrops,"per-gallery toggle is temporary");
        await click("#side [data-go=settings]");
        await click("[data-pref=filterSoftBackdrops]");
        await wait("document.querySelector('[data-pref=filterSoftBackdrops]:not(:checked)')");
        await Open();
        await wait("!document.querySelector('#artQuality').checked&&document.querySelector('#pictureList .is-current')");
        await click("#modal .dialog-head [data-act=close]");
        RequireFrame(!catalog.Store.ReadSettings().FilterSoftBackdrops,"global opt-out persists");
        RequireFrame(await eval("window.smokeErrors.length")=="0","quality UI errors");
        File.WriteAllText(Path.Combine(data,"ok.txt"),$"PASS · {hidden}/{total} filtered · native pixels, lock, manual reveal, preview, poster and persistent opt-out");
        Close();
    }
}
#endif
