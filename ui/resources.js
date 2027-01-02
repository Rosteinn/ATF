import {act,esc} from './views.js';

const latin=t=>/[a-z]/i.test(t)&&!/[一-鿿ぁ-ヿ가-힣]/.test(t);
const chinese=t=>/[一-鿿]/.test(t)&&!/[ぁ-ヿ가-힣]/.test(t);
const labels={zh:'中文',en:'英文',roman:'罗马字',latin:'英文或罗马字',original:'原名',alias:'别名',title:'片名'};

export function searchNames(w,s={},episode){
 const id=w.bangumiId||(w.source==='bgm'?w.sourceId||w.id:null);
 const arr=[],seen=new Set();
 const suffix=episode!=null&&episode!==''&&/^\d{1,5}(?:\.\d+)?$/.test(episode)?' '+String(episode).padStart(2,'0'):'';
 function add(name,kind){
  const t=String(name||'').trim(),key=t.normalize('NFKC').toLocaleLowerCase();
  if(!t||t.length+suffix.length>250||seen.has(key)||/[\\\r\n]|:\/\/|^[a-z]:\//i.test(t))return;
  seen.add(key);
  if(kind==='alias')kind=latin(t)?'latin':chinese(t)?'zh':'alias';
  arr.push({name:t,kind,label:labels[kind]||'别名',query:t+suffix});
 }
 // Prefer stated languages over guessing by alphabet. Name edits remain selectable too.
 const names=[...(w.searchNames||[]),...(w.artLinks||[]).flatMap(link=>link.names||[])];
 for(const key of ['en','zh','roman']){
  for(const n of names)if(n.language===key)add(n.text,key);
  if(key==='en')for(const n of s.english?.[id]||[])add(n,'en');
 }
 add(w.title,w.title===w.original?'original':chinese(w.title)?'zh':'title');
 add(w.original,'original');
 for(const n of names)add(n.text,n.language);
 for(const n of s.aliases?.[id]||[])add(n,'alias');
 // The file name, attachment names and raw scan query never become fallback search terms.
 const byKind=k=>arr.find(x=>x.kind===k);
 const english=byKind('en')||arr.find(x=>x.kind==='original'&&latin(x.name))||
   byKind('roman')||arr.find(x=>latin(x.name));
 const zh=arr.find(x=>x.kind==='zh'&&x.name===w.title)||byKind('zh')||arr.find(x=>x.kind!=='original'&&chinese(x.name));
 const original=byKind('original')||arr.find(x=>x.name===w.original);
 return {choices:arr,nyaa:(english||original||zh||arr[0])?.query||'',dmhy:(zh||original||english||arr[0])?.query||''};
}
const siteName={nyaa:'Nyaa',dmhy:'动漫花园'};
export function searchButtons(names){
 return ['nyaa','dmhy'].map(site=>act('goResource',siteName[site],'primary','external',
  `data-site="${site}" data-default="${esc(names[site])}" title="用${siteName[site]}搜索「${esc(names[site])}」"`)).join('');
}
function option(x){
 return `<option value="${esc(x.query)}">${esc(x.label)}　${esc(x.name)}</option>`;
}
export function resourceButton(command='resource'){
 return act(command,'搜索资源','primary resource-button','search','aria-haspopup="dialog"');
}
export function queryPicker(names){
 if(names.choices.length<=1)return '';
 return `<label class="field"><span>选择片名</span><select id="queryName" aria-label="选择片名">
  <button type="button"><selectedcontent></selectedcontent></button>
  <option value="">自动选名</option>${names.choices.map(option).join('')}
 </select></label>`;
}
export function queryFor(button){
 const input=button.closest('dialog').querySelector('#keyword');
 return input.value.trim()||button.dataset.default;
}
