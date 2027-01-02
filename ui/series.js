import {request} from './bridge.js';
import {act,esc,i,ico,poster,providers,showTitle,statuses} from './views.js';
import * as dlg from './dialogs.js';
import {resourceButton} from './resources.js';
import {selectedPremiere,previewSource,previewArgs} from './premieres.js';
import {whenSettled,duration,coverClip,motionAllowed} from './motion.js';

let current=null,preview=null;
function owned(s,item){
 return s.db.works.find(w=>item.source==='bgm'?w.bangumiId===item.id||w.source==='bgm'&&w.sourceId===item.id:
  w.source===item.source&&w.sourceId===item.id&&w.season===item.season);
}
function asWork(m){return {...m,kind:m.kind||(m.source==='bgm'?'anime':m.source==='tmdbMovie'?'movie':'tv')}}
function seriesName(m){return m.source==='bgm'?m.title:showTitle(m)}
function draw(node,s,x){
 const el=document.querySelector('#series');
 if(!el||el!==node||current!==x)return;
 const rows=x.page?.members||[],slot=el.querySelector('.series-row')?.scrollLeft||0;
 const missing=rows.filter(m=>!owned(s,m)),more=x.page?.more;
 el.hidden=!x.busy&&!x.error&&!more&&rows.length<=1;
 if(el.hidden)return;
 el.innerHTML=`<div class="section-title">
 <h2>系列作品</h2><small>${rows.length>1?rows.length+' 部 · ':''}${esc(providers[x.source])}</small>
 ${x.busy?'<span class="spin"></span>':more||x.error?act('seriesLoad',x.error?'重试':rows.length<=1?'查找系列':'继续加载','link','sync'):''}
 ${rows.length>1&&missing.length&&!x.busy?act('seriesAll',more?'已加载作品加待看':'一键全加待看','secondary','wish',`title="添加 ${missing.length} 部未入库作品，已有作品保持原状态"`):''}
 </div>${x.error?`<small class="warning">${esc(x.error)}</small>`:''}
 ${rows.length>1?`<div class="series-row">${rows.map(m=>{
   const local=owned(s,m),here=x.origin.subjectId?m.id===x.origin.subjectId:local?.id===x.id;
   const name=local?showTitle(local):seriesName(m);
   const tag=here?'<strong>当前作品</strong>':esc(local?statuses[local.status]:m.relation);
   return `<button class="tile" data-key="${esc(m.key)}" data-act="seriesDetail" ${local?`data-owned="${local.id}"`:''}
     ${here?'aria-current="true" disabled':''} title="${esc(name)}">
     ${poster(local||asWork(m),true)}<span class="tile-text"><b class="trim">${esc(name)}</b>
      <small class="trim">${m.year?m.year+' · ':''}${tag}</small></span></button>`;
 }).join('')}</div>`:''}`;
 const row=el.querySelector('.series-row');if(row)row.scrollLeft=slot;
}
async function query(x,s,online,initial=false){
 x.busy=true;x.error='';draw(x.node,s,x);
 const requestPage=request('series',{...x.origin,online,initial});
 x.request=requestPage;
 try{
  const response=await requestPage;
  if(current!==x)return;
  x.page=response;x.error=response.message;
 }catch(e){if(current===x)x.error=e.message}
 finally{
  await whenSettled();
  if(current===x&&x.request===requestPage){x.busy=false;draw(x.node,s,x)}
 }
}
// Restore the row before layout and capture. An async response would be too
// late for both scroll restoration and the target of the returning cover.
export function seriesSnapshot(){
 return current?.page?{tag:current.tag,page:current.page,error:current.error,busy:current.busy}:null;
}
export function mountSeries(s,w,saved){
 const el=document.querySelector('#series');
 const entry=s.route==='preview'?selectedPremiere(s):null;
 if(!el||(!w&&!entry)){
  current?.request?.cancel();current=null;return;
 }
 const origin=entry?previewArgs(previewSource(s),entry.subject.id):{id:w.id};
 const source=entry?'bgm':w.source;
 const tag=[s.route,s.id,source,entry?origin.year:w.sourceId,entry?origin.month:w.season,s.db.settings.fetchMetadata,s.tmdb,s.db.settings.bangumiMirror].join('/');
 if(current?.tag===tag){current.node=el;draw(el,s,current);return}
 current?.request?.cancel();
 const x=current={tag,id:s.id,origin,source,node:el};
 if(saved?.tag===tag){
  x.page=saved.page;x.error=saved.error;
  draw(el,s,x);
  if(!saved.busy)return;
 }
 query(x,s,!!s.db.settings.fetchMetadata&&(!source.startsWith('tmdb')||s.tmdb),true);
}
function previewInfo(s,entry){
 const {item,meta,error}=entry;
 const m=asWork({...item,...meta}),local=owned(s,item);
 const label=[providers[item.source],m.premiere||m.year,m.type||m.platform,m.total>1?(m.provisionalTotal?'已收录 ':'全 ')+m.total+' 集':''].filter(Boolean);
 const text=m.summary?`<p class="selectable">${esc(m.summary)}</p>`:'';
 return `<div class="detail-meta">
  ${m.rating?`<span class="site-rate">${i('star',true)} ${m.rating}</span>`:''}
  ${label.map(x=>`<span>${esc(x)}</span>`).join('')}</div>
  ${error?`<div class="warning">${esc(error)} ${act('retrySeries','重试','link','sync')}</div>`:
    !meta?'<small class="row"><span class="spin"></span> 正在读取资料</small>':''}
  ${s.db.settings.spoilerGuard&&text&&local?.status!==2?`<details><summary>展开简介</summary>${text}</details>`:text}
  ${m.tags?`<small class="credits selectable">${esc(m.tags)}</small>`:''}
  ${m.credits?`<small class="credits selectable">${esc(m.credits)}</small>`:''}`;
}
function previewActions(local){
 return (local?act('seriesOpen','打开详情页','primary','arrow'):act('seriesAdd','加入待看','primary','wish'))
   +resourceButton('seriesResource');
}
function sourceTile(entry){
 return document.querySelector(`.series-row [data-key="${CSS.escape(entry.item.key)}"]`);
}
// The popup stays above the existing page. Both scroll positions, the shelf
// and its in-flight metadata query remain intact until an explicit navigation.
function animateCard(entry,closing=false){
 const {box,settings}=entry;
 const ms=duration(settings,'detail','detail',closing);
 if(!ms||!box.animate)return [];
 const options={duration:ms,easing:getComputedStyle(box).getPropertyValue('--calm').trim()};
 const effects=[];
 function play(el,start,end){
  effects.push(el.animate(closing?[end,start]:[start,end],{...options,fill:'both'}));
 }
 const fade=settings.motionStyle==='fade',cover=box.querySelector('.series-cover');
 const tile=sourceTile(entry),src=tile?.querySelector('.poster');
 const r=src?.getBoundingClientRect(),d=cover.getBoundingClientRect();
 const crop=r&&coverClip(r,document.querySelector('#view').getBoundingClientRect(),tile.parentElement.getBoundingClientRect());
 play(box.querySelector('.series-dim'),{opacity:0},{opacity:1});
 play(box.querySelector('.series-panel'),{opacity:0,transform:fade?'none':'translateY(7px) scale(.982)'},{opacity:1,transform:'none'});
 if(!fade&&r&&crop!==null&&d.width&&d.height){
  play(cover,{transform:`translate(${r.left-d.left}px,${r.top-d.top}px) scale(${r.width/d.width},${r.height/d.height})`,clipPath:crop||'inset(0%)'},
    {transform:'none',clipPath:'inset(0%)'});
 }else play(cover,{opacity:0},{opacity:1});
 // Scripted transforms outlive a CSS media-query change. Finish them before
 // painting a new layout or when Windows disables motion during a reversal.
 const ctrl=new AbortController();
 const finish=()=>{for(const a of effects)if(a.playState!=='idle')a.finish()};
 window.addEventListener('resize',finish,{signal:ctrl.signal});
 matchMedia('(prefers-reduced-motion: reduce)').addEventListener('change',finish,{signal:ctrl.signal});
 finished(effects).then(()=>ctrl.abort());
 return effects;
}
function finished(effects){
 return Promise.allSettled(effects.map(effect=>effect.finished));
}
export function closeSeries(instant=false){
 const entry=preview;
 if(!entry)return;
 const {box}=entry;
 function dismiss(){
  if(preview!==entry)return;
  preview=null;
  entry.task?.cancel();
  for(const a of entry.effects)a.cancel();
  box.close();box.replaceChildren();
  box.oncancel=box.onclick=null;
  if(!instant)sourceTile(entry)?.focus({preventScroll:true});
 }
 if(instant||!motionAllowed(entry.settings)){dismiss();return}
 if(entry.closing)return entry.closing;
 entry.task?.cancel();
 if(entry.effects.some(a=>a.playState==='running')){
  // Reverse in place even if Back was pressed during the opening gesture.
  for(const a of entry.effects)a.reverse();
 }else{
  for(const a of entry.effects)a.cancel();
  entry.effects=animateCard(entry,true);
 }
 if(!entry.effects.length){dismiss();return}
 return entry.closing=finished(entry.effects).then(dismiss);
}
function openSeries(s,parent,item){
 const box=document.querySelector('#seriesCard');
 if(box.open)return;
 const local=owned(s,item);
 const m=local||asWork(item);
 const entry=preview={box,item,parent,settings:s.db.settings,meta:local||null,effects:[]};
 const label=local?[statuses[local.status],local.files.some(f=>!f.missing)?'本地有视频':'已入库'].join(' · '):item.relation;
 box.innerHTML=`<div class="series-dim"></div><div class="series-panel">
   <div class="series-head row">${i('grid')}系列作品${label?`<span class="chip soft">${esc(label)}</span>`:''}
     ${ico('seriesClose','关闭','close','autofocus')}</div>
   <div class="series-copy">
    <h2 id="seriesTitle" class="selectable">${esc(seriesName(m))}</h2>
    ${m.original&&m.original!==m.title?`<div class="sub-title selectable">${esc(m.original)}</div>`:''}
    <div class="series-info" aria-live="polite">${previewInfo(s,entry)}</div>
   </div>
   <div class="series-actions row">${previewActions(local)}</div>
  </div><div class="series-cover">${poster(m,true)}</div>`;
 box.oncancel=event=>{event.preventDefault();closeSeries()};
 box.onclick=event=>{if(event.target.classList.contains('series-dim'))closeSeries()};
 box.showModal();
 entry.effects=animateCard(entry);
 entry.opened=finished(entry.effects).then(()=>{
  if(preview!==entry||entry.closing)return;
  for(const a of entry.effects)a.cancel();
  entry.effects=[];
 });
 if(!local||(!local.fetched&&s.db.settings.fetchMetadata&&!local.locked.includes('all')&&
    (!item.source.startsWith('tmdb')||s.tmdb)))readPreview(s,entry);
}
async function readPreview(s,entry){
 const req=entry.task=request('seriesDetails',{...entry.parent,key:entry.item.key});
 try{
  const meta=await req,local=owned(s,entry.item);
  if(req!==entry.task||preview!==entry||entry.closing)return;
  // A series entry may only have a title and a poster. Fill the gaps in
  // this preview without overwriting local edits or its collection state.
  if(local){
   for(const field of ['title','original','summary','poster','tags','credits','year','total','rating','premiere']){
    if(local[field]||local.locked.includes(field))meta[field]=local[field];
   }
   meta.artLinks=local.artLinks;
  }
  entry.meta=meta;
 }
 catch(e){if(req===entry.task)entry.error=e.message}
 await entry.opened;
 if(req!==entry.task||preview!==entry||entry.closing)return;
 entry.task=null;
 const info=entry.box.querySelector('.series-info');
 info.innerHTML=previewInfo(s,entry);
 info.classList.add('loaded');
 if(entry.meta?.poster&&!entry.item.poster&&!owned(s,entry.item)?.poster){
  entry.box.querySelector('.series-cover').innerHTML=poster(asWork({...entry.item,poster:entry.meta.poster}),true);
 }
}
export async function seriesAction(a,el,s,{load,notice,flushStatus,go}){
 if(preview){
  const entry=preview,{parent,item,meta,box}=entry;
  if(entry.closing)return;
  if(a==='seriesClose')return closeSeries();
  if(a==='seriesResource')return dlg.resource({...item,...meta},null,s);
  if(a==='seriesOpen'){
   const target=owned(s,item);
   if(target)go('detail',target.id,'',sourceTile(entry),{sourceCover:box.querySelector('.series-cover')});
   return;
  }
  if(a==='retrySeries'){
   entry.error='';
   const info=box.querySelector('.series-info');
   info.classList.remove('loaded');info.innerHTML=previewInfo(s,entry);
   return readPreview(s,entry);
  }
  if(a==='seriesAdd'&&item.source==='bgm'&&dlg.askPublicWish(s.db.settings,item.title,'seriesAddConfirmed'))return;
  if(a!=='seriesAdd'&&a!=='seriesAddConfirmed')return;
  const skipWishPromptFor=a==='seriesAddConfirmed'?dlg.skipWishPromptFor():'';
  const result=await request('addSeries',{...parent,key:item.key,all:false,skipWishPromptFor});
  if(a==='seriesAddConfirmed'&&dlg.modal.open)dlg.modal.close();
  await load();
  const target=owned(s,item);
  if(preview===entry&&target&&!entry.closing){
   box.querySelector('.series-actions').innerHTML=previewActions(target);
   box.querySelector('.series-head .chip')?.remove();
   box.querySelector('.series-head .icon-btn').insertAdjacentHTML('beforebegin',`<span class="chip soft">${esc(statuses[target.status])} · 已入库</span>`);
   box.querySelector('[data-act=seriesOpen]').focus({preventScroll:true});
  }
  notice(result.added.length?(s.db.settings.bangumiMirror&&item.source==='bgm'?'已加入本地待看。':'已加入待看。'):'已在片库中，原有状态和进度保持不变。');
  for(const id of result.added)await flushStatus(id);
  return;
 }
 const x=current,key=el.dataset.key;
 if(!x||s.id!==x.id)return;
 const item=x.page?.members?.find(m=>m.key===key);
 if(a==='seriesLoad')return query(x,s,true);
 if(a==='seriesDetail'&&item){
  return openSeries(s,x.origin,item);
 }
 const all=a==='seriesAll'||a==='seriesConfirmed',p=s.db.settings;
 if(!all)return;
 if(a==='seriesAll'&&!p.bangumiMirror&&p.bangumiSync&&!p.bangumiPrivate&&x.source==='bgm'){
   dlg.ask('加入待看','<p>尚未收藏的动漫会同步到 Bangumi，可能公开可见。已收藏的作品将保留原有状态。</p>','seriesConfirmed','','全部加入');return;
 }
 const result=await request('addSeries',{...x.origin,key,all});
 if(dlg.modal.open)dlg.modal.close();
 await load();
 const added=result.added;
 notice(added.length?(p.bangumiMirror&&x.source==='bgm'?'已加入本地待看 ':'已加入待看 ')+added.length+' 部，已有作品状态保持不变。':'系列作品已全部入库。');
 // The status queue is durable even if ATF closes during the batch.
 for(const id of added)await flushStatus(id);
}
