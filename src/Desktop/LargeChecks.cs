#if DEBUG
namespace ATF.Desktop;

internal sealed partial class MainForm
{
    void SeedLarge()
    {
        var file=Path.Combine(data,"large.jpg");
        File.WriteAllBytes(file,MotionHttp.Picture(360,504,Color.Teal));
        var art=catalog.Art.Import(file);
        string wide="";
        if(File.Exists(Path.Combine(data,"banner.flag"))){
            var banner=Path.Combine(data,"wide.jpg");
            File.WriteAllBytes(banner,MotionHttp.Picture(2560,1280,Color.DarkOrchid));
            wide=catalog.Art.Import(banner);
        }
        catalog.Store.Update(db=>{
            var now=DateTimeOffset.UtcNow;
            for(int i=0;i<1200;i++){
                var w=new Work {
                    Kind=i<1000?Media.Anime:i<1100?Media.Tv:Media.Movie,
                    Title="片库测试 "+(i+1),Status=i%6,Added=now.AddMinutes(-i),
                    Poster=art,Backdrop=wide,Rating=6+i%30/10m,Manual=true
                };
                db.Works.Add(w);
            }
        });
    }

    // The click-to-ready timings are diagnostics, not machine-dependent pass limits.
    async Task CheckLarge(Func<string,Task> wait,Func<string,Task<string>> eval,Func<string,Task> capture)
    {
        await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia",
            Json.Write(new{features=new[]{new{name="prefers-reduced-motion",value="no-preference"}}}));
        await eval("window.expectWide="+Json.Write(File.Exists(Path.Combine(data,"banner.flag"))));
        await eval(@"
        (async()=>{
          const $=s=>document.querySelector(s),view=$('#view');
          const tick=()=>new Promise(requestAnimationFrame),native=document.startViewTransition;
          const times={},frames={};let vt;
          const slow=window.largeSlow=[];
          const observer=new PerformanceObserver(list=>{
            for(const entry of list.getEntries())slow.push({...entry.toJSON(),scripts:entry.scripts?.map(s=>s.toJSON())});
          });
          observer.observe({entryTypes:PerformanceObserver.supportedEntryTypes.filter(t=>['long-animation-frame','longtask'].includes(t))});
          document.startViewTransition=function(update){return vt=native.call(this,update)};
          function expect(ok,label){if(!ok)throw Error(label)}
          async function visit(el,label){
            await tick();vt=null;
            const start=performance.now();el.click();
            expect(vt,label+' transition');
            await vt.ready;
            times[label]=Math.round((performance.now()-start)*10)/10;
            const ready=performance.now(),mode=document.documentElement.dataset.moving;
            if(label.endsWith('Open')||label.endsWith('Back'))expect(mode==='cover',label+' cover');
            const gaps=[];let last,handle;
            function sample(t){
              if(last!==undefined)gaps.push(Math.round((t-last)*10)/10);
              last=t;handle=requestAnimationFrame(sample);
            }
            handle=requestAnimationFrame(sample);
            try{await vt.finished}finally{cancelAnimationFrame(handle)}
            frames[label]={mode,gaps,start,ready,end:performance.now()};
            await tick();
            expect(!document.documentElement.dataset.moving&&!view.querySelector('[style*=view-transition-name]'),label+' cleanup');
          }
          try{
            for(const [key,total] of [['anime',1000],['status',1200],['list',1200]]){
              const tab=key==='list'?$('[data-act=layout][data-value=list]'):$('#side [data-go='+key+']');
              await visit(tab,key);
              if(key==='list')expect($('.status-row select[data-watch-id]'),'list actions');
              expect(view.innerText.includes(total+' 部作品'),key+' count');
              if(key==='anime'){
                await visit(view.querySelector('.posters [data-open]'),'topOpen');
                const wide=view.querySelector('.detail-art>img');
                expect(!!wide===window.expectWide,'local art choice');
                if(wide){
                  await wide.decode();
                  expect(wide.naturalWidth===2560,'original local width');
                }
                await visit($('#back'),'topBack');
              }
              const locate=async()=>{
                const size=view.scrollHeight;
                const ids=new Set(),jump=view.clientHeight;
                for(let offset=0;offset<size;offset+=jump){
                  view.scrollTop=offset;
                  view.dispatchEvent(new Event('scroll'));
                  const cards=view.querySelectorAll('[data-open]');
                  expect(cards.length>2&&cards.length<total/2,key+' unbounded DOM '+cards.length);
                  for(const el of cards)ids.add(el.dataset.open);
                  if(key!=='anime')expect(view.querySelectorAll('select[data-watch-id]').length===cards.length,key+' selectors');
                  if(offset%(jump*16)===0)await tick();
                }
                expect(ids.size===total,key+' missing titles '+ids.size);
                view.scrollTop=size;await tick();await tick();
                const cards=view.querySelectorAll('[data-open]');
                expect(cards.length>2&&cards.length<total/2,key+' bounded DOM '+cards.length);
                const end=cards[cards.length-1];
                expect(Math.abs(size-view.scrollHeight)<2&&end.getBoundingClientRect().bottom<=innerHeight&&
                    end.getBoundingClientRect().bottom>innerHeight-160,key+' bottom reachable');
                return cards[cards.length-2];
              };
              const card=await locate();
              const id=card.dataset.open,y=view.scrollTop;
              expect(y>1000,key+' deep scroll');
              await visit(card,key+'Open');
              expect($('.detail-top'),key+' detail');
              await visit($('#back'),key+'Back');
              const target=[...view.querySelectorAll('[data-open]')].find(el=>el.dataset.open===id);
              expect(target&&Math.abs(view.scrollTop-y)<2&&target.getBoundingClientRect().top<innerHeight,key+' restore '+JSON.stringify({y,now:view.scrollTop,height:view.scrollHeight,found:!!target,top:target?.getBoundingClientRect().top}));
            }
            const box=[...view.querySelectorAll('select[data-watch-id]')].at(-1);
            const id=box.dataset.watchId;
            box.value=box.value==='1'?'2':'1';
            const next=box.value;
            box.dispatchEvent(new Event('change',{bubbles:true}));
            for(let n=0;n<160&&box.isConnected;n++)await new Promise(r=>setTimeout(r,25));
            expect(!box.isConnected&&view.scrollTop>1000,'list edit');
            window.largeEdit={id,next};
            expect(!window.smokeErrors.length,JSON.stringify(window.smokeErrors));
            window.largeFrames=frames;
            window.largeTimes=times;
          }catch(e){window.largeFailure=String(e)+' '+e.stack+' '+JSON.stringify(times)}
          finally{document.startViewTransition=native;observer.disconnect()}
        })()");
        await wait("window.largeTimes||window.largeFailure");
        if(await eval("!!window.largeFailure")=="true"){
            await capture("large-failure");throw new Exception(await eval("window.largeFailure"));
        }
        string id=System.Text.Json.JsonSerializer.Deserialize<string>(await eval("window.largeEdit.id"))!;
        int next=int.Parse(await eval("Number(window.largeEdit.next)"));
        RequireFrame(catalog.Store.Read().Get(id).Status==next,"deep list status saved");
        File.WriteAllText(Path.Combine(data,"large-times.json"),await eval("window.largeTimes"));
        File.WriteAllText(Path.Combine(data,"large-frames.json"),await eval("window.largeFrames"));
        File.WriteAllText(Path.Combine(data,"large-slow.json"),await eval("window.largeSlow"));
        await eval("document.querySelector('[data-act=layout][data-value=grid]').click()");
        await wait("document.querySelector('.posters')&&!document.documentElement.dataset.moving");
        await eval("const vp=document.querySelector('#view');vp.scrollTop=vp.scrollHeight/2;");
        await Task.Delay(150);
        await eval(@"window.middleCard=[...document.querySelectorAll('.status-entry .tile')].find(b=>{
            const rect=b.getBoundingClientRect();
            return rect.top>document.querySelector('#view').getBoundingClientRect().top&&rect.bottom<innerHeight;
        })?.dataset.open");
        await wait("window.middleCard");
        ClientSize=new Size(855,615);
        await wait("innerWidth<900");
        await Task.Delay(300);
        await capture("large-narrow");
        const string visible=@"[...document.querySelectorAll('.status-entry .tile')].some(b=>{
            const rect=b.getBoundingClientRect();
            return b.dataset.open===window.middleCard&&rect.top<innerHeight&&rect.bottom>document.querySelector('#view').getBoundingClientRect().top;
        })&&!window.smokeErrors.length";
        RequireFrame(await eval(visible)=="true","middle title visible after resize");
        foreach(int width in new[]{966,1050,1230,1360}){
            ClientSize=new Size(width,844);
            await Task.Delay(150);
            RequireFrame(await eval(visible)=="true","keep title at width "+width);
        }
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · large library, status management, deep scrolling, back and resize");
        Close();
    }
}
#endif
