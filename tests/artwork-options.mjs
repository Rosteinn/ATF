import assert from 'node:assert/strict';
import {artProvider,languageTag,imageLanguages,chooseImages,variedSizes,galleryQuality,qualityLabel,available,scopeLabel,fillOrder} from '../ui/artwork-options.js';
let count=0;
const eq=(a,b)=>{assert.deepEqual(a,b);count++};
const film={kind:'anime',original:'劇場版 星の手紙'};
eq(artProvider(film,'backdrop',true,true),'tmdbMovie');
eq(artProvider(film,'poster',true,true),'bgm');
eq(artProvider(film,'backdrop',false,true),'kitsu');
eq(artProvider(film,'backdrop',false,false),'bgm');
eq(artProvider({kind:'anime',platform:'movie'},'backdrop',true,true),'tmdbMovie');
eq(artProvider({kind:'tv',source:'tmdbTv'},'backdrop',true,true),'tmdbTv');
eq(artProvider({kind:'tv',source:'maze'},'backdrop',true,true),'maze');
const rows=[
 {id:1,language:'ja',width:1280,height:720},
 {id:2,language:'zh',width:1100,height:1700},
 {id:3,language:'EN',width:3840,height:2160},
 {id:4,language:'zh',width:2000,height:3000},
 {id:5,language:'',width:3840,height:2160},
 {id:6,language:'fr',width:1000,height:1440},
 {id:7}, {id:8,language:'<img>'}, {id:9,language:'es',width:1800,height:2800}
];
const ids=list=>list.map(p=>p.id);
eq(languageTag(rows[2]),'en');
eq(languageTag(rows[7]),'none');
eq(imageLanguages([]),[]);
eq(imageLanguages(rows.slice(0,1)),[]);
eq(imageLanguages(rows).slice(0,4),[['none','未标语言 · 3'],['zh','中文 · 2'],['ja','日语 · 1'],['en','英语 · 1']]);
eq(imageLanguages(rows).length,6);
eq(ids(chooseImages(rows,'none')),[5,7,8]);
eq(ids(chooseImages(rows,'zh')),[2,4]);
eq(ids(chooseImages(rows,'zh',true)),[4,2]);
eq(ids(chooseImages(rows,'',true)),[3,5,4,9,2,6,1,7,8]);
eq(ids(chooseImages(rows)),[1,2,3,4,5,6,7,8,9]);
eq(chooseImages(rows,'en')[0]===rows[2],true);
eq(chooseImages(rows,'xx'),[]);
const art=[{...rows[2],scope:'series'},rows[4],{...rows[0],scope:'entry'}];
eq(ids(chooseImages(art)),[1,5,3]);
eq(ids(chooseImages(art,'',true)),[5,3,1]);
eq(art.map(scopeLabel),['系列共用','','本条目']);
eq(ids(fillOrder(art)),[1,5,3]);
eq(ids(fillOrder([...art].reverse())),[1,5,3]);
eq(ids(art),[3,5,1]);
eq(variedSizes([]),false);
eq(variedSizes(rows),true);
eq(variedSizes([rows[2],rows[4]]),false);
const wide=['normal','soft','undersized','small','inconclusive','unknown',null].map((q,i)=>({
 id:i+1,role:'backdrop',quality:q?{state:q}:null,current:i===1
}));
wide.push({...wide[1],id:8,role:'poster'},{...wide[1],id:9,role:'logo'},{...wide[1],id:10,still:true});
const clean=galleryQuality(wide,true);
eq(ids(clean.shown),[1,6,7,8,9,10]);
eq(ids(clean.hidden),[2,3,4,5]);
eq(clean.soft,2);eq(clean.pending,1);eq(clean.failed,1);
eq(ids(wide.filter(p=>available(p,true))),[1,8,9,10]);
eq(ids(wide.filter(p=>available(p,false))),ids(wide));
eq(galleryQuality(wide,false).shown,wide);
eq(clean.hidden[0].current,true);
eq(qualityLabel(wide[1]),'疑似模糊');
eq(qualityLabel(wide[9]),'');
console.log('PASS · '+count+' gallery language, size, identity and stable sorting checks');
