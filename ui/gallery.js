import {$,i,esc,act,ico,opts,pics,providers,showTitle,photo} from './views.js';
import {modal,dialog,failDialog} from './dialogs.js';
import {request} from './bridge.js';
import {artProvider,chooseImages,imageLanguages,variedSizes,checkable,galleryQuality,available,qualityLabel,scopeLabel,fillOrder} from './artwork-options.js';

// The gallery never re-matches a work. The host accepts only an opaque ticket and an index.
let session;
const live=g=>g===session&&modal.open&&modal.dataset.name==='gallery';
const artName=k=>({local:'本地',tmdb:'TMDB',tmdbMovie:'TMDB',tmdbTv:'TMDB',bgm:'Bangumi',maze:'TVmaze',kitsu:'Kitsu'})[k]||k;
const hint=p=>{
 const w=p.quality?.width||p.width,h=p.quality?.height||p.height;
 return [qualityLabel(p),artName(p.source),scopeLabel(p),p.caption,p.language?.toUpperCase(),w&&h?w+' × '+h:''].filter(Boolean).join(' · ');
};
const matching=(g,role=g.role,stills=g.stills)=>[...g.images.values()].filter(p=>p.role===role&&p.still===(role==='backdrop'&&stills));
const fromSource=(g,items)=>items.filter(p=>g.filter==='entry'?p.scope==='entry':!g.filter||artName(p.source)===g.filter);
const browse=g=>galleryQuality(chooseImages(fromSource(g,matching(g)),g.language,g.hd),g.clean).shown;
const relevant=g=>browse(g).filter(p=>available(p,g.clean));
function clearFilters(g){g.filter='';g.language='';g.hd=false;g.page=1}
const seasonSource=t=>t.source==='maze'||t.source==='tmdbTv';
const usable=(g,t)=>!t.source.startsWith('tmdb')||g.s.tmdb;
const key=t=>t.source+'/'+t.sourceId+'/'+t.season;
function stop(){
 const cur=session;
 session=null;
 if(cur){
  for(const task of cur.requests)task.cancel();
  cancelChecks(cur);
 }
}
modal.addEventListener('close',()=>{if(!modal.open)stop()});
export function openGallery(w,s,role='backdrop',onFilled){
 stop();
 const pref=artProvider(w,role,s.tmdb,s.db.settings.kitsuArtwork);
 const services=w.kind==='movie'?{tmdbMovie:'TMDB 电影'}:{maze:'TVmaze',...(w.kind==='anime'?{kitsu:'Kitsu',bgm:'Bangumi'}:{}),tmdbTv:'TMDB 剧集',tmdbMovie:'TMDB 电影'};
 const g=session={w,s,onFilled,role:pics[role]?role:'backdrop',images:new Map(),sources:[],notes:new Set(),
   clean:s.db.settings.filterSoftBackdrops!==false,checks:new Map(),fillPages:[],stillNotes:new Set(),
   filter:'',language:'',hd:false,stills:false,requests:new Set(),fetched:new Set(),page:1,candidates:[],searched:'',bound:[],showLinks:false,resolving:null,selection:null,epoch:0,seq:0};
 const searchTitle=w.kind==='anime'&&/^[\x20-\x7e]+$/.test(w.original)&&w.original?w.original:w.title;
 dialog('更换图片 · '+showTitle(w),`<div class="art-search">
   <select id="artProvider" aria-label="图片来源">${opts(services,pref)}</select>
   <input id="artQuery" type="text" autocomplete="off" maxlength="250" aria-label="搜索作品图片" placeholder="片名、作品编号或链接" value="${esc(searchTitle)}">
   ${act('artFind','搜索图片','secondary','search')}
   ${act('artLinks','跨站匹配','secondary','link','aria-controls="artLinks" aria-expanded="false"')}</div>
   <div id="artLinks" hidden></div>
   <div id="artCandidates" hidden></div>
   <div class="art-tabs"></div><div class="image-tools"></div>
   <div id="artNotice" aria-live="polite"></div><div id="pictureList"></div>
   <div id="imagePager"></div><div id="imagePreview" hidden></div>`,
   act('pickImage','本地图片','secondary','folder',`data-role="${g.role}"`)+act('choosePicture','恢复默认','light','sync',`data-index="-1" data-role="${g.role}"`)+
   `<div class="spacer"></div>${act('gallerySettings','图片来源设置','link','appearance')}${act('close','完成','secondary')}`,
   'picture-dialog','gallery');
 $('#artProvider').addEventListener('change',()=>g.changedProvider=true);
 drawLinks(g);render(g);
 fetchPage(g,{source:'library',sourceId:0,season:w.season},false,true);
}
function report(g,message){if(message)g.notes.add(message)}
function status(g){
 if(!live(g))return;
 const c=$('#artNotice');
 const messages=[...g.notes,...(g.stills?g.stillNotes:[]),...(!g.searched&&!g.showLinks&&!matching(g).length&&!g.requests.size?g.matchNotes||[]:[])].map(esc).join('　');
 c.innerHTML=(g.requests.size?`<span class="row"><span class="spin"></span> ${g.resolving?'正在跨站匹配':'加载图集'}</span>`:'')+`<span>${messages}</span>`;
 c.hidden=!messages&&!g.requests.size;
}
function addPage(g,page,stills){
 for(const [index,p] of page.images.entries()){
  const name=p.role+'/'+(p.still?'still/':'')+p.identity;
  const known=g.images.get(name);
  if(known){
    if(p.width*p.height>(known.width||0)*(known.height||0)){known.width=p.width;known.height=p.height}
    if(!known.language&&p.language)known.language=p.language;
    if(known.source==='local'&&p.source!=='local')known.source=p.source;
    if(!known.scope||p.scope==='entry')known.scope=p.scope;
    if(!known.caption)known.caption=p.caption;
    // The gallery endpoint has original-resolution files. Prefer them over display-sized metadata.
    if(p.original&&!known.original||p.url===known.url){
      known.quality=p.quality??(p.url===known.url?known.quality:null);
      known.original=p.original||known.original;
      known.ticket=page.ticket;known.index=index;known.url=p.url;known.preview=p.preview;
    }
    if(p.current)known.current=true;
    continue;
  }
  g.images.set(name,{...p,uid:++g.seq,ticket:page.ticket,index});
 }
 for(const note of page.notes)if(stills)g.stillNotes.add(note);else report(g,note);
}
function fillWhenReady(g){
 if(!live(g)||g.searched||g.filled||g.requests.size||!g.fillPages.length)return;
 const epoch=g.epoch;
 const pages=fillOrder(g.fillPages.splice(0));
 g.autofill=(g.autofill||Promise.resolve()).then(async()=>{
  for(const page of pages){
   if(!live(g)||g.filled||g.epoch!==epoch)return;
   const identity=await request('fillBackdrop',{id:g.w.id,ticket:page.ticket}).catch(()=>null);
   if(!identity)continue;
   g.filled=true;
   for(const p of g.images.values())if(p.role==='backdrop')p.current=p.identity===identity;
   if(live(g)&&g.epoch===epoch)render(g);
   await g.onFilled?.();
   return;
  }
 }).catch(()=>{}); // Best effort, the manual choices remain available.
}
async function fetchPage(g,t,stills=false,initial=false){
 if(!live(g)||!usable(g,t))return;
 const requestKey=key(t)+'/'+stills;
 if(g.fetched.has(requestKey))return;
 g.fetched.add(requestKey);
 const epoch=g.epoch;
 const task=request('artwork',{id:g.w.id,...t,stills});
 g.requests.add(task);status(g);
 try{
  const page=await task;
  if(!live(g)||epoch!==g.epoch)return;
  addPage(g,page,stills);
  const wide=page.images.find(checkable);
  const shared=wide?.source==='kitsu'&&wide.scope==='entry'&&!g.w.approvedBackdrop&&
   g.w.pictures.some(p=>p.url===g.w.backdrop&&['tmdbTv','maze'].includes(p.source));
  if(!initial&&wide&&!g.searched&&(!g.w.backdrop||shared)&&g.s.db.settings.fetchMetadata&&
     !g.w.locked.some(k=>k==='backdrop'||k==='all'))g.fillPages.push({scope:wide.scope,ticket:page.ticket});
  if(initial){
   g.sources=g.bound=page.sources;
   drawLinks(g);
   if(g.s.db.settings.fetchMetadata)loadSources(g);
  }
 }catch(e){
   if(live(g)&&epoch===g.epoch){report(g,e.message);g.fetched.delete(requestKey)}
 }finally{
   g.requests.delete(task);
  if(live(g)&&epoch===g.epoch){render(g);fillWhenReady(g)}
 }
}
function loadSources(g){
 for(const t of g.sources){
  if(!usable(g,t)||['bgm','kitsu'].includes(t.source)&&g.role==='logo'||t.source==='kitsu'&&!g.searched&&!g.s.db.settings.kitsuArtwork)continue;
  if(g.stills&&!seasonSource(t))continue;
  fetchPage(g,t,g.stills);
 }
}
function cancelChecks(g,keep=[]){
 for(const [p,job] of g.checks)if(!keep.includes(p)||p.url!==job.url||p.quality){
  g.checks.delete(p);job.task.cancel();
 }
}
function checkImage(g,p){
 const current=g.checks.get(p);
 if(current&&current.url===p.url)return current.done;
 current?.task.cancel();
 const task=request('backdropQuality',{id:g.w.id,ticket:p.ticket,index:p.index});
 const job={url:p.url,task};g.checks.set(p,job);
 job.done=task.catch(()=>null).then(result=>{
  if(!live(g)||g.checks.get(p)!==job)return;
  g.checks.delete(p);
  if(job.url===p.url)p.quality=result??{state:'unknown'};
  if(!g.selection&&!g.redraw)g.redraw=requestAnimationFrame(()=>{g.redraw=0;render(g)});
 });
 return job.done;
}
function inspectPage(g,rows){
 cancelChecks(g,rows);
 for(const p of rows){
  if(g.checks.size>=2)break;
  if(!checkable(p)||p.quality||g.checks.has(p))continue;
  checkImage(g,p);
 }
}
function card(p,clean){
 if(!available(p,clean)){
  const failed=p.quality?.state==='unknown';
  return `<div class="picture-option checking"><figure>${failed?'未能读取原图':'检测清晰度…'}</figure><small class="trim">${esc(hint(p))}</small></div>`;
 }
 return `<button data-act="preview" class="picture-option ${p.current?'is-current':''}" data-value="${p.uid}" title="${esc(hint(p))}">
 <figure><span>无法加载预览</span>${photo(p.preview,'eager')}${p.current?`<b>${i('tick')} 使用中</b>`:''}</figure><small class="trim">${esc(hint(p))}</small></button>`;
}
// Keep already decoded images and keyboard focus while other checks finish.
function drawCards(container,rows,clean){
 const keep=new Map([...container.children].map(node=>[node.dataset.value,node]));
 const nodes=rows.map(p=>{
  const previous=keep.get(String(p.uid)),html=card(p,clean);
  if(previous?.cardHTML===html)return previous;
  const box=document.createElement('template');
  box.innerHTML=html;
  const node=box.content.firstElementChild;
  node.dataset.value=String(p.uid);node.cardHTML=html;
  return node;
 });
 for(const node of [...container.children])if(!nodes.includes(node))node.remove();
 nodes.forEach((node,i)=>{
  if(node!==container.children[i])container.insertBefore(node,container.children[i]||null);
 });
}
function render(g,animate=false){
 if(!live(g))return;
 status(g);if(g.selection)return;
 const pageSize=g.role==='poster'?15:9;
 const options=matching(g);
 const bySource=fromSource(g,options),large=bySource.length>pageSize&&!g.stills;
 const languages=large?imageLanguages(bySource):[];
 if(g.language&&!languages.some(([code])=>code===g.language))g.language='';
 const canSort=large&&variedSizes(bySource);
 if(!canSort)g.hd=false;
 const quality=g.role==='backdrop'&&!g.stills;
 const entryFilter=quality&&!g.searched&&g.w.kind==='anime'&&options.some(p=>p.scope==='series');
 const {shown:filtered,hidden,soft,pending,failed}=galleryQuality(chooseImages(bySource,g.language,g.hd),g.clean);
 const focused=document.activeElement;
 const small=hidden.filter(p=>p.quality?.state==='small').length;
 const counts=[(pending?'已通过 ':'')+(filtered.length-pending-failed)+' 张',soft?'已过滤 '+soft+' 张':'',
   small?'尺寸较小 '+small+' 张':'',hidden.length>soft+small?'未判定 '+(hidden.length-soft-small)+' 张':'',pending?'待检测 '+pending+' 张（按页）':'',
   failed?'读取失败 '+failed+' 张':'',hidden.some(p=>p.current)?'当前横图已隐藏':''].filter(Boolean).join(' · ');
 const pages=Math.max(1,Math.ceil(filtered.length/pageSize));g.page=Math.min(Math.max(1,g.page),pages);
 const labels=Object.fromEntries(options.map(p=>[artName(p.source),artName(p.source)]));
 const offerBgm=g.w.kind==='anime'&&g.role!=='logo'&&!g.stills&&(!g.searched||g.sources.some(t=>t.source==='bgm'));
 const visual=matching(g,'poster').find(p=>p.source==='bgm'&&p.width&&p.height);
 if(offerBgm)labels.Bangumi='Bangumi';
 const buttons=['backdrop','poster','logo'].map(r=>{
  const n=galleryQuality(matching(g,r,false),g.clean).shown.length,active=!g.stills&&g.role===r;
  return act('artTab',pics[r]+(n?' '+n:''),active?'active':'','',`data-role="${r}" aria-pressed="${active}"`);
 }).join('');
 const stills=g.stills||g.sources.some(t=>usable(g,t)&&seasonSource(t))?
  act('stills','分集剧照',g.stills?'active':'','',`aria-pressed="${g.stills}" title="单独查看分集画面，可能含剧情信息"`):'';
 const tabs=`<div class="segment" role="group" aria-label="图片类型">${buttons}${stills}</div>
 <div class="spacer"></div><div class="art-filters">
  ${offerBgm||Object.keys(labels).length>1?`<select id="artFilter" aria-label="筛选来源">${opts({'':'全部来源',...(entryFilter?{entry:'仅本条目'}:{}),...labels},g.filter)}</select>`:''}
 ${languages.length?`<select id="artLanguage" aria-label="图片语言" title="按来源的语言标签筛选。未标语言的图片也可能有文字。">${opts({'':'全部语言',...Object.fromEntries(languages)},g.language)}</select>`:''}
 ${canSort?`<label title="按原图像素总数从高到低排列"><input type="checkbox" id="artHD" ${g.hd?'checked':''}>高清优先</label>`:''}
 </div>`;
 if(tabs!==g.tabs){$('.art-tabs').innerHTML=tabs;g.tabs=tabs}
 const bind=g.searched&&!primary(g.w,g.sources[0])&&!g.w.locked.includes('all');
 const linked=bind&&g.w.artLinks?.some(x=>key(x.target)===key(g.sources[0])&&x.manual);
 const tools=`<b class="trim">${esc(g.searched||g.w.title)}${g.stills?' · 分集剧照':''}</b><small id="qualityCount"></small><div class="spacer"></div>
 ${quality?`<label title="仅显示通过原图检测的横图。取消勾选可临时查看全部，已选图片不变。"><input id="artQuality" type="checkbox" ${g.clean?'checked':''}>过滤模糊横图</label>`:''}
 ${pages>4?`<select id="artPage" aria-label="切换图片页码" title="跳转到指定页">${opts(Object.fromEntries(Array.from({length:pages},(_,i)=>[i+1,(i+1)+' / '+pages])),g.page)}</select>`:''}${bind?linked?'<small>已锁定</small>':act('linkArt','锁定此条目','secondary','link','title="保存这个平台的编号，保留主资料和收藏进度"'):''}${g.searched?act('artOriginal','返回原图集','link','back'):''}${ico('artRefresh','重新获取图集','sync')}`;
 if(tools!==g.tools){$('.image-tools').innerHTML=tools;g.tools=tools}
 $('#qualityCount').textContent=counts;
 const rows=filtered.slice((g.page-1)*pageSize,g.page*pageSize);
 const stillOption=g.role==='backdrop'&&!g.stills&&g.sources.some(t=>usable(g,t)&&seasonSource(t));
 const bgmOnly=g.filter==='Bangumi'||g.searched&&g.sources[0]?.source==='bgm';
 const otherBackdrops=bgmOnly&&!g.searched&&g.role==='backdrop'&&options.some(p=>p.source!=='bgm');
 const narrow=bgmOnly&&g.role==='backdrop'&&visual&&visual.width/visual.height<1.28;
 const guidance=hidden.length?'暂时没有通过检测的横图，取消勾选「过滤模糊横图」可查看全部。':narrow?`这张 Bangumi 主图为 ${visual.width} × ${visual.height}，不适合作为横图。`:
   g.requests.size?'正在获取图片…':g.filter==='entry'?'没有匹配本条目的横图，可以切回全部来源或查看分集剧照。':bgmOnly?'暂无可用的 Bangumi '+pics[g.role]+'，可在上方按片名、条目编号或链接搜索。':
   g.stills?'这个季度没有分集剧照':stillOption?'还没有可用的横图，可以查看分集剧照。':'没有找到合适的'+pics[g.role]+'，可以换个片名搜索或选择本地图片。';
 $('#pictureList').className='picture-grid role-'+g.role+(animate?' interactive-change':'');
 const guarded=g.s.db.settings.spoilerGuard&&g.w.status!==2&&g.role==='backdrop'&&!g.revealed;
 const sample=narrow&&!guarded&&visual.width<visual.height?photo(visual.preview,'art-portrait-sample'):'';
 inspectPage(g,quality&&g.clean&&!guarded?rows:[]);
 if(!guarded&&rows.length)drawCards($('#pictureList'),rows,g.clean);
 else $('#pictureList').innerHTML=guarded&&rows.length?`<div class="art-empty">${i('shield')}<span>防剧透已开启，${g.stills?'分集剧照':'横图'}可能包含未看的剧情。</span>${act('revealArt','本次显示图片','secondary')}</div>`:
 `<div class="art-empty">${sample||i('wall')}<span>${guidance}</span>
 <div class="row wrap art-alternatives">
 ${bgmOnly&&g.role==='backdrop'&&matching(g,'poster').some(p=>p.source==='bgm')?act('artTab','查看 Bangumi 封面','secondary','wall','data-role="poster" data-source="Bangumi"'):!g.s.tmdb&&!bgmOnly?act('gallerySettings','在设置中连接 TMDB','link','link'):''}
 ${otherBackdrops?act('artTab','查看其他来源的横图','link','arrow','data-role="backdrop"'):''}</div></div>`;
 const pager=$('#imagePager');pager.hidden=pages<=1;
 pager.innerHTML=ico('artPrev','上一页','arrow',g.page===1?'disabled':'')+`<span>${g.page} / ${pages}</span>`+ico('artNext','下一页','arrow',g.page===pages?'disabled':'');
 for(const node of modal.querySelectorAll('[data-act=pickImage],[data-act=choosePicture]'))node.dataset.role=g.role;
 if(focused&&!focused.isConnected){
  const next=focused.id?document.getElementById(focused.id):focused.dataset.act==='preview'?modal.querySelector('[data-act=preview][data-value="'+focused.dataset.value+'"]'):null;
  next?.focus({preventScroll:true});
 }
}
function applyCrop(g,crop){
 if(!g.selection||g.selection.role!=='backdrop')return;
 const frame=$('.large-image');
 if(!frame)return;
 g.crop=crop;
 $('#positionControls').hidden=!crop;
 frame.classList.toggle('home-crop',crop);
 $('#framing [data-act=artFull]').classList.toggle('active',!crop);
 $('#framing [data-act=artCrop]').classList.toggle('active',crop);
 frame.style.width='';frame.style.height='';
 const img=frame.querySelector('img');
 img.style.objectPosition='50% '+(crop?g.focus:50)+'%';
 if(!crop)return;
 const edge=parseFloat(getComputedStyle(document.querySelector('.detail-main')).paddingLeft);
 const ratio=($('#view').clientWidth-2*edge)/Math.min(492,Math.max(222,Math.min(innerWidth*.29,innerHeight*.44)));
 const height=Math.min(frame.parentElement.clientHeight,frame.clientWidth/ratio);
 frame.style.width=Math.floor(height*ratio)+'px';frame.style.height=Math.floor(height)+'px';
}
window.addEventListener('resize',()=>{if(session?.crop&&live(session))applyCrop(session,true)});
modal.addEventListener('input',e=>{
 if(e.target.id==='artFocus'&&session?.crop){
  session.focus=Number(e.target.value);
  $('.large-image img').style.objectPosition='50% '+session.focus+'%';
 }
});

