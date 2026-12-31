let name='',gl;
try{
 const canvas=new OffscreenCanvas(1,1);
 gl=canvas.getContext('webgl2')||canvas.getContext('webgl');
 const ext=gl?.getExtension('WEBGL_debug_renderer_info');
 if(ext)name=gl.getParameter(ext.UNMASKED_RENDERER_WEBGL)||'';
}catch{
 // Diagnostics are optional on WebView runtimes without offscreen WebGL.
}finally{
 gl?.getExtension('WEBGL_lose_context')?.loseContext();
 postMessage(name);
}
