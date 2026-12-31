using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace ATF.Desktop;

internal sealed partial class MainForm
{
    bool darkWindow;
    Color CaptionInk=>darkWindow
        ? (activeWindow?Color.FromArgb(245,245,247):Color.FromArgb(207,207,213))
        : (activeWindow?Color.FromArgb(25,25,25):Color.FromArgb(72,72,72));
    Color CaptionOverlay=>darkWindow?Color.White:Color.Black;

    // Paint the window before the WebView is ready. Once loaded, WebView2's
    // media query also follows changes to the Windows app theme at run time.
    static bool StartsDark(string mode)
    {
        if(mode is "light" or "dark")return mode=="dark";
        try{
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",1) is 0;
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or System.Security.SecurityException){
            return false;
        }
    }
    void SetWebColors(string mode)
    {
        var scheme=SystemInformation.HighContrast?CoreWebView2PreferredColorScheme.Auto:mode switch{
            "dark"=>CoreWebView2PreferredColorScheme.Dark,
            "light"=>CoreWebView2PreferredColorScheme.Light,
            _=>CoreWebView2PreferredColorScheme.Auto
        };
        var profile=view.CoreWebView2.Profile;
        if(profile.PreferredColorScheme!=scheme)profile.PreferredColorScheme=scheme;
    }
    void SetWindowColors(bool dark)
    {
        if(neutral[3]!=0&&darkWindow==dark)return;
        darkWindow=dark;
        var canvas=SystemInformation.HighContrast?SystemColors.Window:
            dark?Color.FromArgb(22,22,24):Color.FromArgb(243,243,243);
        captionClock.Stop();
        fromBand=toBand=null;
        for(int i=0;i<neutral.Length;i+=4){
            neutral[i]=canvas.B;neutral[i+1]=canvas.G;neutral[i+2]=canvas.R;neutral[i+3]=255;
        }
        neutral.CopyTo(band,0);
        view.DefaultBackgroundColor=BackColor=canvas;
        Invalidate(BandRect);
    }
}