async function stepPreview(g,dir){
 const selected=g.selection;
 if(!selected||g.stepping)return;
 const list=browse(g),pos=list.indexOf(selected);
 if(pos<0)return;
 const step=g.stepping={};
 const counter=$('#previewCount');
 try{
  for(let i=pos+dir;list[i];i+=dir){
   const p=list[i];
   if(g.clean&&checkable(p)&&!p.quality){
    counter.textContent='检测清晰度…';
    await checkImage(g,p);
    if(!live(g)||g.stepping!==step||g.selection!==selected)return;
    if(p.quality?.state==='unknown'){counter.textContent='未能读取原图';return}
   }
   if(available(p,g.clean))return preview(g,p);
  }
  counter.textContent=dir>0?'已是最后一张':'已是第一张';
 }finally{if(g.stepping===step)g.stepping=null}
}
function preview(g,p){
 if(!p||!available(p,g.clean))return;
 g.selection=p;
 g.crop=false;
 g.focus=p.current?Math.max(0,Math.min(100,Number(g.w.focus??50))):50;
 const adjust=p.role==='backdrop'?`<div id="framing" class="segment">${act('artFull','原图','active')}${act('artCrop','主页效果','')}</div>`:'';
 const slider=`<div id="positionControls" hidden><label for="artFocus">上</label>
  <input type="range" aria-label="横图的上下位置" min="0" max="100" value="${g.focus}" id="artFocus"><label for="artFocus">下</label>
  ${act('centerFocus','居中','link')}</div>`;
 const list=browse(g),pos=list.indexOf(p);
 const box=$('#imagePreview');box.hidden=false;
 modal.querySelector('.dialog-error').hidden=true;
 box.innerHTML=`<div class="preview-head">${act('artBack','返回图集','light','back')}${adjust}<span class="spacer"></span><span id="previewCount">${pos+1} / ${list.length}</span></div>
 <div class="preview-stage">${ico('previewPrev','上一张','arrow',pos<=0?'disabled':'')}<div class="large-image"><span class="spin"></span>${photo(p.url,'eager')}<b class="sample-title">${esc(showTitle(g.w))}</b></div>${ico('previewNext','下一张','arrow',pos>=list.length-1?'disabled':'')}</div>
 ${slider}<div class="preview-foot"><div class="spacer"><b>${esc(hint(p))}</b><small id="resolution"></small></div>
 ${act('applyArtwork','用作'+pics[p.role],'primary','tick','disabled')}</div>`;
 modal.classList.add('previewing');
 const img=box.querySelector('img'),apply=box.querySelector('[data-act=applyArtwork]');
 const inspect=()=>{
  if(!live(g)||g.selection!==p||!img.complete)return;
  const w=img.naturalWidth,h=img.naturalHeight;
  const ok=w>0&&h>0;
  const landscape=p.role!=='backdrop'||w/h>=1.28;
  box.querySelector('.spin')?.remove();
  $('#resolution').textContent=ok?(!p.width&&!p.quality?.width?w+' × '+h+'　':'')+(landscape?'使用后锁定此图，其他资料可继续更新。':'这张图片过窄，不适合作为横图。'):'原图未加载成功，可返回重试。';
  apply.disabled=!ok||!landscape;
 };
 img?.addEventListener('load',inspect);img?.addEventListener('error',inspect);if(img)inspect();
}
function back(g){
 const pos=browse(g).indexOf(g.selection);
 if(pos>=0)g.page=1+Math.floor(pos/(g.role==='poster'?15:9));
 g.stepping=null;
 g.crop=false;g.selection=null;$('#imagePreview').hidden=true;$('#imagePreview').replaceChildren();modal.classList.remove('previewing');
 render(g,true);
}
function reset(g){
 g.epoch++;g.lookup=null;g.resolving=null;
 cancelChecks(g);
 for(const task of g.requests)task.cancel();
 g.requests.clear();g.fetched.clear();g.notes.clear();g.stillNotes.clear();g.fillPages=[];g.stills=false;clearFilters(g);
}

