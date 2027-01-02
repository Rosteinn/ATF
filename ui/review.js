import {act,esc,i,statusOptions,showTitle,statuses,bangumiIdentity,bangumiName,reviewPaused} from './views.js';
import {dialog,failDialog,modal} from './dialogs.js';
import {pendingEpisodeCount} from './viewing.js';

const visibility={public:'公开',private:'私密',none:'尚未收藏'};
function reviewFields(w){
 const title=esc(showTitle(w));
 return `<div class="review-identity">
   <strong class="trim" title="${title}">${title}</strong>
   <label class="row"><span>观看状态</span><select id="reviewStatus">${statusOptions(w.status)}</select></label>
  </div>
  <div class="review-stars">
   <div class="row"><b id="valueLabel" aria-live="polite">${w.score?w.score+' / 10':'尚未评分'}</b>
   <span class="spacer"></span>${act('star','清除评分','link','','data-value="0"')}</div>
   <div class="stars" role="group" aria-label="我的评分" data-value="${w.score}">${Array.from({length:10},(_,index)=>
    `<button type="button" class="${index<w.score?'on':''}" data-act="star" data-value="${index+1}" aria-label="${index+1} 分" aria-pressed="${index+1===w.score}" title="${index+1} 分">${i('star',index<w.score)}</button>`).join('')}</div>
  </div>
  <label class="field review-comment"><span>短评</span>
   <textarea id="comment" maxlength="380" rows="4" placeholder="写下你的观后感…">${esc(w.comment)}</textarea>
  </label>`;
}

function cloudFields(w,state){
 if(w.kind!=='anime')return '';
 const changed=pendingEpisodeCount(w);
 const choice=(value,label)=>`<label><input type="radio" name="reviewPrivacy" value="${value}" disabled><span>${label}</span></label>`;
 return `<section class="review-cloud" aria-label="Bangumi">
  <div class="row review-service">${bangumiIdentity(state,w.bangumiId)}
   ${act('pullAsk','从云端读取','link','cloud','hidden')}
   ${act('match','匹配条目','link','link','hidden')}
   ${act('account','连接账户','link','person','hidden')}
   ${act('source','查看条目','link','external','hidden')}
   ${act('confirm','核对条目','link','','hidden')}
  </div>
  <div class="row wrap review-current">
   <span>云端当前可见性</span><b id="cloudVisibility" role="status">正在核对…</b>
   <span class="spacer"></span>${act('retryVisibility','重试','link','sync','hidden')}
   ${act('visibilityAsk','仅更改可见性','link','','hidden')}
  </div>
  <div class="row wrap review-choice" role="radiogroup" aria-labelledby="privacyLabel" id="submitVisibility">
   <span id="privacyLabel">本次提交可见性</span>${choice('public','公开')}${choice('private','私密')}
  </div>
  <div class="review-note">
   <small id="reviewHint" role="status"></small>
   ${changed?`<label class="check" hidden><input id="sendEpisodes" type="checkbox">同时上传 ${changed} 集观看状态，可能产生公开动态</label>`:''}
  </div>
 </section>`;
}

