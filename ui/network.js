import {$,act,esc,badge,i} from './views.js';
import {dialog,modal,failDialog} from './dialogs.js';
import {request} from './bridge.js';

// Keep a late timeout from replacing another dialog (especially a draft or a token field).
// Repeated failures from a single scan must not open a chain of prompts.
export function bindNetworkPrompt(s){
 let pending='',snoozeUntil=0;
 function show(){
  if(!pending||!s.db||document.hidden||modal.open||$('#seriesCard')?.open||document.querySelector(':popover-open'))return;
  const reason=pending;
  pending='';
  if(s.db.settings.bangumiMirror||Date.now()<snoozeUntil)return;
  snoozeUntil=Date.now()+10*60*1000;
  mirrorConsent(reason);
 }
 window.addEventListener('bangumiInterruption',({detail})=>{
  if(s.db?.settings.bangumiMirror||Date.now()<snoozeUntil)return;
  if(detail!=='reset'&&detail!=='timeout')return;
  pending=detail;
  setTimeout(show,0);
 });
 document.addEventListener('visibilitychange',show);
 document.addEventListener('close',show,true);
 document.addEventListener('toggle',show,true);
 return ()=>{
  pending='';
  snoozeUntil=0;
 };
}

export function mirrorConsent(reason=''){
 const title=reason==='timeout'?'Bangumi 官网连接超时':reason==='reset'?'Bangumi 官网连接中断':'切换到镜像网站？';
 const body=`<p>${reason?'要切换到第三方镜像网站 <b>agm.lat</b> 吗？':'<b>agm.lat</b> 是第三方镜像网站。'}镜像可以看到你的 IP、搜索词和浏览的作品，ATF 不会发送账户令牌。</p>
  <div class="mirror-scope">
   <div>${i('tick')}<div><b>可以继续浏览</b><p>发现新番、搜索动画、查看同系列、海报和追番日历。</p></div></div>
   <div>${i('person')}<div><b>个人功能暂停</b><p>无法登录、导入收藏、评分、写短评或同步进度。待看和播放记录仅保存在本机。</p></div></div>
  </div>
  <div class="info-box">${i('info')}<span>要恢复个人功能，请在「设置 → 网络设置」选择「Bangumi 官方网站」。中国大陆地区访问官网可能需要网络代理。</span></div>`;
 dialog(title,body,act('close','暂不切换','secondary','','autofocus')+act('useMirror','切换到镜像网站','primary'),'network-dialog mirror-consent','mirrorConsent');
}

