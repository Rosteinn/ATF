import assert from 'node:assert/strict';
import {localBackdrop,bindBackdropHint,primeDetailText,primeDetailPaint} from '../ui/detail-ready.js';
import {createFrost} from '../ui/frost.js';

let checks=0;
const eq=(value,expected)=>{assert.deepEqual(value,expected);checks++};
const art=(c,ext='jpg')=>'https://art.atf.invalid/'+c.repeat(64)+'.'+ext;
const a=art('A'),b=art('b','webp');
const item={id:'one',status:3,backdrop:a,locked:[],files:[]};
globalThis.document={hidden:false,documentElement:{dataset:{}},createElement(){return {style:{},setAttribute(){}}}};
const state={route:'home',db:{settings:{motion:true},works:[item]}};
const choose=(backdrop,extra={})=>localBackdrop({...item,backdrop,...extra},state);
eq(choose(a),a);
eq(choose(b),b);
for(const src of [null,'','file:///a.jpg','https://image.tmdb.org/t/p/original/a.jpg',a+'?v=1',
 a.replace('invalid/','invalid.example/'),a.replace('invalid/','invalid/../'),art('Z'),art('f','svg')])eq(choose(src),'');
state.db.settings.spoilerGuard=true;
state.revealed=item.id;
eq(choose(a),'');
eq(choose(a,{approvedBackdrop:b}),'');
eq(choose(a,{approvedBackdrop:a}),a);
eq(choose(a,{status:2}),a);
eq(choose(a,{locked:['backdrop'],approvedBackdrop:'hidden'}),'');
state.db.settings.spoilerGuard=false;

const frames=[],idle=new Map(),timers=new Map();
let sequence=0;
globalThis.setTimeout=(fn,ms)=>{timers.set(++sequence,{fn,ms});return sequence};
globalThis.clearTimeout=id=>timers.delete(id);
globalThis.requestAnimationFrame=fn=>frames.push(fn);
globalThis.requestIdleCallback=fn=>{idle.set(++sequence,fn);return sequence};
globalThis.cancelIdleCallback=id=>idle.delete(id);
function flush(map,value){
 for(const [id,callback] of [...map])if(map.delete(id))(callback.fn||callback)(value);
}
const hints=[];
globalThis.Image=class{
 decode(){hints.push([this.src,this.crossOrigin,this.decoding]);return Promise.resolve()}
 removeAttribute(key){delete this[key]}
};
const card={dataset:{open:'one'},closest(){return this},contains:other=>other===card};
const events={},view={contains:node=>node===card,addEventListener(k,cb){events[k]=cb}};
const emit=(type,overrides={})=>events[type]({type,target:card,button:0,relatedTarget:null,...overrides});
bindBackdropHint(view,state);
emit('pointerover');emit('pointerout');flush(timers);
eq(hints.length,0);
emit('pointerdown',{button:3});emit('pointerover',{relatedTarget:card});flush(timers);
eq(hints.length,0);
emit('pointerover');eq(hints.length,0);flush(timers);
eq(hints,[[a,'anonymous','async']]);
emit('pointerdown');emit('focusin');eq(hints.length,1);
item.backdrop=b;emit('focusin');eq(hints.at(-1)[0],b);
eq(timers.size,1);flush(timers);
state.db.settings.spoilerGuard=true;
emit('pointerover');flush(timers);emit('pointerdown');
eq(hints.length,2);
state.db.settings.spoilerGuard=false;
emit('pointerover');card.dataset.open='gone';flush(timers);
eq(hints.length,2);
card.dataset.open='one';

// An empty library or a click before the idle slot must never prepare a page.
const unexpected=()=>assert.fail('unexpected detail preparation');
primeDetailPaint({db:{works:[]}},unexpected);
primeDetailPaint({...state,route:'detail'},unexpected);
state.db.settings.motion=false;
primeDetailPaint(state,unexpected);
state.db.settings.motion=true;
document.documentElement.dataset.moving='cover';
primeDetailPaint(state,unexpected);
delete document.documentElement.dataset.moving;
document.querySelector=()=>null;
const create=document.createElement;
let sample,removed=0;
const top={querySelectorAll:()=>[],querySelector:()=>null};
document.createElement=tag=>tag==='template'?{content:{querySelector:()=>top}}:
 {style:{},setAttribute(){},append(el){eq(el,top)},remove(){removed++}};
document.body={append(el){eq(el.inert,true)}};
primeDetailPaint(state,w=>{sample=w;return ''});
eq([sample.poster,sample.backdrop,sample.files.length,sample.episodes.length],['','',0,0]);
eq(removed,0);
frames.shift()();frames.shift()();eq(removed,0);
frames.shift()();eq(removed,1);
document.createElement=create;
primeDetailText(view,{db:{works:[]}},unexpected);
eq(frames.length,0);
primeDetailText(view,state,unexpected);
eq(frames.length,1);frames.shift()();
state.route='detail';flush(idle,{timeRemaining:()=>12});eq(idle.size,0);

