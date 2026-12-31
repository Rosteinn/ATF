namespace ATF.Desktop;

internal sealed partial class MainForm
{
    NotifyIcon? tray;
    bool inTray,exitRequested;
    sealed class DarkTrayColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground=>Color.FromArgb(45,45,49);
        public override Color MenuBorder=>Color.FromArgb(91,91,97);
        public override Color MenuItemBorder=>MenuItemSelected;
        public override Color MenuItemSelected=>Color.FromArgb(72,72,79);
        public override Color MenuItemSelectedGradientBegin=>MenuItemSelected;
        public override Color MenuItemSelectedGradientEnd=>MenuItemSelected;
    }
    void StyleTrayMenu(ContextMenuStrip menu)
    {
        bool dark=darkWindow&&!SystemInformation.HighContrast;
        menu.ShowImageMargin=!dark;
        menu.ForeColor=dark?Color.FromArgb(243,243,246):SystemColors.MenuText;
        if(dark)menu.Renderer=new ToolStripProfessionalRenderer(new DarkTrayColors());
        else menu.RenderMode=ToolStripRenderMode.ManagerRenderMode;
    }
    internal void BindActivation(EventWaitHandle signal)
    {
        Shown+=(_,_)=>{
            var context=SynchronizationContext.Current!;
            var listener=ThreadPool.RegisterWaitForSingleObject(signal,(_,_)=>context.Post(_=>ReturnToLibrary(),null),
                null,Timeout.Infinite,false);
            FormClosed+=(_,_)=>listener.Unregister(null);
        };
    }
    void ReturnToLibrary()
    {
        if(closing||IsDisposed)return;
        RemoveTray();
        if(!Visible)Show();
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        if(!test){Activate();view.Focus();}
        Send(new{returned=true});
    }
    bool KeepTracking()
    {
        if(inTray)return true;
        try{
            var menu=new ContextMenuStrip();
            menu.Opening+=(_,_)=>StyleTrayMenu(menu);
            menu.Items.Add("打开 ATF",null,(_,_)=>ReturnToLibrary());
            menu.Items.Add("停止记录并退出",null,(_,_)=>{exitRequested=true;Close();});
            tray=new NotifyIcon{Icon=Icon,Text="ATF · 正在记录 PotPlayer 播放进度",ContextMenuStrip=menu};
            tray.MouseDoubleClick+=(_,e)=>{if(e.Button==MouseButtons.Left)ReturnToLibrary();};
            tray.Visible=!test;
            inTray=true;Hide();
            return true;
        }catch(System.ComponentModel.Win32Exception){RemoveTray();return false;}
    }
    void RemoveTray()
    {
        inTray=false;
        if(tray==null)return;
        tray.Visible=false;
        var menu=tray.ContextMenuStrip;
        tray.Dispose();menu?.Dispose();tray=null;
    }
}
