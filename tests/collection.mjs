import assert from 'node:assert/strict';
import {annualModel,annual,wall,duration} from '../ui/collection.js';
import {home,statusOptions,statuses} from '../ui/views.js';
import {hideBackdrop,protect} from '../ui/spoilers.js';
import {settings,sessionText} from '../ui/settings.js';
assert.equal(statuses[2],'已看完');
assert.equal(statuses[3],'正在看');
for(const n of [0,1,3,2,4,5]){
 const rows=[...statusOptions(n).matchAll(/<option value="(\d)"( selected)?>([^<]+)<\/option>/g)];
 assert.deepEqual(rows.map(m=>m[3]),['无状态','待看','正在看','已看完','搁置','弃看']);
 assert.deepEqual(rows.map(m=>Number(m[1])),[0,1,3,2,4,5]);
 assert.deepEqual(rows.filter(m=>m[2]).map(m=>m[3]),[statuses[n]]);
}
const account=(saved,display,key='bgm')=>sessionText({
 db:{settings:{bangumiUser:'demo',bangumiDisplay:display}},
 accounts:{[key]:{saved,state:saved?'active':'none',message:'验证通过'}}
},key);
assert.match(account(true,'试用<&>'),/用户名：试用&lt;&amp;&gt;/);
assert.match(account(true,''),/用户名：demo/);
assert.doesNotMatch(account(false,'旧名字'),/用户名：|旧名字/);
assert.doesNotMatch(account(true,'其他账号','tmdb'),/用户名：|其他账号/);
const source='https://art.atf.invalid/secret.jpg';
const anime={id:'one',kind:'anime',status:3,season:1,title:'A',backdrop:source,locked:[],lastPlay:'2026-12-28T17:00:00Z',
 episodes:[{number:1,title:'seen'},{number:2,title:'spoiler',summary:'plot',image:'still'}],
 files:[{id:'ep1',number:1,path:'seen',watched:true,subs:[]},{id:'ep2',number:2,fileName:'spoiler',path:'plot',caption:'spoiler',subs:[]}]};
const movie={id:'two',kind:'movie',title:'No local file',files:[{missing:true}]};
const db={works:[anime,movie],settings:{spoilerGuard:true,showSpotlight:true},viewing:[
 {day:'2025-12-31',playedMs:123456,workId:'one',kind:'anime',completed:1},
 {day:'2026-01-01',playedMs:50000,workId:'one',kind:'anime',completed:0},
 {day:'2026-02-01',playedMs:120000,workId:'one',kind:'anime',completed:1},
 {day:'2026-02-01',playedMs:6300000,workId:'two',kind:'movie',completed:1},
 {day:'2026-03-01',playedMs:7000,workId:'removed',kind:'tv',title:'Removed',completed:0}]};
