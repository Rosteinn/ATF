using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ATF.Desktop;

// The caption is drawn by the host, above the WebView HWND. Keep WS_CAPTION,
// WS_THICKFRAME and the system menu, including HTMAXBUTTON for Windows 11 snap.
internal sealed partial class MainForm
{
    const int Caption=2,MinButton=8,MaxButton=9,LeftEdge=10,RightEdge=11,
        TopEdge=12,TopLeft=13,TopRight=14,BackBorder=18,CloseButton=20;
    const int BandWidth=128,BandHeight=6,PixelCount=BandWidth*BandHeight*4;
    readonly bool customCaption=!SystemInformation.HighContrast;
    readonly System.Windows.Forms.Timer captionClock=new(){Interval=15};
    readonly byte[] neutral=new byte[PixelCount];
    readonly byte[] band=new byte[PixelCount];
    readonly Bitmap texture=new(BandWidth,BandHeight,PixelFormat.Format32bppPArgb);
    readonly ImageAttributes edges=new();
    byte[]? fromBand,toBand;
    long started;
    int duration,hover,pressed;
    bool activeWindow,wasMaximizedOrMinimized;
    int captionInset,restoringHeight;
    Bitmap? captionBuffer,captionMark;
    HistoryButton? captionBack;
    bool CaptionStopped=>closing||Disposing||IsDisposed;

