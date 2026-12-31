// Only the native host can enumerate/create these derivatives. Use a
// strict name match before composing any URL used in an inline style.
const origin='https://art.atf.invalid/';
const output=/^[pb]-[\da-f]{64}\.jpg$/i;
const source=/^https:\/\/art\.atf\.invalid\/([\da-f]{64})\.(?:jpg|png)$/i;
let files=new Set();
export function installDisplayIndex(names){
 if(Array.isArray(names))files=new Set(names.filter(n=>typeof n==='string'&&output.test(n)));
}
export function displayCopy(url,wide=false){
 const id=source.exec(url||'')?.[1];
 if(!id)return '';
 const name=(wide?'b-':'p-')+id+'.jpg';
 return files.has(name)?origin+'display-v1/'+name:'';
}
export const isDisplayCopy=url=>typeof url==='string'&&url.startsWith(origin+'display-v1/')&&output.test(url.slice((origin+'display-v1/').length));
export function previewStyle(url,position=50){
 const copy=displayCopy(url,true);
 if(!copy)return '';
 const focus=Math.max(0,Math.min(100,Number(position)||0));
 return ' style="background-image:url('+copy+');background-size:cover;background-position:50% '+focus+'%"';
}
export function prepareDisplayCache(request){
 let signature='',pending=false,dirty=false,delay;
 async function run(){
  if(pending){dirty=true;return}
  pending=true;
  try{installDisplayIndex(await request('prepareDisplay'))}
  catch{signature=''} // Original URLs remain usable even on a read-only volume.
  finally{pending=false;if(dirty){dirty=false;run()}}
 }
 return db=>{
  const next=[db.settings.spoilerGuard,...db.works.map(w=>[w.poster,w.backdrop,w.status,w.approvedBackdrop,w.locked?.includes('backdrop')].join('|'))].join('\n');
  if(signature===next)return;
  signature=next;
  clearTimeout(delay);
  delay=setTimeout(run,100);
 };
}
