import {act,badge,esc} from './views.js';
import {request} from './bridge.js';
import {dialog} from './dialogs.js';
export async function journal(filtered=false){
 const items=await request('syncJournal');
 const rows=items.filter(x=>!filtered||['failed','pending'].includes(x.state));
 const states={ok:'完成',pending:'待处理',skipped:'跳过',failed:'失败'};
 const tabs=`<div class="segment">${act('journal','全部',filtered?'':'active')+act('journalIssues','待处理与失败',filtered?'active':'')}</div>`;
 dialog('Bangumi 同步记录',`<div class="row">${tabs}<span class="spacer"></span><small>本机最近 ${items.length} 条</small></div>
 <div class="journal-list">${rows.map(r=>`<div class="journal-row">
  <small>${new Date(r.at).toLocaleString('zh-CN',{month:'2-digit',day:'2-digit',hour:'2-digit',minute:'2-digit',second:'2-digit',hour12:false})}</small>
  <div><b>${esc(r.action)}${r.title?' · '+esc(r.title):''}</b><small>${esc(r.note)}</small></div>
  ${badge(states[r.state]||'记录',r.state==='ok'?'ok':r.state==='skipped'?'soft':'warn')}</div>`).join('')||
   `<p>${filtered?'没有待处理或失败的记录。':'暂无同步记录。'}</p>`}</div>`,
 (items.length?act('clearJournalAsk','清空记录','link','trash'):'')+'<span class="spacer"></span>'+act('journal','刷新','light','sync')+act('close','关闭','primary'),'wide','journal');
}