    // A real WinForms button provides keyboard focus, UI Automation and
    // normal press/cancel behavior. Its background comes from the same
    // caption buffer, including the poster tint during page transitions.
    sealed class HistoryButton:Button
    {
        readonly MainForm owner;
        bool hot;
        public HistoryButton(MainForm owner)
        {
            this.owner=owner;
            AccessibleName="返回上一页";
            AccessibleDescription="Esc";
            Enabled=false;
            FlatStyle=FlatStyle.Flat;
            FlatAppearance.BorderSize=0;
            TabIndex=1;
            DoubleBuffered=true;
            Click+=(_,_)=>{
                if(Focused)owner.view.Focus();
                owner.Send(new{navigation=-1});
            };
            MouseEnter+=(_,_)=>{hot=true;Invalidate();};
            MouseLeave+=(_,_)=>{hot=false;Invalidate();};
            EnabledChanged+=(_,_)=>{hot=false;Invalidate();};
        }
        protected override void OnPaintBackground(PaintEventArgs e){}
        protected override void OnPaint(PaintEventArgs e){
            if(owner.CaptionStopped)return;
            var g=e.Graphics;
            g.Clear(owner.BackColor);
            if(owner.captionBuffer!=null)g.DrawImageUnscaled(owner.captionBuffer,-Left,-Top);
            DrawArrow(g);
        }
        public void DrawArrow(Graphics g){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float scale=owner.DeviceDpi/96f;
            var ink=owner.CaptionInk;
            bool down=Enabled&&hot&&Capture;
            if(Enabled&&hot){
                using var fill=new SolidBrush(Color.FromArgb(down?22:12,owner.CaptionOverlay));
                using var rounded=new GraphicsPath();
                float d=7*scale;
                rounded.AddLine(0,0,Width,0);
                rounded.AddArc(Width-d,Height-d,d,d,0,90);
                rounded.AddLine(Width-d,Height,0,Height);
                rounded.CloseFigure();
                g.FillPath(fill,rounded);
            }
            using var pen=new Pen(Enabled?ink:Color.FromArgb(92,ink),Math.Max(1,scale*.95f)){
                StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round
            };
            float cx=(Width-1)*.5f,cy=(Height-1)*.5f,s=scale*(down ? .91f : 1);
            g.DrawLine(pen,cx-5.8f*s,cy,cx+5.8f*s,cy);
            g.DrawLines(pen,new[]{new PointF(cx-1.2f*s,cy-4.6f*s),new PointF(cx-5.8f*s,cy),new PointF(cx-1.2f*s,cy+4.6f*s)});
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-1,-1));
        }
    }
    void SetCaptionBack(bool enabled){
        if(captionBack!=null)captionBack.Enabled=enabled;
    }
    // The ICO frame is square. Widen its slot along with the artwork so the
    // letters keep their previous height and the caption text stays put.
    int CaptionMarkSize=>(int)Math.Round(Px(18)*1.05);
    int CaptionMarkLeft=>Px(47)-(CaptionMarkSize-Px(18))/2;
    void LayoutCaption(){
        if(CaptionStopped)return;
        Padding=new Padding(0,BandSize,0,0);
        if(captionBack==null)return;
        captionBack.Bounds=new Rectangle(0,0,Px(44),BandSize);
        // Read the DPI-specific icon once, without resampling the system's
        // large icon on every frame of a title-bar transition.
        int size=CaptionMarkSize;
        if(captionMark?.Width==size)return;
        using var native=System.Drawing.Icon.ExtractIcon(Application.ExecutablePath,0,size);
        var previous=captionMark;
        captionMark=(native??Icon)?.ToBitmap();
        previous?.Dispose();
    }

    int Px(int units)=>(int)Math.Round(units*DeviceDpi/96d);
    int BandSize=>customCaption?Px(29):0;
    Rectangle BandRect=>new(0,0,ClientSize.Width,BandSize);
    Rectangle ButtonRect(int code)
    {
        int slot=code==CloseButton?1:code==MaxButton?2:3,w=Px(46);
        return new Rectangle(ClientSize.Width-slot*w,0,w,BandSize);
    }
    void BindCaption()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
        edges.SetWrapMode(WrapMode.TileFlipXY);
        if(customCaption){
            captionBack=new HistoryButton(this);
            Controls.Add(captionBack);
            var tip=new ToolTip();
            tip.SetToolTip(captionBack,$"{captionBack.AccessibleName} ({captionBack.AccessibleDescription})");
            Disposed+=(_,_)=>tip.Dispose();
        }
        LayoutCaption();
        Load+=(_,_)=>LayoutCaption();
        DpiChanged+=(_,_)=>BeginInvoke(()=>{
            if(CaptionStopped)return;
            LayoutCaption();
            var working=Screen.FromControl(this).WorkingArea;
            MinimumSize=new Size(Math.Min(Px(720),working.Width),Math.Min(Px(495),working.Height));
            Invalidate(BandRect);
        });
        Activated+=(_,_)=>{activeWindow=true;Invalidate(BandRect);};
        Deactivate+=(_,_)=>{activeWindow=false;pressed=hover=0;Invalidate(BandRect);};
        captionClock.Tick+=(_,_)=>StepCaption();
        // WebView2.Dispose can dispatch WM_PAINT during FormClosed, while both
        // the form and the back button still have live window handles.
        Disposed+=(_,_)=>{
            captionClock.Dispose();texture.Dispose();edges.Dispose();
            captionBuffer?.Dispose();captionBuffer=null;
            captionMark?.Dispose();captionMark=null;
        };
    }
    void TintCaption(JsonElement args)
    {
        if(CaptionStopped)return;
        SetWindowColors(args.B("dark",darkWindow));
        if(!customCaption)return;
        string encoded=args.S("pixels");
        var next=neutral;
        if(encoded.Length>0){
            if(encoded.Length!=PixelCount*4/3)return;
            next=new byte[PixelCount];
            if(!Convert.TryFromBase64String(encoded,next,out int n)||n!=PixelCount)return;
            for(int i=3;i<n;i+=4)next[i]=255;
        }
        int ms=Math.Clamp(args.I("duration"),0,1200);
        if(ms>0&&toBand!=null&&next.AsSpan().SequenceEqual(toBand))return;
        captionClock.Stop();
        fromBand=null;toBand=null;
        if(band.AsSpan().SequenceEqual(next))return;
        if(ms==0){
            next.CopyTo(band,0);Invalidate(BandRect);return;
        }
        fromBand=(byte[])band.Clone();toBand=next;
        duration=ms;started=Environment.TickCount64;
        captionClock.Start();
    }
    void StepCaption()
    {
        if(CaptionStopped||fromBand==null||toBand==null)return;
        double t=Math.Clamp((Environment.TickCount64-started)/(double)duration,0,1);
        double f=t*t*(3-2*t);
        for(int i=0;i<band.Length;i++)band[i]=(byte)Math.Round(fromBand[i]*(1-f)+toBand[i]*f);
        if(t>=1){captionClock.Stop();fromBand=toBand=null;}
        if(WindowState!=FormWindowState.Minimized)Invalidate(BandRect);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if(CaptionStopped)return;
        if(!customCaption){base.OnPaintBackground(e);return;}
        var state=e.Graphics.Save();
        e.Graphics.ExcludeClip(BandRect);
        base.OnPaintBackground(e);
        e.Graphics.Restore(state);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if(CaptionStopped||!customCaption)return;
        var rect=BandRect;
        if(rect.Width<=0||rect.Height<=0||!e.ClipRectangle.IntersectsWith(rect))return;
        if(captionBuffer?.Size!=rect.Size){
            var previous=captionBuffer;
            captionBuffer=new Bitmap(rect.Width,rect.Height,PixelFormat.Format32bppPArgb);
            previous?.Dispose();
        }
        using(var g=Graphics.FromImage(captionBuffer))DrawCaption(g);
        e.Graphics.DrawImageUnscaled(captionBuffer,Point.Empty);
        captionBack?.Invalidate();
    }
    void DrawCaption(Graphics g)
    {
        if(band.AsSpan().SequenceEqual(neutral))g.Clear(BackColor);
        else{
            var data=texture.LockBits(new Rectangle(0,0,BandWidth,BandHeight),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
            try{Marshal.Copy(band,0,data.Scan0,band.Length);}finally{texture.UnlockBits(data);}
            g.InterpolationMode=InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(texture,BandRect,0,0,BandWidth,BandHeight,GraphicsUnit.Pixel,edges);
        }
        var ink=CaptionInk;
        using var title=new Font("Microsoft YaHei UI",Px(12),GraphicsUnit.Pixel);
        using var label=new SolidBrush(ink);
        // The ICO already contains the wider mark, centered in a square.
        int left=Px(75);
        if(captionMark!=null)g.DrawImageUnscaled(captionMark,CaptionMarkLeft,(BandSize-captionMark.Height)/2);
        using var format=new StringFormat(StringFormatFlags.NoWrap){
            Alignment=StringAlignment.Near,LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter
        };
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawString(Text,title,label,new RectangleF(left,0,Math.Max(0,ButtonRect(MinButton).Left-left-Px(8)),BandSize),format);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.PixelOffsetMode=PixelOffsetMode.Default;
        void Button(int id){
            var r=ButtonRect(id);
            bool hot=hover==id;
            if(hot){
                using var color=new SolidBrush(id==CloseButton?(pressed==id?Color.FromArgb(180,15,25):Color.FromArgb(196,43,28))
                    :Color.FromArgb(pressed==id?38:22,CaptionOverlay));
                g.FillRectangle(color,r);
            }
            using var stroke=new Pen(hot&&id==CloseButton?Color.White:ink,Math.Max(1f,DeviceDpi/112f));
            int d=Px(10),x=r.X+(r.Width-d)/2,y=(r.Height-d)/2;
            if(id==MinButton)g.DrawLine(stroke,x,BandSize/2,x+d,BandSize/2);
            else if(id==CloseButton){
                g.DrawLine(stroke,x,y,x+d,y+d);g.DrawLine(stroke,x+d,y,x,y+d);
            }else if(WindowState==FormWindowState.Maximized){
                int shift=Px(2);
                g.DrawRectangle(stroke,x,y+shift,d-shift,d-shift);
                g.DrawLines(stroke,new[]{new Point(x+shift,y+shift),new Point(x+shift,y),new Point(x+d,y),new Point(x+d,y+d-shift),new Point(x+d-shift,y+d-shift)});
            }else g.DrawRectangle(stroke,x,y,d,d);
        }
        Button(MinButton);Button(MaxButton);Button(CloseButton);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MouseTracking { public int Size,Flags; public IntPtr Window; public int Time; }
    [DllImport("user32.dll")]static extern bool TrackMouseEvent(ref MouseTracking tracking);
    [DllImport("user32.dll")]static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,int message,IntPtr wp,IntPtr lp);
    static Point MessagePoint(IntPtr lp)=>new(unchecked((short)lp.ToInt64()),unchecked((short)(lp.ToInt64()>>16)));
    static bool IsCaptionButton(int id)=>id is MinButton or MaxButton or CloseButton;
    int CaptionHit(Point pt)
    {
        // The back button owns the entire corner, even over the top sizing strip.
        if(captionBack?.Bounds.Contains(pt)==true)return 1;
        bool maximized=IsZoomed(Handle);
        // The restored window also has a non-client border to the left of x=0.
        if(!maximized&&pt.X<0&&pt.Y>=0&&pt.Y<BandSize&&PointToScreen(pt).X>=Left)return BackBorder;
        int corner=Px(7);
        if(!maximized&&pt.Y<Px(4)){
            if(pt.X<corner)return TopLeft;
            if(pt.X>=ClientSize.Width-corner)return TopRight;
            return TopEdge;
        }
        if(pt.X<0)return LeftEdge;
        if(pt.X>=ClientSize.Width)return RightEdge;
        if(!BandRect.Contains(pt))return 1;
        if(ButtonRect(CloseButton).Contains(pt))return CloseButton;
        if(ButtonRect(MaxButton).Contains(pt))return MaxButton;
        if(ButtonRect(MinButton).Contains(pt))return MinButton;
        return Caption;
    }
    void Highlight(int hit)
    {
        int button=IsCaptionButton(hit)?hit:0;
        if(button==hover)return;
        hover=button;Invalidate(BandRect);
        if(hover!=0){
            var track=new MouseTracking{Size=Marshal.SizeOf<MouseTracking>(),Window=Handle,Flags=0x12}; // TME_LEAVE | TME_NONCLIENT
            TrackMouseEvent(ref track);
        }
    }
    void EndPress(int hit,bool overBack=false)
    {
        int initial=pressed;pressed=0;Capture=false;Highlight(hit);Invalidate(BandRect);
        if(initial==BackBorder){
            if(hit==BackBorder||overBack)captionBack?.PerformClick();
            return;
        }
        if(initial==0||hit!=initial)return;
        int command=initial==CloseButton?0xF060:initial==MinButton?0xF020:IsZoomed(Handle)?0xF120:0xF030;
        PostMessage(Handle,0x112,(IntPtr)command,IntPtr.Zero);
    }
    protected override void SetBoundsCore(int x,int y,int width,int height,BoundsSpecified specified)
    {
        // Form.RestoreWindowBoundsIfNecessary adds the *stock* caption to the saved
        // client height. Only correct that exact extra inset, during native restore.
        if(restoringHeight>0&&height==restoringHeight+captionInset)height=restoringHeight;
        base.SetBoundsCore(x,y,width,height,specified);
    }
    bool CaptionMessage(ref Message m)
    {
        if(!customCaption)return false;
        switch(m.Msg){
            case 0x83 when m.WParam!=IntPtr.Zero: { // WM_NCCALCSIZE
                int x=Marshal.ReadInt32(m.LParam),y=Marshal.ReadInt32(m.LParam,4);
                base.WndProc(ref m); // let Windows calculate the real side and bottom resize borders
                int frame=Math.Max(0,Marshal.ReadInt32(m.LParam)-x);
                if(!IsZoomed(m.HWnd)&&!IsIconic(m.HWnd))captionInset=Math.Max(0,Marshal.ReadInt32(m.LParam,4)-y);
                Marshal.WriteInt32(m.LParam,4,y+(IsZoomed(m.HWnd)?frame:0));
                m.Result=IntPtr.Zero;return true;
            }
            case 0x47: { // WM_WINDOWPOSCHANGED
                bool wasSpecial=wasMaximizedOrMinimized;
                wasMaximizedOrMinimized=IsZoomed(m.HWnd)||IsIconic(m.HWnd);
                if(wasSpecial&&!wasMaximizedOrMinimized){
                    restoringHeight=Marshal.ReadInt32(m.LParam,IntPtr.Size*2+12); // WINDOWPOS.cy
                    try{base.WndProc(ref m);}finally{restoringHeight=0;}
                    return true;
                }
                break;
            }
            case 0x84: { // WM_NCHITTEST
                var point=PointToClient(MessagePoint(m.LParam));
                if(point.Y<BandSize){m.Result=(IntPtr)CaptionHit(point);return true;}
                break;
            }
            case 0xA0:Highlight((int)m.WParam);break; // WM_NCMOUSEMOVE
            case 0x2A2:Highlight(0);break;
            // Windows may deliver an edge press to the frame instead of its child button.
            case 0x201:case 0x203: // WM_LBUTTONDOWN / WM_LBUTTONDBLCLK
                if(captionBack?.Enabled==true&&captionBack.Bounds.Contains(MessagePoint(m.LParam))){
                    pressed=BackBorder;Capture=true;return true;
                }
                break;
            case 0xA1:case 0xA3: // WM_NCLBUTTONDOWN / WM_NCLBUTTONDBLCLK
                if((int)m.WParam==BackBorder){
                    if(captionBack?.Enabled==true){pressed=BackBorder;Capture=true;}
                    return true;
                }
                if(!IsCaptionButton((int)m.WParam))break;
                pressed=(int)m.WParam;Capture=true;Highlight(pressed);Invalidate(BandRect);return true;
            case 0x200 when pressed!=0:Highlight(CaptionHit(MessagePoint(m.LParam)));return true;
            case 0x202 when pressed!=0:{
                var point=MessagePoint(m.LParam);
                EndPress(CaptionHit(point),captionBack?.Bounds.Contains(point)==true);return true;
            }
            case 0xA2 when pressed!=0:EndPress((int)m.WParam);return true;
            case 0x215 when pressed!=0:pressed=0;Highlight(0);Invalidate(BandRect);break;
        }
        return false;
    }
}
