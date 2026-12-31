import assert from 'node:assert/strict';
import {bangumiIdentity,bangumiName,home} from '../ui/views.js';
import {pendingEpisodeCount} from '../ui/viewing.js';

globalThis.document={querySelector:()=>null};
const {detail}=await import('../ui/detail.js');
delete globalThis.document;

const account={saved:true};
const settings={bangumiUser:'demo',bangumiDisplay:'  用户 <昵称>  ',showSpotlight:true};
const s={db:{settings,works:[]},accounts:{bgm:account},bangumi:true,selected:{}};
const entry={id:'demo',title:'Title',kind:'anime',source:'bgm',sourceId:99,bangumiId:99,
  status:1,confirmed:true,locked:[],episodes:[],files:[],account:'demo',cloudProgress:0,
  lastSync:'2026-03-03T12:00:00Z',lastPlay:'2026-03-03T11:00:00Z',backdrop:'https://art.atf.invalid/test.jpg'};
const ready={id:'ready',fileName:'video.mkv',size:12345,subs:[],number:1};
const edit={...ready,progressDirty:true};
const data={...entry,episodes:[{id:61,number:1}],files:[edit,{...edit,id:'second-version'}]};
assert.equal(pendingEpisodeCount(data),1);
assert.equal(pendingEpisodeCount({...data,sourceId:98}),0);
assert.equal(pendingEpisodeCount({...data,episodes:[...data.episodes,{id:62,number:1}]}),0);
assert.equal(pendingEpisodeCount({...data,episodes:[...data.episodes,{id:61,number:2}]}),0);
const offline={...ready,id:'offline',number:2,missing:true};
const partial={...entry,total:12,episodes:[{id:1,number:1},{id:2,number:2},{id:3,number:2}]};
assert.match(detail(partial,s),/缺少 2 集 · 仅统计已收录的 2 集/);
assert.doesNotMatch(detail({...partial,kind:'movie'},s),/missing-list/);
const variants=[offline,ready,{...ready,id:'hd',number:2},{...ready,id:'op',number:null},{...ready,id:'ed',number:null}];
const buttons=w=>[...detail(w,s).matchAll(/class="episode [^"]*" data-act="select" data-file="([^"]+)"/g)].map(m=>m[1]);
assert.deepEqual(buttons({...entry,files:variants}),['hd','ready','op','ed']);
assert.deepEqual(buttons({...entry,files:variants,kind:'movie'}),['offline','ready','hd','op','ed']);
assert.match(detail({...partial,files:variants.slice(0,2)},s),/缺少 1 集 · 仅统计已收录的 2 集/);
assert.doesNotMatch(detail({...partial,files:variants},s),/missing-list/);
const play=body=>body.split('class="row wrap detail-actions">')[1].split('</button>')[0];
const unavailable=button=>{
  assert.match(button,/data-act="play" disabled/);
  assert.match(button,/无本地资源/);
  assert.doesNotMatch(button,/data-file|继续播放|继续观看/);
};

for(const kind of ['anime','movie','tv']){
  for(const files of [[],[offline]]){
    const item={...entry,kind,files,lastVideo:'offline'};
    const html=detail(item,s);
    unavailable(play(html));
    assert.match(html,/无本地资源<\/button><button[^>]+data-act="resource"/);
    unavailable(home({...s,db:{settings,works:[item]}}).split('class="play-now')[1].split('</button>')[0]);
  }
  const item={...entry,kind,files:[offline,ready],lastVideo:'offline'};
  const active=play(detail(item,s));
  assert.match(active,/data-file="ready"/);
  assert.match(active,kind==='movie'?/使用 PotPlayer 播放/:/继续播放/);
  assert.doesNotMatch(active,/disabled|无本地资源/);
  s.selected.demo='offline';
  unavailable(play(detail(item,s)));
  assert.match(play(detail({...item,files:[{...offline,missing:false},ready]},s)),/data-file="offline"/);
  delete s.selected.demo;
}

assert.match(detail(entry,s),/class="sync-strip"[^]*?>用户 &lt;昵称&gt;<\/b><span class="bangumi-subject">Bangumi #99<\/span>/);
assert.doesNotMatch(bangumiIdentity(s,99),/<昵称>/);
assert.match(bangumiIdentity(s,null,true),/用户名：用户 &lt;昵称&gt;/);
settings.bangumiDisplay=' ';
assert.equal(bangumiName(s),'demo');
assert.match(detail({...entry,account:'another'},s),/账户已变更/);
const restored=detail({...entry,account:'',cloudProgress:8,private:false},s);
assert.doesNotMatch(restored,/最近同步|云端 8 集| · 公开/);
assert.match(restored,/云端状态待核对/);
account.saved=false;s.bangumi=false;
assert.equal(bangumiName(s),'');
assert.match(bangumiIdentity(s,99),/>Bangumi<\/b><span class="bangumi-subject">#99<\/span>/);
assert.match(detail(entry,s),/账户未连接/);
assert.doesNotMatch(detail(entry,s),/最近同步/);
console.log('PASS · library detail, identity and local playback availability across all three media types');
