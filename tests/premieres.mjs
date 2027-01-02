import assert from 'node:assert/strict';
import {dateKey,airLabel,airState,monthRows,newMonth,premieres,premierePreview,showPreviewPoster,withSchedule,appendPremieres,acceptPremieres} from '../ui/premieres.js';
import {searchNames,queryFor,resourceButton,queryPicker} from '../ui/resources.js';
import {detail} from '../ui/detail.js';
let count=0;
const eq=(a,b)=>{assert.deepEqual(a,b);count++};
const ok=a=>{assert.ok(a);count++};
const d=new Date(2026,11,31,23,59,59),now='2026-12-31';
eq(dateKey(d),now);
eq(dateKey(new Date(2027,0,1,0,0,0)),'2027-01-01');
eq(airState('2027-01-01',now),'明日开播');
eq(airState('2027-01-03',now),'还有 3 天');
eq(airState('2028-03-01','2028-02-28'),'还有 2 天');
eq(airState('2026-12-31',now),'今日开播');
eq(airState('2026-11-30',now),'已开播');
eq(airState(null,now),'日期待定');
eq(airLabel(null),'开播日期待定');
eq(airLabel(now),'2026 年 12 月 31 日开播');
const p=newMonth(d);
eq([p.year,p.month],[2026,0]);
const initial=premieres({db:{works:[]}},d);
ok(initial.includes('在全年中搜索')&&initial.includes('data-act="wholeYear" aria-pressed="true"'));
ok(/data-act="chooseMonth" data-value="12" aria-pressed="false" aria-current="date"/.test(initial));
p.month=12;
const item=(id,day,heat,wishes,type='TV')=>({subject:{id,source:'bgm',title:'动画 '+id,original:'アニメ '+id,
 type,premiere:day,poster:'https://lain.bgm.tv/item/'+id,searchNames:[],summary:'简介 '+id},heat,wishes});
const entries=[item(3,now,220,11),item(4,'2026-12-08',160,21,'WEB'),
 item(5,'2026-12-18',22,22,'剧场版'),item(6,null,null,null),item(7,'2026-12-05',0,0,'其他'),
 item(8,'2026-12-08',101,92),item(10,'2026-12-09',99,13)];
const m=entries[0].subject;
m.title='夜与风';m.original='夜と風';
m.searchNames=[{text:'夜与风',language:'zh'},{text:'Yoru to Kaze',language:'roman'},
 {text:'Night & Wind',language:'en'},{text:'Night & Wind',language:'alias'}];
p.page={items:entries,year:2026,month:12,updated:d.toISOString(),complete:true};
const db={works:[{id:'keep',kind:'anime',bangumiId:4,status:3,files:[{}]},
 {id:'offline',kind:'anime',bangumiId:8,status:1,files:[{missing:true}]},
 {id:'unrelated',kind:'movie',source:'tmdbMovie',sourceId:3,files:[]}]};
