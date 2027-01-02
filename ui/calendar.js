import {act,esc,ico,i,poster,showTitle} from './views.js';

const weekdays=['周一','周二','周三','周四','周五','周六','周日'];
const pad=n=>String(n).padStart(2,'0');
const key=d=>[d.getFullYear(),pad(d.getMonth()+1),pad(d.getDate())].join('-');
const dateText=d=>d?Number(d.slice(5,7))+' 月 '+Number(d.slice(8))+' 日':'';
const shift=(d,n)=>new Date(d.getFullYear(),d.getMonth(),d.getDate()+n,12);
const weekday=d=>(d.getDay()+6)%7;

function schedule(db,w,now){
 const week=db.calendar;
 const age=now-Date.parse(week?.updated||'');
 const slot=age<8*86400000?week?.items?.find(x=>x.id===w.bangumiId):null;
 const premiere=slot?.premiere||w.premiere;
 const dates=(w.episodes||[]).filter(e=>e.airDate&&e.number>0).sort((a,b)=>a.airDate.localeCompare(b.airDate)||a.number-b.number);
 const last=dates.at(-1);
 const today=key(now),next=dates.find(e=>e.airDate>=today);
 const finished=w.total>0&&!w.provisionalTotal&&last&&
  (last.number===w.total||new Set(dates.map(e=>e.number).filter(Number.isInteger)).size===w.total);
 const over=finished&&last.airDate<today;
 function onDay(date){
  const stamp=key(date);
  const episodes=dates.filter(e=>e.airDate===stamp);
  if(episodes.length)return episodes.map(e=>({w,number:e.number,stamp}));
  if(!dates.some(e=>e.number===1)&&premiere===stamp)return [{w,number:1,stamp,opening:true}];
  if(!slot||slot.weekday!==weekday(date)+1||premiere&&premiere>stamp)return [];
  if(finished&&last.airDate<stamp)return [];
  // An actual dated episode in this broadcast week supersedes the recurring weekday.
  const start=shift(date,-weekday(date));
  if(dates.some(e=>e.airDate>=key(start)&&e.airDate<=key(shift(start,6))))return [];
  return [{w,stamp,weekly:true}];
 }
 return {onDay,slot,premiere,over,next,dates};
}
// A dated episode already supplies this week's slot without a network request.
export function needsCalendar(s,now=new Date()){
 if(!['home','detail'].includes(s.route)||!s.db.settings.fetchMetadata||
    now-Date.parse(s.db.calendar?.updated)<6*3600000)return false;
 const start=shift(now,-weekday(now)),first=key(start),last=key(shift(start,6)),today=key(now);
 return s.db.works.some(w=>{
  if(w.kind!=='anime'||!w.bangumiId||![1,3].includes(w.status)||s.route==='detail'&&s.id!==w.id)return false;
  const {over,premiere,dates}=schedule(s.db,w,now);
  if(over||premiere&&premiere>today)return false;
  return !dates.some(e=>e.airDate>=first&&e.airDate<=last);
 });
}
export function calendarModel(db,now=new Date()){
 const start=shift(now,-weekday(now));
 const data=db.works.filter(w=>w.kind==='anime'&&[1,3].includes(w.status)).sort((a,b)=>b.status-a.status)
  .map(w=>schedule(db,w,now));
 return Array.from({length:7},(_,n)=>{
  const date=shift(start,n);
  return {date:key(date),label:weekdays[n],day:date.getDate(),today:n===weekday(now),items:data.flatMap(x=>x.onDay(date))};
 });
}
function description(row,today){
 if(row.weekly)return '每周排期 · 集号待定';
 const local=row.w.files?.find(v=>v.number===row.number&&!v.missing);
 const progress=local?(local.watched?'已看':'本地可播'):row.stamp>today?'待播出':row.stamp===today?'今日排期':'暂无文件';
 return (row.opening?'首播':'第 '+row.number+' 集')+' · '+progress;
}
export function calendarHome(s,now=new Date(),days=calendarModel(s.db,now)){
 if(!s.db.works.some(w=>w.kind==='anime'&&[1,3].includes(w.status)))return '';
 const n=days.reduce((sum,d)=>sum+d.items.length,0);
 const today=key(now);
 const active=days.find(d=>d.date===s.day)||days.find(d=>d.date>=today&&d.items.length)||days.find(d=>d.items.length)||days[weekday(now)];
 const status=s.calendarError?'上次更新未完成':s.db.calendar?.updated?'Bangumi · '+dateText(key(new Date(s.db.calendar.updated)))+' 更新':'本地排期';
 return `<section class="shelf air-week" aria-label="追番日历">
  <div class="shelf-head"><h2 class="shelf-link">追番日历</h2>
  <small>${n?dateText(days[0].date)+' 至 '+dateText(days[6].date):'本周暂无追番排期'}</small>
  <div class="spacer"></div><button class="link" data-go="premieres">浏览新番 ${i('arrow')}</button>${n?act('today','今天','link'):''}${ico('updateCalendar','更新日历 · '+status,'sync')}</div>
  ${!n?'':`<div class="week-switch">${days.map(d=>`<button data-act="day" data-value="${d.date}" aria-pressed="${active===d}" title="${dateText(d.date)} · ${d.items.length} 项">
    <span>${d.today?'今天':d.label}</span><b>${d.day}</b>${d.items.length?`<sup>${d.items.length}</sup>`:''}</button>`).join('')}</div>
    <div class="week-items">${active.items.map(row=>`<button class="air-item" data-open="${row.w.id}">${poster(row.w,true)}
     <span><b class="trim">${esc(showTitle(row.w))}</b><small class="trim">${esc(description(row,today))}</small></span>${i('arrow')}</button>`).join('')||'<small>当天没有已收藏的番剧更新。</small>'}</div>`}
 </section>`;
}
export function calendarDetail(s,w,now=new Date()){
 if(w.kind!=='anime')return '';
 const {slot,premiere,next,over}=schedule(s.db,w,now);
 const today=key(now);
 if(over||!slot&&!next||premiere&&premiere>today)return '';
 const detail=next?dateText(next.airDate)+'　'+description({w,number:next.number,stamp:next.airDate},today):'具体分集日期待公布';
 return `<div class="air-detail">${i('calendar')}<b>${slot?'每'+weekdays[slot.weekday-1]+'更新':'追番日历'}</b><span>${esc(detail)}</span><div class="spacer"></div>${ico('updateCalendar','更新日历','sync')}</div>`;
}
