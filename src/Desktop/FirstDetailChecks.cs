#if DEBUG
namespace ATF.Desktop;

internal sealed partial class MainForm
{
    // Measure the first and repeat visits in a single WebView process. Compare
    // runs on the same machine rather than baking a machine-specific SLA into CI.
    async Task CheckFirstDetail(Func<string,Task> wait,Func<string,Task<string>> eval)
    {
        var target=catalog.Store.Read().Works.Single(w=>w.BangumiId==1);
        await eval("window.detailTile="+Json.Write(".tile[data-open='"+target.Id+"']"));
        await wait("document.querySelector(window.detailTile)");
        await eval(@"
          (async()=>{
            const tick=()=>new Promise(requestAnimationFrame);
            const native=document.startViewTransition;
            const samples=[];
            let transition;
            if(native)document.startViewTransition=function(update){
              return transition=native.call(this,update);
            };
            try{
              async function open(selector,measure){
                const el=document.querySelector(selector);
                el.scrollIntoView({block:'nearest',behavior:'instant'});
                await tick();
                transition=null;
                const start=performance.now();
                el.click();
                if(transition)await transition.ready;
                if(measure){
                  if(!document.querySelector('.detail-text h1')||!document.querySelector('.detail-art img'))
                    throw Error('Detail was not ready');
                  samples.push({ms:Math.round((performance.now()-start)*10)/10,transition:!!transition});
                }
                if(transition)await transition.finished;
                await tick();
              }
              await open(window.detailTile,true);
              await open('#back',false);
              await open(window.detailTile,true);
              if(document.querySelector('[style*=view-transition-name]')||window.smokeErrors.length)
                throw Error('Navigation did not finish cleanly');
              window.detailTimings=samples;
            }catch(e){window.detailFailure=String(e)}
            finally{if(native)document.startViewTransition=native}
          })()
          ");
        await wait("window.detailTimings||window.detailFailure");
        if(await eval("!!window.detailFailure")=="true")throw new Exception(await eval("window.detailFailure"));
        File.WriteAllText(Path.Combine(data,"detail-times.json"),await eval("window.detailTimings"));
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS first and repeat detail transitions");
        Close();
    }
}
#endif
