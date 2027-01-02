import {installDisplayIndex} from './display-cache.js';
// The only dependency on the Windows shell. Themes and views use request() exclusively.
const pending=new Map();
let latest=0;
const bridge=globalThis.chrome?.webview;
export function tintCaption(pixels,duration,dark){
 bridge?.postMessage({cmd:'caption',args:{pixels,duration,dark}});
}
export function enableCaptionBack(enabled){
 bridge?.postMessage({cmd:'captionBack',args:{enabled}});
}
bridge?.addEventListener('message',({data})=>{
  if(data.bangumiInterruption){window.dispatchEvent(new CustomEvent('bangumiInterruption',{detail:data.bangumiInterruption}));return}
  if(data.appUpdate){window.dispatchEvent(new CustomEvent('appUpdate',{detail:data.appUpdate}));return}
  if(data.folderUpdated){window.dispatchEvent(new CustomEvent('folderUpdated',{detail:data}));return}
  if(data.viewing||data.playbackStopped||data.returned){
    window.dispatchEvent(new CustomEvent('playback',{detail:data}));return;
  }
  if(data.navigation===1||data.navigation===-1){
    window.dispatchEvent(new CustomEvent('hostnavigation',{detail:data.navigation}));return;
  }
  const op=pending.get(data.seq);
  if(!op)return;
  if(data.progress){op.update?.(data.progress);return}
  pending.delete(data.seq);
  if(data.ok&&op.cmd==='snapshot')data.value.captionBack=!!data.captionBack;
  if(data.accounts)window.dispatchEvent(new CustomEvent('connections',{detail:data.accounts}));
  if(data.previewFiles)installDisplayIndex(data.previewFiles);
  if(data.ok)op.resolve(data.value);
  else op.reject(new Error(data.error||'操作未完成。'));
});
// A scan or sync may already have read its snapshot when the user changes
// preferences. Guard just this field until a fresh read follows the last write.
export function preferenceWrites(key,write,onFailure){
 let latest,serial=Promise.resolve();
 return {
  select(value){
   const choice=latest={value,pending:true};
   serial=serial.then(async()=>{
    if(choice!==latest)return;
    try{await write(value)}
    catch(error){if(choice===latest){latest=null;onFailure(error)}}
    finally{choice.pending=false}
   });
   return serial;
  },
  beforeRead(){
   const atStart=latest,pending=atStart?.pending;
   return settings=>{
    if(latest&&(pending||latest!==atStart))settings[key]=latest.value;
   };
  }
 };
}

export function request(cmd,args={},update){
  const seq=++latest;
  const task=new Promise((resolve,reject)=>{
    if(!bridge){reject(new Error('请通过 ATF.exe 打开 ATF。'));return}
    pending.set(seq,{cmd,resolve,reject,update});
  try{bridge.postMessage({seq,cmd,args})}
  catch(error){pending.delete(seq);reject(error)}
  });
  task.cancel=()=>bridge?.postMessage({cmd:'cancel',args:{seq}});
  return task;
}
