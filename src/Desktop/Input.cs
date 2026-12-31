namespace ATF.Desktop;

internal sealed partial class MainForm
{
    // Standard browser keys, Windows application commands and native XBUTTON messages
    // scoped to this window. WebView2 also receives mouse events inside the document.
    void BindInput()
    {
        view.KeyDown+=(_,e)=>{
            var direction=KeyDirection(e.KeyData);
            if(direction==0)return;
            e.SuppressKeyPress=true;
            NavigateInApp(direction,"key");
        };
        view.MouseUp+=(_,e)=>{
            if(e.Button is MouseButtons.XButton1 or MouseButtons.XButton2)
                NavigateInApp(e.Button==MouseButtons.XButton1?-1:1,"mouse");
        };
    }
    long lastNavigation;
    int lastDirection;
    string lastDevice="";
    void NavigateInApp(int direction,string device)
    {
        if(closing||!IsHandleCreated||view.CoreWebView2==null)return;
        long now=Environment.TickCount64;
        if(direction==lastDirection&&lastDevice!=device&&now-lastNavigation<140)return;
        (lastDirection,lastNavigation,lastDevice)=(direction,now,device);
        BeginInvoke(()=>Send(new{navigation=direction}));
    }
    static int KeyDirection(Keys keys)=>keys switch{
        Keys.BrowserBack or (Keys.Alt | Keys.Left)=>-1,
        Keys.BrowserForward or (Keys.Alt | Keys.Right)=>1,
        _=>0
    };
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        var direction=KeyDirection(keyData);
        if(direction==0)return base.ProcessCmdKey(ref msg,keyData);
        if(((long)msg.LParam & (1L<<30))==0)NavigateInApp(direction,"key");
        return true;
    }
    protected override void WndProc(ref Message m)
    {
        if(CaptionMessage(ref m))return;
        const int AppCommand=0x0319,XDown=0x020B,XUp=0x020C,XDoubleClick=0x020D;
        if(m.Msg is AppCommand or XDown or XUp or XDoubleClick){
            var value=m.Msg==AppCommand?((long)m.LParam>>16)&0xFFF:((long)m.WParam>>16)&0xFFFF;
            if(value is 1 or 2){
                if(m.Msg==AppCommand||m.Msg==XUp)NavigateInApp(value==1?-1:1,m.Msg==AppCommand?"command":"mouse");
                m.Result=(IntPtr)1;
                return;
            }
        }
        base.WndProc(ref m);
    }
}
