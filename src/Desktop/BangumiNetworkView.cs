using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;

namespace ATF.Desktop;

internal sealed partial class MainForm
{
    void BindBangumiNetwork(CoreWebView2 web)
    {
        var ui=SynchronizationContext.Current!;
        void NetworkNotice(BangumiInterruption reason)=>ui.Post(_=>{
            if(!closing&&!catalog.Online.UsingMirror)
                Send(new{bangumiInterruption=reason==BangumiInterruption.Timeout?"timeout":"reset"});
        },null);
        catalog.Online.BangumiInterrupted+=NetworkNotice;
        FormClosed+=(_,_)=>catalog.Online.BangumiInterrupted-=NetworkNotice;
        web.AddWebResourceRequestedFilter("https://lain.bgm.tv/*",CoreWebView2WebResourceContext.Image,
            CoreWebView2WebResourceRequestSourceKinds.Document);
        web.WebResourceRequested+=MirrorCover;
    }

    async void MirrorCover(object? sender,CoreWebView2WebResourceRequestedEventArgs e)
    {
        if(!catalog.Online.UsingMirror||sender is not CoreWebView2 web)return;
        // Fail closed even for an interrupted download. No changed CSP, public listening port,
        // script execution or navigation to a third-party site is necessary.
        var env=web.Environment;
        e.Response=env.CreateWebResourceResponse(null,404,"Not Found","Cache-Control: no-store");
        if(closing||e.Request.Method!="GET")return;
        using var pendingImage=e.GetDeferral();
        try{
            var url=e.Request.Uri;
            var bytes=await catalog.Art.ReadMirrorCover(url,stop.Token);
            if(closing||!catalog.Online.UsingMirror)return;
            var mime=ImageCache.PictureType(bytes) switch{
                ".jpg"=>"image/jpeg",".png"=>"image/png",".webp"=>"image/webp",_=>"image/avif"
            };
            e.Response=env.CreateWebResourceResponse(new MemoryStream(bytes,false),200,"OK",
                $"Content-Type: {mime}\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store\r\nAccess-Control-Allow-Origin: https://app.atf.invalid");
        }catch(Exception ex)when(ex is OperationCanceledException or HttpRequestException or IOException or
            InvalidDataException or UnauthorizedAccessException or InvalidOperationException or UriFormatException or COMException){
            // WebView displays the normal poster placeholder on a miss.
        }finally{
            try{pendingImage.Complete();}
            catch(Exception ex)when(closing&&ex is InvalidOperationException or COMException){}
        }
    }
}
