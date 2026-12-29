// Standalone rendering control. Two small blue marks, no input or screen capture.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class LayerBench : NativeWindow, IDisposable {
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr h,IntPtr dst,
        ref Point xy,ref Size size,IntPtr src,ref Point origin,uint key,ref uint blend,uint flags);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetWindowPos(IntPtr h,IntPtr z,
        int x,int y,int w,int ht,uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint command);
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr CreateWaitableTimerExW(IntPtr attr,IntPtr name,uint flags,uint access);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetWaitableTimer(IntPtr timer,ref long due,int period,IntPtr proc,IntPtr arg,bool wake);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,uint ms);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    readonly Point position;
    public void Place(bool keepOrder=false){
        // TOPMOST, SHOWWINDOW, NOSIZE and NOACTIVATE, on this test window only.
        if(!SetWindowPos(Handle,new IntPtr(-1),position.X,position.Y,0,0,keepOrder?0x55u:0x51u))
            throw new Win32Exception();
    }
    public LayerBench(bool wide,int index) {
        var desktop=SystemInformation.VirtualScreen;
        var primary=Screen.PrimaryScreen.WorkingArea;
        var dot=new Point(primary.Right-48+14*index,primary.Bottom-16);
        position=wide?desktop.Location:dot;
        var size=wide?desktop.Size:new Size(12,12);
        if((long)size.Width*size.Height>16000000)throw new InvalidOperationException("Test surface too large");
        CreateHandle(new CreateParams{Caption="DesktopLab rendering control",Style=unchecked((int)0x80000000),
            ExStyle=0x08000000|0x80000|0x80|0x20,Width=size.Width,Height=size.Height});
        try {
            using(var bmp=new Bitmap(size.Width,size.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb)){
                using(var g=Graphics.FromImage(bmp)){
                    g.Clear(Color.Transparent);
                    g.FillRectangle(Brushes.DeepSkyBlue,dot.X-position.X,dot.Y-position.Y,8,8);
                }
                var bitmap=bmp.GetHbitmap(Color.FromArgb(0));
                IntPtr dc=CreateCompatibleDC(IntPtr.Zero),old=SelectObject(dc,bitmap);
                try {
                    Point xy=position,src=Point.Empty;
                    uint blend=0x01ff0000;
                    if(old==IntPtr.Zero || !UpdateLayeredWindow(Handle,IntPtr.Zero,ref xy,ref size,dc,ref src,0,ref blend,2))
                        throw new Win32Exception();
                    Place();
                } finally {SelectObject(dc,old);DeleteDC(dc);DeleteObject(bitmap);}
            }
        } catch {Dispose();throw;}
    }
    public void Dispose(){if(Handle!=IntPtr.Zero)DestroyHandle();}

    void Raise(){
        // NOMOVE | NOSIZE | NOACTIVATE | NOOWNERZORDER. Only our two synthetic surfaces.
        if(!SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x213))throw new Win32Exception();
    }
    static bool Ordered(LayerBench bottom,LayerBench top){
        // GW_HWNDPREV checks the immediate neighbour. This says nothing about unrelated windows above both.
        return GetWindow(bottom.Handle,3)==top.Handle;
    }
    static int MaintainPair(LayerBench bottom,LayerBench top,bool guard,LayerBench knownCover=null){
        bool covered=knownCover!=null && GetWindow(top.Handle,3)==knownCover.Handle;
        if(guard && !covered && Ordered(bottom,top))return 0;
        bottom.Raise();
        top.Raise();
        return 2;
    }

    static void CheckOrdering(){
        // The third marker overlaps the top dot. All three belong to this process.
        using(var bottom=new LayerBench(false,0))
        using(var top=new LayerBench(false,1))
        using(var cover=new LayerBench(false,1)){
            if(!Ordered(bottom,top) || GetWindow(top.Handle,3)!=cover.Handle)
                throw new InvalidOperationException("Cover was not reproduced");
            int redundant=MaintainPair(bottom,top,true);
            if(redundant!=0 || GetWindow(top.Handle,3)!=cover.Handle)
                throw new InvalidOperationException("Negative control failed");
            Console.WriteLine("Adjacent pair alone missed the cover");
            int calls=MaintainPair(bottom,top,true,cover);
            if(calls!=2 || !Ordered(bottom,top) || GetWindow(cover.Handle,3)!=bottom.Handle)
                throw new InvalidOperationException("Top marker is still covered");
            if(MaintainPair(bottom,top,true,cover)!=0)throw new InvalidOperationException("Redundant raise");
            bottom.Raise();
            if(MaintainPair(bottom,top,true)!=2 || !Ordered(bottom,top))
                throw new InvalidOperationException("Pair order not repaired");
            var fg=GetForegroundWindow();
            if(fg==bottom.Handle || fg==top.Handle || fg==cover.Handle)
                throw new InvalidOperationException("Unexpected activation");
            Console.WriteLine("Cover and inverted pair restored. Stable state made zero calls.");
        }
    }

