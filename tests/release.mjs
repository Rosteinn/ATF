import assert from 'node:assert/strict';
import {readFileSync,readdirSync,statSync} from 'node:fs';
import {gunzipSync} from 'node:zlib';

const root=new URL('../',import.meta.url);
const read=path=>readFileSync(new URL(path,root),'utf8');
const files=dir=>readdirSync(new URL(dir,root),{withFileTypes:true}).flatMap(entry=>
 entry.isDirectory()?files(dir+entry.name+'/'):[dir+entry.name]);
const props=read('Directory.Build.props');
const label=props.match(/<InformationalVersion>([^<]+)</)[1];
const version=props.match(/<Version>([^<]+)</)[1];
assert.match(label,/^\d+\.\d+(?:\.\d+)?$/);
assert.equal(version,label.split('.').length===2?label+'.0':label);
const showcase=read('README.md');
assert.equal(showcase.split(/\r?\n/,1)[0],'# '+props.match(/<AssemblyTitle>([^<]+)</)[1]);
assert.ok(showcase.split(/^## /m,1)[0].split(/\s+/).includes(label),'README.md release version');
for(const file of ['使用说明.txt','Notices/资料来源.txt']){
 const header=read(file).split(/\r?\n/,1)[0].split(/\s+/);
 assert.ok(header.includes(label),file+' release version');
}
for(const suffix of ['win-x64','source'])
 assert.ok(showcase.includes('ATF-v'+label+'-'+suffix+'.zip'));
// Only documented screenshots should travel with the source archive.
assert.doesNotMatch(showcase,/prefers-color-scheme|-dark\.png/i,'Use light screenshots on every GitHub theme');
const pictures=new Set(showcase.match(/docs\/screenshots\/[\w-]+\.png/g));
assert.ok(pictures.size>0);
assert.deepEqual([...pictures].sort(),files('docs/screenshots/').sort());
let frameSize;
for(const file of pictures){
 const png=readFileSync(new URL(file,root));
 assert.equal(png.subarray(0,8).toString('hex'),'89504e470d0a1a0a',file);
 const size=[png.readUInt32BE(16),png.readUInt32BE(20)];
 frameSize??=size;
 assert.deepEqual(size,frameSize,file+' must use the same window dimensions as the other screenshots');
 for(let at=8;at<png.length;){
  const kind=png.toString('ascii',at+4,at+8);
  assert.doesNotMatch(kind,/^(eXIf|tEXt|zTXt|iTXt)$/,file+' contains embedded metadata');
  at+=png.readUInt32BE(at)+12;
  assert.ok(at<=png.length,file+' has an incomplete chunk');
 }
}
for(const doc of ['README.md','GUIDE.md','使用说明.txt','ui/settings.js']){
 assert.ok(read(doc).includes('Rosteinn · Codex'),doc+' credits');
}
const list=read('tools/release-files.txt').trim().split(/\r?\n/);
const expected=['LICENSE',...files('ui/'),...files('Notices/'),'使用说明.txt'];
assert.deepEqual(list.toSorted(),expected.toSorted(),'review new distribution files explicitly');
assert.match(props,/<PackageLicenseExpression>GPL-3\.0-only<\/PackageLicenseExpression>/);
for(const file of ['README.md','使用说明.txt','Notices/资料来源.txt'])
 assert.ok(read(file).includes('GPL-3.0-only'),file+' license notice');
const license=read('LICENSE');
assert.match(license,/GNU GENERAL PUBLIC LICENSE\s+Version 3, 29 June 2007/);
assert.ok(license.includes('END OF TERMS AND CONDITIONS') && license.includes('How to Apply These Terms to Your New Programs'));
for(const file of ['tools/publish.ps1','tools/installer/Build-Installer.ps1'])
 assert.ok(read(file).includes("'LICENSE'"),file+' requires the license');
for(const file of list){
 assert.ok(statSync(new URL(file,root)).size>0,file);
 assert.doesNotMatch(file,/^\.|(?:^|\/)\.\.|(?:local|secret|token|backup|librarydata|\.log|\.db|\.pdb|\.zip)\b/i);
}
const index=JSON.parse(gunzipSync(readFileSync(new URL('src/Core/anime-index.json.gz',root))));
assert.ok(index.length>=8000,'offline titles available');
console.log('PASS · ATF '+label+' · '+list.length+' public files and '+index.length+' offline titles');