const rows=(v={},today=now)=>monthRows({...p,...v},db,today).map(e=>e.subject.id);
eq(rows(),[3,4,8,10,6]);
eq(rows({order:'wishes'}),[8,4,10,3,6]);
eq(rows({order:'date'}),[4,8,10,3,6]);
eq(rows({group:'all'}),[3,4,8,10,5,7,6]);
eq(rows({group:'cinema'}),[5]);
eq(rows({filter:'owned'}),[4,8]);
eq(rows({filter:'fresh'}),[3,10,6]);
eq(rows({filter:'missing'}),[3,8,10]);
eq(rows({filter:'aired'},'2026-12-08'),[4,8]);
eq(rows({filter:'soon'},'2026-12-08'),[3,10]);
eq(rows({term:'NiGHt &wind'}),[3]);
eq(rows({term:'夜と'}),[3]);
eq(rows({term:'夜与'}),[3]);
eq(rows({term:'Ｙｏｒｕ'}),[3]);
eq(rows({term:'不存在'}),[]);
eq(entries.map(x=>x.subject.id),[3,4,5,6,7,8,10]);
const names=searchNames(m,{},3);
eq(names.nyaa,'Night & Wind 03');eq(names.dmhy,'夜与风 03');
eq(names.choices.filter(x=>x.name==='Night & Wind').length,1);
eq(searchNames(m,{},12.5).nyaa,'Night & Wind 12.5');
eq(searchNames({...m,searchNames:m.searchNames.slice(0,2)}).nyaa,'Yoru to Kaze');
eq(searchNames({title:'冰海战记',original:'ヴィンランド・サガ',bangumiId:240386},{english:{240386:['VINLAND SAGA']}}).nyaa,'VINLAND SAGA');
eq(searchNames({title:'夜与风',query:'X:\\Private\\file.mkv'}).nyaa,'夜与风');
eq(searchNames({title:'Fate/strange Fake',original:'Fate/strange Fake',searchNames:[{language:'alias',text:'FSF'}]}).nyaa,'Fate/strange Fake');
eq(searchNames({title:'夜与风',original:'夜と風',searchNames:[{language:'en',text:'https://example.org/'}]}).nyaa,'夜と風');
eq(searchNames({title:'测试',original:'Test',searchNames:[{language:'en',text:'a'.repeat(259)}]}).nyaa,'Test');
const node={dataset:{default:'Night'},closest:()=>({querySelector:()=>({value:'夜风'})})};
eq(queryFor(node),'夜风');
node.closest=()=>({querySelector:()=>({value:''})});eq(queryFor(node),'Night');
ok(queryPicker(searchNames(m)).includes('Night &amp; Wind'));
const s={premieres:p,db,id:'3',route:'preview'};
const preview=premierePreview(s,now);
ok(preview.includes('aria-label="系列作品" id="series" hidden'));
ok(preview.indexOf('id="series"')<preview.indexOf('同月新番'));
ok(!premierePreview({...s,id:'999999'},now).includes('id="series"'));
ok(premierePreview(s,now).includes('加入待看'));
ok(premierePreview(s,now).includes(resourceButton()));
ok(!premierePreview(s,now).includes('data-act="goResource"'));
ok(!premierePreview(s,'2026-12-30').includes(resourceButton()));
s.id='4';ok(!premierePreview(s,now).includes(resourceButton()));
s.id='6';ok(!premierePreview(s,now).includes(resourceButton()));
s.id='3';const w={bangumiId:3,title:'自定义片名'};
eq(withSchedule(w,{...s,backTo:'premieres'}).premiere,now);
eq(withSchedule(w,{...s,backTo:'home'}).premiere,undefined);
eq(w.premiere,undefined);
const html=premieres(s,d);
ok(html.includes('数据来源：Bangumi　·　'));
ok(html.includes('右键后选择「加入待看」'));
ok(html.includes('data-open="keep"'));
ok(html.includes('data-act="previewPremiere" data-value="3"'));
eq(html.match(/data-act="chooseMonth"/g)?.length,12);
function checkPeriodOrder(markup){
 const strip=markup.slice(markup.indexOf('class="month-strip"'),markup.indexOf('class="row wrap month-options"'));
 const controls=[...strip.matchAll(/id="monthYear"|data-act="(wholeYear|chooseMonth|refreshMonth)"(?: data-value="(\d+)")?/g)];
 eq(controls.map(([,act,month])=>month||act||'year').join(' '),'year wholeYear 1 2 3 4 5 6 7 8 9 10 11 12 refreshMonth');
 eq(strip.match(/aria-pressed="true"/g)?.length,1);
}
checkPeriodOrder(html);
// The marker follows the local calendar even while browsing a different year.
function yearChoices(markup){
 const list=markup.match(/<select id="monthYear"[^>]*>(.*?)<\/select>/s)[1];
 return [...list.matchAll(/<option value="(\d+)"([^>]*)>([^<]+)<\/option>/g)];
}
for(const [markup,current] of [[html,2026],[premieres(s,new Date(2027,0,1)),2027]]){
 const choices=yearChoices(markup);
 eq(choices.filter(([, ,attr])=>attr.includes('aria-current="date"')).map(([,value])=>value),[String(current)]);
 eq(choices.filter(([, ,attr])=>attr.includes('selected')).map(([,value])=>value),['2026']);
 ok(choices.every(([,value,,label])=>label===value+' 年'));
 eq(markup.match(/data-act="chooseMonth"[^>]*aria-current="date"/g)?.length||0,current===2026?1:0);
}
// Simulate loading a full-size portrait on a 150% display.
{
 let notify,layer,stopped=false;
 const draws=[],ctx={drawImage(...args){draws.push(args)}};
 const image={isConnected:true,naturalWidth:1366,naturalHeight:1948,classList:new Set(),
  after(node){layer=node;node.isConnected=true}};
 globalThis.devicePixelRatio=1.5;
 globalThis.requestAnimationFrame=fn=>fn();
 globalThis.ResizeObserver=class{
  constructor(fn){notify=(width,height)=>fn([{contentRect:{width,height}}])}
  observe(node,options){eq(node,image);eq(options.box,'device-pixel-content-box')}
  disconnect(){stopped=true}
 };
 globalThis.document={createElement:()=>({classList:new Set(),getContext:()=>ctx,setAttribute(){},remove(){layer=null}})};
 try{
  showPreviewPoster(image);
  notify(288,403.1875);
  eq([layer.width,layer.height,ctx.imageSmoothingEnabled,ctx.imageSmoothingQuality],[432,605,true,'high']);
  ok(layer.classList.has('ready')&&!image.classList.has('ready'));
  const [src,x,y,sw,sh,...dest]=draws[0];
  ok(src===image&&x===0&&y>0&&sw===1366&&Math.abs(2*y+sh-1948)<.001);
  eq(dest,[0,0,432,605]);
  notify(288,403.1875);eq(draws.length,1);
  notify(240,336);eq([layer.width,layer.height],[360,504]);
  notify(500,700);ok(!layer&&image.classList.has('ready'));
  image.isConnected=false;notify(0,0);ok(stopped);
 }finally{
  delete globalThis.devicePixelRatio;delete globalThis.requestAnimationFrame;
  delete globalThis.ResizeObserver;delete globalThis.document;
 }
}
// Public ratings on discovery cards are separate from the viewer's score.
const owned={...db.works[0],source:'bgm',sourceId:4,rating:7.3,score:10};
const rated=(rating,work=owned,month=12)=>({
 ...s,id:'4',db:{works:[work]},
 premieres:{...p,month,page:{...p.page,month,items:[
  {...entries[1],subject:{...entries[1].subject,rating}}
 ]}}
});
const ratedHtml=premieres(rated(8.6),d);
ok(!ratedHtml.includes('右键后选择「加入待看」'));
ok(/class="badge">.* 8\.6<\/span>/.test(ratedHtml));
ok(ratedHtml.includes('Bangumi 评分 8.6')&&ratedHtml.includes('class="month-mark"'));
ok(!ratedHtml.includes('Bangumi 评分 10'));
ok(premieres(rated(8.6,owned,0),d).includes('Bangumi 评分 8.6'));
ok(premieres(rated(null),d).includes('Bangumi 评分 7.3'));
for(const bad of [null,undefined,0,-1,12,'8.5','<b>8</b>',NaN]){
 const cards=premieres(rated(bad,{...owned,rating:null}),d);
 ok(!cards.includes('class="badge"')&&cards.includes('暂无公开评分'));
}
for(const other of [{sourceId:7},{source:'tmdbTv'},{source:'maze'}])
 ok(!premieres(rated(null,{...owned,...other}),d).includes('class="badge"'));