// Listing and changing categories only read the offline inventory. Each run owns
// a fixed list of buttons from one visible section, never the whole registry.
export async function networkDialog(mirror=false,mirrorOnly=false){
 const intro=mirrorOnly?'检测仅访问第三方镜像 agm.lat，对方能看到你的 IP。不会发送账户令牌或切换访问方式。':
  '一键检测只访问当前分类。连接失败会重试一次。不会发送令牌、片名或本机路径。';
 const tabs='<div id="netTabs" class="segment" role="group" aria-label="网站分类" hidden></div>';
 const foot=`<div id="netSummary" class="spacer"><small role="status"></small><progress aria-label="当前分类检测进度" hidden></progress></div>
  <button type="button" class="primary" id="netAll" disabled>${i('sync')}一键检测</button>`;
 dialog(mirrorOnly?'镜像检测':'网络检测',`<p>${intro}</p>`+tabs+'<div id="netResults">正在读取网站列表…</div>',
  foot+act('close','关闭','secondary'),'network-list'+(mirrorOnly?' mirror-list':''),'network');
 const box=$('#netResults'),bar=$('#netTabs'),all=$('#netAll'),pending=new Map();
 const summary=$('#netSummary small'),progress=$('#netSummary progress');
 let active=null,batch=null,closed=false;
 const visible=()=>!closed&&box.isConnected&&modal.open;
 const buttons=()=>[...active.querySelectorAll('[data-probe]')];
 function update(){
  if(!visible()||!active)return;
  const list=buttons(),finished=list.filter(b=>b.dataset.result);
  const problems=finished.filter(b=>b.dataset.result==='warn').length;
  const total=list.length,done=finished.length;
  all.disabled=!total||!batch&&pending.size>0;
  if(all.dataset.running!==String(!!batch)){
   all.dataset.running=String(!!batch);
   all.innerHTML=batch?'停止检测':i('sync')+'一键检测';
  }
  all.title=batch?'停止当前分类的检测':`只检测「${active.getAttribute('aria-label')}」中的 ${total} 个站点`;
  progress.hidden=!batch;
  progress.max=total||1;progress.value=done;
  const count=`${done} / ${total}`+(problems?` · ${problems} 项异常`:'');
  summary.textContent=batch?'正在检测 '+count:
   done===total?'检测完成 '+count+(problems?'':finished.some(b=>b.dataset.result==='soft')?' · 均有响应':' · 全部可达'):
   active.dataset.stopped?'已停止 '+count:
   '「已响应」表示网站已回复，具体文件仍可能不可用。';
 }
 function paint(button,html,busy=false){
  const label=busy&&!batch?'取消':'检测';
  button.previousElementSibling.innerHTML=html;
  button.setAttribute('aria-busy',String(busy));
  button.textContent=label;
  button.setAttribute('aria-label',label+' '+button.parentElement.querySelector('.selectable').textContent);
 }
 function cancel(button){
  const task=pending.get(button);
  if(!task)return;
  pending.delete(button);
  task.cancel();
  paint(button,badge('已取消','soft'));
 }
 function stop(){
  if(batch){
   batch=null;
   active.dataset.stopped='true';
   for(const button of buttons())button.disabled=false;
  }
  for(const button of [...pending.keys()])cancel(button);
  update();
 }
 modal.addEventListener('close',()=>{closed=true;stop()},{once:true});
 function display(index){
  const panel=box.children[index];
  if(!panel||active===panel)return;
  stop();
  active=panel;
  for(const [n,tab] of [...bar.children].entries()){
   const selected=index===n;
   tab.classList.toggle('active',selected);
   tab.setAttribute('aria-pressed',String(selected));
   box.children[n].hidden=!selected;
  }
  box.scrollTop=0;update();
 }
 function reset(button){
  delete button.dataset.result;
  button.parentElement.querySelector('.net-cause').hidden=true;
 }
 async function probe(button){
  reset(button);
  const loading=text=>paint(button,'<span class="row"><span class="spin"></span>'+text+'</span>',true);
  loading('检测中');
  const task=request('network',{site:button.dataset.probe},step=>{
   if(step.step==='retry'&&visible()&&pending.get(button)===task)loading('正在重试');
  });
  pending.set(button,task);update();
  try{
   const row=await task;
   if(!visible()||pending.get(button)!==task)return;
   const style=row.state==='ok'?'ok':row.state==='responded'?'soft':'warn';
   const note=(row.attempts===2?'重试 · ':'')+(row.status?'HTTP '+row.status+' · ':'')+row.milliseconds+' ms';
   button.dataset.result=style;
   paint(button,badge(row.note,style)+'<small>'+esc(note)+'</small>');
   if(row.note==='安全连接失败')button.parentElement.querySelector('.net-cause').hidden=false;
  }catch{
   if(visible()&&pending.get(button)===task){
    button.dataset.result='warn';
    paint(button,badge('检测未完成','warn'));
   }
  }finally{
   if(pending.get(button)===task){pending.delete(button);update()}
  }
 }
 async function checkGroup(){
  if(!visible()||!active)return;
  if(batch){stop();return}
  if(pending.size)return;
  const job=batch={},list=buttons();
  delete active.dataset.stopped;
  for(const button of list){
   reset(button);button.disabled=true;
   paint(button,badge('未检测','soft'));
  }
  update();
  let cursor=0;
  async function worker(){
   while(batch===job&&visible()&&cursor<list.length)await probe(list[cursor++]);
  }
  // Do not start queued probes after cancellation or a category change.
  await Promise.all(Array.from({length:Math.min(3,list.length)},worker));
  if(batch!==job||!visible())return;
  batch=null;
  for(const button of list)button.disabled=false;
  update();
 }
 try{
  const inventory=await request('networkSites');
  if(!visible())return;
  const sites=inventory.filter(s=>(s.group==='镜像')===mirrorOnly);
  const groups=[...new Set(sites.map(s=>s.group))];
  if(!sites.length)throw new Error('没有可检测的站点。');
  const name=g=>g==='Bangumi'?'Bangumi 官网':g;
  bar.innerHTML=groups.map((group,n)=>`<button type="button" data-section="${n}" aria-pressed="false">${esc(name(group))}</button>`).join('');
  bar.hidden=groups.length===1;
  box.innerHTML=groups.map(group=>{
   const hint=group!=='Bangumi'?'':mirror?'当前使用镜像，检测官网不会切换访问方式。':'当前使用 Bangumi 官方网站。';
   const rows=sites.filter(s=>s.group===group).map(site=>`<div class="row net-site">
    <div class="spacer"><div class="net-name"><b>${esc(site.source)}</b><small class="selectable">${esc(site.host)}</small></div>
     <small>${esc(site.purpose)}</small>
     <small class="net-cause" hidden>未能建立 HTTPS 加密连接，可能与证书、代理或服务器有关。</small></div>
    <div class="net-state" role="status">${badge('未检测','soft')}</div>
    <button type="button" class="secondary" data-probe="${esc(site.key)}" aria-label="检测 ${esc(site.host)}">检测</button></div>`).join('');
   return `<section hidden aria-label="${esc(name(group))}">${hint?'<div class="net-hint">'+i('info')+esc(hint)+'</div>':''}${rows}</section>`;
  }).join('');
  bar.onclick=e=>{
   const button=e.target.closest('[data-section]');
   if(button)display(Number(button.dataset.section));
  };
  box.onclick=e=>{
   const button=e.target.closest('[data-probe]');
   if(!button||!visible()||batch||!active.contains(button))return;
   if(pending.has(button)){cancel(button);update();return}
   delete active.dataset.stopped;
   probe(button);
  };
  all.onclick=checkGroup;
  display(0);
 }catch(e){
  if(visible()){box.textContent='网站列表暂不可用。';failDialog(e.message)}
 }
}
