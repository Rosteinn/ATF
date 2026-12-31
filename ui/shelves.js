// One interaction for library shelves, discovery recommendations and the
// asynchronously inserted series strip. Touch scrolling stays native.
export const shelfRows='.shelf-row,.series-row';
const clamp=(x,max)=>Math.max(0,Math.min(max,x));

function geometry(row){
 const first=row.querySelector('.tile');
 if(!first)return;
 const css=getComputedStyle(row);
 const gap=parseFloat(css.columnGap)||0;
 const step=parseFloat(getComputedStyle(first).width)+gap;
 const max=row.scrollWidth-row.clientWidth;
 if(!(step>0)||max<=1)return;
 const space=row.clientWidth-parseFloat(css.paddingLeft)-parseFloat(css.paddingRight);
 return {step,max,page:step*Math.max(1,Math.floor((space+gap+.5)/step))};
}

// Treat the end of the row as an additional stop. The final card often
// cannot reach the left edge, even when the row has no further travel.
export function shelfStop({step,max},position){
 const x=clamp(position,max);
 const grid=clamp(Math.round(x/step)*step,max);
 return max-x<Math.abs(x-grid)?max:grid;
}

// Only the arrow buttons advance a page. A drag settles from the position
// actually shown at release, regardless of speed, distance or direction.
export function pageStop(layout,start,direction){
 const {step,max,page}=layout;
 // A partial last page shares cards with the previous one.
 if(direction<0&&start>=max-1)return Math.max(0,Math.floor((max-step*.5)/page)*page);
 const next=clamp(start+direction*page,max);
 return direction>0&&max-next<step*.5?max:shelfStop(layout,next);
}

let glide;
function stopGlide(){
 if(!glide)return;
 cancelAnimationFrame(glide.frame);
 delete glide.row.dataset.shelfMotion;
 glide=null;
}
function settle(row,to,settings){
 stopGlide();
 const start=row.scrollLeft,delta=to-start;
 const reduced=matchMedia('(prefers-reduced-motion: reduce)');
 if(!settings.motion||reduced.matches||Math.abs(delta)<2){
  row.scrollLeft=to;delete row.dataset.shelfMotion;return;
 }
 // Keep snap disabled until the chosen anchor is reached. Turning it back
 // on earlier would jump to the nearest poster before the glide starts.
 row.dataset.shelfMotion='settle';
 const begin=performance.now();
 const duration=(160+130*Math.min(1,Math.abs(delta)/row.clientWidth))*(settings.motionStyle==='slow'?1.3:1);
 const tick=now=>{
  if(!row.isConnected){stopGlide();return}
  const t=(!settings.motion||reduced.matches)?1:clamp((now-begin)/duration,1);
  row.scrollLeft=start+delta*(1-(1-t)**3);
  if(t===1)stopGlide();
  else glide.frame=requestAnimationFrame(tick);
 };
 glide={row,frame:requestAnimationFrame(tick)};
}
export function turnShelf(row,direction,settings){
 stopGlide();
 const layout=geometry(row);
 if(layout)settle(row,pageStop(layout,row.scrollLeft,direction),settings);
}

export function bindShelfDrag(view,state){
 let drag=null,suppressClick=false;
 function finish(cancel=false){
  const d=drag;
  if(!d)return;
  drag=null;
  d.listeners.abort();
  if(!d.active)return;
  const {row,pointer,layout,start}=d;
  if(row.hasPointerCapture(pointer))row.releasePointerCapture(pointer);
  if(cancel||!row.isConnected){
   row.scrollLeft=start;delete row.dataset.shelfMotion;
  }else settle(row,shelfStop(layout,row.scrollLeft),state.db.settings);
 }
 function move(e){
  const d=drag;
  if(!d||d.pointer!==e.pointerId)return;
  if(!d.row.isConnected||e.type==='pointermove'&&!(e.buttons&1)){finish(true);return}
  const dx=d.x-e.clientX,dy=d.y-e.clientY;
  if(!d.active){
   if(Math.max(Math.abs(dx),Math.abs(dy))<6)return;
   if(Math.abs(dx)<=Math.abs(dy)){finish(true);return}
   if(e.type==='pointermove'&&e.isTrusted)d.row.setPointerCapture(d.pointer);
   d.active=suppressClick=true;
   d.row.dataset.shelfMotion='drag';
  }
  d.row.scrollLeft=clamp(d.start+dx,d.layout.max);
  e.preventDefault();
 }
 view.addEventListener('pointerdown',e=>{
  if(e.button!==0||!e.isPrimary)return;
  suppressClick=false;finish(true);stopGlide();
  if(e.pointerType!=='mouse')return;
  const row=e.target.closest(shelfRows);
  if(!row)return;
  // Preserve the native scrollbar thumb when the series strip has one.
  if(row.offsetHeight>row.clientHeight&&e.clientY>=row.getBoundingClientRect().top+row.clientHeight)return;
  const layout=geometry(row);
  if(!layout)return;
  const listeners=new AbortController(),options={capture:true,signal:listeners.signal};
  drag={row,layout,listeners,pointer:e.pointerId,x:e.clientX,y:e.clientY,start:row.scrollLeft,active:false};
  window.addEventListener('pointermove',move,options);
  window.addEventListener('pointerup',event=>{
   if(event.pointerId!==drag?.pointer)return;
   move(event);finish();
  },options);
  const cancel=event=>{if(event.pointerId===drag?.pointer)finish(true)};
  window.addEventListener('pointercancel',cancel,options);
  window.addEventListener('lostpointercapture',cancel,options);
 },true);
 view.addEventListener('click',e=>{
  if(!suppressClick||!e.detail)return;
  suppressClick=false;e.preventDefault();e.stopImmediatePropagation();
 },true);
 window.addEventListener('keydown',e=>{
  if(e.key==='Escape'&&drag?.active){e.preventDefault();e.stopImmediatePropagation();finish(true)}
  stopGlide();
 },true);
 window.addEventListener('blur',()=>{finish(true);stopGlide()});
 view.addEventListener('wheel',stopGlide,{passive:true});
}