const family=source=>source.startsWith('tmdb')?'tmdb':source;
const primary=(w,t)=>w.sourceId&&family(w.source)===family(t.source)||w.bangumiId&&t.source==='bgm';
function drawLinks(g){
 const panel=$('#artLinks'),button=$('[data-act=artLinks]');
 const links=g.w.artLinks||[],targets=g.bound||[];
 const extra=(g.suggestions||[]).length;
 button.setAttribute('aria-expanded',String(g.showLinks));
 button.innerHTML=i('link')+'跨站匹配'+(extra?`<span class="chip">${extra} 待确认</span>`:'');
 panel.hidden=!g.showLinks;
 if(panel.hidden)return;
 const rows=targets.map((src,n)=>{
  const main=primary(g.w,src);
  const link=links.find(l=>key(l.target)===key(src));
  const label=main?'主资料':link?.manual?'手动锁定':link?'自动匹配':'编号关联';
  const title=main?showTitle(g.w):link?.title||g.w.title;
  return `<div class="row art-bound">
   <span>${esc(providers[src.source])}　#${Number(src.sourceId)}</span>
   <span class="trim spacer" title="${esc(title)}">${esc(title)}${seasonSource(src)?' · 第 '+Number(src.season)+' 季':''}</span>
   <small>${label}</small>
   ${!main&&!g.w.locked.includes('all')?act('unlinkArt','解除','link','',`data-index="${n}" title="解除图片来源，下次自动匹配时跳过"`):''}
  </div>`;
 }).join('');
 const languages=[...new Set((g.names||[]).map(n=>n.text))].filter(Boolean);
 panel.innerHTML=`<div class="row"><b>已关联来源</b><small class="spacer">仅用于找图和片名搜索，保留原有收藏和进度。</small>
  ${g.resolving?'<small class="row"><span class="spin"></span> 核对片名</small>':act('artResolve','重新匹配','link','sync','title="根据各平台公开片名补全缺少的来源，包括之前解除的来源"')}
  ${ico('artLinks','收起跨站匹配','close')}</div>
  ${rows||'<small>可在上方搜索片名或条目编号，查看图片后再锁定。</small>'}
  ${languages.length?`<details><summary>可用片名 · ${languages.length}</summary><div class="art-aliases">${languages.map(name=>`<button class="chip soft trim" data-act="artAlias" data-value="${esc(name)}" title="用此片名搜索图片">${esc(name)}</button>`).join('')}</div></details>`:''}
  ${extra?`<div class="row"><small>有多个版本或匹配依据不足，请核对作品。</small>${act('artSuggestions','查看候选','link','arrow')}</div>`:''}
  ${g.matchNotes?.length?`<small>${esc(g.matchNotes.join('　'))}</small>`:''}`;
}
function applyLinks(g,data){
 g.bound=data.sources;g.names=data.names;g.matchNotes=data.notes;
 g.suggestions=data.candidates;g.w.artLinks=data.links;g.w.platform=data.platform;
 const current=g.s.db.works.find(w=>w.id===g.w.id);
 if(current&&current.source===g.w.source&&current.sourceId===g.w.sourceId&&current.season===g.w.season){
   current.artLinks=data.links;current.platform=data.platform;
 }
}
async function resolveLinks(g,explicit=false){
 if(!live(g)||g.searched||g.resolving||!explicit&&!g.s.db.settings.fetchMetadata)return;
 const epoch=g.epoch;
 const task=request('artMatch',{id:g.w.id,explicit});
 g.resolving=task;
 g.requests.add(task);status(g);drawLinks(g);
 try{
  const data=await task;
  if(!live(g)||epoch!==g.epoch)return;
  applyLinks(g,data);
  g.sources=data.sources;
  if(!g.changedProvider)$('#artProvider').value=artProvider(g.w,g.role,g.s.tmdb,g.s.db.settings.kitsuArtwork);
  loadSources(g);
 }catch(e){if(live(g)&&epoch===g.epoch)report(g,e.message)}
 finally{
  g.requests.delete(task);
  if(g.resolving===task)g.resolving=null;
  if(live(g)&&epoch===g.epoch){drawLinks(g);render(g);fillWhenReady(g)}
 }
}
async function linkSource(g,t,remove){
 if(!t)return;
 const epoch=g.epoch;
 const task=request('artLink',{id:g.w.id,source:t.source,sourceId:t.sourceId,remove});
 g.requests.add(task);status(g);
 try{
  const data=await task;
  if(!live(g)||epoch!==g.epoch)return;
  reset(g);applyLinks(g,data);
  g.sources=g.bound;g.searched='';g.showLinks=true;g.images.clear();
  $('#artCandidates').hidden=true;
  await fetchPage(g,{source:'library',sourceId:0,season:g.w.season},false,true);
  if(live(g)&&!g.searched){loadSources(g);drawLinks(g);render(g)}
 }catch(e){if(live(g)&&epoch===g.epoch)failDialog(e.message)}
 finally{g.requests.delete(task);status(g)}
}
function showCandidates(g,results){
 const region=$('#artCandidates');
 region.hidden=false;
 const kind=m=>({Animation:'动画',Scripted:'真人剧',Reality:'真人秀',Documentary:'纪录片',TV:'剧集',movie:'剧场版',special:'特别篇'})[m.type]||m.type;
 g.candidates=results;
 region.innerHTML=`<div class="row"><b class="spacer">${results.length?'选择作品查看图片，确认后可锁定来源':'未找到作品，可以尝试原名或编号。'}</b>${ico('closeCandidates','关闭搜索结果','close')}</div>
   <div class="search-results">${results.map((m,n)=>`<button data-act="imageSource" data-source-id="${Number(m.id)}" data-index="${n}" title="${esc(m.original||m.title)}"><span class="trim">${esc(m.title)}</span><small>${esc([providers[m.source],m.premiere||m.year,kind(m)].filter(Boolean).join(' · '))} · #${Number(m.id)}</small>${i('arrow')}</button>`).join('')}</div>`;
}
async function find(g){
 const query=$('#artQuery').value.trim(),provider=$('#artProvider').value;
 if(!query)return failDialog('请输入片名、作品链接或编号。');
 const region=$('#artCandidates');
 region.hidden=false;region.innerHTML='<div class="row"><span class="spin"></span> 正在搜索…</div>';
 const serial=++g.seq;
 g.lookup=serial;
 const task=request('artSearch',{id:g.w.id,source:provider,query});
 g.requests.add(task);
 try{
  const results=await task;
  if(!live(g)||serial!==g.lookup)return;
  const points=m=>(m.id===g.w.sourceId&&m.source===g.w.source||m.source==='maze'&&m.id===g.w.alternateTvId?30:0)
   +(m.year&&m.year===g.w.year?10:0)+(m.type==='Animation'&&g.w.kind==='anime'?6:0);
  results.sort((a,b)=>points(b)-points(a));
  showCandidates(g,results);
 }catch(e){
  if(live(g)&&serial===g.lookup)region.innerHTML=`<div class="row"><span class="spacer">${esc(e.message)}</span>${ico('closeCandidates','关闭搜索结果','close')}</div>`;
 }finally{g.requests.delete(task);status(g)}
}
export async function galleryAction(a,el,change){
 const g=session;if(!g||!live(g))return;
 const {role,value,index}=el.dataset;
 switch(a){
  case 'artTab':g.role=role;clearFilters(g);g.filter=el.dataset.source||'';g.stills=false;if(g.s.db.settings.fetchMetadata||g.searched)loadSources(g);break;
  case 'revealArt':g.revealed=true;break;
  case 'stills':
   if(g.stills)return;
   g.role='backdrop';g.stills=true;g.revealed=false;clearFilters(g);loadSources(g);break;
  case 'artPrev':g.page--;break;
  case 'artNext':g.page++;break;
  case 'preview':return preview(g,relevant(g).find(p=>p.uid===Number(value)));
  case 'previewNext':return stepPreview(g,1);
  case 'previewPrev':return stepPreview(g,-1);
  case 'artBack':return back(g);
  case 'artCrop':return applyCrop(g,true);
  case 'artFull':return applyCrop(g,false);
  case 'centerFocus':g.focus=50;$('#artFocus').value='50';return applyCrop(g,true);
  case 'applyArtwork':
   if(!g.selection||el.disabled)return;
   return change('selectArtwork',{id:g.w.id,role:g.role,ticket:g.selection.ticket,index:g.selection.index,focus:g.role==='backdrop'?g.focus:null},pics[g.role]+'已保存并锁定。');
  case 'artLinks':
    g.showLinks=!g.showLinks;drawLinks(g);status(g);
    if(g.showLinks&&!g.names)return resolveLinks(g);
    return;
  case 'artResolve':
    if(g.searched){reset(g);g.images.clear();g.searched='';g.sources=g.bound}
    return resolveLinks(g,true);
  case 'linkArt':return linkSource(g,g.sources[0],false);
  case 'unlinkArt':return linkSource(g,g.bound[Number(index)],true);
  case 'artSuggestions':g.lookup=null;showCandidates(g,g.suggestions);return;
  case 'artAlias':$('#artQuery').value=value;$('#artQuery').focus();return;
  case 'artFind':return find(g);
  case 'closeCandidates':g.lookup=null;$('#artCandidates').hidden=true;break;
  case 'imageSource':{
    const result=g.candidates[Number(index)];if(!result)return;
    reset(g);$('#artCandidates').hidden=true;g.images.clear();
    g.showLinks=false;drawLinks(g);
    g.searched=result.title;g.sources=[{source:result.source,sourceId:result.id,season:seasonSource(result)?g.w.season:1}];
    if(result.source==='bgm'){
     g.filter='Bangumi';
     if(g.role==='logo')g.role='poster';
    }
    if(result.source==='kitsu'&&(g.role==='logo'||!result.backdrop&&result.poster))g.role='poster';
    loadSources(g);break;
  }
  case 'artRefresh':{
    g.notes.clear();g.stillNotes.clear();g.fetched.clear();
    let retry=false;
    for(const p of matching(g))if(p.quality?.state==='unknown'){p.quality=null;retry=true}
    if(retry)render(g);
    if(!g.sources.some(t=>usable(g,t))&&!g.w.bangumiId)return find(g);
    loadSources(g);break;
  }
  case 'artOriginal':
    reset(g);g.images.clear();g.searched='';g.sources=[];fetchPage(g,{source:'library',sourceId:0,season:g.w.season},false,true);break;
 }
 render(g,true);
 if(['artPrev','artNext','artTab','imageSource','stills'].includes(a))modal.querySelector('.dialog-body').scrollTop=0;
}
modal.addEventListener('change',e=>{
 if(!session||!live(session))return;
 const g=session,{id,value,checked}=e.target;
 if(id==='artFilter'){
  clearFilters(g);g.filter=value;
  if(value==='Bangumi'){
   $('#artProvider').value='bgm';
   const linked=g.sources.find(t=>t.source==='bgm');
   if(linked)fetchPage(g,linked);
   else if(!g.searched&&g.w.bangumiId)fetchPage(g,{source:'bgm',sourceId:g.w.bangumiId,season:g.w.season});
  }
 }
 else if(id==='artLanguage'){g.language=value;g.page=1}
 else if(id==='artHD'){g.hd=checked;g.page=1}
 else if(id==='artQuality'){g.clean=checked;g.page=1}
 else if(id==='artPage')g.page=Number(value);
 else return;
 render(g,true);
 modal.querySelector('.dialog-body').scrollTop=0;
 document.getElementById(id)?.focus({preventScroll:true});
});
modal.addEventListener('keydown',e=>{
 if(!session||!live(session))return;
 if(e.target.id==='artFocus'&&e.key!=='Escape')return;
 if(session.selection&&['Escape','ArrowLeft','ArrowRight'].includes(e.key)){
  e.preventDefault();e.stopPropagation();
  const action={Escape:'artBack',ArrowLeft:'previewPrev',ArrowRight:'previewNext'}[e.key];
  modal.querySelector('[data-act="'+action+'"]')?.click();
 }
 if(e.key==='Enter'&&e.target.id==='artQuery'){e.preventDefault();modal.querySelector('[data-act=artFind]')?.click()}
});
