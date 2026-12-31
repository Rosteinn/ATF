// Sample only the visible artwork in the local image cache. 128 x 6 opaque pixels are sent
// to the native caption. Neither the file name nor a screenshot crosses this bridge.
const W=128,H=6;
const clamp=(v,max)=>Math.min(max,Math.max(0,v));
export function crop(iw,ih,width,height,focus=50){
 const scale=Math.max(width/iw,height/ih);
 const sw=width/scale,sh=height/scale;
 const x=Math.max(0,(iw-sw)/2),y=Math.max(0,ih-sh)*clamp(focus,100)/100;
 const band=Math.min(ih,Math.max(1,54/scale));
 // Continue the actual crop upward when possible, reflecting its first rows at an image edge.
 return {x,y:y>=band?y-band:y,width:sw,height:band,reflect:y<band};
}
function smooth(line,length,stride,radius,start,output){
 const sd=radius*.54;
 for(let n=0;n<length;n++){
  let r=0,g=0,b=0,sum=0;
  for(let t=-radius;t<=radius;t++){
   const index=start+clamp(n+t,length-1)*stride,k=Math.exp(-(t*t)/(2*sd*sd));
   r+=line[index]*k;g+=line[index+1]*k;b+=line[index+2]*k;sum+=k;
  }
  const q=start+n*stride;output[q]=r/sum;output[q+1]=g/sum;output[q+2]=b/sum;
 }
}
export function acrylic(raw,width,left,artWidth,subtle=false,dark=false){
 const canvas=dark?[22,22,24]:[243,243,243];
 const temp=new Float32Array(raw.length),soft=new Float32Array(raw.length);
 const spread=Math.max(3,Math.min(18,Math.round((subtle?95:47)*W/width)));
 for(let y=0;y<H;y++)smooth(raw,W,4,spread,y*W*4,temp);
 for(let x=0;x<W;x++)smooth(temp,H,W*4,5,x*4,soft);
 const pixels=new Uint8ClampedArray(raw.length);
 for(let y=0;y<H;y++)for(let x=0;x<W;x++){
  const px=(x+.5)*width/W;
  const q=4*(y*W+x),u=clamp((px-left)/artWidth*W-.5,W-1);
  const lo=4*(y*W+Math.floor(u)),hi=Math.min(lo+4,4*(y*W+W-1)),f=u%1;
  const rgb=[0,1,2].map(n=>soft[lo+n]*(1-f)+soft[hi+n]*f);
  const luma=rgb[0]*.213+rgb[1]*.715+rgb[2]*.072;
  const edge=clamp((px-left+22)/42,1),buttons=clamp((px-width+224)/86,1);
  const base=(subtle ? .21 : .54+.17*y/(H-1))*edge*(1-.36*buttons)*(dark ? .62 : 1);
  // The full native caption extends past the neutral navigation rail.
  // Constrain the brightest channel under light text, even on saturated covers.
  const lettering=Math.max(clamp((348-px)/100,1),buttons);
  const readable=Math.min(base,dark?46/Math.max(1,Math.max(...rgb)-22):60/Math.max(1,243-luma));
  const tint=base+(readable-base)*lettering;
  for(let n=0;n<3;n++){
   const saturated=luma+(rgb[n]-luma)*1.16;
   pixels[q+2-n]=canvas[n]+(saturated-canvas[n])*tint;
  }
  pixels[q+3]=255;
 }
 return pixels; // BGRA for a 32-bit Win32 DIB
}
export function makeSampler(){
 const canvas=globalThis.OffscreenCanvas?new OffscreenCanvas(W,H):
  Object.assign(document.createElement('canvas'),{width:W,height:H});
 const ctx=canvas.getContext('2d',{willReadFrequently:true});
 return (img,{region,width,left,artWidth,subtle,dark})=>{
  ctx.resetTransform();
  ctx.fillStyle=dark?'#161618':'#f3f3f3';ctx.fillRect(0,0,W,H);
  ctx.imageSmoothingQuality='high';
  if(region.reflect){ctx.translate(0,H);ctx.scale(1,-1)}
  ctx.drawImage(img,region.x,region.y,region.width,region.height,0,0,W,H);
  const raw=ctx.getImageData(0,0,W,H);
  return btoa(String.fromCharCode(...acrylic(raw.data,width,left,artWidth,subtle,dark)));
 };
}

