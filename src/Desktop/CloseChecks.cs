#if DEBUG
namespace ATF.Desktop;

internal sealed partial class MainForm
{
    void CheckClose()
    {
        // Exercise the native caption without moving the user's mouse. Simulate
        // the late WM_PAINT that can run while WebView2 tears down its child HWND.
        bool PaintBand(){
            using var surface=new Bitmap(BandRect.Width,BandRect.Height);
            using var g=Graphics.FromImage(surface);
            using var e=new PaintEventArgs(g,BandRect);
            OnPaint(e);
            return surface.GetPixel(0,0).A!=0;
        }
        RequireFrame(customCaption,"custom caption present");
        if(File.Exists(Path.Combine(data,"max.flag")))WindowState=FormWindowState.Maximized;
        RequireFrame(PaintBand()&&captionBuffer?.Size==BandRect.Size,"caption buffered before close");
        var button=ButtonRect(CloseButton);
        var center=new Point(button.Left+button.Width/2,button.Top+button.Height/2);
        var screen=PointToScreen(center);
        RequireFrame(Hit(center)==CloseButton,"native close hit test");
        // Leave a transition in flight, as when closing directly from a detail page.
        var tint=Enumerable.Repeat((byte)88,PixelCount).ToArray();
        TintCaption(System.Text.Json.JsonSerializer.SerializeToElement(new{pixels=Convert.ToBase64String(tint),duration=1200}));
        RequireFrame(captionClock.Enabled,"caption transition running");
        FormClosed+=(_,e)=>{
            try{
                RequireFrame(e.CloseReason==CloseReason.UserClosing&&closing,"system close from X");
                RequireFrame(!PaintBand()&&!captionClock.Enabled,"late repaint skipped while WebView closes");
                RequireFrame(captionBuffer?.Size==BandRect.Size,"caption survives until window disposal");
            }catch(Exception error){
                Result=1;
                File.WriteAllText(Path.Combine(data,"failed.txt"),error.ToString());
            }
        };
        Disposed+=(_,_)=>{
            if(Result!=0)return;
            RequireFrame(captionBuffer==null&&captionMark==null,"caption buffers released with window");
            File.WriteAllText(Path.Combine(data,"ok.txt"),"PASS · native X, in-flight animation, late caption repaint, disposal");
        };
        SendTestMessage(Handle,0xA1,(IntPtr)CloseButton,(IntPtr)((screen.Y<<16)|(screen.X&65535)));
        SendTestMessage(Handle,0x202,IntPtr.Zero,(IntPtr)((center.Y<<16)|(center.X&65535)));
    }
}
#endif
