import {i} from './views.js';
import {turnShelf} from './shelves.js';


// Rebuilt when a snapshot replaces the page. No timers or observers survive navigation.
let release=()=>{};
export function bindHome(view,s){
 release();release=()=>{};
 if(s.route!=='home'&&s.route!=='preview')return;
 const photoRow=view.querySelector('.spotlight');
 const ctrl=new AbortController();
 const on=(el,ev,fn)=>el?.addEventListener(ev,fn,{signal:ctrl.signal});
 const update=row=>{
  const controls=row.previousElementSibling.querySelectorAll('.icon-btn');
  const max=row.scrollWidth-row.clientWidth;
  controls[0].disabled=row.scrollLeft<1;
  controls[1].disabled=max-row.scrollLeft<1;
  for(const e of controls)e.hidden=max<=1;
 };
 const observer=new ResizeObserver(entries=>entries.forEach(({target})=>update(target)));
 for(const row of view.querySelectorAll('.shelf-row')){
  observer.observe(row);update(row);on(row,'scroll',()=>update(row));
  const buttons=row.previousElementSibling.querySelectorAll('.icon-btn');
  buttons.forEach((el,j)=>on(el,'click',()=>turnShelf(row,j?1:-1,s.db.settings)));
 }
 let timer,visibility;
 release=()=>{clearInterval(timer);ctrl.abort();observer.disconnect();visibility?.disconnect()};
 if(!photoRow)return;
 const slides=Array.from(photoRow.querySelectorAll('.slide'));
 const thumbs=Array.from(photoRow.querySelectorAll('.shot'));
 const strip=photoRow.querySelector('.filmstrip'),toggle=strip.firstElementChild;
 const loaded=new Set();
 let current=-1,manual=false,visible=true,drag=null;
 const reduce=matchMedia('(prefers-reduced-motion: reduce)');
 // Snapshot refreshes and Back replace the DOM. Keep an explicit play/pause
 // choice for this session, independently of the saved startup preference.
 const defaultPaused=()=>reduce.matches||(s.slidePaused??(!s.db.settings.autoRotate||!s.db.settings.motion));
 let paused=defaultPaused();
 const allowed=()=>slides.map((_,n)=>n).filter(n=>loaded.has(n));
 const show=n=>{
  if(!loaded.has(n)||current===n)return;
  const previous=current;
  current=n; s.activeSlide=slides[n].dataset.id;
  for(const [k,el] of slides.entries()){
   el.classList.toggle('outgoing',k===previous);
   el.classList.toggle('dissolve',k===n&&previous>=0);
   el.classList.toggle('visible',n===k);
   el.inert=k!==n;
   el.setAttribute('aria-hidden',String(k!==n));
   thumbs[k].setAttribute('aria-pressed',String(k===n));
  }
 };
 const step=delta=>{
  const valid=allowed();if(valid.length<2)return;
  show(valid[(valid.indexOf(current)+delta+valid.length)%valid.length]);
 };
 const sync=()=>{
  const valid=allowed();
  photoRow.hidden=!valid.length;
  strip.hidden=valid.length<2;
  toggle.title=paused?'开始轮播':'暂停轮播';
  toggle.setAttribute('aria-label',toggle.title);
  toggle.innerHTML=i(paused?'play':'pause');
  for(const [n,button] of thumbs.entries())button.hidden=!loaded.has(n);
  if(!valid.length)return;
  const saved=slides.findIndex(slide=>slide.dataset.id===s.activeSlide);
  if(!manual||!loaded.has(current))show(loaded.has(saved)&&manual?saved:valid[0]);
 };
 const earlier=s.activeSlide;
 on(reduce,'change',()=>{paused=defaultPaused();sync()});
 for(const [n,slide] of slides.entries()){
  const img=slide.querySelector('img');
  const check=()=>{
   if(!img?.complete)return;
   const ok=img.naturalWidth>0&&img.naturalHeight>0&&img.naturalWidth/img.naturalHeight>=1.28;
   if(ok)loaded.add(n);
   else loaded.delete(n);
   if(ok&&earlier===slide.dataset.id&&!manual){manual=true;show(n)}
   sync();
  };
  if(img){
    on(img,'load',check);on(img,'error',check);if(img.complete)check();
  }
  on(thumbs[n],'click',()=>{manual=true;show(n)});
 }
 on(toggle,'click',()=>{s.slidePaused=paused=!paused;manual=true;sync()});
 on(photoRow,'keydown',e=>{
  if(e.key!=='ArrowLeft'&&e.key!=='ArrowRight')return;
  e.preventDefault();manual=true;step(e.key==='ArrowLeft'?-1:1);
  thumbs[current]?.focus({preventScroll:true});
 });
 on(photoRow,'pointerdown',e=>{drag=e.button===0?e.clientX:null});
 on(photoRow,'pointercancel',()=>{drag=null});
 on(photoRow,'pointerup',e=>{
  const dx=drag===null?0:e.clientX-drag;drag=null;
  if(Math.abs(dx)<55)return;
  manual=true;step(dx>0?-1:1);
  const block=evt=>{evt.stopPropagation();evt.preventDefault()};
  photoRow.addEventListener('click',block,{capture:true,once:true,signal:ctrl.signal});
  setTimeout(()=>photoRow.removeEventListener('click',block,true),180);
 });
 visibility=new IntersectionObserver(([entry])=>visible=entry.isIntersecting);
 visibility.observe(photoRow);
 timer=setInterval(()=>{
  if(visible&&!paused&&!document.hidden&&!document.querySelector('dialog[open],:popover-open')&&!photoRow.matches(':hover')&&!photoRow.querySelector(':focus-visible')&&loaded.size>1){
    manual=true;step(1);
  }
 },9500);
}
