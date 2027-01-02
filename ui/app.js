import {request,tintCaption,enableCaptionBack,preferenceWrites} from './bridge.js';
import {createFrost} from './frost.js';
import {$,i,esc,act,kinds,statuses,statusRoute,selected,rail,home,library,navNames,needsLogin,bangumiIdentity,reviewPaused} from './views.js';
import {detail} from './detail.js';
import {needsCalendar} from './calendar.js';
import {primeDetailPaint,primeDetailText,bindBackdropHint} from './detail-ready.js';
import {warmInterface} from './startup.js';
import {prepareDisplayCache} from './display-cache.js';
import {fileProgress,finishDialog,reviewOffer} from './viewing.js';
import {mountSeries,seriesAction,closeSeries,seriesSnapshot} from './series.js';
import {newMonth,premieres,monthResults,appendPremieres,acceptPremieres,refreshPremiereCards,premierePreview,showPreviewPoster,selectedPremiere,previewSource,previewArgs,withSchedule} from './premieres.js';
import {lookupFor,searchReader,bangumiResults,searchPreview} from './search.js';
import {queryFor} from './resources.js';
import {annual,wall} from './collection.js';
import {journal} from './journal.js';
import {settings,sessionText} from './settings.js';
import {bindHome} from './dashboard.js';
import {mountLibraryWindow} from './library-window.js';
import {bindShelfDrag} from './shelves.js';
import {Trail,bindTravel,shelfPositions,restoreShelves} from './navigation.js';
import {originOf,transition,changeTarget,deferTravel,whenSettled,isDetail,duration,bindMotion} from './motion.js';
import {bindSortMenu,bindReorder} from './sorting.js';
import {inspectGraphics} from './graphics.js';
import {networkDialog,bindNetworkPrompt,mirrorConsent} from './network.js';
import {openGallery,galleryAction} from './gallery.js';
import * as dlg from './dialogs.js';
import {openReview} from './review.js';
import {paintUpdate} from './updates.js';
const modal=dlg.modal,view=$('#view'),side=$('#side');
tintCaption('',0,matchMedia('(prefers-color-scheme: dark)').matches);
const frost=createFrost(view,tintCaption);
const cacheDisplay=prepareDisplayCache(request);
let job=null,notifyTimer=null,searchTimer=null,candidate=null,results=[],searchVersion=0;
const trail=new Trail();
let releaseWarmup=()=>{};
const state={db:null,route:'home',id:'',filter:'',layout:'grid',search:'',selected:{},expanded:false,backTo:'',originRow:null};
const resetNetworkPrompt=bindNetworkPrompt(state);
bindMotion();
bindShelfDrag(view,state);
bindBackdropHint(view,state);
const work=()=>state.db?.works.find(w=>w.id===state.id);
const file=()=>work()&&selected(work(),state);
const val=id=>$('#'+id)?.value??'';

const searches=searchReader(request,lookup=>{
 whenSettled().then(()=>{
  if(state.route==='search'&&state.lookup===lookup)render();
 }).catch(error);
});
function openSearch(){
 if(isDetail(state.route)||state.route==='search'||state.route==='wall'&&state.immersive)showSearch();
 else go('search','','',null,{instant:true});
}
function submitSearch(source,refresh=false){
 clearTimeout(searchTimer);
 const q=val('search').trim();
 if(state.route!=='search'&&!q)return;
 // Enter can refresh an old page, including results that have left the local session cache.
 if(refresh&&q&&state.route==='search'&&state.lookup?.source==='bgm'&&state.lookup.query===q){
  if(!state.lookup.loading){
   state.lookup.page=null;state.lookup.error='';
   render(0);
  }
  return;
 }
 go('search','',q,null,{source,instant:true});
}
function clearSearch(){
 if(state.route!=='search'||!val('search'))return endSearch();
 $('#search').value='';
 submitSearch();$('#search').focus();
}
function searchLabel(){
 const online=state.route==='premieres'||state.route==='search'&&state.lookup?.source==='bgm';
 const field=$('#search');
 field.placeholder=online?'搜索 Bangumi 动画':'搜索作品、原名或标签';
 field.setAttribute('aria-label',online?'搜索 Bangumi 动画':'搜索本地片库');
 $('#find').title=field.getAttribute('aria-label')+' (Ctrl + K)';
 $('#endSearch').setAttribute('aria-label',state.route==='search'&&field.value?'清空搜索':'关闭搜索');
}
function showSearch(show=true){
 if(show&&state.route==='wall'&&state.immersive){state.immersive=false;render()}
 const field=$('.search');
 field.hidden=!show;$('#find').hidden=show;
 if(show){$('#search').focus();$('#search').select()}
}
function endSearch(){
 clearTimeout(searchTimer);$('#search').value='';
 if(state.route==='search'&&trail.past.length)back();else showSearch(false);
}
function accountSettings(){
 go('settings','','',null,{after:()=>$('#accountHeading')?.scrollIntoView({block:'start'})});
}
function networkSettings(){
 const focus=()=>$('#networkHeading')?.scrollIntoView({block:'start'});
 if(state.route==='settings')focus();else go('settings','','',null,{after:focus});
}
let switchingNetwork=false;
async function switchNetwork(mirror){
 if(switchingNetwork||!!state.db.settings.bangumiMirror===mirror)return;
 switchingNetwork=true;
 try{
  await request('bangumiNetwork',{mode:mirror?'mirror':'official',confirmed:mirror});
  resetNetworkPrompt();
  if(modal.open&&modal.dataset.name==='mirrorConsent')close();
  state.db.settings.bangumiMirror=mirror;
  // Keep the selected period and filters. A failed public read can resume, but never
  // replay an account request or forward a local library search to the new host.
  if(monthTask){monthTask.req.cancel();monthTask=null;state.monthBusy=false}
  searches.cancel();
  for(const page of [state,...trail.past,...trail.future]){
   // A preview still needs its original card. Reload the catalogue on next entry.
   if(page.premieres)page.premieres.reloadSource=true;
   if(page.route==='search'&&page.lookup){
    const retry=page===state&&page.lookup.source==='bgm'&&
      (!page.lookup.page||page.lookup.error);
    // Don't silently resend terms from earlier searches to a new host.
    const ask=page.lookup.source==='bgm'&&page.lookup.query&&!retry;
    page.lookup={...page.lookup,page:null,loading:false,error:ask?'访问方式已更改，点击重试可重新搜索。':''};
   }
   if(page.series?.error)page.series=null;
  }
  await load();
  notice(mirror?'已切换到镜像网站。个人功能已暂停，观看记录仅保存在本机。':'已切换到 Bangumi 官方网站。',5300);
  if(mirror&&state.calendarError&&state.route==='home'){
   state.calendarError=false;updateCalendar().catch(error);
  }
 }finally{switchingNetwork=false}
}
function showConnections(accounts){
 if(!state.db||!accounts)return;
 state.accounts=accounts;state.bangumi=!state.db.settings.bangumiMirror&&!!accounts.bgm?.usable;state.tmdb=!!accounts.tmdb?.usable;
 const invalid=['bgm','tmdb'].filter(k=>(k!=='bgm'||!state.db.settings.bangumiMirror)&&needsLogin(accounts[k]));
 $('#accounts')?.classList.toggle('session-issue',!!invalid.length);
 const box=$('#connectionAlert');
 box.hidden=!invalid.length;
 if(invalid.length){
  box.innerHTML=i('alert')+'<span>'+invalid.map(k=>(k==='bgm'?'Bangumi':'TMDB')+' '+esc(accounts[k].message)).join('　')+'</span><button data-act="accounts">前往设置</button>';
 }else box.replaceChildren();
 if(state.route==='settings'){
  for(const key of ['bgm','tmdb']){
   const row=$('#session-'+key);
   if(row)row.innerHTML=sessionText(state,key);
  }
 }
}
window.addEventListener('connections',e=>{
 if(JSON.stringify(e.detail)!==JSON.stringify(state.accounts))showConnections(e.detail);
});
// Only the account's own "验证" button triggers a standalone credential check.
// Actual sync operations still confirm the owner immediately before writing.
async function validate(provider){
 if(!['bgm','tmdb'].includes(provider)||!state.accounts?.[provider]?.saved||
    provider==='bgm'&&state.db.settings.bangumiMirror)return;
 const res=await request('checkConnections',{provider});
 showConnections(res);
 if(state.route==='settings'||state.route==='detail'&&!modal.open)await load();
 if(provider==='bgm'&&res.bgm?.state==='active')await suggestBangumi();
 notice((provider==='bgm'?'Bangumi':'TMDB')+' '+res[provider].message,5600);
}
function placeMenu(id,anchor){
 const popup=$(id);
 const place=()=>{
  if(!popup.matches(':popover-open'))return;
  const control=$(anchor);
  if(!control){popup.hidePopover();return}
  const rect=control.getBoundingClientRect();
  const alignStart=id==='#sortMenu'&&rect.left<innerWidth/2;
  const top=Math.max(6,Math.min(innerHeight-popup.offsetHeight-10,rect.bottom+3));
  let left=alignStart?rect.left:rect.right-popup.offsetWidth;
  // On a short window keep the ellipsis available to close the menu.
  if(id==='#commands'&&top<rect.bottom&&rect.left>=popup.offsetWidth+14)left=rect.left-popup.offsetWidth-6;
  popup.style.top=top+'px';
  popup.style.left=Math.max(8,Math.min(innerWidth-popup.offsetWidth-8,left))+'px';
 };
 popup.addEventListener('toggle',place);
 window.addEventListener('resize',place);
 if(id==='#sortMenu'||id==='#commands')new ResizeObserver(place).observe(popup);
}
placeMenu('#commands','#menu');
placeMenu('#sortMenu','#order');
bindSortMenu($('#sortMenu'),()=>state.db.settings,prefs=>saveOrdering('settings',prefs));
bindReorder(view,()=>state,(args,keyboard)=>saveOrdering('moveInOrder',args,keyboard),notice);
let sorting=false;
async function saveOrdering(command,args,keyboard=false){
 if(sorting)return;
 sorting=true;
 const previous=state.route,filter=state.filter;
 try{
  await request(command,args);
  const same=previous===state.route&&filter===state.filter;
  await load(command==='settings'&&same?0:undefined);
  if(same&&keyboard){
   const target=[...view.querySelectorAll('[data-open]')].find(b=>b.dataset.open===args.id);
   target?.focus({preventScroll:true});target?.scrollIntoView({block:'nearest'});
  }else if(same&&command==='settings')$('#order')?.focus({preventScroll:true});
 }catch(e){error(e)}finally{sorting=false}
}

