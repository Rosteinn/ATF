// Injected by the debug-only --smoke motion fixture, never served by the app.
(async()=>{
 const $=s=>document.querySelector(s),root=document.documentElement,view=$('#view');
 const tick=()=>new Promise(requestAnimationFrame);
 const log=window.motionLog=[];
 function check(ok,name){
  if(!ok)throw Error(name);
  log.push(name);
 }
 async function until(fn,label){
  const end=performance.now()+5000;
  while(!fn()){
   if(performance.now()>end)throw Error('Timeout '+label);
   await tick();
  }
 }
 async function capture(){
  window.testFrame=true;
  await until(()=>!window.testFrame,'capture');
 }
 const native=document.startViewTransition;
 let vt;
 document.startViewTransition=function(update){return vt=native.call(this,update)};
 const back=()=>$('#back').click();
 const side=direction=>window.dispatchEvent(new CustomEvent('hostnavigation',{detail:direction}));
 async function travel(start,mode,time,label,freeze=false){
  await tick();
  vt=null;
  start();
  await until(()=>vt,label);
  await vt.ready;
  const anims=document.getAnimations().filter(a=>a.effect?.pseudoElement);
  const moving=anims.some(a=>a.effect.pseudoElement==='::view-transition-group(cover)');
  check(root.dataset.moving===mode&&moving===(mode==='cover')&&root.style.getPropertyValue('--scene-time')===time+'ms',
    label+' '+root.dataset.moving+' '+root.style.getPropertyValue('--scene-time'));
  if(label==='home portrait'){
   const frame=$('button.portrait'),poster=frame.querySelector('.poster');
   check(getComputedStyle(frame).overflow==='visible'&&getComputedStyle(poster).overflow==='hidden'&&
     parseFloat(getComputedStyle(poster).borderRadius)>0,'single rounded poster clip in transfer');
  }
  if(freeze){
   for(const anim of anims){anim.pause();anim.currentTime=time*.32}
   await tick();
   await capture();
   for(const anim of anims)anim.play();
  }
  const cropped=root.dataset.cropped;
  await vt.finished;await tick();
  check(!root.dataset.moving&&!root.dataset.cropped&&!root.style.getPropertyValue('--cover-from')&&
    !document.querySelector('[style*=view-transition-name]'),'clean '+label);
  if(label==='home portrait'){
   const clip=getComputedStyle($('button.portrait')).overflow;
   const overlay=getComputedStyle($('button.portrait>span:last-child')).visibility;
   check(clip==='hidden'&&overlay==='visible','restore frame and hover after transfer '+clip+' '+overlay);
  }
  return cropped;
 }
 const nav=Array.from(document.querySelectorAll('#side [data-go]')).slice(0,5);
 check(nav.map(b=>b.dataset.go).join()==='home,premieres,anime,tv,movie'&&nav[1].textContent.trim()==='发现','discover after home');
 const tile='.tile[data-open="'+window.anchorId+'"]';
 $(tile).scrollIntoView({block:'center'});
 await until(()=>$(tile+' img')?.naturalWidth,'home image');
 const width=()=>$(tile).getBoundingClientRect().width;
 const small=width();
 const sizes=$('#homeSize');
 check(sizes.closest('#commands')&&!sizes.hidden&&!sizes.getClientRects().length&&sizes.querySelector('.active').dataset.value==='small','default home size inside menu');
 let medium;
 for(const size of ['medium','large','small']){
  $('#menu').click();
  await until(()=>sizes.getClientRects().length&&$('#commands:popover-open'),'open home size menu');
  sizes.querySelector('[data-value='+size+']').click();
  await until(()=>root.dataset.homeSize===size&&!root.dataset.moving&&!$('#commands:popover-open'),'home size '+size);
  if(size==='medium')medium=width();
  check((size==='small'?width()===small:size==='large'?width()>medium:width()>small)&&
   sizes.querySelector('[aria-pressed=true]').dataset.value===size,'size '+size);
 }
 $(tile).scrollIntoView({block:'center'});
 const homeY=view.scrollTop;
 await travel(()=>$(tile).click(),'cover',400,'home portrait');
 check(sizes.hidden,'home size absent on details');
 await until(()=>$('.series-row .tile:not([disabled])'),'series');
 const box=$('.portrait').getBoundingClientRect();
 view.scrollTop=box.top+box.height*.73;
 await tick();
 const partial=$('.portrait').getBoundingClientRect(),scroll=view.scrollTop;
 check(partial.bottom>0&&partial.bottom<partial.height*.31,'bottom quarter of portrait');
 await capture();
 check(await travel(()=>side(-1),'cover',340,'clipped back',true)==='yes','clipping animated');
 check(Math.abs(view.scrollTop-homeY)<2,'restore home scroll');
 check(await travel(()=>side(1),'cover',400,'clipped forward')==='yes','clipped forward animation');
 check(Math.abs(view.scrollTop-scroll)<2,'restore partial portrait');
 view.scrollTop=view.scrollHeight;
 $('.series-row').scrollLeft=99999;
 await tick();await tick();
 const x=$('.series-row').scrollLeft,y=view.scrollTop;
 check(x>100&&y>100,'both axes scrolled');
 const serial='.series-row [data-key="bgm-820012"]';
 const local='.series-row [data-key="bgm-810001"]';
 const restored=()=>Math.abs($('.series-row').scrollLeft-x)<2&&Math.abs(view.scrollTop-y)<2;
 const current=$('.series-row [aria-current=true] small strong');
 check(current?.textContent==='当前作品'&&Number(getComputedStyle(current).fontWeight)>=700&&getComputedStyle(current).color!==getComputedStyle(current.parentElement).color,'emphasize current only');
 const popup=$('#seriesCard');
 async function openCard(which,action,hold=false){
  const old=$('.detail-top');
  $(which).click();
  check(popup.open&&old===$('.detail-top')&&restored(),'popup preserves detail');
  const anim=popup.querySelector('.series-cover').getAnimations()[0];
  check(anim&&anim.effect.getTiming().duration===400,'animated popup');
  if(hold){
   for(const a of popup.getAnimations({subtree:true})){a.pause();a.currentTime=145}
   await tick();await capture();
   for(const a of popup.getAnimations({subtree:true}))a.play();
  }
  await anim.finished;
  await tick();
  check(!!popup.querySelector('[data-act='+action+']')&&!!popup.querySelector('[data-act=seriesResource]'),'popup actions '+action);
  check(popup.offsetWidth<innerWidth&&popup.offsetHeight<innerHeight&&popup.querySelector('.series-actions').scrollWidth<=popup.clientWidth+1,'compact preview fits');
 }
 await openCard(serial,'seriesAdd',true);
 await until(()=>$('.series-info')?.innerText.includes('系列介绍'),'series details');
 await capture();
 $('[data-act=seriesResource]').click();
 check($('#modal').open&&popup.open&&$('[data-act=goResource]'),'resource over popup');
 side(-1);
 check(!$('#modal').open&&popup.open,'back closes only resource');
 side(-1);
 check(popup.querySelector('.series-cover').getAnimations()[0].effect.getTiming().duration===340,'popup return timing');
 await until(()=>!popup.open,'close popup');
 check(restored(),'non-library series restore XY');
 await openCard(local,'seriesOpen');
 await travel(()=>$('[data-act=seriesOpen]').click(),'cover',400,'in-library series');
 await travel(()=>side(-1),'cover',340,'in-library back');
 check(restored(),'in-library series restore XY');
 $(serial).click();await tick();side(-1);
 await until(()=>!popup.open,'early reverse');check(restored(),'early reverse XY');
 $(local).click();await tick();
 window.dispatchEvent(new Event('resize'));
 await tick();await tick();
 check(popup.open&&!popup.querySelector('.series-cover').getAnimations().length,'popup settles on resize');
 side(-1);window.dispatchEvent(new Event('resize'));
 await until(()=>!popup.open,'resize during return');
 check(restored(),'return after resize XY');
 await openCard(serial,'seriesAdd');
 $('[data-act=seriesAdd]').click();
 await until(()=>popup.open&&$('[data-act=seriesOpen]'),'add stays in popup');
 await travel(()=>$('[data-act=seriesOpen]').click(),'cover',400,'added series');
 await travel(back,'cover',340,'added series back');
 check(!!$(serial+'[data-owned]')&&restored(),'added series target retained');
 view.scrollTop=0;
 $('.art-tools [data-act=art]').click();
 await until(()=>$('#artFilter option[value=Bangumi]'),'Bangumi filter');
 const selectBgm=()=>{
  const el=$('#artFilter');el.value='Bangumi';el.dispatchEvent(new Event('change',{bubbles:true}));
 };
 selectBgm();
 await until(()=>$('#pictureList.role-backdrop .picture-option')?.innerText.includes('1280 × 720'),'landscape');
 await capture();
 $('#pictureList .picture-option').click();
 await until(()=>$('#imagePreview [data-act=applyArtwork]:enabled'),'preview enabled');
 $('#imagePreview [data-act=applyArtwork]').click();
 await until(()=>!$('dialog[open]')&&$('.detail-art img')?.naturalWidth===1280,'saved backdrop');
 check($('.portrait img')?.naturalWidth!==1280,'poster remains independent');
 $('.art-tools [data-act=art]').click();
 await until(()=>$('#artFilter option[value=Bangumi]'),'next gallery');
 selectBgm();
 await until(()=>$('#pictureList.role-backdrop .picture-option.is-current')?.innerText.includes('1280 × 720'),'reopen saved Bangumi image');
 check($('#pictureList .picture-option.is-current').innerText.includes('Bangumi'),'source name survives reopening');
 $('[data-act=artLinks]').click();
 await until(()=>!$('#artLinks').hidden&&$('#artLinks').innerText.includes('#810000'),'primary link panel');
 check(!$('#artLinks').hidden&&$('#artLinks').innerText.includes('#810000'),'show primary ID');
 $('[data-act=artResolve]').click();
 await until(()=>$('#artLinks').innerText.includes('自动匹配')&&$('#artLinks').innerText.includes('#4123'),'automatic cross-site match');
 check($('#artFilter option[value=Kitsu]')||$('#artNotice').innerText.includes('加载'),'Kitsu results available');
 $('[data-act=unlinkArt]').click();
 await until(()=>!$('#artLinks').innerText.includes('#4123')&&$('#artNotice').hidden,'unlink only the picture source');
 $('#artProvider').value='kitsu';$('#artQuery').value='4123';
 $('[data-act=artFind]').click();
 await until(()=>$('[data-act=imageSource][data-source-id="4123"]'),'search for specific Kitsu ID');
 $('[data-act=imageSource]').click();
 await until(()=>!!$('[data-act=linkArt]'),'manual binding offered');
 $('[data-act=linkArt]').click();
 await until(()=>!$('#artLinks').hidden&&$('#artLinks').innerText.includes('手动锁定')&&$('#artNotice').hidden,'locked target');
 check($('#artLinks').innerText.includes('#810000')&&$('#artLinks').innerText.includes('#4123'),'both IDs retained');
 $('[data-act=artLinks]').click();
 $('#artProvider').value='bgm';$('#artQuery').value='810001';
 $('[data-act=artFind]').click();
 await until(()=>$('[data-act=imageSource]'),'subject lookup');
 $('[data-act=imageSource]').click();
 await until(()=>$('#pictureList .art-empty')?.innerText.includes('1400 × 1981'),'portrait dimensions');
 await until(()=>$('.art-portrait-sample')?.naturalHeight===1981,'portrait sample');
 check($('#artFilter').value==='Bangumi'&&!$('#pictureList .picture-option'),'portrait explained but not offered as landscape');
 await capture();
 $('#pictureList [data-act=artTab]').click();
 await until(()=>$('#pictureList.role-poster .picture-option')?.innerText.includes('Bangumi'),'cover tab');
 $('#modal [data-act=close]').click();
 await tick();
 await travel(back,'cover',340,'gallery back');
 const decode=HTMLImageElement.prototype.decode;
 let held=0,release;
 const blocked=new Promise(done=>release=done);
 HTMLImageElement.prototype.decode=function(){
  if(this.closest('.detail-art')){held++;return blocked}
  return decode.call(this);
 };
 $(tile).click();
 await vt.ready;
 check(held===0&&$('.detail-art img[src]')?.naturalWidth===1280&&getComputedStyle($('.detail-art img')).opacity==='1','cached backdrop present during transition');
 await vt.finished;await tick();
 check(held===0&&$('.detail-art img').src,'no decode gate after navigation');
 side(-1);await vt.ready;
 const active=vt;
 window.dispatchEvent(new KeyboardEvent('keydown',{key:'BrowserBack'}));
 window.dispatchEvent(new WheelEvent('wheel',{deltaY:18}));
 window.dispatchEvent(new CustomEvent('hostnavigation',{detail:-1}));
 await tick();await tick();
 check(root.dataset.moving==='cover'&&vt===active,'duplicate events do not cancel back');
 await vt.finished;await tick();release();HTMLImageElement.prototype.decode=decode;
 check(root.dataset.page==='home'&&!root.dataset.moving,'back after delayed hero');
 await travel(()=>$(tile).click(),'cover',400,'open before scrolling off screen');
 await until(()=>$('.series-row'),'offscreen row');view.scrollTop=99999;
 check($('.portrait').getBoundingClientRect().bottom<=0,'fully clipped');
 await travel(back,'fade',340,'offscreen fallback');
 // An older engine or an unavailable capture must still animate the page.
 const rejected=update=>({ready:Promise.reject(Error('capture skipped')),finished:Promise.resolve().then(update),skipTransition(){}});
 for(const unsupported of [undefined,()=>{throw Error('capture unavailable')},rejected]){
  document.startViewTransition=unsupported;
  $(tile).click();
  await tick();
  check(root.dataset.moving==='fade'&&view.getAnimations().length===1,'compatible fade when snapshots unavailable');
  side(-1);
  await until(()=>root.dataset.page==='home'&&!root.dataset.moving,'back after fallback fade');
  check(!view.getAnimations().length&&!document.querySelector('[style*=view-transition-name]'),'fallback released');
 }
 document.startViewTransition=native;
 check(!window.smokeErrors.length,'no script errors: '+JSON.stringify(window.smokeErrors));
 window.testDone=true;
})().catch(error=>{window.testFailure=String(error)+' '+error.stack+' '+JSON.stringify(window.smokeErrors)});
