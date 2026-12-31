import {displayCopy,isDisplayCopy} from './display-cache.js';
import {localImage,localBackdrop} from './detail-ready.js';
import {library} from './views.js';
import {annual,wall} from './collection.js';
import {premieres,newMonth} from './premieres.js';
import {settings} from './settings.js';

// Exercise each distinct layout once. These are pure templates with a
// bounded sample, never a navigation or an offscreen copy of the library.
function pageSamples(s){
 const works=s.db.works.slice(0,3).map(w=>({...w,poster:'',backdrop:'',logo:'',
  files:w.files.slice(0,1),episodes:[],summary:'',comment:''}));
 const sample={...s,db:{...s.db,works,viewing:[],roots:[],excluded:[]},accounts:{},
  filter:'',layout:'grid',search:'',month:0,premieres:newMonth()};
 return [
  ()=>library({...sample,route:'all'}),
  ()=>settings(sample),
  ()=>library({...sample,route:'all',layout:'list'}),
  ()=>premieres(sample),
  ()=>wall(sample),
  ()=>annual(sample)
 ];
}
function* layoutParts(html){
 const template=document.createElement('template');
 template.innerHTML=html;
 // Strip all media, references and form side effects before connecting.
 template.content.querySelectorAll('img,[src],video,audio,iframe').forEach(node=>node.remove());
 for(const node of template.content.querySelectorAll('[id],[autofocus]')){
  node.removeAttribute('id');node.removeAttribute('autofocus');
 }
 // A full settings page can spend several frames shaping all its text on
 // first use. Retain the surrounding styles and measure one control at a time.
 const page=template.content.firstElementChild;
 if(!page)return;
 if(page.matches('.settings,.annual,.annual-page,.premiere-page')){
  const parts=page.matches('.settings')?page.querySelectorAll('.page-head,.setting-title,.setting-row,.credits-block'):[...page.children];
  for(const item of parts){
   const shell=page.cloneNode(false);
   shell.append(item);yield shell;
  }
 }else yield page;
}
function measure(view,node){
 const probe=document.createElement('div');
 probe.inert=true;
 probe.setAttribute('aria-hidden','true');
 probe.style.cssText='position:fixed;top:0;left:0;height:1px;visibility:hidden;contain:strict;pointer-events:none;overflow:hidden';
 probe.style.width=view.clientWidth+'px';
 probe.append(node);
 document.body.append(probe);
 try{probe.getBoundingClientRect()}finally{probe.remove()}
}

// Prioritize visible and recent works. No directory walk, remote downloads,
// or speculative access to a temporarily revealed or protected backdrop.
export function artworkPlan(view,s){
 const ids=new Set();
 for(const card of view.querySelectorAll('[data-open]')){
  ids.add(card.dataset.open);
  if(ids.size===48)break;
 }
 const displayed=new Set(Array.from(view.querySelectorAll('img'),img=>img.src));
 const works=new Map();
 for(const w of s.db.works){
  if(ids.has(w.id))works.set(w.id,w);
  if(works.size===ids.size)break;
 }
 // Fill the remaining slots from the library so an early jump into a
 // different category also has display-sized pictures ready.
 for(const w of s.db.works){
  if(works.size>=48)break;
  if(displayCopy(w.poster)||displayCopy(localBackdrop(w,s),true)){ids.add(w.id);works.set(w.id,w)}
 }
 const queue=[];
 for(const id of ids){
  const work=works.get(id);
  if(!work)continue;
  for(const role of ['backdrop','poster','logo']){
   const url=role==='backdrop'?localBackdrop(work,s):localImage(work[role]);
   const copy=role==='logo'?'':displayCopy(url,role==='backdrop');
   const target=copy||url;
   if(!target||displayed.has(target)||!copy&&queue.length>=12)continue;
   displayed.add(target);queue.push({id,role,url});
   if(queue.length===48)return queue;
  }
 }
 return queue;
}

// Keep at most one low priority decode in flight. Image dimensions are
// available before decode so unusual originals can be skipped altogether.
export function warmImage(url,budget,signal){
 if(!(localImage(url)||isDisplayCopy(url))||budget<=0||signal.aborted)return Promise.resolve(null);
 return new Promise(resolve=>{
  const img=new Image();
  const cancel=()=>finish(null);
  const timer=setTimeout(cancel,2200);
  function finish(entry){
   clearTimeout(timer);
   img.onerror=img.onload=null;
   signal.removeEventListener('abort',cancel);
   if(!entry)img.removeAttribute('src');
   resolve(entry);
  }
  img.onload=()=>{
   const bytes=img.naturalWidth*img.naturalHeight*4;
   if(!bytes||bytes>budget){cancel();return}
   img.decode().then(()=>finish({img,bytes}),cancel);
  };
  img.onerror=cancel;
  signal.addEventListener('abort',cancel,{once:true});
  img.crossOrigin='anonymous';img.decoding='async';img.fetchPriority='low';img.src=url;
 });
}

export function warmInterface(view,state){
 if(!globalThis.requestIdleCallback)return ()=>{};
 const controller=new AbortController(),{signal}=controller;
 const retained=[];
 let pages,parts,images,decoding=false,idle,frame,delay,expiry;
 let bytes=(navigator.deviceMemory<=4?16:40)*1024*1024;
 const start=performance.now();
 let quietAfter=start;
 const pause=()=>{quietAfter=performance.now()+180};
 function dispose(){
  controller.abort();clearTimeout(expiry);clearTimeout(delay);
  cancelIdleCallback(idle);cancelAnimationFrame(frame);
  for(const img of retained)img.removeAttribute('src');
  retained.length=0;
 }
 const schedule=(nextFrame=false)=>{
  if(signal.aborted)return;
  if(nextFrame)frame=requestAnimationFrame(()=>schedule());
  else idle=requestIdleCallback(step);
 };
 function prepareImage(){
  const {id,role,url}=images.shift();
  const w=state.db.works.find(item=>item.id===id);
  const current=role==='backdrop'?localBackdrop(w,state):localImage(w?.[role]);
  if(url!==current)return;
  decoding=true;
  const copy=role==='logo'?'':displayCopy(url,role==='backdrop');
  warmImage(copy||url,bytes,signal).then(entry=>{
   if(entry&&!signal.aborted){retained.push(entry.img);bytes-=entry.bytes}
   decoding=false;
   if(!parts&&!pages.length&&images.length)schedule(true);
  });
 }
 function step(deadline){
  if(signal.aborted||document.hidden||performance.now()-start>10000)return;
  if(document.documentElement.dataset.moving||performance.now()<quietAfter||document.querySelector('dialog[open]')){
   delay=setTimeout(schedule,125);return;
  }
  if(deadline.timeRemaining()<4){schedule(true);return}
  if(!pages){
   pages=pageSamples(state);
   images=artworkPlan(view,state);
  }
  if(!decoding&&images.length&&bytes>=256*1024)prepareImage();
  if(!parts&&pages.length)parts=layoutParts(pages.shift()());
  if(parts){
   const part=parts.next();
   if(part.done)parts=null;
   else measure(view,part.value);
  }
  if(parts||pages.length||!decoding&&images.length&&bytes>=256*1024)schedule();
 }
 for(const type of ['pointerdown','keydown','wheel'])window.addEventListener(type,pause,{signal,passive:true,capture:true});
 document.addEventListener('visibilitychange',()=>{if(document.hidden)dispose()},{signal});
 expiry=setTimeout(dispose,45000);
 schedule(true);
 return dispose;
}
