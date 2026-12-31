export function artProvider(work,role,tmdb,kitsu){
 if(work.kind==='movie')return 'tmdbMovie';
 if(work.kind==='anime'&&role==='poster')return 'bgm';
 const film=work.source==='tmdbMovie'||work.artLinks?.some(l=>l.target.source==='tmdbMovie')||
   /电影|剧场版|劇場版|movie/i.test(work.platform||'')||/^(剧场版|劇場版)/.test(work.title)||/^劇場版/.test(work.original);
 if(film&&tmdb)return 'tmdbMovie';
 if(film&&work.kind==='anime')return kitsu?'kitsu':'bgm';
 return work.source==='tmdbTv'&&tmdb?'tmdbTv':'maze';
}

// Use the provider's language tag as supplied. An untagged image may still have text.
const display=typeof Intl.DisplayNames==='function'?new Intl.DisplayNames(['zh-CN'],{type:'language',fallback:'none'}):null;
const names={zh:'中文',ja:'日语',en:'英语',ko:'韩语',none:'未标语言'};
const priority=['none','zh','ja','en','ko'];
export const languageTag=p=>/^[a-z]{2,3}$/i.test(p.language||'')?p.language.toLowerCase():'none';
export function imageLanguages(items){
 const counts=new Map();
 for(const item of items){
  const lang=languageTag(item);
  counts.set(lang,(counts.get(lang)||0)+1);
 }
 if(counts.size<2)return [];
 const rank=value=>priority.includes(value)?priority.indexOf(value):priority.length;
 const options=[...counts].sort(([a,n],[b,m])=>rank(a)-rank(b)||m-n||a.localeCompare(b));
 return options.map(([code,n])=>[code,(names[code]||display?.of(code)||code.toUpperCase())+' · '+n]);
}
const pixels=p=>p.width>0&&p.height>0?p.width*p.height:0;
export function variedSizes(items){
 const first=pixels(items[0]||{});
 return items.some(item=>pixels(item)!==first);
}
export const scopeLabel=p=>({entry:'本条目',series:'系列共用'})[p.scope]||'';
const scopePriority=p=>p.scope==='entry'?0:p.scope==='series'?2:1;
export function chooseImages(items,language='',hd=false){
 const selected=language?items.filter(p=>languageTag(p)===language):[...items];
 return selected.sort((a,b)=>(hd?pixels(b)-pixels(a):0)||scopePriority(a)-scopePriority(b));
}
// Network completion order must not decide which season is shown.
export const fillOrder=pages=>[...pages].sort((a,b)=>scopePriority(a)-scopePriority(b));

// Pending slots reserve their place on the current page. Failed checks
// stay retryable instead of requesting the entire gallery during an outage.
export const checkable=p=>p.role==='backdrop'&&!p.still;
export function galleryQuality(items,clean){
 const shown=[],hidden=[];
 let soft=0,pending=0,failed=0;
 for(const p of items){
  const q=clean&&checkable(p)?p.quality:{state:'normal'};
  if(!q)pending++;
  else if(q.state==='unknown')failed++;
  else if(q.state!=='normal'){
   if(q.rejected||q.state==='soft'||q.state==='undersized')soft++;
   hidden.push(p);continue;
  }
  shown.push(p);
 }
 return {shown,hidden,soft,pending,failed};
}
export const available=(p,clean)=>!clean||!checkable(p)||p.quality?.state==='normal';
export function qualityLabel(p){
 if(!checkable(p))return '';
 return ({soft:'疑似模糊',undersized:'实际尺寸偏小',small:'尺寸较小',inconclusive:'细节不足',unknown:'未能检测'})[p.quality?.state]||'';
}
