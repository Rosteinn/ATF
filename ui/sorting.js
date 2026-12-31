// Priority and order are independent. Only the secondary comparison can be reversed.
const priorities={watching:'正在看优先',wish:'待看优先',custom:'自定义排序'};
const keys={added:'添加时间',played:'最近活动',title:'片名',year:'上映年份',score:'网站评分',mine:'我的评分',manual:'手动拖动'};
const byTitle=new Intl.Collator('zh-CN',{numeric:true,sensitivity:'base'});
export const byAdded=(a,b)=>(Date.parse(b.added)||0)-(Date.parse(a.added)||0);
export function byRecent(a,b){
 return Number(!!b.lastPlay)-Number(!!a.lastPlay)||Date.parse(b.lastPlay||b.added)-Date.parse(a.lastPlay||a.added);
}
function group(w,priority){
 if(priority==='custom')return 0;
 const first=priority==='wish'?1:3;
 return w.status===first?0:w.status===1||w.status===3?1:2;
}
export function sortLibrary(works,settings={}){
 const {libraryOrder:key,statusPriority:priority,reverseOrder:reverse,manualOrder=[]}=settings;
 const rank=key==='manual'?new Map(manualOrder.map((id,index)=>[id,index])):null;
 const numberField=({year:'year',score:'rating',mine:'score'})[key];
 return [...works].sort((a,b)=>{
  const level=group(a,priority)-group(b,priority);
  if(level)return level;
  if(rank){
   const delta=(rank.get(a.id)??rank.size)-(rank.get(b.id)??rank.size);
   return delta||byAdded(a,b);
  }
  // Missing years and unrated entries always go last, also when ascending.
  if(numberField){
   const missing=Number(!!b[numberField])-Number(!!a[numberField]);
   if(missing)return missing;
  }
  const result=key==='title'?byTitle.compare(a.title,b.title):numberField?(b[numberField]||0)-(a[numberField]||0):
   key==='played'?byRecent(a,b):byAdded(a,b);
  return (reverse?-result:result)||byAdded(a,b)||byTitle.compare(a.title,b.title)||(a.season||1)-(b.season||1);
 });
}
export function sortSummary(settings,grouped){
 const key=settings.libraryOrder||'added';
 const title=key==='added'?(settings.reverseOrder?'最早添加':'最近添加'):
  key==='played'?(settings.reverseOrder?'最早活动':'最近活动'):
  keys[key]+(key==='manual'?'':(key==='title')!==!!settings.reverseOrder?' ↑':' ↓');
 return (grouped?priorities[settings.statusPriority||'watching']+' · ':'')+title;
}
function directions(key){
 if(key==='title')return ['升序','降序'];
 if(key==='score'||key==='mine')return ['从高到低','从低到高'];
 return ['从新到旧','从旧到新'];
}
export function bindSortMenu(menu,getSettings,save){
 menu.addEventListener('beforetoggle',e=>{
  if(e.newState!=='open')return;
  const settings=getSettings(),priority=settings.statusPriority||'watching';
  const grouped=document.querySelector('#order')?.dataset.grouped==='true';
  menu.innerHTML=`
   ${grouped?`<fieldset><legend>排序</legend>${Object.entries(priorities).map(([value,text])=>
    `<label class="sort-choice"><input type="radio" name="priority" value="${value}" ${priority===value?'checked':''}>${text}</label>`).join('')}</fieldset><hr>`:''}
   <div class="sort-keys">
    <label for="sortKey" id="sortLabel"></label>
    <select id="sortKey">${Object.entries(keys).map(([value,text])=>`<option value="${value}">${text}</option>`).join('')}</select>
    <select id="sortDirection" aria-label="排列方向"></select>
    <small id="manualHint"></small>
   </div><div class="sort-footer"><button type="button">取消</button><button type="button" class="primary">应用</button></div>`;
  const key=menu.querySelector('#sortKey'),direction=menu.querySelector('#sortDirection');
  key.value=settings.libraryOrder||'added';
  const mode=()=>menu.querySelector(':checked[name=priority]')?.value||priority;
  function sync(reset){
   const mixed=!grouped||mode()==='custom';
   menu.querySelector('#sortLabel').textContent=mixed?'排序方式':'组内排序';
   if(reset)direction.innerHTML=directions(key.value).map((d,i)=>`<option value="${i}">${d}</option>`).join('');
   direction.hidden=key.value==='manual';
   const hint=menu.querySelector('#manualHint');
   hint.hidden=!direction.hidden;
   hint.textContent=mixed?'拖动海报或列表项即可调整位置。':'可以在同一组内拖动。选「自定义排序」可跨组移动。';
  }
  sync(true);direction.value=settings.reverseOrder?'1':'0';
  menu.onchange=e=>sync(e.target===key);
  menu.querySelector('.sort-footer button').onclick=()=>menu.hidePopover();
  menu.querySelector('.primary').onclick=()=>{
   const next={libraryOrder:key.value,reverseOrder:!direction.hidden&&direction.value==='1'};
   if(grouped)next.statusPriority=mode();
   menu.hidePopover();save(next);
  };
 });
}
const cardSelector='.manual-order :is(.posters,.list-view,.status-entry)>[data-open]';
export function bindReorder(view,getState,save,notice){
 let drag=null,blockClick=false,raf=0;
 const cards=()=>Array.from(view.querySelectorAll(cardSelector));
 const compatible=(from,to)=>{
  const {db}=getState(),p=db.settings.statusPriority;
  const status=el=>group(db.works.find(w=>w.id===el.dataset.open),p);
  return p==='custom'||status(from)===status(to);
 };
 const warning=()=>notice('只可在组内移动。要跨组拖动，请在排序中选择「自定义排序」。');
 const move=(from,to,keyboard=false)=>{
  if(!to||from===to)return;
  if(!compatible(from,to)){warning();return}
  const after=!!(from.compareDocumentPosition(to)&Node.DOCUMENT_POSITION_FOLLOWING);
  save({id:from.dataset.open,target:to.dataset.open,after},keyboard);
 };
 view.addEventListener('keydown',e=>{
  const from=e.target.closest(cardSelector);
  if(!from||!e.altKey||e.ctrlKey||e.metaKey||!['ArrowUp','ArrowDown'].includes(e.key))return;
  e.preventDefault();
  if(e.repeat)return;
  const row=cards();move(from,row[row.indexOf(from)+(e.key==='ArrowDown'?1:-1)]||null,true);
 });
 function clear(){
  cancelAnimationFrame(raf);
  if(!drag)return;
  const {from,to,pointer}=drag;
  drag=null;
  to?.classList.remove('drop-before','drop-after','drop-blocked');
  from.classList.remove('lifting');from.style.removeProperty('--drag-offset');
  if(from.hasPointerCapture(pointer))from.releasePointerCapture(pointer);
 }
 function position(){
  if(!drag?.active)return;
  const {from,x,y,startX,startY,top}=drag;
  if(!from.isConnected){clear();return}
  const rect=view.getBoundingClientRect();
  const dy=y>rect.bottom-40?Math.min(16,(y-rect.bottom+40)/3):y<rect.top+40?-Math.min(16,(rect.top+40-y)/3):0;
  if(dy)view.scrollTop+=dy;
  from.style.setProperty('--drag-offset','translate3d('+(x-startX)+'px,'+(y-startY+view.scrollTop-top)+'px,0)');
  const to=document.elementFromPoint(x,y)?.closest(cardSelector);
  if(drag.to!==to){
   drag.to?.classList.remove('drop-before','drop-after','drop-blocked');
   drag.to=to;
   if(to&&to!==from)to.classList.add(!compatible(from,to)?'drop-blocked':
    (from.compareDocumentPosition(to)&Node.DOCUMENT_POSITION_FOLLOWING)?'drop-after':'drop-before');
  }
  if(dy)raf=requestAnimationFrame(position);
 }
 view.addEventListener('pointerdown',e=>{
  blockClick=false;
  const from=e.target.closest(cardSelector);
  if(!from||e.button!==0||!e.isPrimary||e.pointerType==='touch')return;
  clear();
  drag={from,pointer:e.pointerId,startX:e.clientX,startY:e.clientY,top:view.scrollTop,active:false};
 });
 window.addEventListener('pointermove',e=>{
  if(!drag||drag.pointer!==e.pointerId)return;
  if(!(e.buttons&1)){clear();return}
  if(!drag.active){
   if(Math.hypot(e.clientX-drag.startX,e.clientY-drag.startY)<6)return;
   if(!drag.from.isConnected){clear();return}
   drag.from.setPointerCapture(e.pointerId);
   drag.from.classList.add('lifting');drag.active=true;blockClick=true;
  }
  drag.x=e.clientX;drag.y=e.clientY;
  cancelAnimationFrame(raf);position();
 });
 window.addEventListener('pointerup',e=>{
  if(drag?.pointer!==e.pointerId)return;
  const {from,to,active}=drag;clear();
  if(active&&from.isConnected&&to?.isConnected)move(from,to);
 });
 window.addEventListener('blur',clear);
 window.addEventListener('pointercancel',clear);
 window.addEventListener('keydown',e=>{if(drag&&e.key==='Escape'){e.preventDefault();e.stopPropagation();clear()}},true);
 view.addEventListener('click',e=>{
  if(!blockClick||e.detail===0)return;
  e.preventDefault();e.stopImmediatePropagation();blockClick=false;
 },true);
}
