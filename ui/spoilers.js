// Build the visible model before creating any image node, title, or accessibility text.
export const guarding=(w,s)=>!!s.db.settings.spoilerGuard&&w.status!==2;
export const permittedBackdrop=w=>!!w.backdrop&&(
 w.approvedBackdrop===w.backdrop||w.locked?.includes('backdrop')&&w.approvedBackdrop!=='hidden');
export const hideBackdrop=(w,s)=>guarding(w,s)&&!permittedBackdrop(w);
export function protect(w,s){
 if(!guarding(w,s)||s.revealed===w.id)return w;
 const seen=new Set(w.files.filter(v=>v.watched&&v.number!=null).map(v=>v.number));
 return {...w,backdrop:hideBackdrop(w,s)?'':w.backdrop,
  episodes:w.episodes.map(e=>seen.has(e.number)?e:{...e,title:'',summary:'',image:''}),
  files:w.files.map(f=>f.watched?f:{...f,caption:'',path:'',fileName:'未看 · 已隐藏文件名',
    subs:f.subs.map(sub=>({...sub,name:'外挂字幕'}))})};
}
