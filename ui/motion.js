// Navigation owns the snapshots. Incidental input and image decoders must not
// cancel them or keep the browser from presenting the first animation frame.
const reduced=globalThis.matchMedia?.('(prefers-reduced-motion: reduce)');
export const isDetail=route=>route==='detail'||route==='preview';
let active=null;
function stopTransfer(){active?.stop()}
export function changeTarget(){
 pending.length=0;
 stopTransfer();
}
export async function whenSettled(){
 while(active)await active.finished;
}
// A native back command can arrive before the view-transition callback has
// committed the destination. Resolve the trail in order, after that snapshot.
const pending=[];
export function deferTravel(run){
 if(!active)return false;
 pending.push(run);
 return true;
}
export function motionAllowed(settings){return settings.motion&&!reduced?.matches}
export function duration(settings,route,previous,back=false){
 if(!motionAllowed(settings))return 0;
 const detail=isDetail(route)||isDetail(previous);
 const normal=detail?(back?340:400):route===previous?300:390;
 return Math.round(normal*(settings.motionStyle==='slow'?1.36:1));
}
export function bindMotion(){
 reduced?.addEventListener('change',stopTransfer);
 window.addEventListener('resize',stopTransfer);
}

// Keep the originating shelf as well as the title. The same work can be on
// multiple shelves, and a preview can become a library entry before we return.
const cards='.tile,.list-item,.air-item,.wall-poster,.time-row';
function cardId(card){return card.dataset.subject||card.dataset.key||card.dataset.open}
function rowKey(card){
 if(card.closest('.series-row'))return 'series';
 if(card.matches('.air-item'))return 'calendar';
 return card.closest('.shelf')?.querySelector('.shelf-link')?.dataset.go||'';
}
export function originOf(card){
 return card?.matches(cards)?{id:cardId(card),row:rowKey(card)}:null;
}
// View transition snapshots escape ancestor overflow. Animate the original
// crop as well as the box so a clipped poster never pops over the header.
export function coverClip(r,view,row=view){
 const top=Math.max(0,view.top-r.top,row.top-r.top);
 const right=Math.max(0,r.right-view.right,r.right-row.right);
 const bottom=Math.max(0,r.bottom-view.bottom,r.bottom-row.bottom);
 const left=Math.max(0,view.left-r.left,row.left-r.left);
 if(top+bottom>=r.height||left+right>=r.width)return null;
 if(!top&&!right&&!bottom&&!left)return '';
 return 'inset('+[top/r.height,right/r.width,bottom/r.height,left/r.width].map(n=>100*n+'%').join(' ')+')';
}
function cover(view,origin,portrait){
 if(!origin?.id)return;
 const id=CSS.escape(origin.id);
 const card=portrait?view.querySelector('.portrait'):
   [...view.querySelectorAll(`[data-open="${id}"],[data-subject="${id}"],[data-key="${id}"]`)]
    .find(x=>x.matches(cards)&&cardId(x)===origin.id&&rowKey(x)===origin.row);
 const node=portrait?card:card?.querySelector('.poster');
 if(!node)return;
 const row=card.closest('.shelf-row,.series-row');
 const clip=coverClip(node.getBoundingClientRect(),view.getBoundingClientRect(),row?.getBoundingClientRect());
 if(clip===null)return;
 return {node,clip};
}
export function transition(view,state,dest,update,back=false,instant=false,sourceCover=null){
 stopTransfer();
 const root=document.documentElement;
 const settings=state.db.settings;
 const ms=duration(settings,dest.route,state.route,back);
 if(instant||!ms||document.hidden||(!document.startViewTransition&&!view.animate)){update();return}
 // For a series or a related premiere both pages are details. Direction
 // determines which page owns the small card and which owns the portrait.
 const entering=isDetail(dest.route)&&(!isDetail(state.route)||!back);
 const origin=(entering?dest:state).originRow;
 const animateCover=document.startViewTransition&&settings.motionStyle!=='fade'&&(entering||isDetail(state.route));
 const replacing=entering&&origin&&origin===state.originRow&&isDetail(state.route);
 const from=animateCover?(sourceCover?.isConnected?{node:sourceCover,clip:''}:cover(view,origin,!entering||replacing)):null;
 // The card identity is stable across cache fills and upgrades from preview
 // to library. A thumbnail and an original need not share the same URL.
 if(from)from.node.style.viewTransitionName='cover';
 root.style.setProperty('--scene-time',ms+'ms');
 root.dataset.moving='fade';
 let applied=false,to,stopped=false,vt,cleaned=false,fade,done;
 const finished=new Promise(resolve=>{done=resolve});
 active={stop,finished};
 const apply=()=>{
  if(applied)return;
  applied=true;update();
  if(stopped)return;
  if(from){
   to=cover(view,origin,entering);
   if(to){
    to.node.style.viewTransitionName='cover';
    root.dataset.moving='cover';
    if(from.clip||to.clip){
     root.style.setProperty('--cover-from',from.clip||'inset(0%)');
     root.style.setProperty('--cover-to',to.clip||'inset(0%)');
     root.dataset.cropped='yes';
    }
   }
  }
 };
 function releaseCover(){
  if(from)from.node.style.viewTransitionName='';
  if(to)to.node.style.viewTransitionName='';
  delete root.dataset.cropped;
  root.style.removeProperty('--cover-from');
  root.style.removeProperty('--cover-to');
 }
 function cleanup(){
  if(cleaned)return;
  cleaned=true;
  done();
  if(active?.stop===stop){
   releaseCover();
   delete root.dataset.moving;
   root.style.removeProperty('--scene-time');
   active=null;
   while(pending.length&&!active)pending.shift()();
  }
 }
 function stop(){
  stopped=true;vt?.skipTransition();fade?.cancel();
  try{apply()}finally{cleanup()}
 }
 // A missing API or a failed capture must not silently turn Back into a cut.
 // Keep the same navigation queue and never run the render callback twice.
 function fallback(){
  if(stopped||cleaned)return;
  try{
   apply();
   releaseCover();
   root.dataset.moving='fade';
   if(document.hidden||!motionAllowed(settings)||!view.animate)return;
   fade=view.animate([{opacity:.35},{opacity:1}],{duration:Math.round(ms*.7),easing:'ease-out'});
   fade.finished.then(cleanup,cleanup);
  }finally{if(!fade)cleanup()}
 }
 if(!document.startViewTransition){fallback();return}
 try{vt=document.startViewTransition(apply)}
 catch{fallback();return}
 Promise.allSettled([vt.ready,vt.finished]).then(([ready,finish])=>{
  if(ready.status==='rejected'&&finish.status==='fulfilled')fallback();
  else cleanup();
 });
}
