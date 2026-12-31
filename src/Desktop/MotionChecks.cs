#if DEBUG
using System.Drawing.Imaging;
using System.Net;
using System.Text;

namespace ATF.Desktop;

internal sealed class MotionHttp:HttpMessageHandler
{
    internal static byte[] Picture(int width,int height,Color color){
        using var bitmap=new Bitmap(width,height);
        using var brush=new SolidBrush(color);
        using var g=Graphics.FromImage(bitmap);
        g.Clear(Color.AliceBlue);
        g.FillRectangle(brush,0,0,width,height*3/4);
        using var stream=new MemoryStream();
        bitmap.Save(stream,ImageFormat.Jpeg);
        return stream.ToArray();
    }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var uri=request.RequestUri!;
        if(request.Headers.Authorization!=null||request.Method!=HttpMethod.Get)throw new Exception("Unexpected authenticated request");
        if(uri.Host is "lain.bgm.tv" or "media.kitsu.app"){
            var bytes=uri.AbsolutePath=="/wide.jpg"?Picture(1280,720,Color.Navy):Picture(1400,1981,Color.MidnightBlue);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)});
        }
        if(uri.Host=="kitsu.app"){
            object movie=new{id="4123",type="anime",attributes=new{canonicalTitle="昨日来信",subtype="movie",startDate="2026-02-01",
                titles=new{en="Letters",ja_jp="Letters"},coverImage=new{original="https://media.kitsu.app/wide.jpg"}}};
            object response=uri.AbsolutePath.EndsWith("/4123")?new{data=movie}:new{data=new[]{movie}};
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Json.Write(response),Encoding.UTF8,"application/json")});
        }
        if(uri.Host!="api.bgm.tv")throw new Exception("Unexpected provider");
        object data;
        if(uri.AbsolutePath=="/v0/episodes")data=new{total=0,data=Array.Empty<object>()};
        else if(uri.AbsolutePath.StartsWith("/v0/subjects/")&&int.TryParse(uri.Segments.Last(),out var id)){
            var url=id==810000?"https://lain.bgm.tv/wide.jpg":id==810001?"https://lain.bgm.tv/tall.jpg":"";
            data=new{id,type=2,platform="剧场版",name="Letters",name_cn="昨日来信",date="2026-02-01",eps=1,summary="系列介绍",images=new{large=url,medium=url}};
        }else throw new Exception("Unexpected request");
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Json.Write(data),Encoding.UTF8,"application/json")});
    }
}
internal sealed partial class MainForm
{
    void SeedMotion()
    {
        var file=Path.Combine(data,"motion.jpg");
        File.WriteAllBytes(file,MotionHttp.Picture(520,728,Color.Teal));
        var art=catalog.Art.Import(file);
        catalog.Store.Update(db=>{
            foreach(var w in db.Works)if(w.Poster=="")w.Poster=art;
            var root=db.Works[0];
            var rows=Enumerable.Range(1,12).Select(n=>new SeriesMember("bgm",820000+n,1,
               "昨日来信 第 "+n+" 部","Letters "+n,art,"续集",2026,null,12)).ToList();
            var child=db.Works[1];
            rows.Add(new("bgm",child.SourceId,1,child.Title,child.Original,child.Poster,"番外",2028,null,12));
            db.Relations["bgm-"+root.SourceId]=new(DateTimeOffset.UtcNow,rows);
            foreach(var row in rows)db.Relations["bgm-"+row.Id]=new(DateTimeOffset.UtcNow,new());
        });
    }
    async Task CheckMotion(Func<string,Task> wait,Func<string,Task<string>> eval,Func<string,Task> capture)
    {
        await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia",
            Json.Write(new{features=new[]{new{name="prefers-reduced-motion",value="no-preference"}}}));
        using var reader=new StreamReader(typeof(MainForm).Assembly.GetManifestResourceStream("motion-webview.js")!);
        var anchor=catalog.Store.Read().Works.Single(w=>w.BangumiId==810000);
        await eval("window.anchorId="+Json.Write(anchor.Id)+";"+reader.ReadToEnd());
        for(int step=0;step<8;step++){
            await wait("window.testFrame||window.testDone||window.testFailure");
            if(await eval("!!window.testFailure")=="true"){
                await capture("motion-failed");throw new InvalidOperationException(await eval("window.testFailure"));
            }
            if(await eval("!!window.testDone")=="true")break;
            await capture("motion-"+step);
            await eval("window.testFrame=false");
        }
        await wait("window.testDone");
        var db=catalog.Store.Read();
        var saved=db.Get(anchor.Id);
        if(db.Works.Count!=7||!saved.Locked.Contains("backdrop")||saved.Locked.Contains("poster")||
            saved.ArtLinks.SingleOrDefault() is not {Manual:true,Target:{Source:"kitsu",SourceId:4123}}||
            saved.Poster!=anchor.Poster||saved.BangumiId!=anchor.BangumiId||db.Works.Single(w=>w.BangumiId==820012).Status!=1)
            throw new Exception("Unexpected gallery or series changes");
        File.WriteAllText(Path.Combine(data,"motion.json"),await eval("window.motionLog"));
        File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS clipped covers / offscreen fallback / series / history / Bangumi art");
        Close();
    }
}
#endif
