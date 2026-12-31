import assert from 'node:assert/strict';
import {shelfStop,pageStop,turnShelf} from '../ui/shelves.js';

const row={step:150,page:900,max:2250};
let checks=0;
function expect(actual,expected){
 assert.equal(actual,expected);
 checks++;
}
// Snap only to the closest visible anchor, even for a long drag.
for(const [position,stop] of [
 [-500,0],[0,0],[52,0],[74,0],[75,150],[76,150],[149,150],[224,150],
 [235,300],[310,300],[590,600],[1210,1200],[1850,1800],[2250,2250],[3000,2250]
])expect(shelfStop(row,position),stop);
expect(pageStop(row,300,-1),0);
expect(pageStop(row,300,1),1200);
expect(shelfStop({...row,max:70},36),70);
expect(shelfStop({...row,max:70},34),0);
expect(shelfStop({...row,max:340},319),300);
expect(shelfStop({...row,max:340},321),340);
// A partial page must not cause the return trip to shift the preceding stops.
// Include fractional pitches at non-integer Windows display scales.
for(const {step,page,max,stops} of [
 {step:138,page:1104,max:1837,stops:[0,1104,1837]},
 {step:155.5,page:1088.5,max:2177,stops:[0,1088.5,2177]},
 {step:170,page:1020,max:2086,stops:[0,1020,2086]},
 {step:152.25,page:913.5,max:3561,stops:[0,913.5,1827,2740.5,3561]},
 {step:138,page:1104,max:42,stops:[0,42]}
]){
 for(let n=0;n<stops.length;n++){
  for(const dir of [-1,1]){
   const next=stops[Math.min(Math.max(n+dir,0),stops.length-1)];
   expect(pageStop({step,page,max},stops[n],dir),next);
  }
 }
 const anchors=[...Array.from({length:Math.floor(max/step)+1},(_,n)=>n*step),max];
 for(let pos=-step;pos<=max+step;pos+=11.75){
  const bounded=Math.min(max,Math.max(0,pos)),distance=v=>Math.abs(v-bounded);
  expect(distance(shelfStop({step,max},pos)),Math.min(...anchors.map(distance)));
 }
}
// Geometry counts only fully visible posters, including the spaces between
// them. Hidden and short rows do not start an animation.
const tile={width:'126px'};
const rail={querySelector:()=>tile,scrollWidth:2234,clientWidth:811,
 scrollLeft:0,dataset:{},paddingLeft:'3px',paddingRight:'3px',columnGap:'24px'};
globalThis.getComputedStyle=el=>el;
globalThis.matchMedia=()=>({matches:true});
turnShelf(rail,1,{motion:false});
expect(rail.scrollLeft,750);
turnShelf(rail,1,{motion:true});
expect(rail.scrollLeft,1423);
turnShelf(rail,-1,{motion:true});
expect(rail.scrollLeft,750);
turnShelf(rail,-1,{motion:true});
expect(rail.scrollLeft,0);
// A system preference can change between two animation frames.
let next;
const media={matches:false};
globalThis.matchMedia=()=>media;
globalThis.requestAnimationFrame=fn=>{next=fn;return 1};
globalThis.cancelAnimationFrame=()=>{next=null};
rail.isConnected=true;
turnShelf(rail,1,{motion:true});
expect(rail.dataset.shelfMotion,'settle');
media.matches=true;
next(performance.now()+10);
expect(rail.scrollLeft,750);
expect(rail.dataset.shelfMotion,undefined);
expect(next,null);
rail.scrollLeft=0;
rail.scrollWidth=rail.clientWidth;
turnShelf(rail,1,{motion:true});
expect(rail.scrollLeft,0);
expect(rail.dataset.shelfMotion,undefined);
console.log('PASS · '+checks+' shelf drag, nearest stop, arrow, edge and reduced motion checks');
