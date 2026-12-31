import {$,act,esc,badge} from './views.js';
import {dialog,modal,failDialog} from './dialogs.js';
import {request} from './bridge.js';

export function networkDialog(){
 const intro='<p>检查公开接口，不发送令牌、片名或本地路径。账号验证在「账户」中单独进行。</p>';
 const probes='<div id="netResults" aria-live="polite">'+['Bangumi','TMDB','TVmaze','Kitsu'].map(name=>'<div class="row"><b class="spacer">'+name+'</b>'+badge('未检测','soft')+'</div>').join('')+'</div>';
 dialog('网络检查',intro+probes,act('close','关闭')+act('testSources','检测连接','primary','sync'),'network-dialog','network');
}
export async function testSources(){
 const box=$('#netResults');
 if(!box||box.dataset.running)return;
 box.dataset.running='1';
 box.innerHTML='<div class="loader"><span class="spin"></span> 正在检测四个资料源…</div>';
 const task=request('network');
 const stop=()=>task.cancel();
 modal.addEventListener('close',stop,{once:true});
 try{
  const rows=await task;
  if(!box.isConnected||!modal.open)return;
  box.innerHTML=rows.map(row=>'<div class="row"><b>'+esc(row.source)+'</b><small class="spacer selectable">'+esc(row.host)+'</small><small>'+(row.state==='ok'?row.milliseconds+' ms':row.status?'HTTP '+row.status:'')+'</small>'+badge(esc(row.note),row.state==='ok'?'ok':'warn')+'</div>').join('');
 }catch(e){
  if(box.isConnected&&modal.open){box.textContent='检测未完成。';failDialog(e.message)}
 }finally{
  delete box.dataset.running;modal.removeEventListener('close',stop);
 }
}
