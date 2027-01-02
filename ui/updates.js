import {act,esc,i,shortDate} from './views.js';

const action=(cmd,title,kind='secondary',icon='')=>act('appUpdate',title,kind,icon,`data-value="${cmd}"`);
export function progressText(u){
 const pct=u.size>0?Math.min(100,Math.floor(100*u.received/u.size)):0;
 const mb=value=>(value/1048576).toFixed(1);
 return {pct,text:`${mb(u.received)} / ${mb(u.size)} MB · ${pct}%`};
}

function summary(u){
 const last=u.checked?'上次检查 '+shortDate(u.checked):'从 GitHub 获取 ATF 正式版';
 const v=esc(u.latest||'');
 const cancel=action('cancel','取消','light');
 const check=action('check','检查更新');
 const download=action('download','下载并安装','primary','cloud');
 const website=action('release','查看发布页','secondary','external');
 switch(u.phase){
 case 'checking':return ['正在检查更新…','仅检查已发布的正式版',cancel];
 case 'current':return ['已是最新版本',last,check];
 case 'available':return ['发现新版本 '+v,u.message?esc(u.message):
  u.installed?'下载完成后，退出 ATF 时自动安装。':'请下载免安装版，保留原来的 LibraryData 文件夹。',u.installed?download:website];
 case 'downloading':return ['正在下载 ATF '+v,'可以继续浏览片库或播放视频，下载会在后台进行。',action('cancel','取消下载')];
 case 'verifying':return ['正在校验安装包','核对文件大小和 SHA-256 摘要',cancel];
 case 'ready':return ['ATF '+v+' 已准备就绪','正常退出时会自动安装。也可以立即重启，沿用当前片库和设置。',
  action('cancel','取消更新','light')+action('restart','重启并更新','primary','sync')];
 case 'updated':return ['更新完成',esc(u.message),check];
 case 'error':return ['更新未完成',esc(u.message),u.installed&&u.latest?action('download','重新下载'):action('check','重试')];
 default:return [u.installed?'检查新版本':'手动更新',esc(u.message||(!u.installed?'仅安装版支持自动更新。':last)),check];
 }
}

export function updateDetails(u){
 const [title,note,buttons]=summary(u);
 const meter=progressText(u);
 const downloading=u.phase==='downloading';
 return `<div class="spacer" data-phase="${u.phase}">
   <div class="row wrap"><b role="status">${title}</b>${downloading?`<span class="update-count">${meter.text}</span>`:''}</div>
   ${downloading?`<progress max="${u.size}" value="${u.received}" aria-label="安装包下载进度"></progress>`:''}
   <small>${note}</small>
  </div><div class="row wrap">${buttons}</div>`;
}

export function updatePanel(u){
 if(!u)return '';
 return `<div id="updatesTitle" class="setting-title"><h2>软件更新</h2><small>当前版本 ${esc(u.current)}</small></div>
 <section class="sheet" aria-labelledby="updatesTitle">
  ${u.installed?`<label class="setting-row"><span class="spacer"><b>自动更新</b><small>开启后每天检查一次 GitHub，后台下载正式版，在退出 ATF 时安装。</small></span>
   <input id="autoUpdate" type="checkbox" role="switch" ${u.enabled?'checked':''}></label>`:''}
  <div class="setting-row" id="updateDetails">${updateDetails(u)}</div>
 </section>`;
}

// Progress must not replace the settings view, the focused switch, or a cancel
// button which the pointer is already pressing.
export function paintUpdate(u){
 const toggle=document.getElementById('autoUpdate');
 if(toggle)toggle.checked=u.enabled;
 const detail=document.getElementById('updateDetails');
 const meter=progressText(u);
 if(detail){
  const bar=detail.querySelector('progress');
  if(u.phase==='downloading'&&bar){
   bar.max=u.size;bar.value=u.received;
   detail.querySelector('.update-count').textContent=meter.text;
  }else detail.innerHTML=updateDetails(u);
 }
 const link=document.getElementById('updateLink');
 link.hidden=!['downloading','verifying','ready'].includes(u.phase);
 if(!link.hidden){
  const label=u.phase==='ready'?'更新就绪':u.phase==='verifying'?'校验中':`下载 ${meter.pct}%`;
  link.innerHTML=i(u.phase==='ready'?'sync':'cloud')+label;
  link.title='软件更新 · '+label;
  link.style.setProperty('--update-pct',(u.phase==='downloading'?meter.pct:100)+'%');
 }
}
