import assert from 'node:assert/strict';
import {home,library,inQueue,sortLibrary,rail} from '../ui/views.js';
let checks=0;
const eq=(actual,expected)=>{assert.deepEqual(actual,expected);checks++};
function make(id,status,year,rating,activity,kind='anime'){
 const time=n=>new Date(Date.UTC(2026,0,n)).toISOString();
 return {id:String(id),title:'系列 '+id,kind,year,rating,status,added:time(id),lastPlay:activity?time(activity):null,files:[]};
}
const works=[
 make(1,1,2022,7,8),make(2,3,2023,8,3),make(3,3,2020,9,4),make(4,1,2024,6,1),
 make(5,2,2025,10,9),make(6,4,2018,null),make(7,5,2015,9),
 make(10,1,2021,7,2,'tv'),make(8,3,2023,7,5,'movie')
];
const original=JSON.stringify(works);
const s={db:{works,settings:{statusPriority:'watching',showSpotlight:false}},search:'',layout:'grid',route:'anime',filter:'queue'};
const ids=html=>[...html.matchAll(/data-open="(\d+)"/g)].map(x=>+x[1]);
const list=()=>ids(library(s));
const queue=()=>sortLibrary(works.filter(inQueue),s.db.settings).map(w=>+w.id);
eq(queue(),[8,3,2,10,4,1]);
eq(list(),[3,2,4,1]);
eq(library(s).includes('data-value="1"'),false);
eq(library(s).includes('data-value="3"'),false);
eq((library(s).match(/在看与待看/g)||[]).length,1);
eq(library(s).includes('正在看优先 · 最近添加'),true);
eq(library(s).includes('正在看 · 暂无文件'),true);
eq(library(s).includes('待看 · 暂无文件'),true);
s.layout='list';
s.db.settings.libraryOrder='title';eq(list(),[2,3,1,4]);eq(queue(),[2,3,8,1,4,10]);
s.db.settings.libraryOrder='score';eq(list(),[3,2,1,4]);eq(queue(),[3,2,8,10,1,4]);
s.db.settings.libraryOrder='year';eq(list(),[2,3,4,1]);eq(queue(),[8,2,3,4,1,10]);
s.db.settings.libraryOrder='played';eq(list(),[3,2,1,4]);eq(queue(),[8,3,2,1,10,4]);
s.db.settings.statusPriority='custom';eq(list(),[1,3,2,4]);
s.db.settings.libraryOrder='title';eq(list(),[1,2,3,4]);
s.db.settings.statusPriority='wish';eq(list(),[1,4,2,3]);
s.db.settings.reverseOrder=true;eq(list(),[4,1,3,2]);
s.db.settings.libraryOrder='score';eq(list(),[4,1,2,3]);
s.db.settings.statusPriority='watching';eq(list(),[2,3,4,1]);
s.db.settings.libraryOrder='manual';s.db.settings.manualOrder=['1','3','4','2'];eq(list(),[3,2,1,4]);
s.db.settings.statusPriority='wish';eq(list(),[1,4,3,2]);
s.db.settings.statusPriority='custom';eq(list(),[1,3,4,2]);
Object.assign(s.db.settings,{statusPriority:'watching',libraryOrder:'title',reverseOrder:false});
s.route='queue';s.filter='';eq(list(),queue());
s.filter='tv';eq(list(),[10]);s.filter='movie';eq(list(),[8]);
s.route='anime';s.filter='2';eq(list(),[5]);eq(library(s).includes('正在看优先 · '),false);
s.filter='4';eq(list(),[6]);s.filter='5';eq(list(),[7]);
s.route='search';s.filter='queue';s.search='系列';eq(list(),queue());
s.route='history';s.filter='';eq(list(),[5,1,8,3,2,10,4]);
eq(rail(s).includes('data-go="status"'),true);
eq(rail(s).includes('watchMenu'),false);
s.route='status';
eq(list().length,works.length);
eq((library(s).match(/data-watch-id=/g)||[]).length,works.length);
eq(library(s).includes('在看与待看<small>6</small>'),true);
eq(library(s).includes('已看完<small>1</small>'),true);
eq(library(s).includes('待确认<small>0</small>'),true);
eq(library(s).includes('已看完</option>'),true);
s.filter='movie';eq(list(),[8]);eq(library(s).includes('在看与待看<small>1</small>'),true);
s.route='done';eq(list(),[]);eq(library(s).includes('data-act="resetStatus"'),true);
s.filter='';eq(list(),[5]);s.route='paused';eq(list(),[6]);
s.route='dropped';eq(list(),[7]);s.route='pending';eq(list(),[]);
eq(library(s).includes('data-act="statusGroup"'),true);
eq(rail(s).includes('title="状态" class="active"'),true);
s.route='status';s.layout='grid';
eq((library(s).match(/class="status-meta"/g)||[]).length,works.length);
eq(library(s).includes('data-value="tv"'),true);
eq(library({...s,route:'pending',db:{...s.db,works:[{...works[0],matchNote:'匹配待确认'}]}}).includes('data-open="1"'),true);
const shelf=home(s).split('data-go="queue"')[1].split('</section>')[0];
eq(ids(shelf),queue());
eq(JSON.stringify(works),original);
{
 const neutral=make(11,0,2026,8,0),db={...s.db,works:[...works,neutral]};
 const page=(route,filter='')=>library({...s,route,filter,db});
 eq(ids(page('unmarked')),[11]);
 eq(ids(page('anime','0')),[11]);
 eq(ids(page('queue')).includes(11),false);
 eq(page('status').includes('无状态<small>1</small>'),true);
 eq(page('unmarked').includes('value="0" selected>无状态'),true);
 eq(page('anime').includes('data-value="0"'),true);
}
console.log('PASS · '+checks+' combined queue, sort, history and status checks');