// Keep both entry points on one editor. A late visibility response may only
// update this editor's cloud controls, never the draft or a newer dialog.
export function openReview(w,state,{request,load,notice,handle}){
 if(reviewPaused(w,state)){notice('镜像网站已暂停个人评分和短评。请在网络设置中切回 Bangumi 官方网站。');return}
 const p=state.db.settings,anime=w.kind==='anime',id=w.id;
 const target={id,user:p.bangumiUser,subjectId:w.bangumiId};
 const mismatch=!!w.account&&w.account!==target.user;
 let confirmed=w.confirmed,cloud='',reading,busy=false,decision=null;
 dialog('我的评分',`<div class="review-editor">${reviewFields(w)}${cloudFields(w,state)}</div>`,
  `<div class="review-actions">${act('saveReview','保存到本地',anime?'secondary':'primary')}
   ${anime?act('uploadReview','保存并上传到 Bangumi','primary','upload','disabled'):''}</div>
   <div class="review-decision" hidden><p role="alert"></p>${act('cancelReviewAction','返回编辑')}${act('confirmReviewAction','确认','primary')}</div>`,
  'review-dialog','review');
 const $=selector=>modal.querySelector(selector);
 const editor=$('.review-editor'),status=$('#reviewStatus'),stars=$('.stars'),comment=$('#comment');
 const info=$('#cloudVisibility'),pub=$('[name=reviewPrivacy][value=public]'),priv=$('[name=reviewPrivacy][value=private]');
 const episodes=$('#sendEpisodes'),hint=$('#reviewHint'),options=$('.review-actions'),prompt=$('.review-decision');
 const button=a=>$(`[data-act="${a}"]`);
 const current=()=>modal.open&&editor.isConnected;
 const draft=()=>({status:Number(status.value),score:Number(stars.dataset.value),comment:comment.value});
 const ready=()=>!!cloud&&status.value!=='0'&&(priv.checked||pub.checked&&!p.bangumiPrivate);
 const visibilityLabel=()=>priv.checked?'私密（仅自己可见）':'公开';
 function unavailable(){
  if(!w.bangumiId)return ['未匹配','匹配 Bangumi 条目后可上传。'];
  if(!confirmed)return ['待核对条目','请先确认上方编号对应这部作品。'];
  if(!state.bangumi||!target.user)return ['账户未连接','连接 Bangumi 后可上传。'];
  if(mismatch)return ['账户已更换','请先核对账户，或读取当前账户的收藏。'];
  return null;
 }
 function update(){
  if(!anime)return;
  const none=status.value==='0',real=cloud==='public'||cloud==='private';
  const unlinked=!w.bangumiId,disconnected=!state.bangumi||!target.user;
  pub.disabled=!cloud||p.bangumiPrivate||none;
  priv.disabled=!cloud||none;
  button('uploadReview').disabled=!ready();
  button('pullAsk').hidden=!real&&!(mismatch&&!disconnected&&confirmed&&w.bangumiId);
  button('visibilityAsk').hidden=!real||!ready()||!!w.pendingBangumi||w.status===0||priv.checked===(cloud==='private');
  hint.hidden=!!episodes&&ready()&&pub.checked;
  if(episodes){
   episodes.closest('label').hidden=!hint.hidden;
   if(!hint.hidden)episodes.checked=false;
  }
  if(!cloud){
   button('match').hidden=!unlinked;
   button('account').hidden=unlinked||!confirmed||!disconnected;
   button('source').hidden=button('confirm').hidden=unlinked||confirmed;
   const reason=unavailable();
   if(reason){info.textContent=reason[0];hint.textContent=reason[1]}
   else hint.textContent=reading?'正在读取云端可见性，可以先编辑或保存到本地。':'暂时无法核对，仍可保存到本地。';
  }else hint.textContent=none?'无状态只保存在本地，已有云端收藏不变。':
   p.bangumiPrivate?'全局私密模式已开启，上传后仅自己可见。':
   priv.checked?'私密收藏仅自己可见，分集标记保留在本机。':'上传后，其他人可以看到这条收藏、评分和短评。';
 }
 async function check(){
  if(!anime||!current())return;
  cloud='';pub.checked=priv.checked=false;
  button('retryVisibility').hidden=true;
  if(unavailable()){update();return}
  info.textContent='正在核对…';
  const pending=reading=request('cloudVisibility',target);
  update();
  try{
   const result=await pending;
   if(!current()||reading!==pending)return;
   if(typeof result!=='string'||!Object.hasOwn(visibility,result))throw Error('无法核对收藏可见性。');
   cloud=result;
   info.textContent=visibility[result];
   const hidden=p.bangumiPrivate||result==='private'||w.pendingBangumi?.private;
   (hidden?priv:pub).checked=true;
  }catch(e){
   if(!current()||reading!==pending)return;
   info.textContent='未能核对';
   button('retryVisibility').hidden=false;
   button('retryVisibility').title=e.message;
  }finally{
   if(current()&&reading===pending){reading=null;update()}
  }
 }
 function ask(text,label,run){
  decision=run;
  editor.inert=true;options.hidden=true;prompt.hidden=false;
  prompt.querySelector('p').textContent=text;
  button('confirmReviewAction').textContent=label;
  button('cancelReviewAction').focus({preventScroll:true});
 }
 function resume(){
  decision=null;editor.inert=false;options.hidden=false;prompt.hidden=true;
 }
 async function finish(message){
  if(current())modal.close();
  await load();notice(message);
 }
 function sameTarget(){
  const live=state.db.works.find(x=>x.id===id);
  if(!live||live.bangumiId!==target.subjectId||state.db.settings.bangumiUser!==target.user)
   throw Error('账户或作品已变更，请重新打开「我的评分」。');
 }
 async function save(upload){
  const review=draft();
  if(upload){
   sameTarget();
   if(!ready())throw Error('请先核对云端可见性，选择观看状态。');
  }
  const transfer=upload?{...target,review,confirmed:true,private:priv.checked,episodes:!!episodes?.checked}:null;
  await request('rate',{id,...review});
  if(!upload)return finish('观看状态、评分和短评已保存到本地。');
  try{
   await request('push',transfer);
  }catch(error){
   await load();
   if(current())check();
   throw Error('已保存到本地，未能确认上传结果。'+error.message);
  }
  await finish('已保存并上传到 Bangumi，'+(transfer.private?'仅自己可见':'公开可见')+'。');
 }
 function setup(el){
  const review=draft();
  if(w.status===review.status&&w.score===review.score&&w.comment===review.comment)return handle(el);
  ask('继续前先把观看状态、评分和短评保存到本地？','保存并继续',async()=>{
   await request('rate',{id,...review});
   await load();
   if(current())await handle(el);
  });
 }
 const actions={
  match:setup,account:setup,
  star(el){
   const value=Number(el.dataset.value);
   stars.dataset.value=value;
   for(const star of stars.querySelectorAll('button')){
    const score=Number(star.dataset.value),on=score<=value;
    star.classList.toggle('on',on);star.setAttribute('aria-pressed',String(score===value));star.innerHTML=i('star',on);
   }
   $('#valueLabel').textContent=value?value+' / 10':'尚未评分';
  },
  saveReview:()=>save(false),
  uploadReview(){
   if(!ready())return;
   const review=draft(),missing=[!review.score&&'评分',!review.comment.trim()&&'短评'].filter(Boolean);
   const clear=cloud!=='none'&&missing.length?'本地'+missing.join('和')+'为空，会清空云端对应内容。':'';
   const activity=episodes?.checked?'将同时上传分集标记，可能产生公开动态。':'';
   if(clear||activity||cloud==='private'&&pub.checked){
    ask(`将「${statuses[review.status]}」、评分和短评上传到 ${bangumiName(state)} 的 Bangumi 收藏并设为${visibilityLabel()}？${clear}${activity}`,'确认上传',()=>save(true));
   }else return save(true);
  },
  retryVisibility(){check()},
  confirm(){
   ask(`确认《${showTitle(w)}》对应 Bangumi #${target.subjectId}？`,'条目正确',async()=>{
    sameTarget();
    await request('confirm',{id,subjectId:target.subjectId});confirmed=true;
    await load();
    if(current()){button('source').hidden=button('confirm').hidden=true;check()}
   });
  },
  pullAsk(){
   ask('用当前账户的云端收藏替换本地观看状态、评分、短评和对应分集进度？未保存的编辑也会被替换。','确认读取',async()=>{
    sameTarget();
    if(!await request('pull',target))throw Error('没有找到可读取的云端收藏，已保留本地内容。');
    await finish('已读取 Bangumi 收藏和对应分集进度。');
   });
  },
  visibilityAsk(){
   const hidden=priv.checked;
   ask(`只把这条云端收藏改为${visibilityLabel()}？保留云端原有评分、短评和进度。${hidden?'':'已有的评分和短评也将公开。'}`,'确认更改',async()=>{
    sameTarget();
    const result=await request('setVisibility',{...target,private:hidden,confirmed:true});
    await load();
    if(current()){
     cloud=result;info.textContent=visibility[result];update();
    }
   });
  },
  cancelReviewAction(){resume();button('saveReview').focus({preventScroll:true})},
  confirmReviewAction(){const run=decision;resume();return run?.()}
 };
 async function click(event){
  const el=event.target.closest('[data-act]');
  if(!el||!Object.hasOwn(actions,el.dataset.act))return;
  event.stopPropagation();
  if(el.disabled||busy||!current())return;
  $('.dialog-error').hidden=true;
  busy=true;
  try{
   const task=actions[el.dataset.act](el);
   if(task){
    editor.inert=options.inert=true;options.setAttribute('aria-busy','true');
    await task;
   }
  }catch(e){
   if(current())failDialog(e.message);else notice(e.message);
  }finally{
   busy=false;
   if(current()){
    editor.inert=!!decision;options.inert=false;options.removeAttribute('aria-busy');
   }
  }
 }
 editor.addEventListener('click',click);
 modal.querySelector('.dialog-foot').addEventListener('click',click);
 if(anime){
  status.onchange=pub.onchange=priv.onchange=update;
  modal.addEventListener('close',()=>{if(!current())reading?.cancel?.()},{once:true});
  check();
 }
}
