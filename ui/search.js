import {act,esc,i,poster,searchSource,totalLabel} from './views.js';
import {card,dateKey,ownership} from './premieres.js';

// A search belongs to the route that opened it. Never make a previous online
// selection the default for a new library search, even after visiting a detail.
export function lookupFor(s,query,source){
 const old=s.route==='search'?s.lookup:null;
 const origin=old?.origin??(s.route==='detail'?s.db.works.find(w=>w.id===s.id)?.kind||'home':
  s.route==='preview'?'anime':s.route);
 const chosen=origin==='premieres'?'bgm':source??old?.source??'local';
 if(old?.query===query&&old.source===chosen)return old;
 return {origin,source:chosen,query,page:old?.query===query?old.page:null,error:'',loading:false};
}

// Only the current, explicitly online query can replace its grid. Requests can
// complete after cancellation, including when the user returns to the same text.
export function searchReader(request,changed){
 let active;
 function cancel(){
  if(!active)return;
  const {lookup,task}=active;
  active=null;
  lookup.loading=false;
  task.cancel();
 }
 async function read(lookup,more=false){
  if(active&&active.lookup===lookup)return;
  cancel();
  if(lookup?.source!=='bgm'||!lookup.query)return;
  const offset=more?lookup.page?.nextOffset:0;
  if(offset==null)return;
  lookup.error='';lookup.loading=true;
  const task=request('searchBangumi',{query:lookup.query,offset});
  active={lookup,task};
  try{
   const page=await task;
   if(active?.task!==task)return;
   const previous=more?lookup.page.items:[];
   const seen=new Set(previous.map(e=>e.subject.id));
   const added=page.items.filter(({subject})=>{
    if(seen.has(subject.id))return false;
    seen.add(subject.id);return true;
   });
   if(page.nextOffset!=null&&page.nextOffset<=offset||more&&page.items.length&&!added.length&&page.nextOffset!=null)
    throw new Error('Bangumi 返回了重复的搜索结果，请稍后重试。');
   lookup.page={items:previous.concat(added),nextOffset:page.nextOffset};
  }catch(e){
   if(active?.task===task)lookup.error=e.message||'暂时无法连接 Bangumi。';
  }finally{
   if(active?.task===task){
    active=null;lookup.loading=false;changed(lookup);
   }
  }
 }
 function mount(s){
  const lookup=s.route==='search'&&s.lookup?.source==='bgm'?s.lookup:null;
  if(active&&active.lookup!==lookup)cancel();
  if(lookup?.query&&!lookup.page&&!lookup.error&&!active)read(lookup);
 }
 return {cancel,mount,read};
}

export function bangumiResults(s){
 const {query,page,error,loading}=s.lookup;
 const library=ownership(s.db),today=dateKey();
 const rows=page?.items||[];
 const cards=rows.map(entry=>{
  const m=entry.subject,work=library.get(m.id);
  const add=work?.status?'':act('quickSearchWish','待看','search-wish','plus',
   `data-value="${m.id}" aria-label="将《${esc(m.title)}》加入待看"`);
  return `<div class="search-result">${card({...entry,work},s.lookup,today)}${add}</div>`;
 }).join('');
 const busy=loading||query&&!page&&!error;
 const resultCount=page?`<small>${rows.length} 部作品</small>`:'';
 const pending=busy?`<span class="row search-loading"><span class="spin"></span>${page?'正在加载更多':'正在搜索 Bangumi'}</span>`:'';
 const warning=error?`<div role="alert" class="row month-warning">${i('alert')}<span>${esc(error)}</span>${act('retrySearch','重试','link','sync')}</div>`:'';
 const empty=!rows.length&&!busy&&!error&&page?.nextOffset==null?`<div class="empty">${i('search')}
  <h2>${query?'Bangumi 暂无匹配的作品':'搜索 Bangumi 动画'}</h2>
  <p>${query?'试试作品原名或其他译名。':'输入片名、原名或其他译名。'}</p></div>`:'';
 return `<div class="page bangumi-search">
  <div class="page-head"><div class="row wrap">${searchSource(s)}
   <span class="row search-summary" role="status" aria-live="polite">${resultCount}${pending}</span>
  </div></div>${empty}
  ${cards?`<div class="posters search-grid">${cards}</div>`:''}
  ${warning}
  ${!error&&page?.nextOffset!=null?act('moreSearch',busy?'加载中…':'显示更多','link more-premieres','',busy?'disabled':''):''}
 </div>`;
}

export function searchPreview(entry){
 const m=entry.subject;
 const details=[m.year&&m.year+' 年',m.type,totalLabel(m)].filter(Boolean);
 return `<div class="search-preview">
  ${poster({...m,poster:m.poster||entry.thumbnail,kind:'anime'},true)}
  <div><h2 class="selectable">${esc(m.title)}</h2>
   ${m.original&&m.original!==m.title?`<p class="selectable">${esc(m.original)}</p>`:''}
   ${m.rating?`<span class="site-rate">${i('star',true)} ${m.rating}</span>`:''}
   <p>${details.map(esc).join(' · ')}</p>
   <div class="row wrap search-actions">
    ${act('quickSearchWish','加入待看','primary','wish',`data-value="${m.id}"`)}
    ${act('previewPremiere','查看详情','secondary','',`data-value="${m.id}"`)}
   </div>
  </div>
 </div>`;
}
