// Run with Node.js: node tools/build-index.cjs /path/to/bangumi-data/dist/data.json
// Source: bangumi-data 0.3.242, CC BY 4.0. Only titles, types, years and provider IDs are retained.
const fs=require('node:fs');
const path=require('node:path');
const zlib=require('node:zlib');
const source=JSON.parse(fs.readFileSync(process.argv[2],'utf8'));
const data=[];
for(const item of source.items){
  const site=k=>item.sites.find(s=>s.site===k)?.id;
  const id=Number(site('bangumi'));
  if(!Number.isSafeInteger(id)||id<1)continue;
  const t=item.titleTranslate??{};
  const names=[...new Set([...(t['zh-Hans']||[]),item.title,...(t['zh-Hant']||[]),...(t.en||[])].filter(Boolean))];
  const row=[id,item.title,names.join('|'),parseInt(item.begin?.slice(0,4))||0,item.type??'',site('tmdb')??'',Number(site('mal'))||0];
  if(t.en?.length)row.push(t.en.join('|'));
  data.push(row);
}
if(data.length<8000)throw Error("Unexpected index format");
const file=path.join(__dirname,'../src/Core/anime-index.json.gz');
fs.writeFileSync(file,zlib.gzipSync(JSON.stringify(data),{level:9}));
console.log(data.length+' titles, '+fs.statSync(file).size+' bytes.');
