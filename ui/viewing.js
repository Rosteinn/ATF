import {act,esc,showTitle,ep,poster} from './views.js';

export function timecode(ms){
 const total=Math.floor(Math.max(0,ms||0)/1000),pad=n=>String(n).padStart(2,'0');
 return (total>=3600?Math.floor(total/3600)+':':'')+pad(Math.floor(total/60)%60)+':'+pad(total%60);
}
export const canResume=f=>f?.positionMs>=1000&&f.durationMs-f.positionMs>1500;
// Match the one-to-one episode mapping required for a Bangumi upload.
export function pendingEpisodeCount(w){
 if(w.source!=='bgm'||!w.bangumiId||w.sourceId!==w.bangumiId)return 0;
 const byNumber=new Map(),seen=new Set(),repeated=new Set(),changed=new Set();
 for(const {id,number} of w.episodes){
  if(!(id>0))continue;
  if(seen.has(id))repeated.add(id);
  seen.add(id);
  byNumber.set(number,byNumber.has(number)?null:id);
 }
 for(const file of w.files){
  const id=byNumber.get(file.number);
  if(file.progressDirty&&file.number!=null&&id&&!repeated.has(id))changed.add(id);
 }
 return changed.size;
}
export function playLabel(w,f,p){
 const part=w.kind==='movie'?'':ep(w,f);
 if(p.resumePlayback&&canResume(f))return ['继续播放',part,timecode(f.positionMs)].filter(Boolean).join('　');
 return w.kind==='movie'?'使用 PotPlayer 播放':(w.lastPlay?'继续播放　':'播放　')+esc(part);
}
export function fileProgress(w,f,p){
 const progress=f.durationMs>0&&f.positionMs>0;
 if(!progress&&(!w.trialMs||w.status!==1))return '';
 return `<div class="resume-row">
 ${progress?`<progress aria-label="上次播放位置" max="${f.durationMs}" value="${f.positionMs}"></progress>
 <span>${timecode(f.positionMs)} / ${timecode(f.durationMs)}</span>`:''}
 ${w.trialMs&&w.status===1?`<span title="同一部作品跨集累计，超过 10 分钟自动移到正在看">累计试看 ${timecode(w.trialMs)}</span>`:''}
 ${progress&&p.resumePlayback&&canResume(f)&&!f.missing?act('play','从头播放','link','','data-start="true"'):''}
 </div>`;
}
export function finishDialog(dlg,w,settings){
 const file=w.files.find(v=>v.id===w.pendingFinish);
 if(!file)return;
 const data=`data-id="${w.id}" data-file="${file.id}"`;
 const sync=!settings.bangumiMirror&&settings.bangumiSync&&w.kind==='anime'&&w.bangumiId;
 dlg.dialog('要加入已看完吗？',`<div class="finish-card">${poster(w,true)}<div><h3>${esc(showTitle(w))}</h3>
 <p>${w.kind==='movie'?'正片已播完。':'已播完最后一集 · '+esc(ep(w,file))}</p>
 ${sync?`<small>确认后，观看状态会同步到 Bangumi。${settings.bangumiPrivate?'仅自己可见。':''}</small>`:''}</div></div>`,
 act('finishNo','先不加入','light','',data)+act('close','稍后提醒')+act('finishYes','加入已看完','primary','done',data),'','finish');
}
export function reviewOffer(dlg,w){
 dlg.dialog('要写短评或打分吗？',`<p>《${esc(showTitle(w))}》已加入已看完。你也可以以后在作品详情里填写。</p>`,
 act('close','以后再说')+act('finishReview','我的评分','primary','star',`data-id="${w.id}"`),'narrow','offerReview');
}