#if FRAME_TEST
    // Only the two test marks are moved. No input injection or real cursor access.
    static void CheckFrameAdapter(){
        using(var bottom=new LayerBench(false,0))
        using(var top=new LayerBench(false,1)){
            int draws=0,repairs=0,stops=0;
            using(var frames=new CursorFrames((x,y)=>{
                // Keep the pair in place in the Z order during movement.
                if(!SetWindowPos(top.Handle,IntPtr.Zero,x,y,0,0,0x15))throw new Win32Exception();
                draws++;
            },()=>{repairs+=MaintainPair(bottom,top,true);},()=>{stops++;top.Dispose();bottom.Dispose();})){
                var origin=top.position;
                for(int frame=1;frame<=180;frame++){
                    if(frame==60 || frame==120){
                        bottom.Raise();
                        frames.OnTopologyChanged();
                    }
                    for(int i=(frame-1)*1000/180;i<frame*1000/180;i++)
                        frames.Move(origin.X-(i%10),origin.Y);
                    frames.Present();
                    if(!Ordered(bottom,top))throw new InvalidOperationException("Unexpected order");
                    var focus=GetForegroundWindow();
                    if(focus==bottom.Handle || focus==top.Handle)throw new InvalidOperationException("Unexpected focus");
                }
                frames.Move(origin.X,origin.Y);
                frames.RequestStop();
                frames.Present();
                if(stops!=0 || draws!=180 || top.Handle==IntPtr.Zero || bottom.Handle==IntPtr.Zero)
                    throw new InvalidOperationException("Cancellation must defer window disposal");
                frames.Stop();
                frames.Present();
                if(draws!=180 || repairs!=4 || stops!=1 || top.Handle!=IntPtr.Zero || bottom.Handle!=IntPtr.Zero)
                    throw new InvalidOperationException("Frame adapter failure");
                Console.WriteLine("1000 synthetic moves, 180 window updates, 4 order calls, 1 release.");
            }
        }
    }
