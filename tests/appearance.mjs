import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {crop,acrylic} from '../ui/frost.js';
let count=0;
const check=predicate=>{assert.ok(predicate);count++};
// Test the shipped palette. The backdrop can be as bright as solid white.
const css=readFileSync(new URL('../ui/theme.css',import.meta.url),'utf8');
const palette=block=>Object.fromEntries([...block.matchAll(/--([a-z-]+):#([a-f0-9]{3,8})(?=[;}])/gi)]
 .map(([,key,value])=>[key,value.length===3?value.replace(/./g,'$&$&'):value]));
const light=palette(css.split('@media')[0]);
const dark=palette(css.split('@media(prefers-color-scheme:dark)')[1].split('@media')[0]);
const rgb=color=>color.match(/../g).slice(0,3).map(s=>parseInt(s,16));
function luminance(triple){
 const [r,g,b]=triple.map(n=>n/255).map(c=>c<=.04045?c/12.92:((c+.055)/1.055)**2.4);
 return .2126*r+.7152*g+.0722*b;
}
function contrast(a,b){
 const x=luminance(a),y=luminance(b);
 return (Math.max(x,y)+.05)/(Math.min(x,y)+.05);
}
for(const colors of [light,dark]){
 for(const surface of ['canvas','surface','elevated','control']){
  for(const text of ['ink','secondary','muted']){
   const ratio=contrast(rgb(colors[text]),rgb(colors[surface]));
   assert.ok(ratio>=4.5,text+' on '+surface+' has contrast '+ratio);count++;
  }
 }
 for(const [text,bg] of [['on-accent','accent'],['warning','warning-bg'],['success','success-bg'],['error','error-bg'],['accent','selected']]){
  check(contrast(rgb(colors[text]),rgb(colors[bg]))>=4.5);
 }
}
const detail=readFileSync(new URL('../ui/detail.css',import.meta.url),'utf8');
const [,shade,opacity]=detail.match(/#([a-f0-9]{6})([a-f0-9]{2}) 55%/i);
const overWhite=rgb(shade).map(n=>255+(n-255)*parseInt(opacity,16)/255);
check(contrast(rgb(dark.ink),overWhite)>=4.5&&contrast(rgb(dark.secondary),overWhite)>=4.5);
const a=crop(1920,1080,1440,540,0);
const b=crop(1920,1080,1440,540,100);
const c=crop(2000,600,800,500,50);
check(a.reflect&&a.y===0&&a.width===1920);
check(!b.reflect&&b.y>a.y&&Math.abs(b.y+b.height-360)<.001);
check(Math.abs(c.width-960)<.001&&Math.abs(c.x-520)<.001);
const W=128,H=6;
function pixels(left,right){
 const data=new Uint8ClampedArray(W*H*4);
 for(let j=0;j<W*H;j++)data.set([...(j%W<W/2?left:right),255],j*4);
 return data;
}
const warm=pixels([225,153,95],[23,78,165]);
const title=acrylic(warm,1320,72,1239);
const lighter=acrylic(warm,1320,72,1239,true);
const at=(x,y=2)=>4*(W*y+x);
check(title.length===W*H*4&&title.every((x,i)=>i%4!==3||x===255));
check([...title.slice(0,4)].join(',')==='243,243,243,255');
check(title[at(26)+2]>title[at(26)]&&title[at(82)]>title[at(82)+2]);
check(title[at(65)]>title[at(35)]&&title[at(65)]<title[at(96)]);
check(lighter[at(25)]>title[at(25)]);
const black=acrylic(pixels([0,0,0],[0,0,0]),1300,72,1219);
check(black[at(125,5)]>=130);
check(black[at(17,5)]>=182&&black[at(22,5)]>=182);
check(black[at(20,5)]>black[at(29,5)]&&black[at(29,5)]>black[at(40,5)]);
check(black[at(80,5)]<black[at(80,0)]);
const darkTitle=acrylic(warm,1320,72,1239,false,true);
check([...darkTitle.slice(0,4)].join(',')==='24,22,22,255');
check(darkTitle[at(26)+2]>darkTitle[at(26)]&&darkTitle[at(82)]>darkTitle[at(82)+2]);
const white=acrylic(pixels([255,255,255],[255,255,255]),1300,72,1219,false,true);
check(white[at(18,5)]<76&&white[at(125,5)]<76);
check(white[at(80,5)]>white[at(80,0)]&&white[at(80,5)]<135);
const pref={matches:false,addEventListener(){}};
globalThis.matchMedia=()=>pref;
globalThis.document={documentElement:{}};
globalThis.window={addEventListener(){}};
const {duration,transition,coverClip,whenSettled,deferTravel,changeTarget}=await import('../ui/motion.js');
const settings={motion:true,motionStyle:'soft'};
for(const [src,dst] of [['anime','detail'],['detail','detail'],['detail','preview'],['preview','preview'],['preview','detail'],['wall','detail'],['premieres','preview']]){
 check(duration(settings,dst,src)===400);
 check(duration(settings,src,dst,true)===340);
}
check(duration({...settings,motionStyle:'slow'},'detail','anime')===544);
check(duration({...settings,motionStyle:'slow'},'detail','detail',true)===462);
const view={top:0,left:72,bottom:750,right:1200};
const portrait={top:-225,bottom:75,left:120,right:320,width:200,height:300};
check(coverClip(portrait,view)==='inset(75% 0% 0% 0%)');
check(coverClip({...portrait,top:-300,bottom:0},view)===null);
check(coverClip({...portrait,top:0,bottom:300},view)==='');
check(coverClip({...portrait,top:600,bottom:900},view)==='inset(0% 0% 50% 0%)');
check(coverClip(portrait,view,{...view,left:220})==='inset(75% 0% 0% 50%)');
check(coverClip(portrait,view,{...view,right:120})===null);
check(duration(settings,'anime','anime')===300);
check(duration({motion:false},'detail','home')===0);
pref.matches=true;check(duration(settings,'home','detail')===0);
let committed=0;
const navigate=()=>transition({}, {db:{settings},route:'home'},{route:'detail'},()=>committed++);
navigate();check(committed===1);
pref.matches=false;navigate();check(committed===2);
const root=document.documentElement={dataset:{},style:{setProperty(){},removeProperty(){}}};
let pending=false,finishFade;
const compatible={animate(){
  const finished=new Promise(resolve=>{finishFade=resolve});
  return {finished,cancel:finishFade};
}};
const fallback=()=>transition(compatible,{db:{settings},route:'home'},{route:'detail'},()=>committed++);
fallback();check(committed===3&&root.dataset.moving==='fade');
check(deferTravel(()=>{pending=true}));changeTarget();await whenSettled();
check(!pending&&!root.dataset.moving);
fallback();deferTravel(()=>{pending=true});finishFade();await whenSettled();
check(pending&&committed===4&&!root.dataset.moving);
document.hidden=true;fallback();check(committed===5&&!root.dataset.moving);
console.log('PASS · '+count+' artwork tint, placement, readability and motion checks');
