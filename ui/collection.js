import {act,esc,i,ico,kinds,opts,poster,local,showTitle,sortLibrary} from './views.js';
import {timecode,canResume} from './viewing.js';

export function wall(s){
 const db=s.db,available=db.works.filter(w=>local(w).length);
 const category=s.wallKind||'',entries=sortLibrary(available.filter(w=>!category||w.kind===category),db.settings);
 const tabs=Object.entries({'':'全部',...kinds}).map(([key,label])=>
  act('wallFilter',label,category===key?'active':'','',`data-value="${key}" aria-pressed="${category===key}"`)).join('');
 const buttons=entries.map(w=>{
  const f=local(w).find(v=>v.id===w.lastVideo);
  const description=f&&canResume(f)?(w.kind==='movie'?'':'第 '+(f.number??'?')+' 集 · ')+timecode(f.positionMs):
    w.kind==='movie'?'本地正片':local(w).length+' 个视频';
  return `<button class="wall-poster" data-open="${w.id}" title="${esc(showTitle(w))} · ${description}" aria-label="${esc(showTitle(w))}">
    ${poster(w)}<span class="wall-info"><b class="trim">${esc(showTitle(w))}</b><small>${description}</small></span>
    ${canResume(f)?`<progress max="${f.durationMs}" value="${f.positionMs}" aria-label="播放位置"></progress>`:''}</button>`;
 }).join('');
 return `<div class="page wall-page">
  <div class="wall-controls">
   <div class="segment">${tabs}</div><small>${entries.length} 部</small><span class="spacer"></span>
   <label class="wall-scale" title="调整海报大小">${i('grid')}<input type="range" id="wallScale" min="95" max="260" step="5" value="${s.wallSize||160}" aria-label="海报大小"></label>
   ${ico('wallMode','沉浸浏览','fullscreen')}
  </div>
  <div class="wall-grid" style="--size:${s.wallSize||160}px">${buttons}</div>
  ${!entries.length?`<div class="empty"><h2>${available.length?'此分类暂无本地视频':'暂无本地视频'}</h2><p>海报墙只展示已有本地片源的作品。</p>${act('add','添加视频','primary','plus',`data-kind="${category||'anime'}"`)}</div>`:''}
  ${ico('wallMode','退出沉浸浏览 (Esc)','exitFull','id="exitWall"')}
 </div>`;
}

