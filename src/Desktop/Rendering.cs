using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace ATF.Desktop;

internal sealed partial class MainForm
{
    bool useGpu,compatibleGpu;
    // Only return rendering diagnostics. No debugging port, WebView protocol handle or driver list goes to the UI.
    async Task<object> GraphicsInfo()
    {
        var web=view.CoreWebView2;
        bool gpuProcess=false;
        string compositing="",raster="",renderer="",session="";
        try{
            gpuProcess=web.Environment.GetProcessInfos().Any(p=>p.Kind==CoreWebView2ProcessKind.Gpu);
            var attach=await web.CallDevToolsProtocolMethodAsync("Target.attachToBrowserTarget","{}");
            using var start=JsonDocument.Parse(attach);
            session=start.RootElement.S("sessionId");
            if(session.Length>0){
                var info=await web.CallDevToolsProtocolMethodForSessionAsync(session,"SystemInfo.getInfo","{}");
                using var doc=JsonDocument.Parse(info);
                var gpu=doc.RootElement.At("gpu");
                compositing=gpu.At("featureStatus").S("gpu_compositing");
                raster=gpu.At("featureStatus").S("rasterization");
                renderer=gpu.At("auxAttributes").S("glRenderer");
            }
        }catch(Exception){
            // Some runtime builds only permit page targets. Ask WebGL locally in that case.
        }finally{
            if(session.Length>0)try{await web.CallDevToolsProtocolMethodAsync("Target.detachFromTarget",Json.Write(new{sessionId=session}));}catch(Exception){}
        }
        return new{useGpu,compatibleGpu,gpuProcess,compositing,raster,renderer};
    }
}
