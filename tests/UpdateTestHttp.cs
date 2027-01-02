using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace ATF;

// No network, accounts, registry writes or runnable binaries in update tests.
internal sealed class UpdateTestHttp : HttpMessageHandler
{
    public string Version="1.1";
    public string Mode="";
    public int Delay;
    public int Calls;
    public int Packages;
    public int Length=512*1024;
    static string Hash(byte[] bytes)=>"sha256:"+Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    sealed class Slow : MemoryStream
    {
        readonly int pause;
        public Slow(byte[] bytes,int delay):base(bytes){pause=delay;}
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default)
        {
            if(pause>0)await Task.Delay(pause,ct);
            return await base.ReadAsync(buffer,ct);
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Calls++;
        var uri=request.RequestUri!;
        if(request.Method!=HttpMethod.Get||uri.Scheme!="https"||request.Headers.Authorization!=null||
           request.Headers.Contains("Cookie")||!request.Headers.UserAgent.Any())
            throw new InvalidOperationException("Untrusted update request");
        var bytes=new byte[Length];
        bytes[0]=0x41;bytes[1]=0x54;bytes[2]=0x46;
        var setup=$"ATF-v{Version}-Setup-x64.exe";
        string hash=Hash(bytes);
        var sums=Encoding.ASCII.GetBytes((Mode=="sums"?new string('f',64):hash[7..])+"  "+setup+"\r\n");
        string home="https://github.com/Rosteinn/ATF/releases/";
        string url=home+"download/v"+Version+"/";
        object Asset(string name,byte[] content)=>new{name,state="uploaded",size=Mode=="too-large"?long.MaxValue:content.Length,
            browser_download_url=(Mode=="wrong-url"?"https://example.org/":url)+name,
            digest=Mode=="no-hash"?"":Hash(content)};
        HttpResponseMessage Response(HttpContent content)=>new(HttpStatusCode.OK){Content=content};
        HttpResponseMessage result;
        if(uri.AbsoluteUri=="https://api.github.com/repos/Rosteinn/ATF/releases/latest"){
            var assets=new List<object>{Asset(setup,bytes),Asset("SHA256SUMS.txt",sums)};
            if(Mode=="duplicate")assets.Add(assets[0]);
            if(Mode=="missing")assets.RemoveAt(1);
            result=Mode=="rate"?new HttpResponseMessage(HttpStatusCode.Forbidden):Response(new StringContent(
                Mode=="invalid"?"not json":Json.Write(new{draft=Mode=="draft",prerelease=Mode=="preview",tag_name="v"+Version,
                    html_url=home+"tag/v"+Version,author=new{id=Mode=="other"?1:370238805},assets})));
        }else if(uri.AbsoluteUri==url+"SHA256SUMS.txt"){
            if(Mode=="bad-list")sums[0]^=1;
            result=Response(new ByteArrayContent(sums));
        }else if(uri.AbsoluteUri==url+setup&&Mode.StartsWith("redirect")){
            result=new HttpResponseMessage(HttpStatusCode.Found);
            result.Headers.Location=new Uri(Mode switch{
                "redirect"=>"https://release-assets.githubusercontent.com/mock/setup",
                "redirect-host"=>"https://release-assets.githubusercontent.com.example.org/mock/setup",
                _=>"http://release-assets.githubusercontent.com/mock/setup"});
        }else if(uri.AbsoluteUri==url+setup||uri.AbsoluteUri=="https://release-assets.githubusercontent.com/mock/setup"){
            Packages++;
            if(Mode=="tamper")bytes[0]^=1;
            if(Mode=="short")Array.Resize(ref bytes,bytes.Length-1);
            result=Response(new StreamContent(new Slow(bytes,Delay)));
        }else throw new InvalidOperationException("Update client followed an unapproved URL");
        return Task.FromResult(result);
    }
}