const pad=n=>String(n).padStart(2,'0');
export function duration(ms){
 const minutes=Math.floor(ms/60000);
 return minutes>=60?Math.floor(minutes/60)+' 小时 '+(minutes%60)+' 分钟':minutes?minutes+' 分钟':ms>0&&ms<1000?'不足 1 秒':Math.floor(ms/1000)+' 秒';
}
export function annualModel(db,year,month=0,day=''){
 const months=Array(12).fill(0),days=new Map(),items=new Map(),byKind={anime:0,tv:0,movie:0};
 let total=0,episodes=0,films=0;
 const inLibrary=new Map(db.works.map(w=>[w.id,w]));
 for(const item of db.viewing||[]){
  if(!item.day.startsWith(year+'-')||!item.playedMs)continue;
  const n=Number(item.day.slice(5,7));
  months[n-1]+=item.playedMs;
  if(month&&n!==month||day&&item.day!==day)continue;
  total+=item.playedMs;
  days.set(item.day,(days.get(item.day)||0)+item.playedMs);
  const w=inLibrary.get(item.workId);
  const kind=w?.kind||item.kind;
  byKind[kind]=(byKind[kind]||0)+item.playedMs;
  if(kind==='movie')films+=item.completed||0;else episodes+=item.completed||0;
  const row=items.get(item.workId)||{w,title:w?showTitle(w):item.title,kind,total:0,completed:0};
  row.total+=item.playedMs;row.completed+=item.completed||0;
  items.set(item.workId,row);
 }
 const ranking=[...items.values()].sort((a,b)=>b.total-a.total);
 return {months,days,ranking,byKind,total,episodes,films};
}
function activity(year,days,month,chosen){
 const start=new Date(Date.UTC(year,0,1)),next=new Date(Date.UTC(year+1,0,1));
 const offset=(start.getUTCDay()+6)%7,blocks=[];
 const weeks=Math.ceil(((next-start)/86400000+offset)/7);
 const first=chosen||[...days.keys()].sort().reverse().find(d=>!month||Number(d.slice(5,7))===month)||[...days.keys()].sort().at(-1);
 for(const [n,label] of ['周一','周三','周五','周日'].entries())
  blocks.push(`<small class="axis-day" style="grid-row:${2*n+2}">${label}</small>`);
 for(let n=0;n<(next-start)/86400000;n++){
  const day=new Date(+start+n*86400000).toISOString().slice(0,10);
  const ms=days.get(day)||0,m=Number(day.slice(5,7)),col=Math.floor((n+offset)/7)+2;
  if(day.endsWith('-01'))blocks.push(`<small class="axis-month" style="grid-column:${col} / span 4">${m}月</small>`);
  const level=[1,1800000,3600000,7200000].filter(v=>ms>=v).length;
  const tag=ms?'button':'span';
  const action=ms?`data-act="selectDay" data-value="${day}" tabindex="${first===day?0:-1}" aria-pressed="${chosen===day}" aria-label="${day}，${duration(ms)}"`:'';
  blocks.push(`<${tag} class="heat-cell level-${level}${month&&month!==m&&chosen!==day?' outside':''}" ${action} title="${day}　${duration(ms)}" style="grid-column:${col};grid-row:${(n+offset)%7+2}"></${tag}>`);
 }
 return `<div class="activity" role="group" style="--weeks:${weeks}" aria-label="全年观影日历，可用方向键浏览有记录的日期">${blocks.join('')}</div>`;
}
export function annual(s){
 const db=s.db,current=new Date().getFullYear();
 const years=Array.from(new Set([current,...(db.viewing||[]).map(day=>Number(day.day.slice(0,4)))] )).sort((a,b)=>b-a);
 const year=s.year||current,month=s.month||0;
 const all=annualModel(db,year),data=month?annualModel(db,year,month):all;
 const peak=Math.max(...all.months,1),label=month?month+' 月':'全年';
 const day=all.days.has(s.statsDay)?s.statsDay:'',detail=day?annualModel(db,year,0,day):data;
 const values=[['观看时长',duration(data.total)],['观影天数',data.days.size+' 天'],['看过作品',data.ranking.length+' 部'],['自动标记已看',data.episodes+' 集 · '+data.films+' 部电影']];
 const stats=values.map(([name,value])=>`<div><small>${name}</small><strong>${value}</strong></div>`).join('');
 const months=all.months.map((ms,j)=>`<button data-act="selectMonth" data-value="${j+1}" aria-pressed="${j+1===month}"
   title="${j+1} 月 · ${duration(ms)}" aria-label="${j+1} 月，${duration(ms)}">
   <span><b style="height:${ms?Math.max(4,100*ms/peak):0}%"></b></span><small>${j+1} 月</small></button>`).join('');
 const types=Object.entries(kinds).map(([k,title])=>`<div class="time-kind">
   <span>${title}</span><meter min="0" max="${data.total||1}" value="${data.byKind[k]}"></meter>
   <small>${duration(data.byKind[k])}</small></div>`).join('');
 const top=detail.ranking.slice(0,day?undefined:10).map((entry,index)=>{
   const {w,title,kind,total}=entry;
   return `<button class="time-row" ${w?`data-open="${w.id}"`:'disabled'}>
    <small>${pad(index+1)}</small>${w?poster(w,true):i('history')}<b class="trim">${esc(title)}</b>
    <small>${kinds[kind]}</small><span>${duration(total)}</span>${w?i('arrow'):''}</button>`;
 }).join('');
 return `<div class="page annual">
 <div class="annual-controls"><select id="annualYear" aria-label="统计年份">${years.map(y=>`<option value="${y}" ${y===year?'selected':''}>${y} 年</option>`).join('')}</select>
 <div class="segment">${act('selectMonth','全年',!month?'active':'','','data-value="0"')}${month?act('selectMonth',label,'active','',`data-value="${month}"`):''}</div>
 <span class="spacer"></span><small>按本地日期统计 · 仅计入实际播放时间</small></div>
 <div class="summary-values">${stats}</div>
 <div class="annual-charts">
  <section class="sheet"><div class="chart-head"><h3>每月观看时长</h3><small>选择月份查看明细</small></div>
  <div class="month-chart">${months}</div></section>
  <section class="sheet"><div class="chart-head"><h3>${label}分类占比</h3></div>${types}</section>
 </div>
 ${!all.total?`<div class="empty"><h2>这一年还没有计时记录</h2><p>从 ATF 启动 PotPlayer 后开始累计，旧的播放记录仍可在历史中查看。</p><button class="secondary" data-go="history">播放记录</button></div>`:`
 <section class="sheet activity-sheet"><div class="chart-head"><h3>观影日历</h3><small>选择日期查看当天的作品</small><span class="spacer"></span><div class="heat-key"><small>少</small>${[0,1,2,3,4].map(n=>`<span class="level-${n}"></span>`).join('')}<small>多</small></div></div>${activity(year,all.days,month,day)}</section>
 <section class="sheet time-list"><div class="chart-head">${day?`<h3>${Number(day.slice(5,7))} 月 ${Number(day.slice(8))} 日　${duration(detail.total)}</h3>${act('selectDay','返回'+label+'排行','link','','data-value=""')}`:`<h3>${label}观看最多</h3><small>按实际观看时长排序</small>`}</div>${top||'<small>本月还没有观影记录。</small>'}</section>`}
 </div>`;
}
