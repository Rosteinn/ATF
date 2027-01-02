import {act,esc,ico,i,opts,poster,photo,statuses,local,totalLabel,seriesMount,yearOptions} from './views.js';
import {resourceButton} from './resources.js';

const batchSize=100;
const pad=n=>String(n).padStart(2,'0');
export const dateKey=(date=new Date())=>[date.getFullYear(),pad(date.getMonth()+1),pad(date.getDate())].join('-');
const number=n=>n==null?'—':n.toLocaleString('zh-CN');
const count=(value,suffix)=>value==null?'':number(value)+' 人'+suffix;
const shortDate=iso=>iso?Number(iso.slice(5,7))+' 月 '+Number(iso.slice(8))+' 日':'日期待定';
const dayOfWeek=iso=>'周'+'日一二三四五六'[new Date(iso+'T12:00:00').getDay()];
export function airLabel(iso){
 return iso?iso.slice(0,4)+' 年 '+shortDate(iso)+'开播':'开播日期待定';
}
export function airState(iso,today=dateKey()){
 if(!iso)return '日期待定';
 if(iso<today)return '已开播';
 if(iso===today)return '今日开播';
 const days=Math.round((Date.parse(iso+'T00:00:00Z')-Date.parse(today+'T00:00:00Z'))/86400000);
 return days===1?'明日开播':'还有 '+days+' 天';
}
export function newMonth(date=new Date()){
 return {year:date.getFullYear(),month:0,group:'shows',order:'heat',filter:'all',term:'',page:null,error:'',requested:0};
}
const filters={all:'全部状态',aired:'已开播',soon:'未开播',missing:'已开播 · 无片源',owned:'已收藏',fresh:'未收藏'};
const groups={shows:'番剧',cinema:'剧场版',all:'全部动画'};
const orders={heat:'热门',wishes:'想看人数',score:'评分',date:'开播日期'};
const collected=w=>!!w&&w.status!==0;
export function ownership(db){
 const result=new Map();
 for(const w of db.works){
  if(w.kind!=='anime')continue;
  const id=w.bangumiId||(w.source==='bgm'?w.sourceId:null);
  if(id&&(!result.has(id)||local(w).length&&!local(result.get(id)).length))result.set(id,w);
 }
 return result;
}
const simplify=t=>String(t||'').normalize('NFKC').toLowerCase().replace(/\s+/g,'');
export const scoreCollectionLimit=300;
const scoreLimited=(p,db)=>p.order==='score'&&db.settings?.filterPremiereScores!==false;
export function monthRows(p,db,today=dateKey()){
 const limited=scoreLimited(p,db);
 const library=ownership(db),term=simplify(p.term);
 const rows=[];
 for(const entry of p.page?.items||[]){
  // Use the total collection count shown on the card, before sorting and batching.
  if(limited&&(!Number.isSafeInteger(entry.heat)||entry.heat<=scoreCollectionLimit))continue;
  const m=entry.subject;
  if(p.group==='shows'&&!['TV','WEB'].includes(m.type?.toUpperCase()))continue;
  if(p.group==='cinema'&&m.type!=='剧场版')continue;
  const aired=!!m.premiere&&m.premiere<=today;
  const w=library.get(m.id);
  if(p.filter==='aired'&&!aired||p.filter==='soon'&&(!m.premiere||aired)||
     p.filter==='missing'&&(!aired||w&&local(w).length)||p.filter==='owned'&&!collected(w)||p.filter==='fresh'&&collected(w))continue;
  if(term&&![m.title,m.original,...(m.searchNames||[]).map(n=>n.text)].some(x=>simplify(x).includes(term)))continue;
  rows.push({...entry,work:w});
 }
 // Rank all loaded entries together, keeping missing values distinct from zero.
 return rows.sort((a,b)=>{
  const dates=(a.subject.premiere||'9999').localeCompare(b.subject.premiere||'9999');
  const heat=(b.heat??-1)-(a.heat??-1),wish=(b.wishes??-1)-(a.wishes??-1);
  const compare=p.order==='score'?(publicRating(b.subject,b.work)??-1)-(publicRating(a.subject,a.work)??-1)||heat||dates:
   p.order==='date'?dates||heat:p.order==='wishes'?wish||heat||dates:heat||wish||dates;
  return compare||a.subject.id-b.subject.id;
 });
}
export function previewSource(s){
 return s.lookup?.source==='bgm'?s.lookup:s.premieres;
}
export function previewArgs(p,subjectId){
 return p.source==='bgm'?{subjectId,fromSearch:true}:{subjectId,year:p.year,month:p.month};
}
export function selectedPremiere(s,id=s.id){
 return previewSource(s)?.page?.items.find(e=>String(e.subject.id)===id);
}
// A personal score or another provider's rating must never appear as a Bangumi badge.
function publicRating(m,w){
 const valid=n=>Number.isFinite(n)&&n>0&&n<=10;
 if(valid(m.rating))return m.rating;
 return w?.source==='bgm'&&w.sourceId===m.id&&valid(w.rating)?w.rating:null;
}
export function withSchedule(w,s){
 if(!w?.bangumiId||(!['premieres','preview'].includes(s.backTo)&&s.lookup?.source!=='bgm'))return w;
 const m=previewSource(s)?.page?.items.find(e=>e.subject.id===w.bangumiId)?.subject;
 return m?{...w,premiere:m.premiere||w.premiere,
  rating:w.source==='bgm'&&w.sourceId===m.id?publicRating(m,w):w.rating,
  searchNames:[...(w.searchNames||[]),...(m.searchNames||[])]}:w;
}
function cardLabels(entry,today){
 const {subject:m,work:w}=entry;
 const monthDay=m.premiere?Number(m.premiere.slice(5,7))+' 月 '+Number(m.premiere.slice(8))+' 日':'日期待定';
 const status=collected(w)?statuses[w.status]+(local(w).length?' · 本地可播':''):'';
 const rating=publicRating(m,w);
 const hint=[m.title,m.type,monthDay,airState(m.premiere,today),rating?'Bangumi 评分 '+rating:'暂无公开评分',count(entry.heat,'收藏'),count(entry.wishes,'想看'),status||'右键后选择「加入待看」'].filter(Boolean).join(' · ');
 const mark=collected(w)?`<span class="month-mark">${i(local(w).length?'play':'wish')}${statuses[w.status]}</span>`:'';
 return {monthDay,rating,hint,mark};
}
export function card(entry,p,today){
 const {subject:m,work:w}=entry;
 const {monthDay,rating,hint,mark}=cardLabels(entry,today);
 const search=p.source==='bgm';
 const metric=p.order==='wishes'?count(entry.wishes,'想看'):count(entry.heat,'收藏');
 const action=w?`data-open="${w.id}"`:`data-act="${search?'previewSearch':'previewPremiere'}" data-value="${m.id}"`;
 const sub=p.order==='date'&&m.premiere?dayOfWeek(m.premiere):metric;
 const picture=search?(w?.poster||m.poster||entry.thumbnail):
  w?.poster&&w.poster!==m.poster?w.poster:entry.thumbnail||m.poster;
 const label=search?[m.year&&m.year+' 年',m.type,totalLabel(m)].filter(Boolean).join(' · '):
  (m.premiere===today?'今日开播':monthDay)+(sub?' · '+sub:'');
 return `<button class="tile month-card" data-subject="${m.id}" ${action} title="${esc(hint)}" aria-label="${esc(hint)}">
  <span class="month-cover">
   ${poster({...m,kind:'anime',poster:picture,rating})}
   ${mark}
  </span>
  <span class="tile-text">
   <b class="trim">${esc(w?.title||m.title)}</b>
   <small class="trim">${esc(label)}</small>
  </span>
 </button>`;
}
function statusLine(page){
 if(!page)return '';
 if(page.nextOffset&&!page.complete)return '已加载 '+page.nextOffset+' / '+page.total;
 const t=new Date(page.updated);
 return (page.cached?'本地缓存 · ':'')+shortDate(dateKey(t))+' '+pad(t.getHours())+':'+pad(t.getMinutes())+' 更新';
}
export function monthResults(s,today=dateKey()){
 const p=s.premieres,r=p.page,scope=p.month?'本月':'全年';
 if(!r&&p.error)return `<div class="empty">${i('calendar')}<h2>新番列表暂时不可用</h2><p>${esc(p.error)}</p>${act('refreshMonth','重新加载','secondary','sync')}</div>`;
 if(!r)return `<div class="loader" role="status"><span class="spin"></span>正在读取 ${p.year} 年 ${p.month?p.month+' 月':'全年'}新番</div>`;
 const rows=monthRows(p,s.db,today);
 const warning=p.error||r.warning;
 const partial=!r.complete?'仅显示已加载的条目。':r.cached?'正在显示上次的完整列表。':'';
 const limit=p.shown||batchSize;
 const next=!r.complete&&r.nextOffset>0;
 const more=rows.length>limit||next?act('morePremieres',s.monthBusy?'加载中…':p.moreError?'重试':'加载更多','link more-premieres','',s.monthBusy?'disabled':''):'';
 const foot=p.moreError?`<div class="row month-warning" role="status"><span>${esc(p.moreError)}</span>${more}</div>`:more;
 const summary=p.order==='score'?'按评分从高到低，暂无评分的排在最后':
  p.order==='wishes'?'按想看人数从多到少':p.order==='date'?'按开播日期从早到晚':'按总收藏人数从多到少';
 const head=`<div class="month-summary row wrap">
   <small aria-live="polite">数据来源：Bangumi${s.db.settings?.bangumiMirror?'（镜像）':''}　·　${rows.length} 部${r.complete?'':'（已加载部分）'}　·　${summary}</small>
   <span class="spacer"></span><small id="catalogueProgress" aria-live="polite">${s.monthBusy?esc(p.progress||'更新中…'):esc(statusLine(r))}</small>
 </div>`;
 const alert=warning?`<div class="row month-warning" role="status">${i('alert')}<span>${esc(warning+partial)}</span>${act('refreshMonth','重试','link','sync')}</div>`:'';
 if(!rows.length){
  if(next)return head+alert+`<div class="empty"><h2>已加载的作品中暂无匹配结果</h2>${foot}</div>`;
  const empty=!r.items.length,limited=scoreLimited(p,s.db);
  const hint=empty?'Bangumi 暂无这个时段的新番，可以选择其他年份或月份。':
   limited?`可以关闭「收藏超过 ${scoreCollectionLimit} 人」，或调整其他筛选条件。`:'可以试试其他片名，或查看'+scope+'全部动画。';
  return head+alert+`<div class="empty">${i('calendar')}<h2>${empty?scope+'暂无收录':'没有符合条件的作品'}</h2>
    <p>${hint}</p>
    ${empty||limited?'':act('clearMonth','查看全部动画','secondary')}</div>`;
 }
 return head+alert+`<div class="posters month-grid">${rows.slice(0,limit).map(e=>card(e,p,today)).join('')}</div>`+foot;
}
// Keep scroll, search focus and decoded images intact when a wish is saved.
export function refreshPremiereCards(view,s,today=dateKey()){
 const search=s.route==='search'&&s.lookup?.source==='bgm';
 const p=search?s.lookup:s.premieres;
 if(!p?.page)return false;
 if(!search&&(s.lookup||!['premieres','preview'].includes(s.route)||['fresh','owned','missing'].includes(p.filter)))return false;
 const library=ownership(s.db);
 if(s.route==='preview'&&library.has(Number(s.id)))return false;
 const entries=new Map(p.page.items.map(e=>[e.subject.id,e]));
 for(const button of view.querySelectorAll('.month-card[data-subject]')){
  const id=Number(button.dataset.subject),w=library.get(id),entry=entries.get(id);
  if(!entry||!w)continue;
  if(button.dataset.open===w.id&&button.querySelector('.month-mark')?.textContent.trim()===(collected(w)?statuses[w.status]:undefined))continue;
  const {hint,mark}=cardLabels({...entry,work:w},today);
  delete button.dataset.act;
  delete button.dataset.value;
  button.dataset.open=w.id;
  button.title=hint;
  button.setAttribute('aria-label',hint);
  button.querySelector('.month-mark')?.remove();
  button.querySelector('.month-cover').insertAdjacentHTML('beforeend',mark);
  if(search&&mark)button.closest('.search-result')?.querySelector('.search-wish')?.remove();
 }
 return true;
}
export function appendPremieres(view,s,today=dateKey()){
 const p=s.premieres,grid=view.querySelector('.month-grid'),more=view.querySelector('.more-premieres');
 if(!more||!p.page||s.monthBusy)return 0;
 const rows=monthRows(p,s.db,today),start=grid?.childElementCount||0;
 const next=p.page.complete?0:p.page.nextOffset||0;
 // Exhaust locally available cards before asking Bangumi for another page.
 if(!grid||start>=rows.length)return next;
 p.shown=start+batchSize;
 grid.insertAdjacentHTML('beforeend',rows.slice(start,p.shown).map(e=>card(e,p,today)).join(''));
 if(p.shown>=rows.length&&!next)more.remove();
 return 0;
}
export function acceptPremieres(p,data,offset){
 if(data.year!==p.year||data.month!==p.month||offset&&p.page?.nextOffset!==offset)return;
 if(offset){
  p.shown=(p.shown||batchSize)+batchSize;
  p.page={...data,items:p.page.items.concat(data.items)};
 }else{
  p.shown=0;
  p.page=data;
 }
}
export function premieres(s,now=new Date()){
 const p=s.premieres??=newMonth(now);
 if(p.reloadSource)Object.assign(p,{page:null,error:'',moreError:'',progress:'',requested:0,shown:0,reloadSource:false});
 const year=now.getFullYear();
 const years=yearOptions(Array.from({length:year+5-1900+1},(_,i)=>year+5-i),p.year,year);
 const periods=Array.from({length:12},(_,i)=>i+1).map(m=>
  act('chooseMonth',m+' 月',p.month===m?'active':'','',
   `data-value="${m}" aria-pressed="${p.month===m}" ${p.year===year&&m===now.getMonth()+1?'aria-current="date"':''}`)).join('');
 const tabs=Object.entries(groups).map(([k,v])=>act('monthGroup',v,k===p.group?'active':'','',
  `data-value="${k}" aria-pressed="${p.group===k}" ${k==='shows'?'title="TV 和 WEB 动画"':''}`)).join('');
 return `<div class="page premiere-page">
 <div class="month-strip">
  <select id="monthYear" aria-label="新番年份">${years}</select>
  ${act('wholeYear','全年',p.month?'link':'link active','',`aria-pressed="${!p.month}" title="查看 ${p.year} 年全部新番"`)}
  <div class="months" role="group" aria-label="开播月份">${periods}</div>
  ${ico('refreshMonth',p.month?'刷新本月新番':'刷新全年新番','sync',s.monthBusy?'disabled':'')}
 </div>
 <div class="row wrap month-options">
   <div class="segment" aria-label="动画类型">${tabs}</div>
   <label class="month-search">${i('search')}<input id="monthTerm" type="search" placeholder="在${p.month?'本月':'全年'}中搜索" aria-label="在${p.month?'本月':'全年'}中搜索" maxlength="100" autocomplete="off" value="${esc(p.term)}"></label>
   <div class="spacer"></div>
   <div class="row wrap month-filters">
    <label id="scoreLimit" ${p.order==='score'?'':'hidden'} title="按评分排序时，只显示 Bangumi 总收藏人数超过 ${scoreCollectionLimit} 人的作品">
     收藏超过 ${scoreCollectionLimit} 人<input type="checkbox" role="switch" data-pref="filterPremiereScores" aria-label="仅显示收藏超过 ${scoreCollectionLimit} 人的作品" ${s.db.settings?.filterPremiereScores!==false?'checked':''}>
    </label>
    <select id="monthFilter" aria-label="筛选新番">${opts(filters,p.filter)}</select>
    <label class="month-sort">${i('sort')}<select id="monthOrder" aria-label="新番排序">${opts(orders,p.order)}</select></label>
   </div>
 </div>
 <div id="monthResults">${monthResults(s,dateKey(now))}</div></div>`;
}