#endif

    static int Replay(string file,string mode,int rate,LayerBench a,LayerBench b){
        // An offered slot is used at most once. Never issue catch-up bursts after a missed deadline.
        IntPtr timer=CreateWaitableTimerExW(IntPtr.Zero,IntPtr.Zero,2,0x100002);
        if(timer==IntPtr.Zero)throw new Win32Exception();
        int calls=0,next=0,faultAt=rate*3,slots=rate*9;
        var rows=new System.Text.StringBuilder(384*1024);
        rows.AppendLine("slot,offset_us,work_us,issued,reordered,ordered,setup_calls");
        try {
            // Window creation can still be settling. Account for initial repair outside the timed loop.
            Application.DoEvents();
            int setup=MaintainPair(a,b,true);
            if(!Ordered(a,b))throw new InvalidOperationException("Unstable initial order");
            var sw=Stopwatch.StartNew();
            long freq=Stopwatch.Frequency;
            while(next<slots){
                Application.DoEvents();
                long start=sw.ElapsedTicks;
                long wait=next*freq/rate-start;
                if(wait>0){
                    long due=-Math.Max(1,wait*10000000/freq);
                    if(!SetWaitableTimer(timer,ref due,0,IntPtr.Zero,IntPtr.Zero,false))throw new Win32Exception();
                    if(WaitForSingleObject(timer,1000)!=0)throw new TimeoutException();
                    continue;
                }
                int slot=(int)(start*rate/freq);
                if(slot>=slots)break;
                next=slot+1;
                bool changed=slot>=faultAt;
                if(changed){
                    a.Raise();faultAt+=3*rate;
                    if(Ordered(a,b))throw new InvalidOperationException("Reorder control failed");
                }
                long before=sw.ElapsedTicks;
                int issued=mode=="blind"?0:MaintainPair(a,b,mode=="guard");
                long us=(sw.ElapsedTicks-before)*1000000/freq;
                calls+=issued;
                bool ordered=Ordered(a,b);
                if(!ordered)MaintainPair(a,b,false); // Restore our pair after the deliberate negative control.
                if(GetForegroundWindow()==a.Handle || GetForegroundWindow()==b.Handle)
                    throw new InvalidOperationException("Unexpected activation");
                rows.Append(slot).Append(',').Append(start*1000000/freq).Append(',').Append(us).Append(',')
                    .Append(issued).Append(',').Append(changed?1:0).Append(',').Append(ordered?1:0)
                    .Append(',').AppendLine(setup.ToString());
                setup=0;
            }
        } finally {CloseHandle(timer);}
        using(var fileOut=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write)))fileOut.Write(rows);
        return calls;
    }

    [STAThread] static void Main(string[] args){
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        if(!SetProcessDpiAwarenessContext(new IntPtr(-4)))throw new Win32Exception();
#if DISPATCH_TEST
        if(args.Length==1 && args[0]=="--dispatch"){DispatchCheck();return;}
#endif
        if(args.Length==1 && args[0]=="--check-order"){
            CheckOrdering();
#if FRAME_TEST
            CheckFrameAdapter();
#endif
            return;
        }
        string[] cases=args[1].Split(',');
        if(cases.Length<2 || cases.Length>9)throw new ArgumentException("2 to 9 phases");
        using(var log=new StreamWriter(new FileStream(args[0],FileMode.CreateNew,FileAccess.Write,FileShare.Read))){
            log.AutoFlush=true;
            log.WriteLine("epoch_ms,phase,event,calls,process_cpu_ms,focus_stolen,width,height");
            var app=Process.GetCurrentProcess();
            var screen=SystemInformation.VirtualScreen;
            int index=0;
            foreach(string test in cases){
                string[] parts=test.Split('-');
                bool replay=parts.Length==2 && (parts[0]=="pair" || parts[0]=="blind" || parts[0]=="guard");
                int rate=0;
                if(replay && (!int.TryParse(parts[1],out rate) || (rate!=125 && rate!=500 && rate!=1000)))
                    throw new ArgumentException("Unknown rate");
                if(test!="none" && test!="small" && test!="wide" && test!="small-repeat" && test!="wide-repeat"
                    && test!="wide-fixed" && test!="wide-one" && !replay)
                    throw new ArgumentException("Unknown phase");
                index++;
                bool wide=replay || test.StartsWith("wide"), repeat=test.Contains("-"),fixedOrder=test=="wide-fixed";
                using(var a=test=="none"?null:new LayerBench(wide,0))
                using(var b=test=="none"?null:new LayerBench(wide,1))
                using(var timer=new Timer()){
                    var sw=Stopwatch.StartNew();
                    int calls=0,focus=0;
                    Action<string> record=kind=>log.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7}",
                        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),test,kind,calls,
                        (long)app.TotalProcessorTime.TotalMilliseconds,focus,screen.Width,screen.Height);
                    record("start");
                    if(replay){
                        calls=Replay(Path.Combine(Path.GetDirectoryName(args[0]),index+"-"+test+".csv"),parts[0],rate,a,b);
                        record("end");
                        continue;
                    }
                    timer.Interval=15;
                    timer.Tick+=delegate{
                        if(a!=null){
                            IntPtr fg=GetForegroundWindow();
                            if(fg==a.Handle || fg==b.Handle)focus++;
                            if(repeat){
                                (test=="wide-one"?b:a).Place(fixedOrder);
                                b.Place(fixedOrder);
                                calls+=2;
                            }
                        }
                        if(sw.ElapsedMilliseconds>=9500 || focus>0){
                            timer.Stop();
                            Application.ExitThread();
                        }
                    };
                    timer.Start();
                    Application.Run();
                    record("end");
                    if(focus!=0)throw new InvalidOperationException("Unexpected activation");
                }
            }
        }
    }
}
