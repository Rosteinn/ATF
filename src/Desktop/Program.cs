using System.Security.Cryptography;
using System.Text;

namespace ATF.Desktop;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var appData=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var directory=Path.Combine(appData,"ATF");
        // Portable mode is opt-in and uses no global profile or registry setting.
        if(File.Exists(Path.Combine(AppContext.BaseDirectory,"portable.flag")))
            directory=Path.Combine(AppContext.BaseDirectory,"LibraryData");
        bool selfCheck=args.Length==1&&args[0]=="--self-check";
        bool test=selfCheck;
        if(selfCheck)directory=Path.Combine(Path.GetTempPath(),"ATF.Checks",Media.Id());
#if DEBUG
        if(args.Length==2&&args[0]=="--smoke"){
            directory=Path.GetFullPath(args[1].Trim());
            test=true;
        }
#endif
        var identity=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(directory)))[..24];
        using var mutex=new Mutex(true,@"Local\ATF-"+identity,out var first);
        using var activate=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ATF-Show-"+identity);
        if(!first){activate.Set();return 0;}
        try{
            Directory.CreateDirectory(directory);
            var secrets=new WindowsSecrets(Path.Combine(directory,"secrets"));
            using var store=new LibraryStore(directory);
            HttpMessageHandler? transport=null,images=null;
#if DEBUG
            // The renderer and native colors are chosen before WebView2 starts.
            if(test&&!selfCheck&&(File.Exists(Path.Combine(directory,"sample.flag"))||
                File.Exists(Path.Combine(directory,"large.flag")))){
                if(!File.Exists(Path.Combine(directory,"restored-size.flag"))){
                    if(store.Read().Works.Count!=0||secrets.Present("bgm")||secrets.Present("tmdb"))
                        throw new InvalidOperationException("示例测试需要空片库。");
                    store.Update(db=>{
                        db.Settings.HardwareAcceleration=!File.Exists(Path.Combine(directory,"software.flag"));
                        if(File.Exists(Path.Combine(directory,"sample.flag")))db.Settings.ColorMode="light";
                    });
                }
                if(!File.Exists(Path.Combine(directory,"kitsu.flag"))){
                    transport=new MotionHttp();images=new MotionHttp();
                }
            }
            if(test&&!selfCheck&&(File.Exists(Path.Combine(directory,"motion.flag"))||
                File.Exists(Path.Combine(directory,"appearance.flag")))){
                transport=new MotionHttp();images=new MotionHttp();
            }
            if(test&&!selfCheck&&File.Exists(Path.Combine(directory,"account.flag")))
                transport=SmokeAccount.Instance;
            if(test&&!selfCheck&&File.Exists(Path.Combine(directory,"extended.flag")))
                transport=new ExtendedHttp();
            if(test&&!selfCheck&&File.Exists(Path.Combine(directory,"progress.flag")))
                transport=new ProgressHttp();
            if(test&&!selfCheck&&File.Exists(Path.Combine(directory,"monthly.flag")))
                transport=new MonthlyHttp();
            if(test&&!selfCheck&&File.Exists(Path.Combine(directory,"mirror.flag"))){
                transport=new MirrorSmokeHttp();images=new MirrorSmokeHttp();
            }
            if(test&&!selfCheck&&File.Exists(Path.Combine(directory,"search.flag"))&&
               !File.Exists(Path.Combine(directory,"public-search.flag")))transport=new SearchHttp();
            if(test&&!selfCheck&&File.Exists(Path.Combine(directory,"shelves.flag"))){
                transport=new MonthlyHttp();images=new MotionHttp();
            }
#endif
            using var art=new ImageCache(Path.Combine(directory,"artwork"),images){Inspector=BackdropInspector.Inspect};
            using var online=new Providers(secrets,transport);
            var service=new Catalog(store,online,art,secrets);
            using var main=new MainForm(service,directory,test,selfCheck);
            main.BindActivation(activate);
            Application.Run(main);
            return main.Result;
        }catch(Exception e){
            if(test)File.WriteAllText(Path.Combine(directory,"failed.txt"),e.ToString());
            else MessageBox.Show("ATF 无法启动，请检查本地数据目录和 WebView2 运行时。\n\n"+e.Message,"ATF",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 1;
        }
    }
}