// Directly shrinking a large poster in WebView2 can break thin outlines.
// Sample the centered cover crop once per physical size, keeping the original
// image as a fallback and the thumbnail visible until the new layer is ready.
export function showPreviewPoster(image){
 if(!image.isConnected)return;
 let canvas,observer;
 function original(){
  canvas?.remove();canvas=null;
  image.classList.add('ready');
 }
 function resize([entry]){
  if(!image.isConnected){observer.disconnect();return}
  const dpr=globalThis.devicePixelRatio||1;
  const width=Math.round(entry.contentRect.width*dpr);
  const height=Math.round(entry.contentRect.height*dpr);
  if(!width||!height||canvas?.width===width&&canvas.height===height)return;
  const iw=image.naturalWidth,ih=image.naturalHeight;
  const scale=Math.max(width/iw,height/ih);
  if(scale>=.5||width*height>4000000){original();return}
  try{
   canvas??=document.createElement('canvas');
   canvas.width=width;canvas.height=height;
   const ctx=canvas.getContext('2d',{willReadFrequently:true});
   ctx.imageSmoothingEnabled=true;
   ctx.imageSmoothingQuality='high';
   const sw=width/scale,sh=height/scale;
   ctx.drawImage(image,(iw-sw)/2,(ih-sh)/2,sw,sh,0,0,width,height);
   if(!canvas.isConnected){
    canvas.className='preview-hi';
    canvas.setAttribute('aria-hidden','true');
    image.after(canvas);
    requestAnimationFrame(()=>canvas?.classList.add('ready'));
   }
  }catch{observer.disconnect();original()}
 }
 try{
  observer=new ResizeObserver(resize);
  observer.observe(image,{box:'device-pixel-content-box'});
 }catch{observer?.disconnect();original()}
}