const handoff={...rated(8.6),backTo:'premieres'};
eq(withSchedule(owned,handoff).rating,8.6);
eq(withSchedule({...owned,source:'maze'},handoff).rating,7.3);
eq(owned.rating,7.3);
{
 const neutral={...owned,status:0};
 const db={settings:{filterPremiereScores:false},works:[neutral,{kind:'anime',status:1,bangumiId:8,source:'maze',sourceId:8,rating:10,score:10,files:[]}]};
 const page={...p.page,items:entries.map(e=>({...e,heat:e.heat==null?null:e.heat+200,subject:{...e.subject,rating:({3:7.1,6:8.9,8:0,10:7.3})[e.subject.id]}}))};
 for(const month of [0,12]){
  const query={...p,page,month,order:'score'};
  const ids=filter=>monthRows({...query,filter},db,now).map(e=>e.subject.id);
  eq(ids('all'),[6,4,10,3,8]);
  eq(ids('owned'),[8]);
  eq(ids('fresh'),[6,4,10,3]);
  const grid=premieres({db,premieres:query},d);
  ok(grid.includes('id="scoreLimit"')&&!grid.includes('id="scoreLimit" hidden'));
  const limited={works:db.works};
  eq(monthRows(query,limited,now).map(e=>e.subject.id),[4,3,8]);
  eq(monthRows({...query,filter:'fresh'},limited,now).map(e=>e.subject.id),[4,3]);
  eq(monthRows({...query,filter:'owned'},limited,now).map(e=>e.subject.id),[8]);
  ok(grid.includes('按评分从高到低')&&grid.includes('value="score" selected>评分'));
  ok(grid.includes('data-open="keep"')&&!grid.includes('无状态</span>'));
  ok(grid.indexOf('data-subject="6"')<grid.indexOf('data-subject="4"'));
 }
}
{
 const items=[null,0,6,299,300,301,411,undefined].map((heat,k)=>item(900+k,now,heat,0));
 items[4].subject.rating=10;
 items[5].subject.rating=8.6;
 const page={...p.page,items};
 for(const month of [0,12]){
  const query={...newMonth(d),month,order:'score',page};
  const all={works:[],settings:{filterPremiereScores:false}};
  eq(monthRows(query,db,now).map(e=>e.heat),[301,411]);
  eq(monthRows(query,all,now)[0].heat,300);
  eq(monthRows(query,all,now).length,items.length);
  for(const order of ['heat','date','wishes']){
   eq(monthRows({...query,order},db,now).length,items.length);
   ok(premieres({db,premieres:{...query,order}},d).includes('id="scoreLimit" hidden'));
  }
  const empty=premieres({db,premieres:{...query,term:'动画 904'}},d);
  ok(empty.includes('可以关闭「收藏超过 300 人」')&&empty.includes('0 部'));
  eq(monthRows({...query,term:'动画 904'},all,now).length,1);
  const cinema={...query,group:'cinema',page:{...page,items:[item(20,now,300,222,'剧场版'),item(21,now,301,1,'剧场版')]}};
  eq(monthRows(cinema,db,now).map(e=>e.subject.id),[21]);
  eq(monthRows({...cinema,order:'wishes'},db,now).map(e=>e.subject.id),[20,21]);
  eq(monthRows({...cinema,group:'all'},db,now).map(e=>e.subject.id),[21]);
 }
}
ok(premierePreview(rated(null),now).includes('aria-label="Bangumi 评分 7.3"'));
ok(premierePreview({...s,db:{works:[owned]},id:'3'},now).includes('Bangumi 评分 7.3'));
let appended='';
const grid={childElementCount:100,insertAdjacentHTML:(where,markup)=>{appended=markup}};
const nextBatch=rated(7.8,owned,0);
nextBatch.premieres.page.items=Array.from({length:101},(_,n)=>({...item(800+n,now,101-n,1),subject:{...m,id:800+n,rating:n===100?7.8:null}}));
appendPremieres({querySelector:s=>s==='.month-grid'?grid:{remove(){}}},nextBatch,now);
ok(appended.includes('data-subject="900"')&&appended.includes('Bangumi 评分 7.8'));
const yearState={...s,premieres:{...newMonth(d),month:0,page:{updated:now,complete:true,items:
 Array.from({length:180},(_,n)=>item(100+n,n===179?now:'2026-01-01',200+n,180-n))}}};
