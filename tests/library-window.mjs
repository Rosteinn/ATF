import assert from 'node:assert/strict';
import {visibleRange} from '../ui/library-window.js';
import {library} from '../ui/views.js';

// One-column lists and fluid grids. Keep every visible row and reserve the
// correct space for both the skipped rows and a partially populated last row.
for(const count of [97,1000,1201,10003])
for(const columns of [1,3,7,9,14])
for(const pitch of [103.171875,277.40625,420.5])
for(const height of [170,753,1400]){
  const rows=Math.ceil(count/columns),total=rows*pitch;
  for(const top of [-600,0,pitch*1.25,total*.71,total-height,total+500]){
    const {start,end,before,after}=visibleRange(count,columns,pitch,height,top);
    const first=Math.max(0,Math.min(total-height,top));
    assert.equal(start%columns,0);
    assert.ok(end===count||end%columns===0);
    assert.ok(start>=0&&start<end&&end<=count);
    assert.ok(start<=Math.floor(first/pitch)*columns);
    assert.ok(end>=Math.min(count,Math.ceil((first+height)/pitch)*columns));
    assert.equal(before+Math.ceil((end-start)/columns)*pitch+after,total);
    assert.ok(end-start<=columns*(2*Math.ceil(height/pitch)+6));
  }
}

const works=Array.from({length:201},(_,n)=>({
  title:'作品 '+n,id:'w'+n,kind:n%2?'anime':'tv',status:n%6,files:[],
  added:new Date(1700000000000+n*3600000).toISOString(),lastPlay:'2025-05-01T12:00:00Z'
}));
for(const route of ['anime','status','history','search','all'])
for(const layout of ['grid','list']){
  const settings={libraryOrder:'manual',statusPriority:'wish',manualOrder:['w9','w3','w7']};
  const s={db:{works,settings},route,layout,search:'作品',filter:''};
  const plan={},initial=library(s,plan),full=library(s);
  assert.equal(plan.count,route==='anime'?100:201);
  assert.equal(plan.manual,route!=='history');
  assert.ok(initial.length<full.length/2);
  assert.equal(initial.replace(plan.markup(0,16),plan.markup(0,plan.count)),full);
  assert.equal(plan.markup(0,51)+plan.markup(51,118)+plan.markup(118,plan.count),plan.markup(0,plan.count));
  const small={...s,db:{...s.db,works:works.slice(0,96)}},noPlan={};
  assert.equal(library(small,noPlan),library(small));
  assert.deepEqual(noPlan,{});
}
console.log('PASS · large library · row coverage, scroll range, sorting, search, history and status controls');