export function premierePreview(s,today=dateKey()){
 const entry=selectedPremiere(s);
 if(!entry)return `<div class="empty"><h2>请重新选择作品</h2>${act('back','返回发现','secondary','back')}</div>`;
 const m=entry.subject,library=ownership(s.db),owned=library.get(m.id);
 const rating=publicRating(m,owned);
 const aired=m.premiere&&m.premiere<=today;
 const air=m.premiere?airLabel(m.premiere)+'　'+dayOfWeek(m.premiere):'开播日期待定';
 const hint=[m.type,totalLabel(m),count(entry.wishes,'想看'),count(entry.watching,'在看'),count(entry.heat,'收藏')].filter(Boolean);
 const similar=s.lookup?[]:monthRows(s.premieres,s.db,today).filter(e=>e.subject.id!==m.id).slice(0,12);
 const english=m.searchNames?.find(n=>n.language==='en')?.text;
 const aliases=[...new Set([m.original,english].filter(v=>v&&v!==m.title))];
 const thumb=entry.thumbnail||m.poster;
 const full=m.poster&&m.poster!==thumb?photo(m.poster,'preview-hi eager'):'';
 const action=collected(owned)?`<button class="primary" data-open="${owned.id}">${i('grid')}查看片库作品</button>`:
   act('addPremiere','加入待看','primary','wish',`data-value="${m.id}"`);
 return `<div class="detail-top premiere-preview">
   <div class="detail-art no-back"></div>
   <div class="detail-main">
    <div class="preview-art"><div class="portrait">${poster({...m,kind:'anime',poster:thumb},true)}${full}</div></div>
    <div class="detail-text">
     <div class="premiere-air row wrap">${i('calendar')}<b>${esc(air)}</b>${m.premiere?`<span>${airState(m.premiere,today)}</span>`:''}</div>
     <h1 class="selectable">${esc(m.title)}</h1>
     ${aliases.map(a=>`<div class="sub-title selectable">${esc(a)}</div>`).join('')}
     <div class="detail-meta">
      ${rating?`<span class="site-rate" aria-label="Bangumi 评分 ${rating}">${i('star',true)} ${rating}</span>`:''}
      ${hint.map(a=>`<span>${esc(a)}</span>`).join('')}
     </div>
     ${m.summary?`<div class="synopsis selectable ${s.expanded?'expanded':''}">${esc(m.summary)}</div>
     ${m.summary.length>96||m.summary.split('\n').length>4?act('expand',s.expanded?'收起':'展开简介','link expand'):''}`:
      '<p class="summary-hint">Bangumi 暂未收录简介。</p>'}
     ${m.credits?`<small class="credits selectable">${esc(m.credits)}</small>`:''}
     ${m.tags?`<small class="credits selectable">${esc(m.tags)}</small>`:''}
     <div class="row wrap detail-actions">${action}${aired&&(!owned||!local(owned).length)?resourceButton():''}${act('premiereWeb',s.db.settings?.bangumiMirror?'Bangumi 官网':'Bangumi','secondary','external')}</div>
     ${s.db.settings?.bangumiMirror?`<div class="row wrap"><small>镜像网站 · 待看仅保存到本机</small>${act('openNetwork','网络设置','link','link')}</div>`:''}
    </div>
   </div>
 </div>
 ${seriesMount(m.source,m.id)}
 ${similar.length?`<section class="preview-more shelf">
  <div class="shelf-head"><h2 class="shelf-link">同月新番</h2><div class="spacer"></div>
    ${ico('previousShelf','向左滚动','arrow','disabled')}${ico('nextShelf','向右滚动','arrow')}</div>
  <div class="shelf-row">${similar.map(e=>card(e,s.premieres,today)).join('')}</div></section>`:''}`;
}