// One worker per window, with only the most recent request eligible to repaint
// the caption. Never pass the worker a URL, file path or library record.
function createSampler(){
 let worker,local,job,timeout,serial=0;
 let supported=!!(globalThis.Worker&&globalThis.OffscreenCanvas&&globalThis.createImageBitmap);
 const cancel=()=>{clearTimeout(timeout);job=null};
 function fallback(){
  try{local??=makeSampler();return local(job.img,job.options)}
  catch{return ''}
 }
 function finish(pixels){
  if(!job)return;
  const {done}=job;
  const value=pixels||fallback();
  cancel();done(value);
 }
 function disable(){
  worker?.terminate();worker=null;supported=false;
  finish('');
 }
 async function draw(img,box,subtle,dark,done){
  const focus=parseFloat(img.style.objectPosition.split(' ')[1])||0;
  const region=crop(img.naturalWidth,img.naturalHeight,box.width,box.height,focus);
  const options={region,width:innerWidth,left:box.left,artWidth:box.width,subtle,dark};
  const ticket=++serial;
  job={ticket,img,options,done};
  if(!supported){finish('');return}
  timeout=setTimeout(()=>{if(job?.ticket===ticket)disable()},2000);
  let image;
  try{
   if(!worker){
    worker=new Worker(new URL('./frost-worker.js',import.meta.url),{type:'module'});
    worker.onmessage=({data})=>{if(job?.ticket===data.ticket)finish(data.pixels)};
    worker.onerror=e=>{e.preventDefault();disable()};
    worker.onmessageerror=disable;
   }
   // Transfer only the narrow band needed for the caption. Keep the subpixel
   // offset to match the full-resolution crop in the local fallback.
   const x=Math.floor(region.x),y=Math.floor(region.y);
   const right=Math.min(img.naturalWidth,Math.ceil(region.x+region.width));
   const bottom=Math.min(img.naturalHeight,Math.ceil(region.y+region.height));
   image=await createImageBitmap(img,x,y,right-x,bottom-y);
   if(job?.ticket!==ticket){image.close();return}
   const band={...region,x:region.x-x,y:region.y-y};
   worker.postMessage({ticket,image,options:{...options,region:band}},[image]);
  }catch{
   image?.close();
   if(job?.ticket===ticket)disable();
  }
 }
 return {draw,cancel};
}
export function createFrost(view,post){
 // Keep only the tiny caption strips. Sampling a full-size image can block on
 // GPU readback, so never do it in the navigation / view transition callback.
 const strips=new Map();
 const schedule=fn=>globalThis.requestIdleCallback?requestIdleCallback(fn,{timeout:100}):setTimeout(fn,0);
 const unschedule=globalThis.cancelIdleCallback?handle=>cancelIdleCallback(handle):handle=>clearTimeout(handle);
 const sampler=createSampler();
 let timer,activeState,last='',current='',release=()=>{};
 const scheme=matchMedia('(prefers-color-scheme: dark)');
 const reduced=matchMedia('(prefers-reduced-motion: reduce)');
 const enabled=matchMedia('(forced-colors: active), (prefers-reduced-transparency: reduce)');
 scheme.addEventListener('change',()=>{
  // Clear the old strip before resampling. The image may still be downloading.
  post('',0,scheme.matches);
  if(activeState)refresh(activeState,0);
 });
 return refresh;
 function refresh(state,ms){
  release();
  activeState=state;
  const dark=scheme.matches;
  const ctrl=new AbortController();
  let idle=null,pending='';
  const listen=(el,type,fn)=>el?.addEventListener(type,fn,{signal:ctrl.signal});
  const cancel=()=>{
   if(idle!==null)unschedule(idle);
   sampler.cancel();idle=null;pending='';
  };
  release=()=>{clearTimeout(timer);cancel();ctrl.abort()};
  const send=(value,millis)=>{
   cancel();
   const duration=state.db.settings.motion&&!reduced.matches&&!enabled.matches?millis:0;
   if(value===last&&duration)return;
   last=value;post(value,duration,dark);
  };
  const scene=view.querySelector('.detail-art');
  if(!scene){current='';send('',ms);return}
  const banner=scene.querySelector('img'),poster=view.querySelector('.portrait img');
  const same=current===state.id;
  current=state.id;
  const update=(duration=ms)=>{
   if(ctrl.signal.aborted||enabled.matches){if(!ctrl.signal.aborted)send('',0);return}
   const local=el=>el&&!el.hidden&&el.src.startsWith('https://art.atf.invalid/');
   const img=local(banner)?banner:local(poster)?poster:null;
   if(!img){send('',duration);return}
   if(!img.complete){if(!same)send('',duration);return}
   if(!img.naturalWidth){send('',duration);return}
   const box=scene.getBoundingClientRect(),subtle=img!==banner;
   if(!box.width||!innerWidth)return;
   if(subtle)box.height=Math.max(1,box.width*.58);
   if(box.height<=0||!subtle&&view.scrollTop>=box.height*.68){send('',duration);return}
   const signature=[img.src,img.style.objectPosition,box.width,box.height,box.left,innerWidth,subtle,dark].join('@');
   const cached=strips.get(signature);
   if(cached){send(cached,duration);return}
   if(pending===signature)return;
   cancel();pending=signature;
   idle=schedule(()=>{
    idle=null;
    if(ctrl.signal.aborted||pending!==signature)return;
    sampler.draw(img,box,subtle,dark,pixels=>{
     if(pixels){
      if(strips.size>=12)strips.delete(strips.keys().next().value);
      strips.set(signature,pixels);
     }
     send(pixels,duration);
    });
   });
  };
  for(const img of [banner,poster]){
   listen(img,'load',()=>update());listen(img,'error',()=>update());
  }
  listen(enabled,'change',()=>update(0));listen(reduced,'change',()=>update(0));
  listen(view,'scroll',()=>update(350));
  listen(window,'resize',()=>{cancel();clearTimeout(timer);timer=setTimeout(()=>update(240),100)});
  update();
 }
}
