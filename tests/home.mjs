// Optional frontend checks. Run from the repository root with Node.js 22 or newer.
import assert from 'node:assert/strict';
import {latestFive,home} from '../ui/views.js';
const date=n=>new Date(Date.UTC(2026,0,10-n)).toISOString();
const art=n=>'https://art.atf.invalid/art-'+n+'.jpg';
const newWork=n=>({
  id:String(n),title:'Title '+n,kind:'anime',season:1,source:'bgm',sourceId:20+n,
  lastPlay:date(n),added:date(-n),status:n%2===0?2:3,files:[],backdrop:art(n),poster:art('poster'+n)
});
const list=[...Array(7).keys()].map(newWork).reverse();
const view=(works,showSpotlight=true)=>home({db:{works,settings:{showSpotlight}},selected:{}});
const cards=html=>[...html.matchAll(/class="slide" data-slide="\d+" data-id="(\d+)"/g)].map(x=>x[1]);
assert.deepEqual(latestFive(list).map(w=>w.id),['0','1','2','3','4']);
assert.deepEqual(cards(view(list)),['0','1','2','3','4']);
assert.deepEqual(cards(view(list,false)),[]);
assert.deepEqual(cards(view(list.map(w=>({...w,lastPlay:null})))),[]);
assert.ok(!view(list.map(w=>({...w,lastPlay:null}))).includes('class="spotlight"'));
assert.ok(!view([]).includes('<img'));
assert.match(view([]),/class="page empty-library"/);
assert.deepEqual(cards(view(list.map(w=>({...w,backdrop:Number(w.id)<5?'':w.backdrop})))),[]);
assert.deepEqual(cards(view(list.map(w=>({...w,backdrop:Number(w.id)%2===0?w.backdrop:''})))),['0','2','4']);
assert.deepEqual(cards(view([{...list[6],id:'90',lastPlay:date(3)},...list])),['0','1','2','3','4']);
assert.equal(latestFive([{...newWork(4),lastPlay:'missing'},newWork(1)]).length,1);
assert.equal(latestFive([{...newWork(2),season:2,id:'42'},newWork(2)]).length,2);
assert.ok(!view(list.map(x=>({...x,backdrop:'https://example.invalid/other.png'}))).includes('class="spotlight"'));
const timetable=[{...newWork(3),lastPlay:'2026-03-04T10:00:00+08:00'},{...newWork(7),lastPlay:'2026-03-04T05:00:00Z'}];
assert.equal(latestFive(timetable)[0].id,'7');
assert.ok(!view([{...newWork(8),title:'<script>foo</script>'}]).includes('<script>'));
console.log('PASS · 15 homepage checks');
