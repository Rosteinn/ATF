import {previewStyle} from './display-cache.js';
import {i,esc,kinds,statusOptions,providers,act,ico,badge,local,selected,count,episodeCount,ep,humanBytes,shortDate,source,showTitle,nameWith,poster,photo,totalLabel,bangumiIdentity,noLocalPlay,seriesMount,reviewPaused,mirrorDisabled} from './views.js';
import {playLabel,fileProgress} from './viewing.js';
import {calendarDetail} from './calendar.js';
import {resourceButton} from './resources.js';
import {airLabel} from './premieres.js';
import {protect,guarding,permittedBackdrop} from './spoilers.js';
export function detail(w,s){
 const guarded=guarding(w,s),shown=s.revealed===w.id,allowed=permittedBackdrop(w);
 const controls=guarded?act('unveil',shown?'恢复隐藏':'临时显示','glass','shield',
  `title="${shown?'重新隐藏本页剧情信息':'临时显示横图和未看分集信息，离开本页后恢复隐藏'}"`):'';
 w=protect(w,s);
 const f=selected(w,s),movie=w.kind==='movie',files=local(w);
 const paused=reviewPaused(w,s);
 const total=w.provisionalTotal?0:w.total||0,watched=count(w);
 const present=new Set(files.map(v=>v.number));
 // Build each version group once, keeping the original order and separate
 // entries for movies and for files without a known episode number.
 const byNumber=new Map(),grouped=[];
 for(const file of w.files){
  if(movie||file.number==null){grouped.push(file);continue}
  const group=byNumber.get(file.number);
  if(group)group.push(file);
  else{byNumber.set(file.number,[file]);grouped.push(file)}
 }
 const same=file=>byNumber.get(file?.number)??[file];
 const versionsOfSelection=movie?w.files:same(f);
 const episodeNames=new Map(w.episodes.map(e=>[e.number,e]));
 const missing=movie?[]:episodeNames.size?[...episodeNames.values()].filter(e=>!present.has(e.number)):
  Array.from({length:Math.min(total,3000)},(_,n)=>({number:n+1,title:''})).filter(e=>!present.has(e.number));
 const knownOnly=episodeNames.size>0&&(w.provisionalTotal||episodeNames.size<total);
 const subSelect=f?`<select id="subtitle" aria-label="外挂字幕" title="选择传给 PotPlayer 的外挂字幕">
 <button type="button"><selectedcontent></selectedcontent></button>
 <option value="-1">自动匹配字幕</option><option value="-2" ${f.selectedSub==='off'?'selected':''}>交给 PotPlayer</option>
 ${f.subs.map((sub,index)=>`<option value="${index}" ${sub.path===f.selectedSub?'selected':''} title="${esc(sub.name)}">${esc(sub.language)} · ${esc(sub.name)}</option>`).join('')}</select>`:'';
 const line=`<div class="detail-meta">
 ${w.rating?`<button class="site-rate" data-act="source">${i('star',true)} ${w.rating} <small>${source(w)}</small></button>`:w.sourceId?act('source',source(w),'link','external'):badge('本地条目','soft')}
 ${[kinds[w.kind],w.kind==='anime'&&w.premiere?airLabel(w.premiere):w.year,totalLabel(w),w.tags].filter(Boolean).map(x=>`<span>${esc(x)}</span>`).join('')}
 ${w.locked.length?badge('已锁定 '+w.locked.length+' 项','soft'):''}</div>`;
 const mainPlay=f&&!f.missing?act('play',playLabel(w,f,s.db.settings),'primary','play',`data-file="${f.id}"`):noLocalPlay();
 const background=photo(w.backdrop,'eager',w.focus,true);
 const intro=`<div class="detail-top">
 <div class="detail-art ${background?'':'no-back'} kind-${w.kind}"${previewStyle(w.backdrop,w.focus)}>
   ${background}<div class="shade"></div>
 </div>
 <div class="art-tools">${controls}${guarded&&shown&&w.backdrop?act('safeImage',allowed?'隐藏这张横图':'允许这张横图','glass','',`data-allow="${!allowed}"`):''}${act('art','更换图片','glass','wall','data-role="backdrop"')}${act('more','','glass','more','title="更多操作" aria-label="更多操作"')}</div>
 <div class="detail-main">
  <button class="portrait" data-act="art" data-role="poster" title="更换海报">${poster(w,true)}<span>${i('wall')} 更换海报</span></button>
  <div class="detail-text">
   ${w.logo?`<div class="title-logo">${photo(w.logo,'eager')}</div>`:''}
   <h1 class="selectable">${esc(showTitle(w))}</h1>
   ${w.original&&w.title!==w.original?`<div class="sub-title selectable">${esc(w.original)}</div>`:''}
   ${line}
   ${w.summary?`<div class="synopsis selectable ${s.expanded?'expanded':''}">${esc(w.summary)}</div>${w.summary.length>84?act('expand',s.expanded?'收起':'展开简介','link expand'):''}`:`<p class="summary-hint">${esc(w.matchNote||'暂无简介，可以匹配在线条目或手动填写。')}</p>`}
   ${w.alternateTvId?act('web',w.usesTvFallback?'补充资料来自 TVmaze':'图片来源 TVmaze','link','external','data-target="altSource"'):''}
   ${w.credits?`<small class="trim credits" title="${esc(w.credits)}">${esc(w.credits)}</small>`:''}
   <div class="row wrap detail-actions">${mainPlay}${resourceButton()}<select id="status" aria-label="观看状态">${statusOptions(w.status)}</select>
    ${w.pendingFinish?act('askFinish','确认已看完','secondary','done'):''}
    ${act('review',i('star',w.score>0)+(w.score?'我的评分 '+w.score:'我的评分'),'secondary','',paused?mirrorDisabled:'')}
    ${ico('edit','编辑作品资料','edit')}${ico('match','重新匹配条目','link')}
   </div>
  </div>
 </div></div>`;
 const p=s.db.settings;
 const syncText=paused?'镜像网站 · 评分、短评和同步已暂停':w.status===0?'无状态 · 暂停同步':!s.bangumi?'账户未连接':
  w.account&&w.account!==p.bangumiUser?'账户已变更':
  w.pendingBangumi?(!w.confirmed&&!w.bangumiMatched?'待核对条目':'观看状态待同步'):
  w.dirty?'已保存到本地 · 尚未上传':w.lastSync&&!w.account?'云端状态待核对':
  w.lastSync?'最近同步 '+shortDate(w.lastSync)+' · 云端 '+w.cloudProgress+' 集'+(w.private?' · 仅自己可见':' · 公开'):
  !w.confirmed?'待核对条目':'已确认条目';
 const cloud=w.kind==='anime'&&(w.bangumiId||paused)?`<div class="sync-strip" role="status">
 ${bangumiIdentity(s,w.bangumiId)}<span class="sync-note">${esc(syncText)}</span>${paused?act('openNetwork','网络设置','link','link'):''}</div>`:'';
 let rows='';
 if(f){
 const currentName=f.caption||episodeNames.get(f.number)?.title||(movie?'本地正片':'');
 rows=`<div class="file-panel">
    <div class="file-intro">
    <div class="file-glyph">${i(movie?'movie':'file')}</div>
    <div class="spacer trim"><div class="row"><b class="trim">${esc(ep(w,f))}　${esc(currentName)}</b>${f.absoluteNumber!=null?badge('原始第 '+esc(f.absoluteNumber)+' 集','soft'):''}${f.watched?badge('已看','ok'):''}${f.missing?badge('文件离线','warn'):''}${f.quality?badge(f.quality,'soft'):''}${f.duration?badge(f.duration,'soft'):''}</div>
    <small class="trim selectable" title="${esc(f.path)}">${esc(f.fileName)} · ${humanBytes(f.size)}</small></div>
    ${ico('folder','打开文件夹','folder')}${ico('episode','修改集号和集名','edit')}
    ${act('watched',f.watched?'取消已看':'标记已看',f.watched?'light':'secondary','done')}${ico('play','播放所选视频','play',f.missing?'disabled':'')}</div>
    <div id="fileProgress" data-file="${f.id}">${fileProgress(w,f,p)}</div>
    <div class="file-sub"><span>${i('sub')} 外挂字幕 ${f.subs.length||''}</span>${subSelect}
     ${ico('pickSub','选择本地字幕文件','plus')}<span class="spacer"></span>
     ${act('inspect',f.tracks?'查看轨道':'读取媒体信息','link','info')}
     ${act('move','调整归属','link','move')}</div>
    ${episodeNames.get(f.number)?.summary?`<details><summary>本集简介</summary><p class="selectable">${esc(episodeNames.get(f.number).summary)}</p></details>`:''}
 </div>`;
 }
 const versions=movie||grouped.length<w.files.length;
 function btn(v,n){
   const e=episodeNames.get(v.number);
   const label=movie?(w.files.length>1?'版本 '+(n+1):'正片'):v.number==null?v.caption||('文件 '+(n+1)):String(v.number).padStart(2,'0');
   const name=v.caption||e?.title||v.fileName;
   return `<button class="episode ${v.watched?'seen':''} ${f?.id===v.id?'current':''} ${v.missing?'missing':''}" data-act="select" data-file="${v.id}" title="${esc(name)}&#10;${esc(v.fileName)}" aria-label="选择${esc(ep(w,v))}">
    <b>${esc(label)}</b>${movie?`<small>${esc(v.quality||humanBytes(v.size))}</small>`:same(v).length>1?`<small>×${same(v).length}</small>`:''}${v.watched?i('tick'):''}</button>`;
 }
 const batch=grouped.map((entry,index)=>{
   const versions=movie?[entry]:same(entry);
   const row=versions.find(v=>v.id===f?.id)||versions.find(v=>!v.missing)||entry;
   return btn(row,index);
 }).join('');
 const switcher=!movie&&versionsOfSelection.length>1?`<div class="row wrap versions-bar"><small>第 ${f.number} 集版本</small>${versionsOfSelection.map((v,n)=>`<button data-act="select" class="${v.id===f.id?'active':''}" data-file="${v.id}" title="${esc(v.fileName)}">版本 ${n+1} · ${esc(v.quality||humanBytes(v.size))}${v.subs.length?' · 外挂 '+v.subs.length:''}</button>`).join('')}</div>`:'';
 const missingInfo=missing.length?`<details class="missing-list"><summary>缺少 ${missing.length} 集 · ${knownOnly?'仅统计已收录的 '+episodeNames.size+' 集':'查看未找到本地文件的分集'}</summary>
 <div class="row wrap">${missing.map(e=>act('resource','第 '+e.number+' 集','secondary','',`data-num="${e.number}" title="${esc(e.title||'搜索本集资源')}"`)).join('')}</div></details>`:'';
 const myScore=w.score?`<span class="chip review-score" aria-label="我的评分 ${esc(w.score)} 分，满分 10 分">${i('star',true)}${esc(w.score)} / 10</span>`:'';
 const review=`<article class="sheet review-card" ${paused?'aria-disabled="true"':'data-act="review"'}><div class="row"><h3>我的短评</h3>${myScore}<span class="spacer"></span>${act('review','编辑','link','edit','aria-label="编辑我的短评和评分" '+(paused?mirrorDisabled:''))}</div><p class="selectable">${esc(w.comment||'尚未填写短评。')}</p></article>`;
 return intro+`<div class="detail-body panel-in">${calendarDetail(s,w)}${cloud}
 <section><div class="section-title"><h2>${movie?'本地版本':'本地分集'}</h2><small>${movie?files.length+' 个可用文件':episodeCount(w)+' 集 · '+files.length+' 个文件 · 已看 '+watched+(total?' / '+total:'')+' 集'}</small>
 ${act('add','添加视频','link','plus',`data-kind="${w.kind}"`)}</div>
 ${w.files.length?`<div class="episodes ${versions?'versions':''}">${batch}</div>${switcher}${rows}`:`<div class="empty-tip">${i('folder')}<div><b>还没有关联本地视频</b><p>可添加同名文件夹，或在已有视频的“调整归属”中选择这部作品。</p></div>${act('add','导入视频','secondary','plus',`data-kind="${w.kind}"`)}</div>`}
 ${missingInfo}</section>${review}${seriesMount(w.source,w.sourceId)}
 <div class="row wrap bottom-links">${act('match','重新匹配','link','link')}${w.sourceId?act('refetch','重新获取资料','link','sync'):''}
 <span class="spacer"></span>${act('remove','从片库移除','link quiet','trash')}</div></div>`;
}
