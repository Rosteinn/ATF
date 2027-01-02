import {$,i,esc,act,ico,opts,kinds,providers,pics,kindIcon,showTitle,photo,source,bangumiIdentity,reviewPaused,mirrorDisabled} from './views.js';
import {searchNames,queryPicker,searchButtons,resourceButton} from './resources.js';
export const modal=$('#modal');
const cancel=act('close','取消');
const field=(title,control)=>`<label class="field"><span>${title}</span>${control}</label>`;
const input=(name,val='',type='text',extra='')=>`<input id="${name}" type="${type}" value="${esc(val)}" autocomplete="off" ${extra}>`;
const check=(name,text,yes=false)=>`<label class="check"><input id="${name}" type="checkbox" ${yes?'checked':''}>${text}</label>`;
const info=(text,warning=false)=>`<div class="info-box ${warning?'alert':''}">${i(warning?'alert':'info')}<span>${text}</span></div>`;
const picker=(name,map,value)=>`<select id="${name}">${opts(map,value)}</select>`;
const save=(a='save',label='保存')=>cancel+act(a,label,'primary');
export function dialog(title,body,foot='',size='',name=''){
 modal.className=size;modal.dataset.name=name;
 modal.innerHTML=`<div class="dialog-head"><h2>${esc(title)}</h2>${ico('close','关闭','close')}</div><div class="dialog-body">${body}<div class="dialog-error" hidden></div></div>${foot?`<div class="dialog-foot">${foot}</div>`:''}`;
 if(!modal.open)modal.showModal();
 modal.querySelector('[autofocus]')?.focus();
}
export function failDialog(text){
 const el=modal.querySelector('.dialog-error');
 if(el){el.hidden=false;el.textContent=text;el.scrollIntoView({block:'nearest'})}
}
export function ask(title,body,next,extra='',button='确认',danger=false){
 dialog(title,body,cancel+act(next,button,danger?'danger':'primary','',extra),'narrow','confirm')
}
export function askPublicWish(p,title,next,extra=''){
 if(p.bangumiMirror||!p.bangumiSync||p.bangumiPrivate||p.confirmPublicWish===false)return false;
 dialog('将《'+title+'》加入待看？',
  '<p>已开启 Bangumi 自动同步，新收藏可能公开可见。已有收藏将保留原有状态。</p>',
  check('skipPublicWish','下次不再提示')+cancel+act(next,'加入待看','primary','',extra),
  'narrow public-wish','confirm');
 modal.querySelector('#skipPublicWish').value=p.bangumiUser||'';
 return true;
}
export function skipWishPromptFor(){
 const choice=modal.open&&modal.querySelector('#skipPublicWish');
 return choice?.checked?choice.value:'';
}
function chooseTypes(k){
 return `<div class="choose-types">${Object.entries(kinds).map(([key,title])=>act('kind',title,key===k?'active':'',kindIcon(key),`data-kind="${key}"`)).join('')}</div>`;
}
export function add(k,mode,s){
 if(mode==='wish'){
  dialog('添加待看作品',chooseTypes(k)+field('作品名称',input('newtitle','','text','placeholder="输入片名或原名" maxlength="250" autofocus'))+
  field('季号',input('newseason',1,'number','min="0" max="99"'))+info('不用先下载视频。添加后可以搜索在线条目、查找资源或自己填写资料。'),save('create','加入待看'),'','wish');
 }else{
  dialog('导入本地视频',chooseTypes(k)+`<p>请选择一种分类。可以一次选多个文件夹，已有子目录也会一并扫描。</p>
  ${check('autoMeta','联网匹配作品简介、封面与分集资料',s.db.settings.fetchMetadata)}
  ${info('只读取视频与字幕信息，原文件保留在原位置。联网时会向对应资料源查询片名或条目编号，此偏好保存在设置中。')}
  <button type="button" class="link" data-act="wish">还没下载？先加到待看 ${i('arrow')}</button>`,
  act('pickFiles','选择视频文件','secondary','file')+act('pickRoot','添加文件夹','primary','folder'),'','add');
 }
}
export function edit(w){
 const labels={title:'片名',original:'原名',summary:'简介',tags:'标签',credits:'主创',year:'年份',total:'总集数',...pics};
 dialog('编辑作品资料',`<div class="two">${field('显示片名',input('title',w.title,'text','maxlength="250" autofocus'))}${field('原名',input('original',w.original))}</div>
 <div class="three">${field('分类',picker('mediaKind',kinds,w.kind))}${field('年份',input('year',w.year,'number','min="1800" max="2300"'))}
 ${field('季号',input('season',w.season,'number','min="0" max="99"'))}</div>
 <div class="three">${field('总集数',input('total',w.total,'number','min="0" max="9999"'))}${field('标签',input('tags',w.tags))}${field('主创与演员',input('credits',w.credits))}</div>
 ${w.provisionalTotal&&w.total>0?check('confirmTotal','确认当前集数为正片总集数，锁定后用于末集提醒'):''}
 ${field('简介',`<textarea id="summary" maxlength="20000" rows="4">${esc(w.summary)}</textarea>`)}
 ${field('横幅焦点 · 从上到下',input('focus',w.focus,'range','min="0" max="100"'))}
 ${check('lockAll','锁定整部作品的资料',w.locked.includes('all'))}
 ${w.locked.some(key=>key!=='all')?`<div class="stack"><small>点击已锁定的项目可解除保护，下次更新时恢复在线资料。</small><div class="lock-tags">${w.locked.filter(k=>k!=='all').map(key=>act('unlock',labels[key]||key,'on','lock',`data-value="${esc(key)}"`)).join('')}</div></div>`:''}
 ${info('手动修改的字段会自动锁定。更换分类或季号会解除当前在线条目关联，保留视频文件。') }`,save('saveEdit'),'wide','edit');
}
export function match(w,s){
 const map=w.kind==='anime'?{local:'本地番剧索引',bgm:'Bangumi',tmdbTv:'TMDB 剧集',tmdbMovie:'TMDB 电影',maze:'TVmaze'}:w.kind==='movie'?{tmdbMovie:'TMDB 电影'}:{tmdbTv:'TMDB 剧集',maze:'TVmaze'};
 const initial=w.kind==='anime'?'local':w.kind==='movie'?'tmdbMovie':s.tmdb?'tmdbTv':'maze';
 dialog('匹配作品',`<div class="field-row">${picker('provider',map,initial)}${input('query',w.title,'text','placeholder="输入片名、来源编号或作品链接" autofocus maxlength="250"')}${act('searchOnline','搜索','primary','search')}</div>
 <small>支持 Bangumi、TMDB、TVmaze 条目链接。使用编号时请选中对应来源。${w.kind==='anime'?'离线索引只提供片名和编号。':''}</small>
 <div id="results" class="results"><div class="info-box">${i('search')}<span>核对片名、年份和季度后再确认。如果找不到合适的条目，可以直接编辑本地资料。</span></div></div>`,
 act('edit','编辑本地资料','light','edit')+'<div class="spacer"></div>'+act('close','关闭'),'wide','match');
}
export function candidates(results){
 const rows=results.map((m,index)=>`<button class="candidate" data-act="candidate" data-index="${index}">
 <span class="candidate-art">${i('movie')}${photo(m.poster)}</span>
 <span class="spacer"><b class="trim">${esc(m.title)}</b><small class="trim">${esc(m.original)}</small>
 <small class="trim">${[providers[m.source]+' #'+m.id,m.year,m.type,m.total?'全 '+m.total+' 集':'',m.rating?'评分 '+m.rating:''].filter(Boolean).map(esc).join(' · ')}</small></span>${i('arrow')}</button>`).join('');
 return rows||info('没有找到匹配项。试试另一种语言的片名，或直接粘贴作品链接。');
}
export function chooseCandidate(w,m){
 dialog('确认作品关联',`<p>将「${esc(w.title)}」匹配到以下条目。</p>
 <div class="candidate"><span class="candidate-art">${i('movie')}${photo(m.poster)}</span><span class="spacer"><b class="trim">${esc(m.title)}</b><small>${esc(m.original)}</small><small>${providers[m.source]} #${m.id} · ${m.year||'年份未知'}</small></span></div>
 ${m.summary?`<p>${esc(m.summary.slice(0,240))}</p>`:''}
 ${info('会保留已锁定的自定义资料和本地视频。只取图片时，原有资料源和账号关联保持不变。')}
 ${w.kind==='anime'&&w.bangumiId&&m.source!=='bgm'?info('改用该来源会解除当前 Bangumi 关联。只需要换图时请选择“只取图片”。',true):''}`,
 act('match','返回搜索','light')+'<div class="spacer"></div>'+act('useArt','只取图片')+act('useMatch','确认匹配','primary'),'','candidate');
}
export function offerBangumi(s){
 const p=s.db.settings;
 dialog('要自动同步 Bangumi 进度吗？',`<div class="row">${bangumiIdentity(s)}<small>已连接</small></div>
 <p>开启后，新添加的动漫匹配成功就会加入 Bangumi「想看」。已有云端进度的作品会沿用原来的状态。</p>
 <p>切换到「正在看」或「已看完」时会自动同步。打开 ATF 和重新扫描时也会核对进度。</p>
 ${info(p.bangumiPrivate?'私密模式已开启。评分和短评需手动提交，单集标记只保存在本机。':'私密模式已关闭，新收藏可能公开。评分和短评需手动提交。',!p.bangumiPrivate)}
 <small>默认关闭，稍后可在「设置 → 账户与图片来源」中开启。</small>`,
 act('close','暂不开启','secondary','', 'autofocus')+act('enableBangumi','开启自动同步','primary'),'','offerBangumi');
}
export function account(s,key){
 const bgm=key==='bgm',session=s.accounts?.[key],connected=session?.saved;
 const prefix=bgm?'Bangumi':'TMDB';
 let body=bgm&&connected?bangumiIdentity(s):'';
 if(connected)body+=info(esc(session.message),!session.usable);
 if(bgm&&session?.usable)body+=act('importAsk','从 Bangumi 导入动漫收藏','secondary','cloud');
 body+=`<p>在${prefix}网站登录后，获取${bgm?'个人访问令牌':'API Read Access Token（v4）'}，仅在这里粘贴。</p>
  ${act('web',bgm?'打开个人令牌页面':'打开 TMDB API 设置','light','external',`data-target="${key}"`)}
  ${bgm?'':`<details class="token-help"><summary>第一次申请怎么填？</summary>
   <p>个人非商业使用选免费 Developer Plan。应用名填 ATF，个人自用选 Personal，发布桌面软件可选 Desktop Application。</p>
   <p>应用网址填以 https:// 开头的真实项目地址。尚未发布可尝试自己的 GitHub 主页。请如实填写联系方式并阅读条款。</p>
   <p>应用简介示例</p><p class="selectable" lang="en">ATF is a personal, non-commercial Windows desktop app. I use TMDB for titles, synopses, posters and backdrops in my local media library.</p>
   <p>在 API 设置中复制较长的读取令牌，请勿在聊天、截图或公开代码中分享。</p>
  </details>`}
  ${field(bgm?'访问令牌':'API Read Access Token',input('token','','password','placeholder="不含 Bearer 前缀" autocomplete="new-password" maxlength="4096"'))}
 ${info('验证成功后仅加密保存到当前 Windows 账户。令牌不会写入片库或发送给其他资料源。')}`;
 dialog(prefix+(bgm?' 账户':' 读取令牌'),body,(connected?act('disconnect','断开连接','light','',`data-value="${key}"`):'')+'<div class="spacer"></div>'+cancel+act('connect','验证并保存','primary','',`data-value="${key}"`),'','credential');
}
export function resource(w,n,s={}){
 const names=searchNames(w,s,n);
 const auto=names.nyaa===names.dmhy?names.nyaa:'';
 const note=auto?'点击站点后，用默认浏览器打开搜索结果。':
  `<b>Nyaa</b>　${esc(names.nyaa)}<br><b>动漫花园</b>　${esc(names.dmhy)}`;
 dialog('搜索资源',queryPicker(names)+field('搜索关键词',input('keyword',auto,'text',
   'maxlength="250" placeholder="留空按站点选名，也可直接输入" autofocus'))+
   `<div id="autoHint">${info(note)}</div>`,
   cancel+searchButtons(names),'','resource');
 const picker=$('#queryName'),keyword=$('#keyword');
 const update=()=>{
  $('#autoHint').hidden=!!keyword.value.trim()&&keyword.value.trim()!==auto;
  for(const b of modal.querySelectorAll('[data-act=goResource]')){
   const query=keyword.value.trim()||b.dataset.default;
   b.title='用'+b.textContent.trim()+'搜索「'+query+'」';b.disabled=!query;
  }
 };
 picker?.addEventListener('change',()=>{keyword.value=picker.value||auto;update()});
 keyword.addEventListener('input',()=>{
  if(picker)picker.value=names.choices.find(x=>x.query===keyword.value)?.query||'';
  update();
 });
 update();
}
export function editEpisode(w,f){
 dialog('编辑本地分集',`<p class="selectable">${esc(f.fileName)}</p><div class="two">
 ${field('集号',input('episodeNumber',f.number,'number','min="0" max="99999" step="0.1"'))}${field('显示名称',input('caption',f.caption,'text','maxlength="250"'))}</div>${info('修改会保存在片库中，不会改动文件名。特别篇可以留空集号，自定义显示名称。')}`,
 act('autoEpisode','自动识别','link','sync')+'<div class="spacer"></div>'+save('saveEpisode'),'','episode');
}
export function move(w,f,db){
 const others=db.works.filter(x=>x.id!==w.id);
 dialog('调整视频归属',`<p class="selectable">${esc(f.fileName)}</p>
 ${field('目标作品',picker('targetWork',Object.fromEntries(others.map(x=>[x.id,kinds[x.kind]+' · '+showTitle(x)])),''))}
 ${check('moveAll','一起移动本条目下的所有视频')}
 ${info('只改变片库内的归属，硬盘里的文件位置保持不变。若目标不存在，可先添加一个待看条目。')}`,
 cancel+act('saveMove','确认调整','primary','',others.length?'':'disabled'),'','move');
}
export function more(w,s){
 const a=(cmd,label,icon)=>act(cmd,label,cmd==='remove'?'danger-text':'',icon,
  reviewPaused(w,s)&&['review','confirm'].includes(cmd)?mirrorDisabled:'');
 dialog('作品选项',`<div class="menu">${a('edit','编辑作品资料','edit')}${a('art','搜索横图和封面','wall')}${a('match','重新匹配作品','link')}
 ${w.sourceId?a('source','在 '+source(w)+' 查看条目','external')+a('refetch','重新获取资料','sync'):''}
 ${w.kind==='anime'&&w.bangumiId&&!w.confirmed?a('confirm','核对 Bangumi 条目','link'):''}${resourceButton()}${a('review','我的评分','star')}${a('remove','从媒体库移除','trash')}</div>`,'','narrow','more');
}
export function taskDialog(job){
 dialog(job.label,`<div class="row"><span class="spin"></span><span class="trim" id="jobinfo">${esc(job.text||'正在处理…')}</span></div><p>关闭此窗口后可以继续浏览片库。</p>`,act('cancelJob','取消任务','secondary')+act('close','在后台继续','primary'),'','job');
}
