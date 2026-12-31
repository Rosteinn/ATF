// Posters have a shared aspect ratio and the title lines are clamped. Measure
// a full row at the current zoom. A single tile can be a fraction of a pixel
// shorter than its neighbours, enough to shift the last row in a large library.
// Preserve the full scroll range with padding, even for a partial last row.
export function visibleRange(count,columns,pitch,height,top){
 const rows=Math.ceil(count/columns);
 const visible=Math.max(1,Math.ceil(height/pitch));
 const buffer=Math.max(2,Math.ceil(visible/2));
 const row=Math.max(0,Math.min(rows-visible,Math.floor(top/pitch)));
 const first=Math.max(0,row-buffer),last=Math.min(rows,row+visible+buffer+1);
 return {start:first*columns,end:Math.min(count,last*columns),before:first*pitch,after:(rows-last)*pitch};
}

export function mountLibraryWindow(view,plan,scroll){
 if(!plan.count)return;
 const grid=view.querySelector('.posters,.list-view');
 grid.style.overflowAnchor='none';
 const {count,markup,manual}=plan;
 let from=0,to=grid.childElementCount,origin,columns,pitch,height;
 let anchor,adjustedTop;
 function draw(y,force=false){
  const range=visibleRange(count,columns,pitch,height,y-origin);
  let {start,end}=range;
  if(!force&&from===start&&to===end)return;
  // Do not remove the pointer-capture element during an edge-scroll drag.
  if(manual&&grid.querySelector('.lifting')){
   start=Math.min(start,from);end=Math.max(end,to);
  }
  if(start>=to||end<=from){
   grid.innerHTML=markup(start,end);
  }else{
   // Leave overlapping elements in place to preserve focus, selects and images.
   while(from<start){grid.firstElementChild.remove();from++}
   while(to>end){grid.lastElementChild.remove();to--}
   if(start<from)grid.insertAdjacentHTML('afterbegin',markup(start,from));
   if(end>to)grid.insertAdjacentHTML('beforeend',markup(to,end));
  }
  from=start;to=end;
  grid.style.paddingTop=(start===range.start?range.before:start/columns*pitch)+'px';
  grid.style.paddingBottom=(end===range.end?range.after:Math.ceil((count-end)/columns)*pitch)+'px';
  if(manual)for(const card of grid.querySelectorAll('[data-open]:not([aria-keyshortcuts])'))
   card.setAttribute('aria-keyshortcuts','Alt+ArrowUp Alt+ArrowDown');
 }
 function measure(y){
  // Keep the first fully visible title at the same relative height. Track its
  // index across successive resize events so rounding to a new column count
  // does not gradually move the user backwards through the library.
  if(!anchor&&pitch>0&&y>=origin){
   const row=(y-origin)/pitch;
   const first=Math.min(Math.ceil(row),Math.ceil(count/columns)-1);
   anchor={index:first*columns,offset:first-row};
  }
  const style=getComputedStyle(grid);
  columns=grid.classList.contains('list-view')?1:style.gridTemplateColumns.split(' ').length;
  pitch=grid.firstElementChild.getBoundingClientRect().height+(parseFloat(style.rowGap)||0);
  origin=grid.getBoundingClientRect().top-view.getBoundingClientRect().top+view.scrollTop;
  height=view.clientHeight;
  if(!(pitch>0))return;
  const target=anchor?origin+(Math.floor(anchor.index/columns)-anchor.offset)*pitch:y;
  draw(target,true);
  if(anchor&&Math.abs(target-y)>=.5){
   view.scrollTop=target;
   adjustedTop=view.scrollTop;
  }
 }
 measure(scroll);
 const move=()=>{
  if(view.scrollTop!==adjustedTop)anchor=null;
  if(pitch>0)draw(view.scrollTop);
 };
 const observer=new ResizeObserver(()=>{if(grid.isConnected)measure(view.scrollTop)});
 observer.observe(view);
 view.addEventListener('scroll',move,{passive:true});
 return ()=>{observer.disconnect();view.removeEventListener('scroll',move)};
}