function notice(text,timeout=4000){
 const box=$('#toast');clearTimeout(notifyTimer);
 box.textContent=text;box.hidden=false;
 notifyTimer=setTimeout(()=>box.hidden=true,timeout);
}
function error(e){
 const text=e?.message||String(e);
 if(modal.open)dlg.failDialog(text);
 else notice(text,6200);
}
function close(){if(modal.open)modal.close()}
function current(){
 const {route,id,filter,search,backTo,expanded,originRow,layout,activeSlide,latest}=state;
 return {route,id,filter,search,lookup:state.lookup,backTo,expanded,originRow,layout,activeSlide,latest,immersive:state.immersive,
   ...(['premieres','preview'].includes(route)&&state.premieres?{premieres:{...state.premieres}}:{}),
   series:seriesSnapshot(),
   selectedFile:state.selected[id],scroll:view.scrollTop,rows:shelfPositions(view)};
}
const settingWriter=key=>preferenceWrites(key,value=>request('settings',{[key]:value}),e=>{error(e);load().catch(error)});
const sizeWrites=settingWriter('homeCoverSize');
const scoreWrites=settingWriter('filterPremiereScores');
const spoilerWrites=settingWriter('spoilerGuard');
const colorWrites=settingWriter('colorMode');
function renderHomeSize(){
 const tools=$('#homeSize');
 tools.hidden=state.route!=='home'||!state.db.works.length;
 const size=state.db.settings.homeCoverSize||'small';
 document.documentElement.dataset.homeSize=size;
 for(const btn of tools.querySelectorAll('button')){
  btn.classList.toggle('active',btn.dataset.value===size);
  btn.setAttribute('aria-pressed',String(btn.dataset.value===size));
 }
}
function setHomeSize(size){
 if(state.route!=='home'||state.db.settings.homeCoverSize===size)return;
 changeSection(()=>{
  // Resize in place so the running slideshow and already loaded covers survive.
  const top=view.getBoundingClientRect().top;
  const shelf=Array.from(view.querySelectorAll('.shelf')).find(el=>el.getBoundingClientRect().bottom>top);
  const offset=shelf?.getBoundingClientRect().top;
  state.db.settings.homeCoverSize=size;
  renderHomeSize();
  if(shelf&&offset<=top)view.scrollTop+=shelf.getBoundingClientRect().top-offset;
  sizeWrites.select(size);
 });
}
let releaseLibrary;
function render(scroll=view.scrollTop,rows=shelfPositions(view),series){
 if(!state.db)return;
 releaseLibrary?.();
 const plan={};
 closePremiereMenu();
 if(state.route==='detail'&&!work()){state.route='home';state.id=''}
 $('#heading').textContent=statusRoute(state.route)?navNames.status:navNames[state.route]||'主页';
 $('#mirrorLink').hidden=!state.db.settings.bangumiMirror;
 document.documentElement.dataset.page=isDetail(state.route)?'detail':state.route;
 document.documentElement.classList.toggle('wall-mode',state.route==='wall'&&!!state.immersive);
 document.documentElement.dataset.motion=state.db.settings.motion?'yes':'no';
 document.documentElement.dataset.style=state.db.settings.motionStyle||'soft';
 syncBack();
 renderHomeSize();
 searchLabel();
 side.innerHTML=rail(state);
 const page=state.route==='detail'?detail(withSchedule(work(),state),state):state.route==='settings'?settings(state):
    state.route==='premieres'?premieres(state):state.route==='preview'?premierePreview(state):
    state.route==='search'&&state.lookup?.source==='bgm'?bangumiResults(state):
    state.route==='home'?home(state):state.route==='wall'?wall(state):state.route==='annual'?annual(state):library(state,plan);
 view.innerHTML=page;
 releaseLibrary=mountLibraryWindow(view,plan,scroll);
 if(!plan.count)for(const card of view.querySelectorAll('.manual-order [data-open]'))card.setAttribute('aria-keyshortcuts','Alt+ArrowUp Alt+ArrowDown');
 if(state.route==='settings')whenSettled().then(()=>state.route==='settings'&&inspectGraphics(state)).catch(error);
 showConnections(state.accounts);
 bindHome(view,state);
 mountSeries(state,work(),series);
 mountPremieres();
 searches.mount(state);
 if(state.route==='detail')hydrateSeriesEntry(work());
 restoreShelves(view,rows);
 view.scrollTop=scroll;
 previousTop=view.scrollTop;
 frost(state,parseInt(document.documentElement.style.getPropertyValue('--scene-time'))||duration(state.db.settings,'detail',state.route));
}
const hydrated=new Set();
async function hydrateSeriesEntry(w){
 const legacy=w?.source==='bgm'&&w.fetched&&!w.lastDetailCheck&&(!w.rating||!w.backdrop&&!w.locked.includes('backdrop'));
 if(!legacy&&(!/^(series|premiere|bgm):/.test(w?.key)||w.fetched)||w.locked.includes('all')||!state.db.settings.fetchMetadata||
   hydrated.has(w.id)||job||w.source.startsWith('tmdb')&&!state.tmdb)return;
 hydrated.add(w.id);
 try{
  await request('refetch',{id:w.id});
  await load();
 }catch(e){if(state.id===w.id)notice('已保留现有资料，稍后可重新获取详情。',4500)}
}
function display(dest,direction,options={}){
 transition(view,state,dest,()=>{
  closeSeries(true);
  const {scroll,rows,selectedFile,series,...values}=dest;
  if(state.route!==dest.route||state.id!==dest.id)state.revealed=null;
  Object.assign(state,values);
  if(dest.route==='detail'&&selectedFile!==undefined)state.selected[dest.id]=selectedFile;
  if(dest.route!=='search'||val('search').trim()!==dest.search)$('#search').value=dest.search;
  if(dest.route!=='search')showSearch(false);
  else if($('.search').hidden)showSearch();
  render(scroll,rows,series);
  if(dest.route==='home'||dest.route==='detail')updateCalendar().catch(error);
  options.after?.();
 },direction<0,options.instant||dest.route===state.route&&dest.id===state.id,options.sourceCover);
}
function go(route,id='',q='',card=null,options={}){
 if(!state.db)return;
 changeTarget();
 close();clearTimeout(searchTimer);
 const same=state.route===route&&state.id===id;
 const lookup=route==='search'?lookupFor(state,q,options.source):isDetail(route)?state.lookup:null;
 if(!same&&!options.replace)trail.save(current());
 else if(options.replace)trail.future.length=0;
 else if(route==='search'&&state.lookup!==lookup)trail.future.length=0;
 display({route,id,search:q,lookup,filter:'',expanded:false,immersive:false,
  originRow:options.replace||same?state.originRow:originOf(card),
  backTo:isDetail(route)?(isDetail(state.route)?state.backTo:state.route):'',scroll:0,rows:[]},1,options);
}
let captionCanBack;
function syncBack(){
 if(!state.db)return;
 const button=$('#back');
 const can=!!trail.past.length||modal.open||$('#seriesCard').open||!$('.search').hidden||!!document.querySelector(':popover-open');
 button.disabled=!can;
 button.hidden=!!state.captionBack;
 if(state.captionBack&&can!==captionCanBack){
  captionCanBack=can;
  enableCaptionBack(can);
 }
}
const backObserver=new MutationObserver(syncBack);
for(const el of [modal,$('#seriesCard'),$('.search')])backObserver.observe(el,{attributes:true,attributeFilter:['open','hidden']});
document.addEventListener('toggle',event=>{if(event.target.hasAttribute('popover'))syncBack()},true);
function travel(direction){
 if(!state.db)return;
 clearTimeout(searchTimer);
 const prev=direction<0;
 if(modal.open){
  if(prev){
   const preview=modal.querySelector('#imagePreview:not([hidden]) [data-act=artBack],.review-decision:not([hidden]) [data-act=cancelReviewAction]');
   if(preview)preview.click();else close();
  }
  return;
 }
 const menu=document.querySelector(':popover-open');
 if(menu){menu.hidePopover();return}
 if($('#seriesCard').open){if(prev)closeSeries();return}
 if(prev&&state.route!=='search'&&!$('.search').hidden){endSearch();return}
 if(deferTravel(()=>travel(direction)))return;
 const next=trail.visit(direction,current(),page=>page.route!=='detail'||state.db.works.some(w=>w.id===page.id));
 if(next)display(next,direction);
 else syncBack();
}
function back(){travel(-1)}
bindTravel(travel);
let latestSnapshot=0;
async function load(scroll,quickWish=false){
 const version=++latestSnapshot;
 const merges=[sizeWrites,scoreWrites,spoilerWrites,colorWrites].map(writer=>writer.beforeRead());
 const snap=await request('snapshot');
 await whenSettled();
 if(version!==latestSnapshot)return;
 for(const merge of merges)merge(snap.db.settings);
 Object.assign(state,snap);
 if(!quickWish||!refreshPremiereCards(view,state))render(scroll);
 else if(state.route==='preview')mountSeries(state,work());
 cacheDisplay(state.db);
}
async function change(cmd,args={},text='',leave=true){
 const result=await request(cmd,args);
 if(result===null)return null;
 if(leave)close();
 await load();
 if(text)notice(text);
 if(args.id&&['status','watched','match','confirm','refetch','finish'].includes(cmd))
  flushStatus(args.id).catch(e=>notice(e.message,5800));
 return result;
}
const deferredFinish=new Set();
let playbackDirty=false,returnTimer;
function askFinished(){
 if(!state.db?.settings.askOnFinish||modal.open||$('#seriesCard').open||document.hidden||document.querySelector(':popover-open'))return;
 const entry=state.db.works.filter(w=>w.pendingFinish&&[1,3].includes(w.status)&&!deferredFinish.has(w.id)&&w.files.some(f=>f.id===w.pendingFinish))
   .sort((a,b)=>Date.parse(b.lastPlay)-Date.parse(a.lastPlay))[0];
 if(entry){deferredFinish.add(entry.id);finishDialog(dlg,entry,state.db.settings)}
}
function returned(){
 clearTimeout(returnTimer);
 returnTimer=setTimeout(async()=>{
  if(!state.db||document.hidden)return;
  try{
   if(playbackDirty){playbackDirty=false;await load()}
   askFinished();
  }catch(e){error(e)}
 },180);
}
window.addEventListener('focus',returned);
window.addEventListener('playback',async({detail:data})=>{
 if(data.returned){returned();return}
 try{
  const point=data.viewing;
  if(point&&state.db){
   const w=state.db.works.find(x=>x.id===point.id),v=w?.files.find(x=>x.id===point.file);
   if(v){
    v.positionMs=point.positionMs;v.durationMs=point.durationMs;w.trialMs=point.trialMs;
    const el=$('#fileProgress');
    if(el&&el.dataset.file===v.id)el.innerHTML=fileProgress(w,v,state.db.settings);
    playbackDirty=true;
   }
   if(point.promoted||point.watched||point.prompt){
    await load();
    if(point.promoted){
     notice('《'+(w?.title||'作品')+'》累计观看已超过 10 分钟，已加入正在看。');
     flushStatus(point.id).catch(e=>notice(e.message,5800));
    }
    if(point.prompt){
     deferredFinish.delete(point.id);
     if(document.hasFocus())askFinished();
    }
   }
  }
  if(data.playbackStopped){
   if(data.notice)notice(data.notice,6500);
   if(document.hasFocus())returned();
  }
 }catch(e){error(e)}
});
async function suggestBangumi(){
 const p=state.db.settings;
 if(modal.open||p.bangumiMirror||!p.bangumiUser||p.bangumiPrompted||p.bangumiSync||state.accounts?.bgm?.state!=='active')return;
 p.bangumiPrompted=true;
 dlg.offerBangumi(state);
 await request('settings',{bangumiPrompted:true,user:p.bangumiUser});
}
const flushing=new Map();
async function flushStatus(id,quickWish=false){
 const entry=state.db.works.find(w=>w.id===id);
 const rev=entry?.pendingBangumi?.revision;
 if(!rev||state.db.settings.bangumiMirror||!state.db.settings.bangumiSync||flushing.get(id)===rev)return;
 if(!entry.bangumiId){notice('已在本机保存。匹配 Bangumi 条目后会继续同步。');return}
 flushing.set(id,rev);
 try{
  const report=await request('syncBangumi',{id});
  if(flushing.get(id)!==rev)return;
   await load(undefined,quickWish);
  if(state.db.settings.bangumiMirror||!state.db.settings.bangumiSync)return;
  if(report.messages.length)notice(report.messages.join(' ')+(report.pending?' 启动或重新扫描时会重试。':''),6700);
  else if(report.synced&&state.id===id)notice('观看状态已同步到 Bangumi。');
 }finally{if(flushing.get(id)===rev)flushing.delete(id)}
}
async function syncNow(){
 const report=await runJob('syncBangumi',{},'同步 Bangumi');
 await load();
 notice(report.messages.join(' ')||`已同步 ${report.synced} 部动漫，${report.written} 部更新到 Bangumi。`,5600);
}
function showJob(){
 const b=$('#job');b.hidden=!job;
 if(!job)return;
 // Preserve the rotating element and its animation timeline across progress reports.
 const label=b.querySelector('.job-label');
 if(label.textContent!==job.label)label.textContent=job.label;
 b.title=(job.text||job.label)+' · 点击查看任务';
 if(modal.open&&$('#jobinfo'))$('#jobinfo').textContent=job.text;
}
async function runJob(cmd,args,label){
 if(job)throw new Error('有一项任务正在运行。请先等待完成或点击顶部进度取消。');
 const req=request(cmd,args,p=>{
  if(job?.task!==req)return;
  job.text=(p.total?p.current+' / '+p.total+'　':p.current+'　')+p.title;
  job.label=p.step==='scan'?label:p.step==='metadata'?'更新资料':p.step==='cloud'?'读取进度':p.step==='sync'?'同步进度':'导入收藏';showJob();
 });
 job={label,task:req,text:label+'…'};showJob();
 try{return await req}
 finally{job=null;showJob();if(modal.dataset.name==='job')close()}
}
async function refresh(force=false,quiet=false){
 if(!state.db.works.length||!state.db.settings.fetchMetadata&&!state.bangumi)return;
 const report=await runJob('refresh',{force,incremental:quiet},'同步片库');
 if(report.updated||report.synced||report.messages.length||report.pending)await load();
 if(report.messages.length&&(!quiet||state.db.works.some(w=>w.pendingBangumi)))notice(report.messages.join(' '),7200);
 else if(!quiet&&(force||report.updated||report.synced))notice(state.db.settings.bangumiMirror?
  `已更新 ${report.updated} 部作品资料。镜像模式下已暂停 Bangumi 自动匹配和同步。`:
  `已更新 ${report.updated} 部作品资料，${state.db.settings.bangumiSync?'同步':'读取'} ${report.synced} 部观看进度。`);
}
let calendarTask=null,calendarDate=new Date().toDateString();
function checkCalendarDate(){
 if(!state.db||document.hidden)return;
 const today=new Date().toDateString();
 if(calendarDate===today)return;
 calendarDate=today;state.day=null;state.calendarError=false;
 if(['home','detail','annual','premieres','preview'].includes(state.route))Promise.resolve(whenSettled()).then(()=>render()).catch(error);
 updateCalendar().catch(error);
}
document.addEventListener('visibilitychange',checkCalendarDate);
window.addEventListener('focus',checkCalendarDate);
setInterval(checkCalendarDate,60000);
async function updateCalendar(force=false){
 if(calendarTask)return calendarTask;
 if(!force&&(document.hidden||state.calendarError||!needsCalendar(state)))return;
 calendarTask=(async()=>{
   try{
    const before=state.db.calendar?.updated;
    const week=await request('calendar',{force});
    state.db.calendar=week;state.calendarError=false;
    if((force||before!==week.updated)&&['home','detail'].includes(state.route)){
     await whenSettled();render();
    }
    if(force)notice('已更新 Bangumi 追番日历。');
   }catch(e){state.calendarError=true;if(force)error(e)}
   finally{calendarTask=null}
 })();
 return calendarTask;
}
const changedFolders=new Set();
let monthTask,previousTop=0;
function morePremieres(){
 if(monthTask||state.route!=='premieres')return;
 const offset=appendPremieres(view,state);
 if(offset)return readMonth(false,offset);
}
function displayMonthBatch(list,extend){
 const grid=extend&&list.querySelector('.month-grid');
 if(!grid){list.innerHTML=monthResults(state);return}
 // Keep loaded posters in place. Build the next list in an inert template so
 // images from previous batches aren't requested again when the ranking changes.
 const template=document.createElement('template');
 template.innerHTML=monthResults(state);
 const next=template.content.querySelector('.month-grid');
 if(!next){list.replaceChildren(template.content);return}
 const prior=new Map([...grid.children].map(card=>[card.dataset.subject,card]));
 let cursor=grid.firstElementChild;
 for(const fresh of [...next.children]){
  const card=prior.get(fresh.dataset.subject)||fresh;
  if(card!==cursor)grid.insertBefore(card,cursor);
  cursor=card.nextElementSibling;
 }
 while(cursor){const orphan=cursor;cursor=cursor.nextElementSibling;orphan.remove()}
 while(grid.previousSibling)grid.previousSibling.remove();
 while(grid.nextSibling)grid.nextSibling.remove();
 while(next.previousSibling)grid.before(template.content.firstChild);
 while(next.nextSibling)grid.after(template.content.lastChild);
}
// Require downward movement. A short or filtered page must never trigger an
// automatic chain of requests just because its footer stays in the viewport.
view.addEventListener('scroll',()=>{
 const top=view.scrollTop,down=top>previousTop;
 previousTop=top;
 if(!down||state.route!=='premieres'||monthTask||state.premieres.moreError||state.premieres.error||state.premieres.page?.warning)return;
 if(view.scrollHeight-top-view.clientHeight<640)morePremieres();
},{passive:true});
function mountPremieres(){
 const p=state.premieres;
 if(monthTask&&(state.route!=='premieres'||monthTask.period!==p)){
  monthTask.req.cancel();monthTask=null;state.monthBusy=false;
 }
 if(state.route!=='premieres'||monthTask)return;
 const age=Date.now()-Date.parse(p.page?.updated);
 if((p.page?.complete||p.page?.nextOffset)&&age>=0&&age<(p.page.items.length?6:1)*3600000)return;
 if((p.error||p.page&&(p.page.complete||p.page.warning))&&Date.now()-p.requested<300000)return;
 readMonth(false).catch(error);
}
async function readMonth(force,offset=0){
 if(monthTask||state.route!=='premieres')return;
 const p=state.premieres;
 p.error='';p.moreError='';p.requested=Date.now();state.monthBusy=true;
 p.progress=offset?'正在加载更多…':'';
 const req=request('premieres',{year:p.year,month:p.month,force,offset},update=>{
  if(monthTask?.req!==req||state.route!=='premieres'||state.premieres!==p)return;
  p.progress=update.total?'正在加载全年 · '+update.current+' / '+update.total:'正在更新全年';
  if(update.preview&&!p.page){
   p.page=update.preview;
   $('#monthResults').innerHTML=monthResults(state);
  }
  const info=$('#catalogueProgress');
  if(info)info.textContent=p.progress;
 });
 monthTask={req,period:p};
 const button=$('.month-strip [data-act=refreshMonth]');
 if(button)button.disabled=true;
 const results=$('#monthResults');
 if(force&&results)results.innerHTML=monthResults(state);
 if(offset){
  const more=view.querySelector('.more-premieres');
  if(more){more.disabled=true;more.textContent='加载中…'}
  const info=$('#catalogueProgress');
  if(info)info.textContent=p.progress;
 }
 try{
  const data=await req;
  if(monthTask?.req===req)acceptPremieres(p,data,offset);
 }catch(e){if(monthTask?.req===req)p[offset?'moreError':'error']=e.message}
 finally{
  if(monthTask?.req===req){
   monthTask=null;state.monthBusy=false;p.progress='';
   if(state.route==='premieres'&&state.premieres===p){
    const refresh=$('.month-strip [data-act=refreshMonth]');
    if(refresh)refresh.disabled=false;
    const list=$('#monthResults');
    if(list)displayMonthBatch(list,offset>0);
    previousTop=view.scrollTop;
   }
  }
 }
}
// User-initiated changes use the same transition as the library filters.
// Typing and asynchronous results update in place without replaying it.
function changeSection(update){transition(view,state,state,update)}
function selectPeriod(year,month){
 const p=state.premieres;
 if(p.year===year&&p.month===month)return;
 changeSection(()=>{
  state.premieres={...newMonth(),year,month,order:p.order,group:p.group};
  render(0);
 });
}
function refreshMonthRows(){
 state.premieres.shown=0;
 $('#monthResults').innerHTML=monthResults(state);view.scrollTop=0;
}
function refineMonth(key,value){
 if(state.route!=='premieres')return;
 closePremiereMenu();
 const p=state.premieres;
 if(p[key]===value)return;
 const update=()=>{
  p[key]=value;
  if(key==='order')$('#scoreLimit').hidden=value!=='score';
  if(key==='group'){
   for(const t of view.querySelectorAll('[data-act=monthGroup]')){
    t.classList.toggle('active',t.dataset.value===value);
    t.setAttribute('aria-pressed',String(t.dataset.value===value));
   }
  }
  refreshMonthRows();
 };
 if(key==='term')update();else changeSection(update);
}
const addingPremieres=new Set();
const premiereMenu=$('#premiereMenu'),wishPremiere=$('#wishPremiere');
let wishTarget=null;
function closePremiereMenu(){
 if(premiereMenu.matches(':popover-open'))premiereMenu.hidePopover();
}
premiereMenu.addEventListener('beforetoggle',e=>{
 if(e.newState==='closed')wishTarget=null;
});
view.addEventListener('scroll',closePremiereMenu,{passive:true});
window.addEventListener('resize',closePremiereMenu);
function showPremiereMenu(card,ev){
 closePremiereMenu();
 const existing=state.db.works.find(w=>w.id===card.dataset.open);
 const marked=existing&&existing.status!==0;
 wishPremiere.disabled=!!marked||addingPremieres.has(card.dataset.subject);
 wishPremiere.innerHTML=i('wish')+(marked?'已标记为「'+statuses[existing.status]+'」':'加入待看');
 wishTarget={card,subject:card.dataset.subject,period:previewSource(state)};
 const rect=card.getBoundingClientRect();
 const keyboard=ev.button!==2||(!ev.clientX&&!ev.clientY);
 const x=keyboard?rect.left+12:ev.clientX,y=keyboard?rect.top+12:ev.clientY;
 premiereMenu.showPopover();
 const width=premiereMenu.offsetWidth,height=premiereMenu.offsetHeight;
 premiereMenu.style.left=Math.max(6,Math.min(x,innerWidth-width-6))+'px';
 premiereMenu.style.top=Math.max(6,Math.min(y+height+6>innerHeight?y-height:y,innerHeight-height-6))+'px';
 if(keyboard)wishPremiere.focus({preventScroll:true});
}
wishPremiere.addEventListener('click',()=>{
 const target=wishTarget;
 closePremiereMenu();
 if(!target||modal.open||previewSource(state)!==target.period||!view.contains(target.card)||
    target.card.dataset.subject!==target.subject)return;
 addPremiere(target.subject,true).catch(error);
});
let wishQueue=Promise.resolve();
async function addPremiere(subject,quick=false,confirmed=false){
 const p=previewSource(state);
 const m=selectedPremiere(state,subject)?.subject;
 if(!m||addingPremieres.has(subject)||!['preview','premieres','search'].includes(state.route))return;
 if(state.route==='search'&&p.source!=='bgm')return;
 if(!quick&&(state.route!=='preview'||state.id!==subject))return;
 if(!confirmed&&dlg.askPublicWish(state.db.settings,m.title,'confirmPremiere',
  `data-value="${m.id}" data-quick="${quick}"`))return;
 const skipWishPromptFor=confirmed?dlg.skipWishPromptFor():'';
 addingPremieres.add(subject);
 try{
  // Serialize local writes and their snapshots, not the network sync that follows.
  const save=wishQueue.then(async()=>{
   const result=await request('addPremiere',{...previewArgs(p,m.id),skipWishPromptFor});
   if(confirmed&&modal.open&&modal.querySelector('[data-act=confirmPremiere]')?.dataset.value===subject)close();
   if(modal.open&&modal.dataset.name==='searchPreview'&&modal.querySelector('[data-act=quickSearchWish]')?.dataset.value===subject)close();
   await load(undefined,quick);
   return result;
  });
  wishQueue=save.catch(()=>{});
  const result=await save;
  if(!quick&&state.route==='preview'&&state.id===subject&&previewSource(state)===p){
   go('detail',result.id,'',null,{replace:true});
  }
  notice(result.created?'《'+m.title+'》'+(state.db.settings.bangumiMirror?'已加入本地待看。':'已加入待看。'):'已在片库中，原有状态和进度保持不变。');
  if(result.created)await flushStatus(result.id,quick);
 }finally{addingPremieres.delete(subject)}
}
let folderTimer,processingFolders=false;
function handleFolderChanges(){
 clearTimeout(folderTimer);
 folderTimer=setTimeout(async()=>{
  if(!state.db?.settings.watchFolders){changedFolders.clear();return}
  if(job||processingFolders||modal.open){handleFolderChanges();return}
  processingFolders=true;
  try{
   let newMedia=false;
   for(const id of [...changedFolders]){
    changedFolders.delete(id);
    if(!state.db.roots.some(r=>r.id===id&&!r.singleFile))continue;
    const before=state.db.works.flatMap(w=>w.files).filter(f=>f.root===id&&!f.missing);
    const result=await runJob('watchScan',{id},'检查新增视频');
    await load();
    const paths=new Set(before.map(f=>f.path));
    if(result.created||result.videos>before.length||
       state.db.works.some(w=>w.files.some(f=>f.root===id&&!f.missing&&!paths.has(f.path))))newMedia=true;
    if(result.warnings.length)notice(result.warnings.join(' '),6500);
    else if(result.created||result.videos>before.length||result.subs>before.reduce((n,v)=>n+v.subs.length,0))
     notice(`已更新媒体位置 · 新增 ${result.created} 部作品，${Math.max(0,result.videos-before.length)} 个视频`);
   }
   if(newMedia){
    if(!job)await refresh(false,true);
    updateCalendar().catch(error);
   }
  }catch(e){notice(e.message,6000)}
  finally{processingFolders=false;if(changedFolders.size)handleFolderChanges()}
 },1400);
}
window.addEventListener('folderUpdated',({detail:data})=>{
 if(!data.available){notice('有媒体位置暂时无法监听，请检查磁盘后重新扫描。',6400);return}
 changedFolders.add(data.folderUpdated);handleFolderChanges();
});
async function scan(auto=false){
 const settings=state.db.settings;
 if(state.db.roots.length&&(!auto||settings.scanOnOpen)){
  const x=await runJob('scan',{automatic:auto},'扫描本地文件');
  await load();
  if(x.warnings.length)notice(x.warnings.join(' '),6200);
  else if(!auto||x.created)notice(`扫描完成 · ${x.videos} 个视频，新增 ${x.created} 部作品，${x.subs} 条字幕关联`);
 }else if(!auto&&!state.db.roots.length&&!state.db.works.length){dlg.add('anime','add',state);return}
 updateCalendar().catch(error);
 if(auto&&!settings.scanOnOpen&&(settings.bangumiMirror||!settings.pullOnOpen&&!settings.bangumiSync))return;
 await refresh(false,auto);
}
async function searchOnline(){
 const q=val('query').trim();if(!q)throw new Error('请输入片名、条目编号或链接。');
 const box=$('#results');if(!box)return;
 const run=++searchVersion;
 const source=val('provider');
 box.innerHTML='<div class="loader"><span class="spin"></span> 正在查找…</div>';
 modal.querySelector('.dialog-error').hidden=true;
 try{
  const data=await request('search',{source,query:q,season:work().season});
  if(run!==searchVersion||$('#results')!==box)return;
  results=data;box.innerHTML=dlg.candidates(results);
 }catch(e){if(run===searchVersion&&$('#results')===box){box.innerHTML='';dlg.failDialog(e.message)}}
}
function chooseKind(){
 return modal.querySelector('.choose-types .active')?.dataset.kind||'anime';
}
function showUpdate(status){
 const first=!state.appUpdate;
 state.appUpdate=status;
 if(first&&state.route==='settings')render();
 paintUpdate(status);
}
window.addEventListener('appUpdate',e=>showUpdate(e.detail));
async function updateAction(action,enabled){
 if(action==='restart'&&job)throw new Error('请等当前任务完成后再重启。');
 showUpdate(await request('appUpdate',{action,enabled}));
}
function confirm(body,next,label,extra='',danger=false){
 dlg.ask('请确认',`<p>${esc(body)}</p>`,next,extra,label,danger);
}
async function handle(el){
 const a=el.dataset.act,{value,role,index,kind}=el.dataset;
 if(!a)return;
 const w=work(),v=file(),id=el.dataset.id||w?.id||'',fid=el.dataset.file??v?.id??'';
 const args={id,file:fid};
 const category=kind||(modal.open&&modal.querySelector('.choose-types .active')?.dataset.kind)||kinds[state.route]&&state.route||w?.kind||'anime';
 switch(a){
 case 'close':close();break;
 case 'back':back();break;
 case 'job':if(job)dlg.taskDialog(job);break;
 case 'openUpdates':{
   const focus=()=>$('#updatesTitle')?.scrollIntoView({block:'center'});
   if(state.route==='settings')focus();else go('settings','','',null,{after:focus});
   break;
 }
 case 'appUpdate':await updateAction(value);break;
 case 'cancelJob':job?.task.cancel();close();break;
 case 'scan':await scan();break;
 case 'journal':case 'journalIssues':await journal(a==='journalIssues');break;
 case 'clearJournalAsk':confirm('清空本机的 Bangumi 同步记录？片库、待同步内容及云端收藏均会保留。','clearJournal','清空','',true);break;
 case 'clearJournal':await request('clearJournal');await journal();break;
 case 'oneDriveAsk':{
   const path=await request('oneDriveTarget');
   dlg.ask('使用 OneDrive 备份？',`<p>以后的备份将保存到以下文件夹，由本机 OneDrive 客户端同步。</p>
     <p class="selectable path">${esc(path)}</p>
     <p>ZIP 未加密，包含媒体路径、短评和观看记录。备份不含登录令牌。请核对账户和目录。</p>`,
     'backupFolder','data-target="oneDrive"','使用此目录');break;
 }
 case 'backupFolder':await change('backupFolder',{target:el.dataset.target},'已更新备份位置。');break;
 case 'backupOpen':await request('backupOpen',{safety:el.dataset.safety==='true'});break;
 case 'backup':{
   const r=await runJob('backup',{},'创建备份');
   await load();
   dlg.dialog('备份已保存',`<p>${r.works} 部作品 · ${r.images} 张图片</p><p class="path selectable">${esc(r.path)}</p>`,
    act('backupOpen','打开目录','secondary','folder')+act('close','完成','primary'),'','backupDone');break;
 }
 case 'chooseRestore':{
   if(job)throw new Error('请等待当前任务完成后再恢复。');
   const result=await request('chooseRestore');if(!result)break;
   const {ticket,info}=result;
   dlg.ask('恢复这份片库备份？',`<b class="selectable path">${esc(info.name)}</b>
    <p>${esc(new Date(info.created).toLocaleString())}　${info.works} 部作品 · ${info.videos} 个视频记录 · ${info.images} 张图片</p>
    <p>会替换当前片库和观看记录，保留本机登录状态。恢复前会在本地另存一份当前片库，恢复后会关闭 Bangumi 自动同步和自动读取。</p><small>仅恢复自己信任的备份。视频和字幕原文件不受影响。</small>`,
     'restoreBackup',`data-ticket="${ticket}"`,'确认恢复',true);break;
 }
 case 'restoreBackup':{
   const safety=await request('restoreBackup',{ticket:el.dataset.ticket});
   close();releaseWarmup();trail.past.length=trail.future.length=0;deferredFinish.clear();hydrated.clear();
   // A restored profile must start with its own slideshow and viewing preferences.
   clearTimeout(searchTimer);$('#search').value='';playbackDirty=false;
   Object.assign(state,{route:'home',id:'',backTo:'',originRow:null,selected:{},expanded:false,filter:'',
    year:null,month:0,statsDay:'',search:'',lookup:null,day:null,revealed:null,immersive:false,wallKind:'',
    slidePaused:undefined,activeSlide:null,latest:null});
   showSearch(false);await load(0);
   releaseWarmup=warmInterface(view,state);
   dlg.dialog('已恢复片库',`<p>如需同步进度，请核对条目后在设置中重新开启。恢复前的备份已保存到本机。</p><p class="path selectable">${esc(safety.path)}</p>`,
     act('backupOpen','查看原备份','secondary','folder','data-safety="true"')+act('close','完成','primary'),'','restored');break;
 }
 case 'homeSize':setHomeSize(value);break;
 case 'wallFilter':if(state.wallKind!==value)changeSection(()=>{state.wallKind=value;render(0)});break;
 case 'wallMode':changeSection(()=>{state.immersive=!state.immersive;render()});break;
 case 'selectMonth':changeSection(()=>{state.month=Number(value)===state.month?0:Number(value);state.statsDay='';render()});break;
 case 'selectDay':changeSection(()=>{
   state.statsDay=state.statsDay===value?'':value;render();
   $('.activity button[tabindex="0"]')?.focus({preventScroll:true});
   if(state.statsDay)$('.time-list .time-row')?.scrollIntoView({block:'nearest'});
 });break;
 case 'day':if(state.day!==value)changeSection(()=>{state.day=value;render()});break;
 case 'today':{
   const d=new Date(),today=[d.getFullYear(),d.getMonth()+1,d.getDate()].map(x=>String(x).padStart(2,'0')).join('-');
   if(state.day!==today)changeSection(()=>{state.day=today;render()});break;
 }
 case 'updateCalendar':await updateCalendar(true);break;
 case 'wholeYear':selectPeriod(state.premieres.year,0);break;
 case 'morePremieres':await morePremieres();break;
 case 'chooseMonth':selectPeriod(state.premieres.year,Number(value));break;
 case 'monthGroup':refineMonth('group',value);break;
 case 'clearMonth':changeSection(()=>{Object.assign(state.premieres,{group:'all',filter:'all',term:'',shown:0});render(0)});break;
 case 'refreshMonth':await readMonth(true);break;
 case 'previewSearch':{
  const entry=selectedPremiere(state,value);
  if(entry)dlg.dialog('Bangumi',searchPreview(entry),'','','searchPreview');
  break;
 }
 case 'quickSearchWish':await addPremiere(value,true);break;
 case 'previewPremiere':{
  const tile=modal.open?view.querySelector('[data-subject="'+CSS.escape(value)+'"]'):el;
  go('preview',value,'',tile);break;
 }
 case 'premiereWeb':await request('web',{target:'premiere',subjectId:selectedPremiere(state)?.subject.id});break;
 case 'addPremiere':await addPremiere(value);break;
 case 'confirmPremiere':await addPremiere(value,el.dataset.quick==='true',true);break;
 case 'seriesLoad':case 'seriesDetail':case 'seriesClose':case 'seriesOpen':case 'retrySeries':case 'seriesResource':case 'seriesAdd':case 'seriesAddConfirmed':case 'seriesAll':case 'seriesConfirmed':
   await seriesAction(a,el,state,{load,notice,flushStatus,go});break;
 case 'refresh':if(!state.db.settings.fetchMetadata)throw new Error('请先打开自动匹配作品资料。');await refresh(true);break;
 case 'pickPlayer':case 'resetPlayer':await change(a,{},'已更新播放器。');break;
 case 'rootDrop':confirm('从媒体库移除该位置的文件记录？原始视频和字幕不会被删除。','dropRoot','确认移除',`data-id="${id}"`,true);break;
 case 'dropRoot':await change('rootDrop',{id},'已从片库移除位置。');break;
 case 'restoreExcluded':await change(a,{},'已将忽略的文件重新纳入扫描。');await refresh();break;
 case 'kind':modal.querySelectorAll('[data-act="kind"]').forEach(x=>x.classList.toggle('active',x===el));break;
 case 'add':case 'wish':dlg.add(category,a,state);break;
 case 'create':{
   const id=await change('wish',{title:val('newtitle'),season:Number(val('newseason')),kind:chooseKind()});
   go('detail',id);break;
 }
 case 'pickRoot':case 'pickFiles':{
   const k=chooseKind(),fetchMetadata=$('#autoMeta').checked;
   if(job)throw new Error('请等待已有任务完成或取消后再添加。');
   const x=await runJob(a,{kind:k,fetchMetadata},'导入视频');
   if(!x)return;
   close();await load();
   if(x.videos)go(k);
   notice(x.warnings.length?x.warnings.join(' '):`读取 ${x.videos} 个视频，新增 ${x.created} 部作品，${x.subs} 条字幕关联。`);
   if(x.videos)await refresh();break;
 }
 case 'statusGroup':if(statusRoute(state.route)&&statusRoute(value)&&state.route!==value)
   changeSection(()=>{state.route=value;render(0)});break;
 case 'resetStatus':changeSection(()=>{state.route='status';state.filter='';render(0)});break;
 case 'filter':if(state.filter!==(value||''))changeSection(()=>{state.filter=value||'';render(0)});break;
 case 'layout':if(state.layout!==value)changeSection(()=>{state.layout=value;render(0)});break;
 case 'play':await request('play',{...args,fromStart:el.dataset.start==='true'});close();notice('已交给 PotPlayer 播放。');break;
 case 'askFinish':finishDialog(dlg,w,state.db.settings);break;
 case 'finishYes':case 'finishNo':{
   await change('finish',{...args,done:a==='finishYes'});
   if(a==='finishYes'){
    const finished=state.db.works.find(x=>x.id===id);
    if(reviewPaused(finished,state))notice('已在本机标记为已看完。');
    else if(finished)reviewOffer(dlg,finished);
   }
   else notice('保留原有观看状态。');
   break;
 }
 case 'finishReview':{
   const target=state.db.works.find(x=>x.id===id);
   if(!target)throw new Error('这部作品已移出片库。');
   go('detail',id,'',null,{instant:true});openReview(target,state,{request,load,notice,handle});break;
 }
 case 'select':state.selected[id]=fid;render();break;
 case 'expand':state.expanded=!state.expanded;render();break;
 case 'more':dlg.more(w,state);break;
 case 'edit':dlg.edit(w);break;
 case 'unlock':el.classList.toggle('on');break;
 case 'saveEdit':{
   const values=Object.fromEntries(['title','original','summary','tags','credits'].map(k=>[k,val(k)]));
   await change('edit',{id,...values,kind:val('mediaKind'),year:Number(val('year')),season:Number(val('season')),total:Number(val('total')),focus:Number(val('focus')),
      confirmTotal:!!$('#confirmTotal')?.checked,
      unlock:[...modal.querySelectorAll('[data-act="unlock"]:not(.on)')].map(x=>x.dataset.value),lockAll:$('#lockAll').checked},'作品资料已保存。');break;
 }
 case 'remove':confirm('从媒体库移除《'+w.title+'》及对应的本地观看、统计和同步记录？视频、字幕、云端收藏及旧备份会保留。可在设置中重新纳入扫描。','removeWork','移除','',true);break;
 case 'removeWork':{
   await request('remove',{id});close();trail.remove(id);
   Object.assign(state,await request('snapshot'));
   if(trail.past.length)back();else render(0);
   notice('已从片库移除。');break;
 }
 case 'match':dlg.match(w,state);if(val('provider')==='local')await searchOnline();break;
 case 'searchOnline':await searchOnline();break;
 case 'candidate':candidate=results[Number(index)];dlg.chooseCandidate(w,candidate);break;
 case 'useMatch':case 'useArt':{
   const apply={id,source:candidate.source,sourceId:candidate.id,artOnly:a==='useArt'};
   await change('match',apply,'已保存匹配结果。'+(apply.artOnly?'只更新未锁定的图片。':''));break;
 }
 case 'confirm':dlg.ask('核对 Bangumi 条目',`${bangumiIdentity(state,w.bangumiId)}<p>请确认「${esc(w.title)}」与上方条目对应。核对后可以手动提交评分和短评。${w.pendingBangumi?'待同步的观看状态也将继续同步。':''}</p>${act('source','打开网站核对','light','external')}`,'confirmLink','','条目正确');break;
 case 'confirmLink':await change('confirm',{id},'已确认关联。');break;
 case 'refetch':await change('refetch',{id},'已更新未锁定的资料。');break;
 case 'find':openSearch();break;
 case 'endSearch':clearSearch();break;
 case 'searchSource':
  if(state.lookup?.source!==value)submitSearch(value);
  $('#search').focus({preventScroll:true});break;
 case 'retrySearch':case 'moreSearch':
  if(state.route==='search'&&state.lookup?.source==='bgm'){
   searches.read(state.lookup,!!state.lookup.page);render();
  }
  break;
 case 'accounts':case 'gallerySettings':accountSettings();break;
 case 'checkConnections':await validate(value);break;
 case 'graphics':await inspectGraphics(state,true);break;
 case 'openNetwork':networkSettings();break;
 case 'chooseNetwork':
   if(switchingNetwork)break;
   if(value==='mirror'&&!state.db.settings.bangumiMirror)mirrorConsent();
   if(value==='official'&&state.db.settings.bangumiMirror)await switchNetwork(false);
   break;
 case 'useMirror':
   if(modal.open&&modal.dataset.name==='mirrorConsent')await switchNetwork(true);
   break;
 case 'network':case 'mirrorNetwork':await networkDialog(!!state.db.settings.bangumiMirror,a==='mirrorNetwork');break;
 case 'heroArt':{
   const target=state.db.works.find(x=>x.id===id);if(!target)return;
   go('detail',id,'',null,{instant:true});openGallery(target,state,'backdrop',load);break;
 }
 case 'art':openGallery(w,state,role||'backdrop',load);break;
 case 'unveil':state.revealed=state.revealed===id?null:id;render();break;
 case 'safeImage':{
   const allow=el.dataset.allow==='true';
   state.revealed=null;
   await change('safeImage',{id,allow,url:w.backdrop},allow?'已允许这张横图，其他图片仍受保护。':'这张横图已隐藏。');break;
 }
 case 'artLinks':case 'artResolve':case 'linkArt':case 'unlinkArt':case 'artSuggestions':case 'artAlias':case 'revealArt':
 case 'artFull':case 'artCrop':case 'centerFocus':case 'artFind':case 'closeCandidates':case 'artTab':case 'stills':case 'preview':case 'artBack':case 'artPrev':
 case 'artNext':case 'previewNext':case 'previewPrev':case 'applyArtwork':case 'imageSource':case 'artRefresh':case 'artOriginal':
   await galleryAction(a,el,change);break;
 case 'pickImage':await change('pickImage',{id,role},'图片已保存并锁定。');break;
 case 'choosePicture':await change(a,{id,role,index:Number(index)},Number(index)<0?'已恢复默认图片。':'已选用图片并锁定。');break;
 case 'review':{
   if(el.matches('.review-card')&&window.getSelection()?.containsNode(el,true)&&!window.getSelection().isCollapsed)break;
   openReview(w,state,{request,load,notice,handle});break;
 }
 case 'watched':await change('watched',{...args,value:!v.watched},v.watched?'已取消标记。':'已标记看过。');break;
 case 'episode':dlg.editEpisode(w,v);break;
 case 'autoEpisode':case 'saveEpisode':await change('episode',{...args,number:val('episodeNumber')===''?null:Number(val('episodeNumber')),caption:val('caption'),auto:a==='autoEpisode'},'已更新分集。');break;
 case 'move':dlg.move(w,v,state.db);break;
 case 'saveMove':{
   const target=val('targetWork');
   await change('move',{id,file:$('#moveAll').checked?'':fid,target},'已调整视频归属。');go('detail',target);break;
 }
 case 'folder':await request('folder',args);break;
 case 'pickSub':await change('pickSub',args,'已为这个视频选择字幕。');break;
 case 'inspect':{
   const track=v.tracks?{tracks:v.tracks,duration:v.duration}:await change('inspect',args);
   dlg.dialog('媒体信息',`<b class="selectable">${esc(v.fileName)}</b><p>片长　${esc(track.duration||'未知')}</p><div class="row wrap">${track.tracks.split(' · ').map(t=>`<span class="chip soft">${esc(t)}</span>`).join('')}</div><p>外挂字幕 ${v.subs.length} 个。播放器可直接切换内封字幕和音轨。</p>`,act('close','知道了','primary'));break;
 }
 case 'resource':{
   const subject=state.route==='preview'?selectedPremiere(state)?.subject:withSchedule(w,state);
   if(subject)dlg.resource(subject,el.dataset.num,state);
   break;
 }
 case 'goResource':{
   await request('resource',{site:el.dataset.site,query:queryFor(el)});
   close();break;
 }
 case 'source':case 'web':await request('web',{id,target:a==='source'?'source':el.dataset.target});break;
 case 'account':case 'tmdb':dlg.account(state,a==='account'?'bgm':'tmdb');break;
 case 'connect':{
   let token=val('token').trim().replace(/^Bearer\s+/i,'');$('#token').value='';
   if(value==='tmdb'&&/^[a-f0-9]{32}$/i.test(token))throw new Error('这看起来是较短的 API Key。请复制 TMDB 页面上较长的 API Read Access Token。');
   await change('credential',{provider:value,token},'令牌已验证并加密保存。');
   if(value==='bgm')await suggestBangumi();
   break;
 }
 case 'disconnect':await change('disconnect',{provider:value},'已清除本机对应凭据。');break;
 case 'enableBangumi':await change('settings',{bangumiSync:true},'已开启自动同步。已有收藏不会批量上传。');break;
 case 'syncBangumi':await syncNow();break;
 case 'importAsk':confirm('从 Bangumi 读取全部动漫收藏？已关联的作品会跳过，其他收藏将加入本地片库。','importCollection','导入收藏');break;
 case 'importCollection':{
   close();const added=await runJob('import',{},'导入收藏');await load();notice('已从 Bangumi 添加 '+added+' 部作品。');
   if(added&&state.db.settings.fetchMetadata&&!job){
    const result=await runJob('fillGaps',{},'补全资料');
    if(result.updated||result.messages.length)await load();
    if(result.messages.length)notice(result.messages.join(' '),6500);
   }
   break;
 }
 }
}
document.addEventListener('click',async event=>{
 const el=event.target.closest('[data-act],[data-open],[data-go]');
 if(!el||el.disabled||!state.db||el.dataset.busy)return;
 el.closest('.flyout')?.hidePopover();
 if(el.dataset.go){go(el.dataset.go);return}
 if(el.dataset.open){go('detail',el.dataset.open,'',el);return}
 if(el.id==='back'){back();return}
 el.dataset.busy='1';
 const wait=setTimeout(()=>{if(el.isConnected){el.disabled=true;el.classList.add('waiting')}},180);
 try{await handle(el)}
 catch(e){error(e)}
 finally{clearTimeout(wait);if(el.isConnected){el.disabled=false;el.classList.remove('waiting');delete el.dataset.busy}}
});
// Keep the focused switch mounted throughout its animation. Serialize rapid changes
// so the last selection also wins when the SQLite writer is busy.
function setSpoilerGuard(input){
 const spoilerGuard=input.checked;
 if(spoilerGuard)releaseWarmup();
 state.revealed=null;
 state.db.settings.spoilerGuard=spoilerGuard;
 input.closest('label').querySelector('.spoiler-state').textContent=spoilerGuard?'已开启':'已关闭';
 return spoilerWrites.select(spoilerGuard);
}
function setScoreLimit(input){
 state.db.settings.filterPremiereScores=input.checked;
 if(state.route==='premieres'&&state.premieres.order==='score'){
  closePremiereMenu();
  changeSection(refreshMonthRows);
 }
 return scoreWrites.select(input.checked);
}
document.addEventListener('change',async e=>{
 const t=e.target;
 try{
   if(t.id==='autoUpdate'){
    try{await updateAction('automatic',t.checked)}
    finally{t.checked=state.appUpdate.enabled}
    return;
   }
   if(t.id==='annualYear'){const year=Number(t.value);changeSection(()=>{state.year=year;state.month=0;state.statsDay='';render(0)})}
   else if(t.id==='monthYear')selectPeriod(Number(t.value),state.premieres.month);
   else if(t.id==='monthFilter')refineMonth('filter',t.value);
   else if(t.id==='monthOrder')refineMonth('order',t.value);
   else if(t.dataset.watchId&&statusRoute(state.route)){
    const w=state.db.works.find(w=>w.id===t.dataset.watchId),status=Number(t.value);
    if(!w||w.status===status||!statuses[status])return;
    t.disabled=true;
    try{await change('status',{id:w.id,status},statusMessage(w,status),false)}
    finally{if(t.isConnected)t.disabled=false}
   }
   else if(t.id==='status')await change('status',{id:work().id,status:Number(t.value)},statusMessage(work(),Number(t.value)));
  else if(t.id==='subtitle')await change('selectSub',{id:work().id,file:file().id,index:Number(t.value)},'下次播放将使用所选字幕。');
  else if(t.id==='provider'){searchVersion++;$('#results').innerHTML='';if(t.value==='local')await searchOnline()}
  else if(t.dataset.pref){
   if(t.dataset.pref==='colorMode'){state.db.settings.colorMode=t.value;await colorWrites.select(t.value);return}
   if(t.dataset.pref==='filterPremiereScores'){await setScoreLimit(t);return}
   if(t.dataset.pref==='spoilerGuard'){await setSpoilerGuard(t);return}
   await change('settings',{[t.dataset.pref]:t.type==='checkbox'?t.checked:t.value});
   if(['motion','autoRotate','showSpotlight'].includes(t.dataset.pref))delete state.slidePaused;
   if(t.dataset.pref==='bangumiSync')notice(t.checked?'已开启自动同步。新动漫和之后的状态更改会同步到 Bangumi。':'已关闭自动同步。未发送的更改已保留在本机。');
   if(t.dataset.pref==='bangumiPrivate')notice(t.checked?'之后提交的收藏仅自己可见。':'新收藏默认公开，已有收藏保留原可见性。');
   if(t.dataset.pref==='hardwareAcceleration')notice(state.graphics?.useGpu===t.checked?'已恢复当前渲染设置。':'重启 ATF 后生效。');
  }
 }catch(err){error(err);await load()}
});
document.addEventListener('load',({target})=>{
 if(target instanceof HTMLImageElement&&target.matches('img.preview-hi,.preview-art .poster:only-child>img'))showPreviewPoster(target);
},true);
document.addEventListener('error',({target})=>{
 if(target instanceof HTMLImageElement&&target.dataset.original){
  const original=target.dataset.original;delete target.dataset.original;
  target.src=original;return;
 }
 if(target instanceof HTMLImageElement){target.hidden=true;if(target.closest('.detail-art'))target.closest('.detail-art').classList.add('no-back')}
},true);
function statusMessage(w,status){
 if(status===0)return '已设为无状态，保留本地资料和进度。'+(w.bangumiId?'已有 Bangumi 收藏不变。':'');
 return '《'+w.title+'》已移至「'+statuses[status]+'」。';
}
document.addEventListener('contextmenu',ev=>{
 const premiere=ev.target.closest('.month-card[data-subject]')||ev.target.closest('.search-result')?.querySelector('.month-card');
 if(premiere&&view.contains(premiere)){
  ev.preventDefault();
  if(!state.db||modal.open||premiere.disabled||ev.pointerType==='touch')return;
  showPremiereMenu(premiere,ev);
  return;
 }
 const card=ev.target.closest('[data-open]');
 if(card){ev.preventDefault();go('detail',card.dataset.open,'',card,{instant:true});dlg.more(work(),state)}
});
document.addEventListener('dblclick',ev=>{
 const b=ev.target.closest('.episode');
 if(b&&!b.classList.contains('missing'))document.querySelector('.file-intro [data-act="play"]')?.click();
});
view.addEventListener('input',e=>{
 if(e.target.id==='monthTerm')refineMonth('term',e.target.value);
 if(e.target.id==='wallScale'){
  state.wallSize=e.target.valueAsNumber;
  $('.wall-grid')?.style.setProperty('--size',state.wallSize+'px');
 }
});
function queueSearch(e){
 clearTimeout(searchTimer);
 if(e.isComposing)return;
 if(state.route==='search'&&val('search').trim()!==state.search)searches.cancel();
 const online=state.route==='search'&&state.lookup?.source==='bgm';
 searchTimer=setTimeout(()=>submitSearch(),online?380:160);
}
$('#search').addEventListener('compositionstart',()=>clearTimeout(searchTimer));
$('#search').addEventListener('compositionend',queueSearch);
$('#search').addEventListener('input',queueSearch);
document.addEventListener('keydown',e=>{
 // The first Escape belongs to an expanded picker, including inside a dialog.
 if(e.key==='Escape'&&e.target.closest?.('select:is(:open)'))return;
 if(modal.open){
  if(e.key==='Escape'){
   const cancel=modal.querySelector('.review-decision:not([hidden]) [data-act=cancelReviewAction]');
   if(cancel){e.preventDefault();cancel.click()}
  }
  if(e.key==='Enter'&&e.target.matches('input[type="text"],input[type="password"]')){
   const name={match:'searchOnline',wish:'create',credential:'connect',edit:'saveEdit'}[modal.dataset.name];
   if(name){e.preventDefault();modal.querySelector('[data-act="'+name+'"]')?.click()}
  }
  return;
 }
 if($('#seriesCard').open)return;
 if(e.target.matches?.('.activity button')&&!e.altKey&&!e.ctrlKey&&['ArrowLeft','ArrowRight','ArrowDown','ArrowUp','Home','End'].includes(e.key)){
  e.preventDefault();
  const days=[...document.querySelectorAll('.activity button')],index=days.indexOf(e.target);
  const step=e.key==='Home'?-days.length:e.key==='End'?days.length:['ArrowLeft','ArrowUp'].includes(e.key)?-1:1;
  const next=days[Math.max(0,Math.min(days.length-1,index+step))];
  e.target.tabIndex=-1;next.tabIndex=0;next.focus();return;
 }
 if(e.isComposing||e.keyCode===229)return;
 if(e.ctrlKey&&e.key.toLowerCase()==='k'){e.preventDefault();openSearch();return}
 if(e.key==='Enter'&&e.target.id==='search'){e.preventDefault();submitSearch(undefined,true);return}
 if(e.key==='Escape'&&document.querySelector(':popover-open'))return;
 if(e.key==='Escape'&&e.target.id==='monthTerm'&&e.target.value){
  e.preventDefault();e.target.value='';refineMonth('term','');return;
 }
 if(e.key==='Escape'&&!$('.search').hidden){e.preventDefault();endSearch();return}
 if(e.key==='Escape'&&state.route==='wall'&&state.immersive){e.preventDefault();state.immersive=false;render();return}
 if(e.key==='Escape'&&(state.route!=='home'||trail.past.length)){e.preventDefault();back()}
 if(e.key==='F5'){e.preventDefault();$('#sync').click()}
});
modal.addEventListener('close',()=>{const field=modal.querySelector('#token');if(field&&!modal.open)field.value=''});
modal.addEventListener('click',ev=>{
 if(ev.target!==modal)return;
 const r=modal.getBoundingClientRect();
 if(ev.clientX<r.left||ev.clientY<r.top||ev.clientX>r.right||ev.clientY>r.bottom)close();
});
$('#back').innerHTML=i('back');
$('#lens').innerHTML=i('search');
$('#sync').innerHTML=i('sync')+'重新扫描';
$('#find').innerHTML=i('search')+'搜索';
$('#menu').innerHTML=i('more');
$('#endSearch').innerHTML=i('close');
$('#newWish').innerHTML=i('wish')+'添加待看';
$('#allWorks').innerHTML=i('grid')+'全部作品';
$('#openWall').innerHTML=i('wall')+'本地海报墙';
$('#openAnnual').innerHTML=i('chart')+'年度观影统计';
$('#add').innerHTML=i('plus')+'添加本地视频';
try{
 await load(0);
 document.documentElement.dataset.ready='true';
 updateAction('status').catch(error);
 primeDetailPaint(state,detail);
 primeDetailText(view,state,detail);
 releaseWarmup=warmInterface(view,state);
 askFinished();
 if(state.db.settings.autoBackup)request('backup',{automatic:true}).then(r=>{
   if(r)state.db.settings.lastBackup=r.created;
 }).catch(e=>notice('自动备份未完成。'+e.message,7000));
 await scan(true);
}catch(e){if(!state.db)view.innerHTML=`<div class="empty"><h2>无法打开片库</h2><p>${esc(e.message)}</p></div>`;else error(e)}
