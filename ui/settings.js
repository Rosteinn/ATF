import {i,esc,kinds,act,ico,opts,shortDate,badge,bangumiIdentity,mirrorDisabled} from './views.js';
import {graphicsText} from './graphics.js';
import {scoreCollectionLimit} from './premieres.js';
import {updatePanel} from './updates.js';
const toggle=(key,title,note,s,disabled=false)=>`<label class="setting-row"><span class="spacer"><b>${title}</b><small>${note}</small></span><input type="checkbox" role="switch" data-pref="${key}" ${s[key]?'checked':''} ${disabled?'disabled':''}></label>`;
const heading=(title,desc)=>`<div class="setting-title"><h2>${title}</h2><small>${desc||''}</small></div>`;
export function networkSettings(p){
 const mirror=!!p.bangumiMirror;
 const choice=(label,selected,mode)=>act('chooseNetwork',label,selected?'active':'','',`data-value="${mode}" aria-pressed="${selected}"`);
 return `<div class="setting-title setting-tools" id="networkHeading"><h2>网络设置</h2>${act('network','网络检测','light','sync')}</div>
 <section class="sheet" aria-labelledby="networkHeading">
  <div class="setting-row network-source">
   <div class="spacer"><b>Bangumi 访问方式</b>
    <small>中国大陆地区访问官网可能需要网络代理。</small></div>
   <div class="segment" role="group" aria-label="Bangumi 访问方式">
    ${choice('Bangumi 官方网站',!mirror,'official')}${choice('镜像网站',mirror,'mirror')}
   </div>
  </div>
  <div class="setting-row mirror-note"><div class="spacer">
   <b>第三方镜像 · agm.lat</b>
   ${mirror?`<small>仅提供新番、搜索、同系列、海报和日历等公开资料。账户连接、导入收藏、个人评分与短评、进度同步已暂停。</small>
   <small>待看和播放进度仅保存在本机。切回官网可恢复个人功能。</small>`:
   '<small>可单独检测镜像接口与封面，检测不会切换访问方式。</small>'}
  </div>${act('mirrorNetwork','镜像检测','secondary','sync')}</div>
 </section>`;
}
export function sessionText(s,key){
 const status=s.accounts?.[key]||{};
 if(key==='bgm'&&s.db.settings.bangumiMirror){
  return `<div class="spacer"><div class="row">${bangumiIdentity(s,null,true)}${badge('镜像模式 · 已暂停','soft')}</div>
   <small>切换到 Bangumi 官方网站后可使用账户功能。${status.saved?'已保留本机登录信息。':''}</small></div>
   ${status.saved?act('checkConnections','验证','light','sync','data-value="bgm" '+mirrorDisabled):''}
   ${act('account',status.saved?'管理':'连接账户','secondary','',mirrorDisabled)}`;
 }
 const name=key==='bgm'?'Bangumi':'TMDB';
 const state=({active:'已连接',pending:'等待验证',none:'未连接',unreadable:'凭据不可用',offline:'暂时离线',changed:'账号已改变',expired:'登录失效',restricted:'访问受限'})[status.state]||'未连接';
 const time=status.checkedAt?'　'+shortDate(status.checkedAt):'';
 const mark=badge(state,status.state==='active'?'ok':!status.saved||status.state==='pending'?'soft':'warn');
 const accountHeader=key==='bgm'&&status.saved?`<div class="row">${bangumiIdentity(s,null,true)}${mark}</div>`:`<b>${name} ${mark}</b>`;
 return `<div class="spacer">${accountHeader}
  <small>${esc(!status.saved?(key==='bgm'?'动漫封面、个人收藏与分集进度':'电影与剧集横图、各季海报和无字图片'):status.message+time)}</small></div>
  ${status.saved?act('checkConnections','验证','light','sync',`data-value="${key}"`):''}
  ${act(key==='bgm'?'account':'tmdb',status.saved?(status.usable?'管理':'重新连接'):(key==='bgm'?'连接账户':'配置令牌'),'secondary')}`;
}
export function accountRows(s){
 const p=s.db.settings,connected=s.accounts?.bgm?.saved,paused=!!p.bangumiMirror;
 const pending=s.db.works.filter(w=>w.pendingBangumi?.user===p.bangumiUser).length;
 return `<div class="setting-row" id="session-bgm">${sessionText(s,'bgm')}</div>
 ${toggle('bangumiSync','自动同步 Bangumi 进度',paused?'镜像模式下，待看和观看状态只保存到本机。':!connected?'连接 Bangumi 后可开启。默认关闭。':'新动漫匹配后加入待看，切换观看状态时自动同步。启动和重新扫描时核对云端进度。评分、短评需手动提交。',p,paused||!connected)}
 ${toggle('bangumiPrivate','Bangumi 私密模式',paused?'已保留原有可见性设置。':p.bangumiPrivate?'上传时收藏、评分和短评仅自己可见。单集标记只保存在本机。开启此项不会批量更改已有收藏。':'新收藏默认公开。已有私密收藏保持私密，可在作品详情的「我的评分」里逐条修改。',p,paused)}
 ${p.bangumiSync&&!p.bangumiPrivate?toggle('confirmPublicWish','加入待看前提示',paused?'镜像模式下不会公开收藏。':'单部作品加入待看时，提醒新收藏可能公开。批量加入始终需要确认。',p,paused):''}
 ${connected?(p.bangumiSync?`<div class="setting-row"><div class="spacer"><b>${pending?pending+' 部动漫等待同步':'没有待提交的观看状态'}</b><small>${paused?'切回官网后可继续同步之前的待提交记录。':'找不到唯一条目时，请在作品详情中核对。断网后可在这里重试。'}</small></div>${act('syncBangumi','立即同步','secondary','sync',paused?mirrorDisabled:'')}</div>`:toggle('pullOnOpen','仅从 Bangumi 读取进度','启动和重新扫描时读取已确认的条目，保留未提交的本地修改。',p,paused)):''}
 <div class="setting-row"><div class="spacer"><b>同步记录</b><small>本机保留最近 200 条操作结果，便于检查状态变化和失败原因。</small></div>
 ${act('journal','查看记录','secondary','history')}<input type="checkbox" role="switch" aria-label="记录 Bangumi 同步结果" data-pref="recordSync" ${p.recordSync?'checked':''}></div>
 <div class="setting-row" id="session-tmdb">${sessionText(s,'tmdb')}</div>
 ${toggle('filterSoftBackdrops','过滤模糊横图','自动配图和图集只显示通过检测的横图。首次查看会读取原图，结果保存在本机。图集里可临时查看全部，已选图片保持不变。',p)}
 <label class="setting-row"><span class="spacer"><b>Kitsu ${badge('无需登录','soft')}</b><small>自动补齐动漫缺少的横图和封面。关闭后仍可在「更换图片」手动搜索。</small></span><input type="checkbox" role="switch" data-pref="kitsuArtwork" ${s.db.settings.kitsuArtwork?'checked':''}></label>
 <div class="setting-row"><div class="spacer"><b>TVmaze ${badge('无需登录','soft')}</b><small>剧集和部分动漫的背景、剧照和封面，图片由 TVmaze 提供。</small></div>${act('web','访问','link','external','data-target="homeMaze"')}</div>`;
}
function appearance(s){
 const p=s.db.settings;
 return `${heading('个性化')}
 <section class="sheet">
 <label class="setting-row">
  ${i('palette')}
  <span class="spacer"><b>外观</b><small id="colorModeHelp">选择「跟随系统」时，ATF 会随 Windows 自动切换浅色和深色。</small></span>
  <select data-pref="colorMode" aria-label="外观" aria-describedby="colorModeHelp">${opts({system:'跟随系统',light:'浅色',dark:'深色'},p.colorMode||'system')}</select>
 </label>
 <label class="setting-row spoiler-setting">
  ${i('shield')}
  <span class="spacer"><b id="spoilerTitle">防剧透模式</b>
   <small id="spoilerHelp">开启后，隐藏未看完作品自动获取的横图，以及未看分集的标题、简介和文件名。<br>封面和自选横图照常显示。在详情页点「临时显示」即可查看，离开后自动隐藏。</small>
  </span>
  <span class="spoiler-state" aria-hidden="true">${p.spoilerGuard?'已开启':'已关闭'}</span>
  <input type="checkbox" role="switch" data-pref="spoilerGuard" aria-labelledby="spoilerTitle" aria-describedby="spoilerHelp" ${p.spoilerGuard?'checked':''}>
 </label>
 ${toggle('filterPremiereScores','发现页评分排序',`仅在按评分排序时筛选作品，要求 Bangumi 总收藏人数超过 ${scoreCollectionLimit} 人。`,p)}
 ${toggle('showSpotlight','显示最近观看的横图','仅取最近播放的 5 部作品。没有可用横图时直接显示作品列表。',p)}
 ${toggle('autoRotate','自动切换横图','有多张横图时轮播。鼠标悬停或窗口隐藏时暂停。',p)}
 ${toggle('motion','动态效果','页面、海报和弹窗平滑过渡。遵循 Windows 的减少动画设置。',p)}
 ${p.motion?`<label class="setting-row"><span class="spacer"><b>页面过渡</b><small>「仅淡化」保留页面之间的渐变，封面保持原位。</small></span><select data-pref="motionStyle" aria-label="页面过渡">${opts({soft:'柔和',slow:'更慢',fade:'仅淡化'},p.motionStyle)}</select></label>`:''}
 ${toggle('hardwareAcceleration','硬件加速','允许 WebView2 使用 GPU 绘制界面。更改后重启生效。',p)}
 <div class="setting-row"><div class="spacer" id="currentGraphics">${graphicsText(s.graphics,p.hardwareAcceleration)}</div>${act('graphics','重新检测','secondary','sync')}</div></section>`;
}
export function settings(s){
 const db=s.db,p=db.settings;
 return `<div class="page settings">
 ${networkSettings(p)}
 ${appearance(s)}
 <div class="setting-title setting-tools"><h2>媒体位置</h2><small>${db.roots.length} 个位置</small>${act('scan','重新扫描','light','sync')}</div>
 <section class="sheet">
 ${db.roots.map(r=>`<div class="setting-row">${i(r.singleFile?'file':'folder')}<div class="spacer">
 <b class="trim selectable" title="${esc(r.path)}">${esc(r.path)}</b><small>${kinds[r.kind]} · ${r.videoCount} 个视频 · ${shortDate(r.lastScan)}</small>
 ${r.error?`<small class="warning">${esc(r.error)}</small>`:''}</div>${ico('rootDrop','从媒体库移除位置','trash',`data-id="${r.id}"`)}</div>`).join('')}
 <div class="setting-row"><div class="spacer"><b>添加位置</b><small>按分类添加文件夹或单个视频。不会移动、重命名或删除源文件。</small></div>${act('add','添加','secondary','plus')}</div>
 ${db.excluded.length?`<div class="setting-row"><div class="spacer">已忽略 ${db.excluded.length} 个文件</div>${act('restoreExcluded','重新纳入扫描','light')}</div>`:''}
 ${toggle('scanOnOpen','启动时扫描媒体库','自动检查新增视频、外挂字幕和文件状态。',p)}
 ${toggle('watchFolders','运行时监听下载完成','监听已添加的文件夹及子目录。视频或字幕停止写入约 12 秒后自动扫描，沿用资料匹配和 Bangumi 同步设置。仅添加单个视频时不监听所在目录。',p)}
 ${toggle('hideExtras','略过花絮和菜单','略过 EXTRA、PV、CM、NCOP、样片等内容。下次扫描时生效。',p)}
 </section>
 <div class="setting-title" id="accountHeading"><h2>账户与图片来源</h2>${p.bangumiMirror?act('openNetwork','网络设置','link','link'):''}</div>
 <section class="sheet">
 ${toggle('fetchMetadata','自动匹配作品资料',p.bangumiMirror?'镜像模式下动漫优先使用本地索引，不会将本地文件名自动发往镜像。电影和电视剧的资料源不变。':'从文件名提取片名，优先使用离线索引。联网时向相应资料源查询片名或条目编号，不上传原始视频、字幕或路径。',p)}
 ${accountRows(s)}
 <div class="setting-row">${i('grid')}<div class="spacer"><b>本地番剧索引</b><small>${s.indexSize.toLocaleString()} 条 · 只含标题、年份、类别和条目编号，不含海报与简介。</small></div>${act('refresh','更新片库资料','secondary','sync')}</div>
 </section>
 ${heading('播放与字幕','从 ATF 启动 PotPlayer 后，累计实际观看超过 10 分钟，待看才会转为正在看。')}
 <section class="sheet">
 <div class="setting-row">${i('play')}<div class="spacer"><b>PotPlayer　${s.playerAvailable?badge('已检测到','ok'):badge('未找到','warn')}</b><small class="selectable path">${esc(s.player||'请手动选择 PotPlayerMini64.exe')}</small></div>${p.player?act('resetPlayer','自动检测','link'):''}${act('pickPlayer','选择程序','secondary','folder')}</div>
 ${toggle('resumePlayback','记住播放位置','按视频续播，也可以在分集下方选择从头播放。暂停和跳过的部分不计入时长。',p)}
 ${toggle('trackOnClose','播放时关闭窗口继续计时','仅在跟踪 PotPlayer 时暂驻系统托盘。双击图标或重新启动 ATF 即可返回，播放结束后自动退出。',p)}
 ${toggle('autoWatched','自动标记已看','看过本集或正片至少 90% 的内容后标记已看。重看片段只算一次，作品状态仍由你确认。',p)}
 ${toggle('askOnFinish','看完后提醒','末集或电影播完后，回到 ATF 时询问是否加入已看完，再选择要不要评分和写短评。',p)}
 <div class="setting-row"><div class="spacer"><b>优先外挂字幕</b><small>可在每个视频下单独选择。内封字幕由播放器管理。</small></div><select data-pref="subLanguage" aria-label="优先外挂字幕">${opts({sc:'简体中文',tc:'繁体中文',ja:'日语',en:'英语',off:'交给 PotPlayer'},p.subLanguage)}</select></div>
 <div class="setting-row"><div class="spacer"><b>FFprobe</b><small>用于按需读取片长、分辨率和内封轨道。缺少时不影响播放。</small></div>${badge(s.probe?'可用':'未检测到',s.probe?'ok':'soft')}</div></section>
 ${heading('备份与恢复',p.lastBackup?'上次写入 '+shortDate(p.lastBackup):'尚未在此位置备份')}
 <section class="sheet backup-panel">
  <div class="setting-row">
   <div class="spacer"><b>备份位置</b><small class="selectable path">${esc(s.backupDirectory)}</small></div>
   <div class="row wrap">${p.backupFolder?act('backupFolder','默认位置','link','','data-target="local"'):''}
    ${act('oneDriveAsk','使用 OneDrive','secondary')+act('backupFolder','选择目录','secondary','folder','data-target="pick"')}</div>
  </div>
  ${toggle('autoBackup','每天首次启动时自动备份','按星期轮换 7 份自动备份，手动和恢复前的副本会一直保留。',p)}
  <div class="setting-row">
   <div class="spacer"><b>片库备份</b><small>ZIP 包含本地路径、观看记录、评分短评和缓存图片。请妥善保管。视频、字幕原文件和登录凭据不打包。</small></div>
   <div class="row wrap">${act('backupOpen','打开目录','link')+act('chooseRestore','恢复备份','secondary')+act('backup','立即备份','primary')}</div>
  </div>
 </section>
 ${updatePanel(s.appUpdate)}
 ${heading('关于 ATF',[esc(s.version||''),'Windows x64'].filter(Boolean).join('  ·  '))}
 <section class="sheet">
 <div class="setting-row"><img class="atf-mark" src="assets/atf.svg" height="46" alt="ATF"><div class="spacer"><b>ATF · AnimeTvFilm Manager</b><small>片库、图片缓存和加密凭据保存在本机。分享程序时请勿分享个人数据目录。</small></div>${act('folder','打开数据目录','secondary','folder','data-file=""')}</div>
 <div class="credits-block">
 <p>制作人员　Rosteinn · Codex</p>
 <p>动漫资料由 ${act('web','Bangumi','link','','data-target="homeBgm"')} 提供。离线索引精简自 ${act('web','bangumi-data 0.3.242','link','','data-target="index"')}，遵循 ${act('web','CC BY 4.0','link','','data-target="license"')}。</p>
 <p>剧集资料来自 ${act('web','TVmaze','link','','data-target="homeMaze"')}，遵循 ${act('web','CC BY-SA','link','','data-target="mazeLicense"')}。</p>
 <p>补充动漫图片来自 ${act('web','Kitsu','link','','data-target="homeKitsu"')} 的公开图集。</p>
 <p class="row wrap"><button data-act="web" data-target="homeTmdb" aria-label="TMDB"><img src="assets/tmdb.svg" alt="TMDB" width="72"></button> This product uses the TMDB API but is not endorsed or certified by TMDB.</p>
 </div></section></div>`;
}
