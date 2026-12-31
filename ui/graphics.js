import {request} from './bridge.js';
import {esc,badge} from './views.js';

function sampleRenderer(){
 // Creating the first WebGL context synchronously can block the UI thread.
 // A failed probe only omits the adapter name, never changes GPU settings.
 return new Promise(resolve=>{
  let worker,timer;
  const stop=name=>{clearTimeout(timer);worker?.terminate();resolve(name)};
  try{
   worker=new Worker(new URL('./renderer-worker.js',import.meta.url));
   worker.onmessage=e=>stop(e.data);
   worker.onerror=e=>{e.preventDefault();stop('')};
   timer=setTimeout(()=>stop(''),3000);
  }catch{stop('')}
 });
}
export function classify(g){
 const software=/swiftshader|llvmpipe|softpipe|software|basic render|warp\b/i.test(g.renderer);
 const hardware=/nvidia|radeon|intel|apple gpu|adreno|geforce|qualcomm|AMD\b|arc\(tm\)/i.test(g.renderer);
 if(g.compositing.startsWith('enabled'))return ['GPU 合成','ok'];
 if(g.compositing.startsWith('disabled')||g.compositing.startsWith('unavailable')||!g.useGpu)return ['软件渲染','soft'];
 if(software)return ['WebGL 软件渲染','soft'];
 if(hardware)return ['已检测到硬件渲染','ok'];
 return ['由系统调度','soft'];
}
export function graphicsText(g,pref){
 if(!g)return '<b>当前渲染</b><small>正在检测图形设备…</small>';
 const [label,tone]=classify(g);
 const renderer=g.renderer.replace(/^ANGLE \(([^,]+),\s*/, '').replace(/,\s*(D3D\w*|OpenGL.*|Vulkan.*)\)$/,'').replace(/\s+(?:\(0x[0-9a-f]+\)\s+)?Direct3D.*/i,'');
 const details=[renderer||(g.useGpu&&!g.probed?'点击「重新检测」读取显卡型号':'当前环境未提供显卡型号')];
 if(g.raster)details.push(g.raster.startsWith('enabled')?'GPU 光栅化':'软件光栅化');
 else if(g.gpuProcess&&g.useGpu)details.push('GPU 进程运行中');
 if(g.compatibleGpu)details.push('兼容渲染');
 if(pref!==g.useGpu)details.push('重启后'+(pref?'开启':'关闭')+'硬件加速');
 return '<b>当前渲染　'+badge(label,tone)+'</b><small class="selectable">'+esc(details.join(' · '))+'</small>';
}
let querying;
export async function inspectGraphics(state,refresh=false){
 if(querying)return querying;
 if(state.graphics&&!refresh)return;
 querying=(async()=>{
   try{
    const g=await request('graphics');
    // A first WebGL context competes with the compositor even in a worker.
    // Only create one if the user explicitly requests detailed diagnostics.
    if(refresh&&!g.renderer&&g.useGpu){g.probed=true;g.renderer=await sampleRenderer()}
    state.graphics=g;
    const row=document.querySelector('#currentGraphics');
    if(row)row.innerHTML=graphicsText(g,state.db.settings.hardwareAcceleration);
   }finally{querying=null}
 })();
 return querying;
}
