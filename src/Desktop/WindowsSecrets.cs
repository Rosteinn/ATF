using System.Security.Cryptography;
using System.Text;

namespace ATF.Desktop;

internal sealed class WindowsSecrets : ISecrets
{
    readonly string directory;
    public WindowsSecrets(string directory){this.directory=directory;Directory.CreateDirectory(directory);}
    string FileFor(string key)=>Path.Combine(directory,key switch{"bgm"=>"bangumi.bin","tmdb"=>"tmdb.bin",_=>throw new ArgumentException("无效的资料源。")});
    public bool Present(string key)=>File.Exists(FileFor(key));
    public string Get(string key)
    {
        string path=FileFor(key);
        if(!File.Exists(path))return "";
        try{
            byte[] data=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
            try{return Encoding.UTF8.GetString(data);}
            finally{CryptographicOperations.ZeroMemory(data);}
        }catch(CryptographicException){return "";}
    }
    public void Set(string key,string token)
    {
        var path=FileFor(key);
        if(token==""){if(File.Exists(path))File.Delete(path);return;}
        byte[] raw=Encoding.UTF8.GetBytes(token);
        try{
            var bytes=ProtectedData.Protect(raw,null,DataProtectionScope.CurrentUser);
            File.WriteAllBytes(path+".staging",bytes);File.Move(path+".staging",path,true);
        }finally{CryptographicOperations.ZeroMemory(raw);}
    }
}
