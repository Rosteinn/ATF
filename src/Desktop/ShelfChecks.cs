#if DEBUG
namespace ATF.Desktop;

internal sealed partial class MainForm
{
    // CDP sends actual mouse input to this WebView only. This exercises hit
    // testing, native image drag, pointer capture and the generated click.
    async Task CheckShelves(Func<string,Task> click,Func<string,Task> wait,Func<string,Task<string>> eval)
    {
        var web=view.CoreWebView2;
        async Task Mouse(string type,int x,int y,bool down=false){
            string button=type=="mouseMoved"&&!down?"none":"left";
            await web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                Json.Write(new{type,x,y,button,buttons=down?1:0,clickCount=type=="mouseMoved"?0:1,pointerType="mouse"}));
        }
        async Task Assert(string expression,string name){
            RequireFrame(await eval("!!("+expression+")")=="true",name+" / "+await eval("[track.scrollLeft,track.clientWidth,track.scrollWidth,track.dataset.shelfMotion,window.smokeErrors]"));
        }
        async Task Select(string row){
            var selector=Json.Write(row);
            await wait("document.querySelector("+selector+")?.children.length>1&&!document.documentElement.dataset.moving");
            await eval("window.track=document.querySelector("+selector+");track.scrollIntoView({block:'center',behavior:'instant'});track.scrollLeft=0");
            await Task.Delay(160);
            await eval("window.scrollY0=document.querySelector('#view').scrollTop;window.rowClicks=0;track.addEventListener('click',()=>rowClicks++)");
            await Assert("track.scrollWidth>track.clientWidth+1&&track.scrollLeft<1","overflow "+row);
            await eval(@"window.wholePosters=()=>{
              const style=getComputedStyle(track),box=track.getBoundingClientRect();
              const left=box.left+parseFloat(style.paddingLeft),right=box.right-parseFloat(style.paddingRight);
              const visible=Array.from(track.children,c=>c.getBoundingClientRect()).filter(b=>b.right>left+1&&b.left<right-1);
              return visible.length>0&&Math.abs(visible[0].left-left)<2&&Math.abs(visible.at(-1).right-right)<2;
            }");
            await Assert("wholePosters()","both edges aligned before dragging "+row);
        }
        async Task<int[]> PointOnCard(bool forward){
            var fraction=forward?"0.72":"0.25";
            return Json.Read<int[]>(await eval(@"(()=>{
                const r=track.getBoundingClientRect(),w=track.clientWidth,x=r.left+w*"+fraction+@";
                const cards=[...track.querySelectorAll('.poster')].map(c=>c.getBoundingClientRect());
                const center=b=>b.left+b.width/2;
                const b=cards.sort((a,b)=>Math.abs(center(a)-x)-Math.abs(center(b)-x))[0];
                return [Math.round(center(b)),Math.round(b.top+b.height/2),Math.round(.4*w)];
            })()"));
        }
        async Task Drag(bool forward,bool cancel=false,int percent=0,bool pause=false,bool pastEnd=false){
            var p=await PointOnCard(forward);
            int x=p[0],y=p[1],dir=forward?-1:1;
            await eval(@"window.startX=track.scrollLeft;
              window.stride=track.children[1].getBoundingClientRect().left-track.children[0].getBoundingClientRect().left");
            await Mouse("mouseMoved",x,y);
            await Mouse("mousePressed",x,y,true);
            await Mouse("mouseMoved",x+dir*50,y+2,true);
            await Assert("track.dataset.shelfMotion==='drag'&&Math.abs(track.scrollLeft-Math.max(0,Math.min(track.scrollWidth-track.clientWidth,startX-("+dir+")*50)))<2","drag follows pointer");
            int distance=percent==0?p[2]:Json.Read<int>(await eval("Math.round(stride*"+percent+"/100)"));
            int end=x+dir*distance;
            int endY=pastEnd?Math.Max(5,y-250):y+3;
            await Mouse("mouseMoved",end,endY,true);
            if(pause)await Task.Delay(155);
            await eval(@"window.dropX=track.scrollLeft;
              window.expectedX=[...track.children].map(item=>item.offsetLeft-track.children[0].offsetLeft)
                .filter(v=>v<track.scrollWidth-track.clientWidth).concat(track.scrollWidth-track.clientWidth)
                .sort((a,b)=>Math.abs(a-dropX)-Math.abs(b-dropX))[0]");
            await Assert("Math.abs(dropX-Math.max(0,Math.min(track.scrollWidth-track.clientWidth,startX-("+dir+")*"+distance+")))<2","drag tracks release distance");
            if(cancel)await eval("window.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',cancelable:true}))");
            await Mouse("mouseReleased",end,endY);
            await wait("!track.dataset.shelfMotion");
            await Task.Delay(110);
            await Assert("track.isConnected&&!rowClicks&&!document.querySelector('dialog[open]')&&Math.abs(document.querySelector('#view').scrollTop-scrollY0)<2","no activation or vertical jump");
            await Assert("wholePosters()","no partial poster after release");
            if(cancel)await Assert("Math.abs(track.scrollLeft-startX)<2","cancel returns to starting position");
            else await Assert("Math.abs(track.scrollLeft-expectedX)<2&&Math.abs(track.scrollLeft-dropX)<=stride/2+1","nearest card, never a whole-page jump");
        }
        await web.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia",
            Json.Write(new{features=new[]{new{name="prefers-reduced-motion",value="no-preference"}}}));
        const string home=".dashboard .shelf:has([data-go=queue]) .shelf-row";
        var initialSize=ClientSize;
        foreach(int width in new[]{918,1111}){
            ClientSize=new Size(width,initialSize.Height);
            await Task.Delay(200);await Select(home);
            await Drag(true,percent:135);await Drag(false,percent:135);
        }
        ClientSize=initialSize;await Task.Delay(250);
        await Select(home);
        await Drag(true,cancel:true);
        await Drag(true,percent:38);
        await Assert("track.scrollLeft<1","fast drag shorter than half a card");
        await Drag(true,percent:65,pause:true);
        await Assert("Math.abs(track.scrollLeft-stride)<2","slow drag snaps to one card");
        await Drag(false,percent:65);
        await Assert("track.scrollLeft<1","symmetric backwards drag");
        await Drag(true);
        await Assert("!track.previousElementSibling.querySelector('[data-act=previousShelf]').disabled","previous arrow enabled");
        await eval("window.landed=track.scrollLeft");
        await Drag(false);
        await Assert("track.scrollLeft<1","return to first item with mouse");
        await Drag(true,pause:true);
        await Assert("Math.abs(track.scrollLeft-landed)<2","same landing with or without pause");
        await Drag(false);
        async Task Arrow(string action){
            await click(".dashboard .shelf:has([data-go=queue]) [data-act="+action+"Shelf]");
            await wait("!track.dataset.shelfMotion");await Task.Delay(100);
        }
        await Arrow("next");
        await Assert("track.scrollLeft>landed+stride/2&&track.scrollLeft>=track.clientWidth*.7","arrow keeps full page turn");
        await eval("window.landed=track.scrollLeft");
        await Arrow("next");
        await Assert("track.scrollWidth-track.clientWidth-track.scrollLeft<1","last partially filled page");
        await Drag(true,pastEnd:true);
        await Arrow("previous");
        await Assert("Math.abs(track.scrollLeft-landed)<2","arrow returns from partial last page");
        var point=await PointOnCard(false);
        await Mouse("mouseMoved",point[0],point[1]);
        await Mouse("mousePressed",point[0],point[1],true);
        await Mouse("mouseMoved",point[0]+2,point[1]+1,true);
        await Mouse("mouseReleased",point[0]+2,point[1]+1);
        await wait("document.querySelector('.detail-main')&&!document.documentElement.dataset.moving");
        await click("#back");
        await wait("document.querySelector("+Json.Write(home)+")&&!document.documentElement.dataset.moving");
        await Assert("Math.abs(document.querySelector("+Json.Write(home)+").scrollLeft-landed)<2","small jitter still opens and back restores row");
        await Select(".dashboard .shelf:has([data-go=all]) .shelf-row");
        await Drag(true);await Drag(false);
        var anchor=catalog.Store.Read().Works.Single(w=>w.BangumiId==810000);
        await click(".dashboard .tile[data-open='"+anchor.Id+"']");
        await Select(".series-row");
        // The current member is a disabled button. It must still be a
        // working grab point, even though it cannot open a preview.
        await eval("track.querySelector('[aria-current=true]').scrollIntoView({block:'nearest',inline:'center',behavior:'instant'})");
        await Task.Delay(120);
        var at=Json.Read<int[]>(await eval(@"(()=>{
            const b=track.querySelector('[aria-current=true] .poster').getBoundingClientRect();
            return [Math.round(b.left+b.width/2),Math.round(b.top+b.height/2),Math.round(track.scrollLeft),track.scrollLeft>100?65:-65];
        })()"));
        await Mouse("mouseMoved",at[0],at[1]);
        await Mouse("mousePressed",at[0],at[1],true);
        await Mouse("mouseMoved",at[0]+at[3],at[1],true);
        await Assert("track.dataset.shelfMotion==='drag'&&Math.abs(track.scrollLeft-"+at[2]+")>60","current series member is draggable");
        await Mouse("mouseReleased",at[0]+at[3],at[1]);
        await wait("!track.dataset.shelfMotion");
        await Assert("!rowClicks&&!document.querySelector('dialog[open]')","no dialog after dragging current member");
        await eval("track.scrollLeft=0");await Task.Delay(100);
        await Drag(true);await Drag(false);
        await click("#side [data-go=premieres]");
        await click(".months [data-value='1']");
        await click(".month-grid [data-subject='800101']");
        await Select(".preview-more .shelf-row");
        await web.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia",
            Json.Write(new{features=new[]{new{name="prefers-reduced-motion",value="reduce"}}}));
        await Drag(true);await Drag(false);
        await Assert("window.smokeErrors.length===0","no script errors");
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS WebView2 distance-only dragging, nearest card, arrows, cancellation, click, return, home, series, discovery and reduced motion");
        Close();
    }
}
#endif