const yearHtml=premieres(yearState,d);
checkPeriodOrder(yearHtml);
ok(yearHtml.includes('data-act="wholeYear" aria-pressed="true"')&&yearHtml.includes('在全年中搜索'));
ok(yearHtml.includes('180 部')&&yearHtml.includes('data-subject="279"')&&!yearHtml.includes('data-subject="100"'));
eq(yearHtml.match(/class="tile month-card"/g)?.length,100);
const firstHundred=yearState.premieres.page.items.slice(0,100);
for(const month of [0,10]){
 const period={...newMonth(d),month,group:'all'};
 const current={...s,premieres:period};
 const batch={year:2026,month,updated:now,items:firstHundred,complete:false,nextOffset:100,total:180};
 acceptPremieres(period,batch,0);
 ok(premieres(current,d).includes('已加载 100 / 180'));
 const view={querySelector:q=>q==='.month-grid'?grid:{remove(){}}};
 eq(appendPremieres(view,current,now),100);
 eq(appendPremieres(view,{...current,monthBusy:true},now),0);
 period.term='no matches';
 ok(premieres(current,d).includes('加载更多')&&!premieres(current,d).includes('暂无收录'));
 eq(appendPremieres({querySelector:q=>q==='.month-grid'?null:{}},current,now),100);
 period.moreError='请求过多';
 ok(premieres(current,d).includes('重试')&&premieres(current,d).includes('请求过多'));
 period.term='';period.moreError='';
 const last={...batch,items:yearState.premieres.page.items.slice(100),nextOffset:0,complete:true};
 acceptPremieres(period,{...last,year:2025},100);
 acceptPremieres(period,last,99);
 eq(period.page.items.length,100);
 acceptPremieres(period,last,100);
 acceptPremieres(period,last,100);
 eq(period.page.items.length,180);
 eq(premieres(current,d).match(/class="tile month-card"/g)?.length,180);
 ok(!premieres(current,d).includes('more-premieres'));
}
eq(appendPremieres({querySelector:q=>q==='.month-grid'?grid:{remove(){}}},yearState,now),0);
eq(appended.match(/class="tile month-card"/g)?.length,80);
ok(appended.includes('data-subject="100"'));
yearState.premieres.order='score';
ok(premieres(yearState,d).includes('79 部'));
ok(premieres(yearState,d).includes('data-subject="201"')&&!premieres(yearState,d).includes('data-subject="200"'));
yearState.premieres.order='wishes';
ok(premieres(yearState,d).includes('data-subject="100"'));
yearState.premieres.term='动画 279';
ok(premieres(yearState,d).includes('data-subject="279"'));
ok(!premieres(yearState,d).includes('data-subject="100"'));
yearState.premieres.page=null;
ok(premieres(yearState,d).includes('2026 年 全年新番')&&!premieres(yearState,d).includes(' 0 月'));
// Resource controls always start collapsed. Available local episodes keep their play action.
const video={id:'ep1',number:1,path:'',fileName:'Test.mkv',subs:[],size:100};
const anime={...m,id:'entry',bangumiId:m.id,kind:'anime',premiere:'2020-07-01',status:1,
 locked:[],episodes:[],files:[video],total:12};
