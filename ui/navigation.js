import {shelfRows} from './shelves.js';
// Keep the navigation history local. WebView2 only ever loads the single trusted app origin.
export class Trail {
 constructor(limit=70){this.limit=limit;this.past=[];this.future=[]}
 save(page){
  this.future.length=0;
  if(this.past.length===this.limit)this.past.shift();
  this.past.push(page);
 }
 visit(direction,here,valid=()=>true){
  const [from,to]=direction<0?[this.past,this.future]:[this.future,this.past];
  while(from.length){
   const entry=from.pop();
   if(!valid(entry))continue;
   if(valid(here))to.push(here);
   return entry;
  }
  return null;
 }
 remove(id){
  this.past=this.past.filter(x=>x.id!==id);
  this.future=this.future.filter(x=>x.id!==id);
 }
}
export function directionForKey(event){
 if(event.ctrlKey||event.metaKey||event.shiftKey||event.isComposing)return 0;
 if(event.key==='BrowserBack'||event.altKey&&event.key==='ArrowLeft')return -1;
 if(event.key==='BrowserForward'||event.altKey&&event.key==='ArrowRight')return 1;
 return 0;
}
export function directionForButton(button){return button===3?-1:button===4?1:0}
// A single click may produce a mouse event followed by both auxclick and a Windows application command.
export function makeDispatcher(run,clock=()=>performance.now()){
 let last=null;
 return (direction,source)=>{
  const now=clock();
  if(![-1,1].includes(direction))return;
  if(last&&last.direction===direction&&last.source!==source&&now-last.now<140)return;
  last={direction,source,now};
  run(direction);
 };
}
export function bindTravel(run){
 const dispatch=makeDispatcher(run);
 for(const type of ['mousedown','mouseup','auxclick']){
  window.addEventListener(type,event=>{
   const direction=directionForButton(event.button);
   if(!direction)return;
   event.preventDefault();event.stopImmediatePropagation();
   if(type!=='mousedown')dispatch(direction,type);
  },true);
 }
 window.addEventListener('keydown',event=>{
  const direction=directionForKey(event);
  if(!direction)return;
  event.preventDefault();event.stopImmediatePropagation();
  if(!event.repeat)dispatch(direction,'keyboard');
 },true);
 window.addEventListener('hostnavigation',event=>dispatch(event.detail,'windows'));
}
const shelfId=row=>row.matches('.series-row')?'series':row.previousElementSibling.querySelector('[data-go]')?.dataset.go||'monthly';
export function shelfPositions(view){
 return Array.from(view.querySelectorAll(shelfRows),row=>[shelfId(row),row.scrollLeft]);
}
export function restoreShelves(view,positions){
 if(!positions?.length)return;
 const offsets=new Map(positions);
 for(const row of view.querySelectorAll(shelfRows)){
  const x=offsets.get(shelfId(row));
  if(x)row.scrollLeft=x;
 }
}