const s={db,year:2026};
const normal={db:{...db,settings:{showSpotlight:true}}};
const settingsPage=p=>settings({db:{...db,settings:p,excluded:[],roots:[]},indexSize:5});
for(const bangumiMirror of [false,true]){
 const html=settingsPage({bangumiMirror});
 assert.match(html,/class="page settings">\s*<div class="setting-title setting-tools" id="networkHeading">/);
 assert.match(html,/网络设置<\/h2><button[^>]*data-act="network"[^>]*>.*?网络检测<\/button>/);
 assert.equal((html.match(/id="networkHeading"/g)||[]).length,1);
 assert.equal((html.match(/data-act="mirrorNetwork"/g)||[]).length,1);
 assert.match(html,/class="setting-row mirror-note"[\s\S]*?data-act="mirrorNetwork"[^>]*>.*?镜像检测<\/button>/);
 assert.ok(html.indexOf('class="setting-row network-source"')<html.indexOf('媒体位置'));
 assert.match(html,/媒体位置<\/h2>.*?data-act="scan"/);
}
const off=settingsPage({}),on=settingsPage({spoilerGuard:true});
assert.equal(off.match(/data-pref="spoilerGuard"/g)?.length,1);
assert.ok(off.indexOf('防剧透模式')<off.indexOf('媒体位置'));
assert.match(off,/role="switch" data-pref="spoilerGuard" aria-labelledby="spoilerTitle" aria-describedby="spoilerHelp"\s*>/);
assert.ok(off.includes('已关闭')&&off.includes('自动获取的横图')&&off.includes('文件名'));
assert.match(on,/data-pref="spoilerGuard"[^>]* checked/);
assert.ok(on.includes('已开启'));
assert.equal(hideBackdrop(anime,normal),false);
assert.ok(home(normal).includes(source));
assert.equal(protect(anime,normal),anime);
assert.equal(protect(anime,{db:{settings:{spoilerGuard:false}}}).episodes[1].summary,'plot');
assert.equal(hideBackdrop(anime,s),true);
assert.ok(!home(s).includes(source));
const redacted=protect(anime,s);
assert.ok(!JSON.stringify(redacted).includes('spoiler'));
assert.equal(redacted.episodes[0].title,'seen');
assert.equal(redacted.files[1].path,'');
assert.equal(redacted.episodes[1].summary,'');
assert.equal(protect(anime,{...s,revealed:'one'}).backdrop,source);
assert.equal(hideBackdrop({...anime,status:2},s),false);
assert.equal(hideBackdrop({...anime,approvedBackdrop:'another'},s),true);
assert.equal(hideBackdrop({...anime,approvedBackdrop:source},s),false);
assert.equal(hideBackdrop({...anime,locked:['backdrop']},s),false);
assert.equal(hideBackdrop({...anime,locked:['backdrop'],approvedBackdrop:'hidden'},s),true);
assert.equal(anime.episodes[1].title,'spoiler');
const summary=annualModel(db,2026);
assert.equal(summary.total,6477000);
assert.equal(summary.days.size,3);
assert.equal(summary.months[1],6420000);
assert.equal(summary.ranking[0].w.title,'No local file');
assert.equal(summary.byKind.tv,7000);
assert.equal(summary.episodes,1);
assert.equal(summary.films,1);
assert.equal(annualModel(db,2026,1).total,50000);
assert.equal(annualModel(db,2025).total,123456);
assert.equal(duration(6300000),'1 小时 45 分钟');
assert.ok(annual(s).includes('Removed'));
assert.equal(annualModel(db,2026,0,'2026-02-01').total,6420000);
const day=annual({...s,statsDay:'2026-02-01'});
assert.equal((day.match(/class="axis-month"/g)||[]).length,12);
assert.equal((day.match(/class="heat-cell/g)||[]).length,365);
assert.equal((day.match(/class="time-row"/g)||[]).length,2);
assert.ok(!day.includes('Removed'));
assert.ok(day.includes('data-value="2026-02-01" tabindex="0" aria-pressed="true"'));
const leap=annual({db:{...db,viewing:[{...db.viewing[1],day:'2012-02-29'}]},year:2012});
const yearOptions=[...leap.matchAll(/<option value="(\d+)"([^>]*)>([^<]*)<\/option>/g)];
assert.deepEqual(yearOptions.filter(([,,attr])=>attr.includes('aria-current="date"')).map(([,n])=>n),[String(new Date().getFullYear())]);
assert.deepEqual(yearOptions.filter(([,,attr])=>attr.includes('selected')).map(([,n,,text])=>[n,text]),[['2012','2012 年']]);
assert.equal((leap.match(/class="heat-cell/g)||[]).length,366);
assert.ok(leap.includes('--weeks:54'));
assert.ok(!wall(s).includes('No local file'));
assert.match(wall(s),/data-open="one"/);
assert.ok(!wall({...s,wallKind:'movie'}).includes('data-open="one"'));
console.log('PASS · account, spoiler, settings, network, wall, annual, monthly and daily checks');
