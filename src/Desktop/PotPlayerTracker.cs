using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ATF.Desktop;

// Confine IPC to a /new process launched by ATF. A synchronous filename round-trip
// prevents time from another playlist item or another player's window being attributed.
internal sealed class PotPlayerTracker : IDisposable
{
    readonly Process player;
    readonly LibraryStore store;
    readonly string workId;
    readonly bool fromStart;
    string fileId,path;
    readonly Action<ViewingResult> changed;
    readonly Action<string> stopped;
    readonly ManualResetEventSlim cancel=new();
    readonly Thread worker;
    readonly Stopwatch time=Stopwatch.StartNew();
    readonly ViewingClock clock=new();
    long lastSave,trial;
    bool disposed;

    public PotPlayerTracker(Process player,LibraryStore store,Work work,Video file,Action<ViewingResult> changed,Action<string> stopped,bool fromStart=false)
    {
        this.player=player;this.store=store;this.workId=work.Id;
        fileId=file.Id;path=file.Path;trial=work.TrialMs;
        this.changed=changed;this.stopped=stopped;
        this.fromStart=fromStart;
        worker=new Thread(Watch){IsBackground=true,Name="ATF playback"};
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;cancel.Set();worker.Join();
        cancel.Dispose();player.Dispose();
    }
    bool Save(bool ended=false)
    {
        if(!clock.HasSample||!clock.Changed&&!ended)return true;
        var delta=clock.Take(ended);
        lastSave=time.ElapsedMilliseconds;
        var result=store.Change(db=>{
            var w=db.Works.Find(x=>x.Id==workId);
            var v=w?.Files.Find(f=>f.Id==fileId&&string.Equals(f.Path,path,StringComparison.OrdinalIgnoreCase));
            return w==null||v==null?null:Viewing.Record(db,w,v,delta,DateTimeOffset.Now);
        });
        if(result==null)return false;
        trial=result.Promoted?0:result.TrialMs;
        changed(result);return true;
    }
    bool SwitchEpisode(string name)
    {
        var work=store.FindWork(workId);
        var next=work?.Files.Find(x=>string.Equals(x.Path,name,StringComparison.OrdinalIgnoreCase)&&!x.Missing);
        if(next==null)return false;
        path=next.Path;fileId=next.Id;
        return true;
    }
    void Watch()
    {
        string notice="";
        try{
            using var ipc=new PlayerWindow(player.Id);
            bool seen=false,wasPlaying=false,checkedStart=false;
            long badSince=-1;
            while(!cancel.IsSet&&!player.HasExited){
                var reading=ipc.Read();
                var now=time.ElapsedMilliseconds;
                if(cancel.IsSet)break;
                if(reading is not { } point){
                    if(clock.HasSample){
                        if(!Save(clock.ReachedEnd(now)))return;
                        clock.Break();
                    }
                    if(badSince<0)badSince=now;
                    if(now-badSince>15000){
                        if(!seen)notice="无法读取 PotPlayer 播放位置。本次不计时，请检查播放器与 ATF 的运行权限。";
                        break;
                    }
                }else{
                    badSince=-1;
                    if(!string.Equals(point.Path,path,StringComparison.OrdinalIgnoreCase)){
                        if(!Save(clock.ReachedEnd(now)))return;
                        clock.Break();
                        if(!seen||!SwitchEpisode(point.Path))break;
                    }
                    if(!checkedStart){
                        checkedStart=true;
                        if(fromStart&&point.Position>1800&&now<10000){
                            ipc.StartOver();cancel.Wait(350);continue;
                        }
                    }
                    if(clock.HasSample&&clock.ReachedEnd(now)&&point.Position<1500&&point.Duration>4000){
                        if(!Save(true))return;
                        clock.Break();
                    }
                    clock.Observe(new(now,point.Position,point.Duration,point.Playing));
                    bool endPause=!point.Playing&&point.Duration-point.Position<=200&&clock.ReachedEnd(now);
                    if(!seen||wasPlaying!=point.Playing||now-lastSave>=5000||
                        trial<=Viewing.TrialLimit&&trial+clock.PendingMs>Viewing.TrialLimit||endPause){
                        if(!Save(endPause))return;
                        if(endPause)clock.Break();
                    }
                    seen=true;wasPlaying=point.Playing;
                }
                // PotPlayer updates the reported position in ~500 ms steps on some
                // renderers. Sample just beyond that cadence so repeated ticks remain
                // a reliable indication of a stall, even over a long viewing session.
                cancel.Wait(680);
            }
            // Closing ATF or switching to another launch is not evidence of natural EOF.
            Save(!cancel.IsSet&&clock.ReachedEnd(time.ElapsedMilliseconds));
            if(!seen&&!cancel.IsSet&&notice=="")notice="未能确认 PotPlayer 的播放文件，本次不计时。";
        }catch(Exception){
            notice="播放记录写入中断，请检查文件与片库是否可用。";
        }finally{
            if(!cancel.IsSet)stopped(notice);
        }
    }

    internal sealed class PlayerWindow : NativeWindow, IDisposable
    {
        readonly int processId;
        IntPtr source;
        bool requesting;
        string? filename;
        delegate bool WindowCallback(IntPtr hwnd,IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback,IntPtr data);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder text,int size);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr hwnd,uint msg,IntPtr wParam,IntPtr lParam,
            uint flags,uint timeout,out IntPtr result);
        [StructLayout(LayoutKind.Sequential)] struct CopyData { public IntPtr Code; public int Length; public IntPtr Bytes; }
        public PlayerWindow(int pid)
        {
            processId=pid;
            CreateHandle(new CreateParams{Parent=new IntPtr(-3),Caption="ATF playback"});
        }
        public void Dispose()=>DestroyHandle();
        bool Owns(IntPtr h)=>h!=0&&GetWindowThreadProcessId(h,out var id)!=0&&id==processId;
        IntPtr Find()
        {
            IntPtr result=0;
            EnumWindows((h,_)=>{
                if(!Owns(h))return true;
                var name=new StringBuilder(50);GetClassName(h,name,name.Capacity);
                if(name.ToString() is not ("PotPlayer64" or "PotPlayer" or "PotPlayer32"))return true;
                result=h;return false;
            },0);
            return result;
        }
        long Query(int command,IntPtr argument=default)
            =>Owns(source)&&SendMessageTimeout(source,0x400,command,argument,0x22,250,out var value)!=0?(long)value:-1;
        public void StartOver()=>Query(0x5005,0);
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==0x4A&&requesting&&m.WParam==source&&Owns(source)&&m.LParam!=0){
                var copy=Marshal.PtrToStructure<CopyData>(m.LParam);
                if(copy.Code==0x6020&&copy.Length is >0 and <131072&&copy.Bytes!=0){
                    filename=Marshal.PtrToStringUTF8(copy.Bytes,copy.Length)?.TrimEnd('\0');
                    m.Result=1;return;
                }
            }
            base.WndProc(ref m);
        }
        public (string Path,long Duration,long Position,bool Playing)? Read()
        {
            if(!Owns(source))source=Find();
            if(source==0)return null;
            var status=Query(0x5006);
            if(status is not (1 or 2))return null;
            long duration=Query(0x5002),position=Query(0x5004);
            if(duration<=0||position<0||position>duration)return null;
            filename=null;requesting=true;
            try{Query(0x6020,Handle);}finally{requesting=false;}
            if(string.IsNullOrEmpty(filename)||!Path.IsPathFullyQualified(filename))return null;
            return (filename,duration,position,status==2);
        }
    }
}