// Measure title-strip work, not wall clock. Stale idle callbacks must never
// send a caption, even if the next scene points to the same URL.
globalThis.innerWidth=1200;
const scheme=Object.assign(new EventTarget(),{matches:false});
globalThis.matchMedia=query=>query.includes('prefers-color-scheme')?scheme:{matches:false,addEventListener(){}};
globalThis.window=new EventTarget();
let draws=0,canvases=0;
globalThis.OffscreenCanvas=class{
 constructor(){canvases++}
 getContext(){
  return {resetTransform(){},fillRect(){},scale(){},translate(){},drawImage(){draws++},
   getImageData(){return {data:new Uint8ClampedArray(128*6*4).fill(100)}}};
 }
};
const image=Object.assign(new EventTarget(),{src:a,style:{objectPosition:'50% 50%'},complete:true,naturalWidth:1920,naturalHeight:1080});
const scene={getBoundingClientRect:()=>({left:72,width:1119,height:525}),querySelector:()=>image};
const panel=Object.assign(new EventTarget(),{scrollTop:0,querySelector:q=>q==='.detail-art'&&state.route==='detail'?scene:null});
const sent=[],paint=createFrost(panel,(pixels,ms)=>sent.push([pixels,ms]));
paint(state,600);eq(draws,0);eq(idle.size,1);
const stale=[...idle.values()][0];
state.route='home';paint(state,510);stale();
eq(draws,0);eq(sent.length,0);eq(idle.size,0);
state.route='detail';paint(state,600);
image.dispatchEvent(new Event('load'));eq(idle.size,1);flush(idle);
eq(draws,1);eq(sent.at(-1)[0].length,4096);
const first=sent.at(-1);
// Navigating directly between works must not keep the last title's colors
// while the next local banner is decoding.
state.id='next';image.complete=false;image.src=b;paint(state,600);
eq(sent.at(-1),['',600]);eq(idle.size,0);
state.id='one';image.complete=true;image.src=a;paint(state,600);
eq(sent.at(-1),first);
state.route='home';paint(state,510);eq(sent.at(-1),['',510]);
state.route='detail';paint(state,600);eq(sent.at(-1),first);eq(draws,1);
image.style.objectPosition='50% 75%';paint(state,600);flush(idle);eq(draws,2);
image.src=b;paint(state,600);
panel.scrollTop=520;panel.dispatchEvent(new Event('scroll'));flush(idle);
eq(draws,2);eq(sent.at(-1)[0],'');
panel.scrollTop=0;panel.dispatchEvent(new Event('scroll'));flush(idle);
eq(draws,3);eq(canvases,1);
image.src='https://image.tmdb.org/t/p/original/a.jpg';
paint(state,600);flush(idle);eq(draws,3);eq(sent.at(-1)[0],'');
for(const c of '0123456789ABCDEF'){image.src=art(c);paint(state,600);flush(idle)}
const afterEviction=draws;
image.src=b;paint(state,600);flush(idle);eq(draws,afterEviction+1);
eq(canvases,1);

// A delayed readback must not tint the next title, scroll position or page.
let painter,closed=0,terminated=0;
const sentToWorker=[],rects=[],shown=[];
globalThis.Worker=class{
 constructor(){painter=this}
 postMessage(message,transfer){eq(transfer[0],message.image);sentToWorker.push(message)}
 terminate(){terminated++}
};
globalThis.createImageBitmap=async(src,x,y,w,h)=>{
 rects.push([x,y,w,h]);
 return {close:()=>closed++};
};
const asyncPaint=createFrost(panel,(value,ms)=>shown.push([value,ms]));
image.src=a;asyncPaint(state,600);flush(idle);
state.route='home';asyncPaint(state,510);
await Promise.resolve();
eq(closed,1);eq(sentToWorker.length,0);eq(shown.length,0);
state.route='detail';asyncPaint(state,600);flush(idle);await Promise.resolve();
const job1=sentToWorker[0];
eq(rects[1][3]<image.naturalHeight,true);
eq(JSON.stringify(job1).includes('https://'),false);
eq(job1.options.region.y>=0&&job1.options.region.y<1,true);
image.src=b;asyncPaint(state,600);flush(idle);await Promise.resolve();
const job2=sentToWorker.at(-1);
eq(job2.ticket>job1.ticket,true);
painter.onmessage({data:{ticket:job1.ticket,pixels:'old'}});
eq(shown.length,0);
painter.onmessage({data:{ticket:job2.ticket,pixels:'new'}});
eq(shown,[['new',600]]);
image.src=a;asyncPaint(state,600);flush(idle);await Promise.resolve();
const job3=sentToWorker.at(-1);
state.route='home';asyncPaint(state,510);
painter.onmessage({data:{ticket:job3.ticket,pixels:'ignored'}});
eq(shown.at(-1),['',510]);
state.route='detail';asyncPaint(state,600);flush(idle);await Promise.resolve();
painter.onerror({preventDefault(){}});
eq(terminated,1);eq(shown.at(-1)[0].length,4096);
const attempts=sentToWorker.length;
image.src=art('E');asyncPaint(state,600);flush(idle);await Promise.resolve();
eq(sentToWorker.length,attempts);
eq(shown.at(-1)[0].length,4096);
// Switching appearance on an already painted detail must cancel pending
// samples, recolor the same artwork and reuse only the matching palette.
const lightBand=shown.at(-1)[0];
scheme.matches=true;scheme.dispatchEvent(new Event('change'));
eq(shown.at(-1),['',0]);flush(idle);
eq(shown.at(-1)[0]!==lightBand,true);
eq(shown.at(-1)[0].length,4096);
const countAtSwitch=draws;
scheme.matches=false;scheme.dispatchEvent(new Event('change'));flush(idle);
eq(shown.at(-1),[lightBand,0]);
eq(draws,countAtSwitch);
console.log('PASS · '+checks+' first detail, privacy, hover, cancellation and caption cache checks');
