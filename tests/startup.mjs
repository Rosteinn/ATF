import assert from 'node:assert/strict';
import {artworkPlan,warmImage} from '../ui/startup.js';

const asset=c=>'https://art.atf.invalid/'+c.repeat(64)+'.jpg';
const works=[
 {id:'one',backdrop:asset('1'),poster:asset('2'),status:3},
 {id:'two',backdrop:asset('3'),poster:asset('4'),status:2},
 {id:'three',backdrop:'https://image.tmdb.org/t/p/original/movie.jpg',logo:'file:///test.jpg'},
 {id:'four',backdrop:asset('5'),locked:['backdrop']},
 {id:'five',backdrop:asset('6'),poster:asset('7')}
];
const state={db:{works,settings:{spoilerGuard:true}},revealed:'one'};
let visible=['two','one','two','three','four'];
const view={querySelectorAll:selector=>selector==='img'?[{src:asset('2')}]:visible.map(open=>({dataset:{open}}))};
assert.deepEqual(artworkPlan(view,state).map(x=>x.url),[asset('3'),asset('4'),asset('5')]);
state.db.settings.spoilerGuard=false;
assert.deepEqual(artworkPlan(view,state).map(x=>x.url),[asset('3'),asset('4'),asset('1'),asset('5')]);
visible=[];
for(let i=0;i<900;i++){
 visible.push('work'+i);
 works.push({id:visible.at(-1),poster:'https://art.atf.invalid/'+i.toString(16).padStart(64,'0')+'.jpg'});
}
assert.equal(artworkPlan(view,state).length,12);
let created=0,decoded=0,cancelled=0;
globalThis.Image=class{
 constructor(){created++}
 set src(url){
  assert.equal(url,asset('a'));assert.equal(this.crossOrigin,'anonymous');assert.equal(this.fetchPriority,'low');
  this.naturalWidth=1280;this.naturalHeight=720;
  queueMicrotask(()=>this.onload?.());
 }
 decode(){decoded++;return Promise.resolve()}
 removeAttribute(){cancelled++}
};
const ctrl=new AbortController(),bytes=1280*720*4;
for(const url of ['https://image.tmdb.org/t/p/original/x.jpg','file:///x.jpg',asset('X'),asset('a')+'?query']){
 assert.equal(await warmImage(url,bytes,ctrl.signal),null);
}
assert.equal(created,0);
assert.equal(await warmImage(asset('a'),bytes-1,ctrl.signal),null);
assert.equal(decoded,0);
assert.equal((await warmImage(asset('a'),bytes,ctrl.signal)).bytes,bytes);
assert.equal(decoded,1);
const pending=warmImage(asset('a'),bytes,ctrl.signal);
ctrl.abort();
assert.equal(await pending,null);
assert.equal(await warmImage(asset('a'),bytes,ctrl.signal),null);
assert.equal(created,3);assert.equal(cancelled,2);
console.log('PASS · startup image priority, cap, spoiler policy, local paths and cancellation');
