import {displayCopy} from './display-cache.js';
import {motionAllowed} from './motion.js';
import {hideBackdrop} from './spoilers.js';

// Let WebView paint the common gradient, typography and controls once. A
// hidden layout pass alone doesn't compile their paint operations. Keep the
// sample below one 8-bit opacity step and independent of every actual work.
export function primeDetailPaint(state,detail){
 if(!state.db.works.length||!motionAllowed(state.db.settings)||document.hidden||state.route!=='home'||
    document.documentElement.dataset.moving||document.querySelector('dialog[open]'))return;
 const template=document.createElement('template');
 const sample={id:'',kind:'anime',rating:8,title:'作品详情',status:2,total:1,files:[],episodes:[],locked:[],source:'',poster:'',backdrop:'',logo:''};
 template.innerHTML=detail(sample,state);
 const top=template.content.querySelector('.detail-top');
 if(!top)return;
 top.querySelector('.detail-art')?.classList.remove('no-back');
 for(const el of top.querySelectorAll('img,[src]'))el.remove();
 for(const el of top.querySelectorAll('[id],[data-act]')){
  el.removeAttribute('id');el.removeAttribute('data-act');
 }
 const layer=document.createElement('div');
 layer.inert=true;
 layer.setAttribute('aria-hidden','true');
 layer.style.cssText='position:fixed;inset:0 auto auto 0;width:min(780px,100vw);height:min(720px,100vh);opacity:.001;contain:strict;pointer-events:none;overflow:hidden;z-index:200';
 layer.append(top);
 document.body.append(layer);
 // Cover the full gradient (up to 690px). On a fresh graphics profile the
 // first paint can be coalesced with startup. Leave a second paint opportunity
 // without delaying startup, image requests or input.
 requestAnimationFrame(()=>requestAnimationFrame(()=>requestAnimationFrame(()=>layer.remove())));
}

// Layout the common text and controls once, in small idle slices after home is
// visible. Reuse the real template for the current language, font and zoom.
// There is no navigation, image, series lookup or event binding in this pass.
export function primeDetailText(view,state,detail){
 if(!state.db.works.length||!globalThis.requestIdleCallback)return;
 const until=performance.now()+2500;
 let parts;
 const probe=document.createElement('div');
 probe.inert=true;
 probe.setAttribute('aria-hidden','true');
 probe.style.cssText='position:fixed;inset:0 auto auto 0;height:1px;contain:strict;visibility:hidden;overflow:hidden;pointer-events:none';
 const run=deadline=>{
  if(document.hidden||state.route!=='home'||document.documentElement.dataset.moving||performance.now()>until)return;
  if(!parts){
   const card=view.querySelector('[data-open]:hover')||view.querySelector('.slide.visible [data-open],.tile[data-open]');
   const w=state.db.works.find(x=>x.id===card?.dataset.open);
   if(!w)return;
   const item={...w,poster:'',backdrop:'',logo:'',comment:'',summary:w.summary?.slice(0,240),total:Math.min(12,w.total||0),
    episodes:[],files:w.files.slice(0,1).map(f=>({...f,subs:f.subs.slice(0,1)}))};
   const template=document.createElement('template');
   template.innerHTML=detail(item,state);
   template.content.querySelectorAll('img,[src]').forEach(el=>el.remove());
   template.content.querySelectorAll('[id]').forEach(el=>el.removeAttribute('id'));
   parts=[...template.content.querySelectorAll('.art-tools,.detail-text>*,.sync-strip,.section-title,.file-panel,.bottom-links')];
   probe.style.width=view.clientWidth+'px';
  }else{
   const start=performance.now();
   while(parts.length&&deadline.timeRemaining()>2&&performance.now()-start<5){
    const part=parts.shift();
    probe.className=part.parentElement?.classList.contains('detail-text')?'detail-text':'';
    probe.replaceChildren(part);
    document.body.append(probe);
    try{probe.getBoundingClientRect()}finally{probe.remove()}
   }
  }
  if(parts.length)requestIdleCallback(run);
 };
 requestAnimationFrame(()=>requestIdleCallback(run));
}

// Only an actual local cache entry may be speculatively decoded. Match the
// display policy even if a previous detail page was temporarily revealed.
export const localImage=url=>/^https:\/\/art\.atf\.invalid\/[a-fA-F0-9]{64}\.(?:jpg|png|webp|avif)$/.test(url)?url:'';
export function localBackdrop(w,state){
 if(!w||hideBackdrop(w,state))return '';
 return localImage(w.backdrop);
}

export function bindBackdropHint(view,state){
 let timer,expiry,held;
 const stop=()=>clearTimeout(timer);
 const release=()=>{clearTimeout(expiry);held?.removeAttribute('src');held=null};
 const hint=event=>{
  const card=event.target.closest('[data-open]');
  if(!card||card.contains(event.relatedTarget)||event.button>0)return;
  stop();
  const start=()=>{
   if(!view.contains(card)||document.hidden)return;
   const original=localBackdrop(state.db?.works.find(w=>w.id===card.dataset.open),state);
   const src=displayCopy(original,true)||original;
   if(!src||held?.src===src)return;
   release();
   held=new Image();
   held.crossOrigin='anonymous';
   held.decoding='async';
   held.fetchPriority='low';
   held.src=src;
   held.decode().catch(()=>{});
   expiry=setTimeout(release,3000);
  };
  if(event.type==='pointerover')timer=setTimeout(start,85);
  else start();
 };
 view.addEventListener('pointerover',hint);
 view.addEventListener('pointerout',e=>{if(!e.target.closest('[data-open]')?.contains(e.relatedTarget))stop()});
 view.addEventListener('focusin',hint);
 view.addEventListener('pointerdown',hint);
}