const localPage=(override={})=>detail({...anime,...override},{selected:{},db:{...db,settings:{spoilerGuard:true}}});
const regular=localPage();
const ratingButton=page=>page.split('data-act="review"')[1].split('</button>')[0];
for(const kind of ['anime','tv','movie']){
 for(const score of [1,8,10]){
  const page=localPage({kind,score});
  const chip=page.split('class="chip review-score"')[1]?.split('</span>')[0];
  ok(chip?.includes('<svg')&&chip.includes('</svg>'+score+' / 10'));
  ok(ratingButton(page).includes('class="ic fill"')&&ratingButton(page).includes('</svg>我的评分 '+score));
 }
 const commentOnly=localPage({kind,score:0,comment:'只有短评'});
 ok(!commentOnly.includes('review-score')&&ratingButton(commentOnly).includes('class="ic"'));
 const emptyReview=localPage({kind,score:0,comment:''});
 ok(emptyReview.includes('class="sheet review-card" data-act="review"')&&emptyReview.includes('尚未填写短评。'));
 ok(ratingButton(emptyReview).includes('class="ic"')&&ratingButton(emptyReview).endsWith('</svg>我的评分'));
 eq(emptyReview.includes('class="sync-strip"'),kind==='anime');
 if(kind==='anime'){
  const strip=emptyReview.split('class="sync-strip"')[1].split('</div>')[0];
  ok(strip.includes('<img class="bangumi-tv" src="assets/bangumi.ico"')&&!strip.includes('<button')&&!strip.includes('>B</'));
 }
}
ok(regular.includes('data-act="play"')&&regular.indexOf('data-act="play"')<regular.indexOf(resourceButton()));
ok(regular.includes('data-num="2"')&&!regular.includes('Test.mkv'));
for(const override of [{},{premiere:''},{kind:'tv'},{kind:'movie'},{premiere:'2999-01-01'},{files:[]},{files:[{...video,missing:true}]}]){
 const page=localPage(override);
 eq(page.match(/class="primary resource-button"/g)?.length,1);
 ok(page.indexOf(resourceButton())>page.indexOf('class="row wrap detail-actions"')&&page.indexOf(resourceButton())<page.indexOf('id="status"'));
 ok(!page.includes('data-act="goResource"')&&!page.includes('自动选名')&&!page.includes('id="keyword"'));
}
m.title='<script>bad()</script>';m.summary='<img onerror="bad()">';m.tags='<b id="bad">';
m.searchNames.push({text:'"><input id="bad">',language:'alias'});
for(const text of [premierePreview(s,now),premieres(s,d)]){
 ok(!text.includes('<script>')&&!text.includes('<img onerror')&&!text.includes('id="bad"'));
 ok(text.includes('&lt;script&gt;'));
}
p.page.complete=false;p.page.warning='网络错误';
ok(premieres(s,d).includes('仅显示已加载的条目'));
p.page=null;p.error='错误';ok(premieres(s,d).includes('重新加载'));
console.log('PASS · '+count+' monthly ranking, date, navigation, title and resource checks');
