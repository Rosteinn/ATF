import {displayCopy} from './display-cache.js';
import {icon as i,bangumiTV} from './icons.js';
import {calendarHome,calendarModel} from './calendar.js';
import {hideBackdrop} from './spoilers.js';
import {canResume,timecode} from './viewing.js';
import {sortLibrary,sortSummary,byRecent,byAdded} from './sorting.js';
export {sortLibrary};
export {i};
export const $=s=>document.querySelector(s);
export const esc=s=>String(s??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
export const kinds={anime:'动漫',tv:'电视剧',movie:'电影'}, statuses=['无状态','待看','已看完','正在看','搁置','弃看'];
// Bangumi stores completed as 2 and watching as 3. Only change their order in pickers.
export const statusOptions=selected=>[0,1,3,2,4,5].map(n=>
 `<option value="${n}"${n===selected?' selected':''}>${statuses[n]}</option>`).join('');
export const providers={bgm:'Bangumi',tmdbMovie:'TMDB 电影',tmdbTv:'TMDB 剧集',maze:'TVmaze',kitsu:'Kitsu',local:'离线番剧索引'};
export const pics={backdrop:'横图',poster:'封面',logo:'标题图'};
export const kindIcon=k=>k==='tv'?'drama':k;
export const act=(a,text,cls='secondary',ico='',extra='')=>`<button type="button" class="${cls}" data-act="${a}" ${extra}>${ico?i(ico):''}${text}</button>`;
export const ico=(a,name,icon,extra='')=>act(a,'','icon-btn',icon,`title="${esc(name)}" aria-label="${esc(name)}" ${extra}`);
export const opts=(map,selected)=>Object.entries(map).map(([key,name])=>`<option value="${esc(key)}" ${key==selected?'selected':''}>${esc(name)}</option>`).join('');
// Keep the label plain when closed. Only the picker draws the current-year marker.
export const yearOptions=(years,selected,current)=>years.map(n=>{
 const marker=n===current?` aria-current="date" aria-label="${n} 年，今年"`:'';
 return `<option value="${n}"${n===selected?' selected':''}${marker}>${n} 年</option>`;
}).join('');
export const badge=(text,cls='')=>`<span class="chip ${cls}">${esc(text)}</span>`;
export const noLocalPlay=(cls='primary')=>act('play','无本地资源',cls+' play-unavailable','play','disabled');
export const mirrorDisabled='disabled title="镜像网站仅提供公开资料，请在「设置 → 网络设置」切回 Bangumi 官方网站。"';
export const reviewPaused=(w,s)=>!!s?.db?.settings?.bangumiMirror&&w?.kind==='anime';
export function seriesMount(source,id){
 return ['bgm','tmdbMovie','tmdbTv','maze'].includes(source)&&id?
  '<section class="series-area" aria-label="系列作品" id="series" hidden></section>':'';
}
// The ID belongs to the subject. The account name always comes from the current session.
export function bangumiName(s){
 const p=s.db.settings;
 return s.accounts?.bgm?.saved===false?'':p.bangumiDisplay?.trim()||p.bangumiUser?.trim()||'';
}
export function bangumiIdentity(s,subjectId,withLabel=false){
 const account=bangumiName(s),name=esc(account||'Bangumi');
 const subject=[account&&'Bangumi',subjectId&&'#'+subjectId].filter(Boolean).join(' ');
 return `<span class="bangumi-identity">${bangumiTV}<b class="trim" dir="auto" title="${name}">${account&&withLabel?'用户名：':''}${name}</b>${subject?`<span class="bangumi-subject">${esc(subject)}</span>`:''}</span>`;
}
export const local=w=>w.files.filter(v=>!v.missing);
export const episodeCount=w=>new Set(local(w).map(v=>v.number??v.id)).size;
export const selected=(w,state)=>w.files.find(v=>v.id===state.selected[w.id])||local(w).find(v=>v.id===w.lastVideo&&!v.watched)||local(w).find(v=>!v.watched)||local(w)[0]||w.files[0];
export const count=w=>new Set(w.files.filter(v=>v.watched).map(v=>v.number??v.id)).size;
export const ep=(w,f)=>w.kind==='movie'?'正片':f?.number!=null?'第 '+f.number+' 集':'本地视频';
export const humanBytes=n=>n>1073741824?(n/1073741824).toFixed(2)+' GB':(n/1048576).toFixed(0)+' MB';
export const shortDate=x=>x?new Date(x).toLocaleString('zh-CN',{month:'short',day:'numeric',hour:'2-digit',minute:'2-digit',hour12:false}):'未扫描';
export const source=w=>providers[w.source]||'本地';
export const showTitle=w=>w.title+(w.season>1&&!/(?:[Ss](?:eason)? ?\d+|第.+[季期])/.test(w.title)?' · 第 '+w.season+' 季':'');
export const totalLabel=w=>w.kind!=='movie'&&w.total?(w.provisionalTotal?'已收录 ':'全 ')+w.total+' 集':'';
export const nameWith=w=>[kinds[w.kind],w.year,totalLabel(w)].filter(Boolean).join('  ·  ');
export function photo(url,cls='',pos=50,high=false,thumbnail=false){
 if(!url||!(/^(https:\/\/(art\.atf\.invalid|image\.tmdb\.org|lain\.(?:bangumi|bgm)\.tv|static2?\.tvmaze\.com|media\.kitsu\.app)\/)/i).test(url))return '';
 const copy=thumbnail?displayCopy(url):'';
 const fallback=copy?' data-original="'+esc(url)+'"':'';
 const cors=url.startsWith('https://art.atf.invalid/')?' crossorigin="anonymous"':'';
 return `<img class="${cls}" draggable="false" alt=""${cors} decoding="async" ${high?'fetchpriority="high" ':''}src="${esc(copy||url)}"${fallback} loading="${cls.includes('eager')?'eager':'lazy'}" style="object-position:50% ${Number(pos)||0}%">`;
}
export function poster(w,big=false){
 return `<span class="poster"><span class="fallback">${i(kindIcon(w.kind))}<b>${esc(w.title)}</b><small>${kinds[w.kind]}　${w.year||''}</small></span>${photo(w.poster,big?'eager':'',50,big,!big)}${w.rating&&!big?`<span class="badge">${i('star',true)} ${w.rating}</span>`:''}</span>`;
}

export const navNames={home:'主页',premieres:'发现',...kinds,preview:'新番详情',status:'状态',paused:'搁置',dropped:'弃看',unmarked:'无状态',queue:'在看与待看',done:'已看完',history:'播放记录',all:'全部作品',settings:'设置',search:'搜索结果',pending:'待确认',detail:'作品详情',wall:'本地海报墙',annual:'年度观影统计'};
export const inQueue=w=>w.status===3||w.status===1;
const pending=w=>!w.manual&&!w.confirmed&&!!w.matchNote;
const statusTests={status:()=>true,queue:inQueue,done:w=>w.status===2,paused:w=>w.status===4,dropped:w=>w.status===5,unmarked:w=>w.status===0,pending};
export const statusRoute=route=>Object.hasOwn(statusTests,route);
export const needsLogin=c=>['expired','unreadable','changed'].includes(c?.state);
export function rail(s){
 const current=s.lookup?.origin||(s.route==='preview'?'premieres':s.route==='detail'?s.backTo||'home':s.route);
 const nav=(key,icon=key)=>`<button data-go="${key}" title="${navNames[key]}" ${current===key?'class="active" aria-current="page"':''}>${i(icon)}<span>${navNames[key]}</span></button>`;
 const top=nav('home')+nav('premieres','calendar')+Object.keys(kinds).map(k=>nav(k,kindIcon(k))).join('');
 const watching=statusRoute(current);
 return top+`<div class="spacer"></div>
  <button id="watchButton" data-go="status" title="状态" ${watching?'class="active" aria-current="page"':''}>${i('wish')}<span>状态</span></button>
  ${nav('history')}
  <button id="accounts" data-act="accounts" title="账户与图片来源">${i('person')}<span>账户</span></button>
  ${nav('settings','appearance')}`;
}
function tile(w,compact=false){
 const n=local(w).length;
 const note=n?(w.kind==='movie'?(n===1?'本地正片':n+' 个版本'):'本地 '+episodeCount(w)+' 集'):(w.files.length?'文件离线':'暂无文件');
 return `<button class="tile" data-open="${w.id}" title="${esc(showTitle(w))}">${poster(w,compact)}
 <span class="tile-text"><b class="trim">${esc(showTitle(w))}</b>${compact?'':`<small class="trim">${statuses[w.status]} · ${note}</small>`}</span></button>`;
}
function item(w,history){
 const resume=history&&local(w).find(f=>f.id===w.lastVideo&&canResume(f));
 return `<button class="list-item" data-open="${w.id}">${poster(w)}<div class="spacer"><b class="trim">${esc(showTitle(w))}</b><small class="trim">${resume?esc(ep(w,resume))+'　'+timecode(resume.positionMs)+' / '+timecode(resume.durationMs):esc(nameWith(w))+' · '+source(w)}</small></div>
 ${badge(statuses[w.status],w.status===2?'ok':'')}<small class="faded trim">${history?shortDate(w.lastPlay):w.files.length?'本地 '+local(w).length+' 个文件':'暂无文件'}</small>${i('arrow')}</button>`;
}
function shelf(title,to,rows,compact=false){
 if(!rows.length&&!compact)return '';
 return `<section class="shelf"><div class="shelf-head">
   <button data-go="${to}" class="shelf-link">${title}${i('arrow')}</button>
   ${rows.length?`<div class="spacer"></div>${ico('previousShelf','向左滚动','arrow','disabled')}${ico('nextShelf','向右滚动','arrow')}`:''}
   </div>${rows.length?`<div class="shelf-row">${rows.slice(0,32).map(w=>tile(w,true)).join('')}</div>`:''}</section>`;
}
export function latestFive(works){
 const seen=new Set();
 // Limit by viewing history first. Missing artwork must never promote an older or unplayed item.
 return works.filter(w=>w.lastPlay&&Number.isFinite(Date.parse(w.lastPlay))).sort(byRecent).filter(w=>{
   const id=w.source&&w.sourceId?[w.kind,w.source,w.sourceId,w.season].join('/'):w.id;
   if(seen.has(id))return false;
   seen.add(id);return true;
 }).slice(0,5);
}
function spotlight(recent,s){
 const newest=recent[0]?.id+'#'+recent[0]?.lastPlay;
 if(s.latest!==newest){s.activeSlide=null;s.latest=newest}
 const candidates=recent.filter(w=>w.backdrop&&!hideBackdrop(w,s)&&photo(w.backdrop));
 if(!candidates.length||!s.db.settings.showSpotlight)return '';
 const slides=candidates.map((w,n)=>{
   const choices=local(w);
   const f=choices.find(v=>v.id===w.lastVideo&&!v.watched)||choices.find(v=>!v.watched)||choices.find(v=>v.id===w.lastVideo)||choices[0];
   return `<article class="slide" data-slide="${n}" data-id="${w.id}" aria-hidden="true" inert>
    ${photo(w.backdrop,'slide-art eager',w.focus)}
    <button class="to-detail" data-open="${w.id}" title="${esc(showTitle(w))}" aria-label="打开${esc(showTitle(w))}"></button>
    <div class="slide-copy"><span>最近观看　·　${esc(kinds[w.kind])}</span><h2>${esc(showTitle(w))}</h2>
     <div class="row">${f?act('play',(f.watched?'再次播放':'继续观看')+(w.kind==='movie'?'':'　'+esc(ep(w,f))),'play-now','play',`data-id="${w.id}" data-file="${f.id}"`):noLocalPlay('play-now')}
     <button class="see-work" data-open="${w.id}">查看详情 ${i('arrow')}</button></div>
    </div>
    ${ico('heroArt','更换横图','wall',`data-id="${w.id}"`)}
   </article>`;
 }).join('');
 return `<section class="spotlight" hidden aria-label="最近观看的作品" aria-roledescription="轮播图">
  ${slides}<div class="filmstrip" hidden>${ico('toggleSlides','暂停轮播','pause')}${candidates.map((w,n)=>`<button class="shot" data-act="showSlide" data-index="${n}" title="${esc(showTitle(w))}" aria-label="切换至${esc(showTitle(w))}" hidden>${photo(w.backdrop,'eager',w.focus)}</button>`).join('')}</div>
 </section>`;
}
export function home(s){
 const all=s.db.works;
 if(!all.length)return `<div class="page empty-library">
   <h2>添加作品</h2><div class="feature-grid">${Object.keys(kinds).map(k=>`<button class="feature" data-act="add" data-kind="${k}">${i(kindIcon(k))}<span>${kinds[k]}</span>${i("plus")}</button>`).join('')}</div>
   <p>选择本地视频或文件夹，也可以先${act('wish','加入待看','link')}或<button class="link" data-go="premieres">浏览新番 ${i('arrow')}</button>。</p></div>`;
 const played=all.filter(w=>w.lastPlay).sort(byRecent), recent=latestFive(played);
 const added=[...all].sort(byAdded);
 const queue=sortLibrary(all.filter(inQueue),s.db.settings);
 const content=spotlight(recent,s);
 const now=new Date(),days=calendarModel(s.db,now),calendar=calendarHome(s,now,days);
 const upfront=content&&days.some(day=>day.items.length);
 const used=new Set();
 function group(title,dest,works,allowEmpty=false){
   const key=works.slice(0,32).map(w=>w.id).sort().join('/');
   const dup=key&&used.has(key);
   if(key)used.add(key);
   return shelf(title,dest,dup&&dest!=='queue'?[]:works,allowEmpty);
 }
 return `<div class="page dashboard">${content}
  ${upfront?calendar:''}
  ${group('最近观看的作品','history',played)}
  ${upfront?'':calendar}
  ${group(navNames.queue,'queue',queue,true)}
  ${group('最近添加','all',added)}
  ${group('已看完','done',all.filter(w=>w.status===2).sort(byRecent),true)}
 </div>`;
}
function statusBar(s){
 const byKind=s.db.works.filter(w=>!s.filter||w.kind===s.filter);
 const groups=Object.keys(statusTests).map(key=>{
  const n=byKind.filter(statusTests[key]).length,active=s.route===key;
  const text=key==='status'?'全部':navNames[key];
  const title=key==='pending'?' title="资料匹配需要确认的作品，可能与其他分组重合"':'';
  return act('statusGroup',text+'<small>'+n+'</small>',active?'active':'','',
   `data-value="${key}" aria-pressed="${active}"${title}`);
 }).join('');
 return `<div class="status-bar"><div class="status-groups" role="group" aria-label="观看状态">${groups}</div>
  ${act('wish','添加待看','secondary','plus',s.filter?`data-kind="${s.filter}"`:'')}</div>`;
}
function managedItem(w,list){
 const title=esc(showTitle(w));
 const status=`<label class="status-select"><select data-watch-id="${w.id}" aria-label="更改《${title}》的观看状态">${statusOptions(w.status)}</select></label>`;
 const files=w.files.length?'本地 '+local(w).length+' 个文件':'暂无文件';
 if(list)return `<div class="status-entry status-row">
  <button class="list-item" data-open="${w.id}" title="${title}">${poster(w)}
   <div class="spacer"><b class="trim">${title}</b><small class="trim">${esc(nameWith(w))} · ${source(w)}</small></div>
   <small class="faded trim">${files}</small></button>${status}</div>`;
 return `<div class="status-entry">
   <button class="tile" data-open="${w.id}" title="${title} · ${files}">${poster(w)}
    <span class="tile-text"><b class="trim">${title}</b></span></button>
   <div class="status-meta"><small>${kinds[w.kind]}</small>${status}</div>
  </div>`;
}
export function searchSource(s){
 const brand=bangumiTV+'Bangumi';
 if(s.lookup?.origin==='premieres')return `<span class="search-brand">${brand}</span>`;
 const bgm=s.lookup?.source==='bgm';
 return `<div class="segment search-source" role="group" aria-label="搜索范围">
  ${act('searchSource','本地片库',bgm?'':'active','',`data-value="local" aria-pressed="${!bgm}"`)}
  ${act('searchSource',brand,bgm?'active':'','',`data-value="bgm" aria-pressed="${bgm}"`)}
 </div>`;
}
export function library(s,plan){
 const k=s.route,db=s.db,category=k in kinds,history=k==='history',isStatus=statusRoute(k);
 let works=db.works.filter(w=>category?w.kind===k:history?!!w.lastPlay:statusTests[k]?statusTests[k](w):
    k==='search'?[w.title,w.original,w.query,w.tags,w.credits,...(w.searchNames||[]).map(n=>n.text),...(s.aliases?.[w.bangumiId]??[])].some(t=>t?.toLowerCase().includes(s.search.toLowerCase())):true);
 const full=works.length;
 if(s.filter)works=works.filter(w=>isStatus?w.kind===s.filter:s.filter==='queue'?inQueue(w):w.status===Number(s.filter));
 const countFiles=works.reduce((n,w)=>n+local(w).length,0);
 works=history?works.sort(byRecent):sortLibrary(works,db.settings);
 const tabs=isStatus?{'':'全部类型',...kinds}:{'':'全部',queue:navNames.queue,'2':'已看完','4':'搁置','5':'弃看','0':'无状态'};
 const buttons=(isStatus?['',...Object.keys(kinds)]:['','queue','2','4','5','0']).map(n=>act('filter',tabs[n],s.filter===n?'active':'','',`data-value="${n}" aria-pressed="${s.filter===n}"`)).join('');
 const pin=isStatus?['status','queue','pending'].includes(k):!s.filter||s.filter==='queue';
 const manual=!history&&db.settings.libraryOrder==='manual';
 const summary=sortSummary(db.settings,pin);
 const list=history||s.layout==='list';
 const row=w=>isStatus?managedItem(w,list):list?item(w,history):tile(w);
 if(plan&&works.length>96){
  plan.count=works.length;plan.manual=manual;
  plan.markup=(start,end)=>works.slice(start,end).map(row).join('');
 }
 const rows=plan?.count?plan.markup(0,16):works.map(row).join('');
 const reset=isStatus&&(s.filter||k!=='status');
 const help=reset?'可以切换观看状态或作品类型。':history?'使用 PotPlayer 从 ATF 打开视频后，记录会显示在这里。':
  k==='search'?'试试原名、其他译名或标签。':s.filter?'切换筛选条件，看看其他作品。':'支持导入本地目录，也可以先添加想看的作品。';
 const empty=`<div class="empty">${i(category?kindIcon(k):history?'history':isStatus?'wish':'search')}
  <h2>${history?'还没有播放记录':k==='search'?(s.search?'本地片库中没有匹配的作品':'本地片库还没有作品'):k==='pending'?'暂时没有待确认的条目':'这里还没有作品'}</h2><p>${help}</p>
  ${reset?act('resetStatus','查看全部作品','secondary'):s.filter?act('filter','清除筛选','secondary'):
   k==='search'?`<div class="row wrap search-actions">${act('searchSource',bangumiTV+'在 Bangumi 搜索','primary','','data-value="bgm"')}${act('wish','加入待看','secondary','plus')}</div>`:
   history?'<button class="primary" data-go="home">返回首页</button>':isStatus?'':act('wish','加入待看','primary','plus',category?`data-kind="${k}"`:'')}</div>`;
 const manualTip=manual?'<small class="manual-tip">拖动作品或按 Alt + ↑ / ↓ 调整顺序</small>':'';
 const totals=`<small${k==='search'?' aria-live="polite"':''}>${works.length} 部作品　·　${countFiles} 个可用视频</small>`;
 return `<div class="page${manual?' manual-order':''}${isStatus?' status-page':''}">
 ${isStatus?statusBar(s):`<div class="page-head"><div${k==='search'?' class="row wrap"':''}>${k==='search'?searchSource(s):''}${totals}${manualTip}</div>
  ${history?`<button class="secondary" data-go="annual">${i('chart')}年度观影统计</button>`:
   act('add','导入视频','secondary','plus',category?`data-kind="${k}"`:'')}</div>`}
 ${!history&&(full||isStatus)?`<div class="page-tools"><div class="segment" role="group" aria-label="${isStatus?'作品类型':'观看状态'}">${buttons}</div>
  ${isStatus?`<div class="status-total">${totals}${manualTip}</div>`:''}
  <div class="sort-tools"><button type="button" id="order" aria-label="排序，${summary}" title="排序 · ${summary}" data-grouped="${pin}" popovertarget="sortMenu">${i('sort')}<span>${summary}</span>${i('down')}</button>
 <div class="segment">${['grid','list'].map(x=>act('layout','',s.layout===x?'active':'',x,`data-value="${x}" aria-pressed="${s.layout===x}" title="${x==='grid'?'海报墙':'列表'}"`)).join('')}</div></div></div>`:''}
 ${works.length?`<div class="${list?'list-view':'posters'}">${rows}</div>`:empty}</div>`;
}
