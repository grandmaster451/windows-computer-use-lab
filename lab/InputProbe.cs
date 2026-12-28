using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// Foreground-only observations in the fixture. No global input hooks.
sealed class InputProbe : IMessageFilter, IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct Device { public ushort page, usage; public uint flags; public IntPtr target; }
    [DllImport("user32.dll", SetLastError=true)]
    static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);
    [DllImport("user32.dll")] static extern int GetMessageTime();
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds {public int left,top,right,bottom;}
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Bounds r);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd,int field);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder b,int length);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    delegate bool Visit(IntPtr hwnd,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visit visitor,IntPtr data);
    [DllImport("kernel32.dll")] static extern IntPtr OpenThread(uint access,bool inherit,uint tid);
    [DllImport("kernel32.dll")] static extern bool GetThreadTimes(IntPtr h,out long start,out long end,out long kernel,out long user);
    [DllImport("kernel32.dll")] static extern bool QueryThreadCycleTime(IntPtr thread,out long cycles);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    readonly IntPtr target;
    readonly string folder;
    readonly Thread observer;
#if PACE
    readonly Thread pacer;
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    void Pace(){
        try {
            using(var log=new StreamWriter(Path.Combine(folder,"pace.csv"))){
                log.WriteLine("epoch_ms,gap_us,wait_us,hresult");
                long last=Stopwatch.GetTimestamp(),freq=Stopwatch.Frequency;
                while(!stop.WaitOne(0)){
                    long start=Stopwatch.GetTimestamp();
                    int hr=DwmFlush();
                    long t=Stopwatch.GetTimestamp(),wait=(t-start)*1000000/freq;
                    log.WriteLine("{0},{1},{2},{3}",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        (t-last)*1000000/freq,wait,hr);
                    if(hr!=0)break;
                    last=t;
                    if(wait<500)stop.WaitOne(1); // Bound overhead if composition stops blocking.
                }
            }
        } catch(IOException e) { Console.Error.WriteLine(e.GetType().Name); }
    }
#endif
    readonly bool registered;
    readonly ManualResetEvent stop=new ManualResetEvent(false);
    int raw,moves,wheels,maxAge;
    long previous,largestGap,over16,over32;
    long lastMove,moveGap;
    public InputProbe(Form form,string directory) {
        folder=directory;
        target=form.Handle;
        var mouse=new Device{page=1,usage=2,target=target};
        registered=RegisterRawInputDevices(new[]{mouse},1,(uint)Marshal.SizeOf(mouse));
        Application.AddMessageFilter(this);
        observer=new Thread(Observe){IsBackground=true};
        observer.Start();
#if PACE
        pacer=new Thread(Pace){IsBackground=true};
        pacer.Start();
#endif
    }
    public bool PreFilterMessage(ref Message msg) {
        // Only count dispatches. Never read payloads, keys, device IDs or coordinates.
        if(msg.Msg==0xff && msg.HWnd==target && msg.WParam==IntPtr.Zero){
            Interlocked.Increment(ref raw);
            long t=Stopwatch.GetTimestamp();
            long gap=t-previous;
            previous=t;
            if(gap>0 && gap<Stopwatch.Frequency/4){
                if(gap*1000>16*Stopwatch.Frequency)Interlocked.Increment(ref over16);
                if(gap*1000>32*Stopwatch.Frequency)Interlocked.Increment(ref over32);
                if(gap>Interlocked.Read(ref largestGap))Interlocked.Exchange(ref largestGap,gap);
            }
            int age=unchecked(Environment.TickCount-GetMessageTime());
            if(age>maxAge)Interlocked.Exchange(ref maxAge,age);
        } else if(msg.Msg==0x200){
            Interlocked.Increment(ref moves);
            long t=Stopwatch.GetTimestamp();
            long before=Interlocked.Exchange(ref lastMove,t);
            if(before!=0 && t-before<Stopwatch.Frequency/4 && t-before>Interlocked.Read(ref moveGap))
                Interlocked.Exchange(ref moveGap,t-before);
        }
        else if(msg.Msg==0x20a || msg.Msg==0x20e)Interlocked.Increment(ref wheels);
        return false;
    }

    static long Cpu(uint tid,out long cycles) {
        cycles=-1;
        if(tid==0)return -1;
        IntPtr h=OpenThread(0x0800,false,tid);
        if(h==IntPtr.Zero)return -1;
        try{
            long a,b,k,u;
            if(!QueryThreadCycleTime(h,out cycles))cycles=-1;
            return GetThreadTimes(h,out a,out b,out k,out u)?(k+u)/10000:-1;
        } finally { CloseHandle(h); }
    }
    void Observe(){
        try {
            using(var log=new StreamWriter(Path.Combine(folder,"input.csv"))){
                log.WriteLine("epoch_ms,span_ms,foreground,registered,raw,moves,wheels,max_age_ms,max_gap_us,gap16,gap32,overlays,owners,thread_cpu_ms,min_area,max_area,full_desktop,thread_cycles,helper_windows,layered,no_redirection,max_width,max_height,screen_width,screen_height,max_move_gap_us");
                var name=new StringBuilder(128);
                int count=0;
                long min=0,max=0;
                int full=0,helper=0,layered=0,redirect=0,width=0,height=0;
                var desktop=SystemInformation.VirtualScreen;
                uint tid=0,prior=0,helperPid=0;
                long lastCpu=-1,lastCycles=-1;
                const string overlay="CodexComputerUseCursorOverlay";
                var owners=new System.Collections.Generic.HashSet<uint>();
                Visit visitor=delegate(IntPtr hwnd,IntPtr unused){
                    if(IsWindowVisible(hwnd) && GetClassName(hwnd,name,128)==overlay.Length && name.ToString()==overlay){
                        uint pid;
                        uint thread=GetWindowThreadProcessId(hwnd,out pid);
                        int style=GetWindowLong(hwnd,-20);
                        if((style&0x80000)!=0)layered++;
                        if((style&0x200000)!=0)redirect++;
                        if(pid!=helperPid){
                            try {
                                using(var p=Process.GetProcessById((int)pid)){
                                    if(string.Equals(p.ProcessName,"codex-computer-use",StringComparison.OrdinalIgnoreCase))helperPid=pid;
                                }
                            } catch(ArgumentException){} catch(InvalidOperationException){} catch(System.ComponentModel.Win32Exception){}
                        }
                        if(pid!=0 && pid==helperPid)helper++;
                        if(count==0)tid=thread;
                        else if(tid!=thread)tid=0;
                        Bounds rect;
                        if(GetWindowRect(hwnd,out rect)){
                            long area=(long)(rect.right-rect.left)*(rect.bottom-rect.top);
                            width=Math.Max(width,rect.right-rect.left);
                            height=Math.Max(height,rect.bottom-rect.top);
                            min=count==0?area:Math.Min(min,area);
                            max=Math.Max(max,area);
                            if(rect.left==desktop.Left && rect.top==desktop.Top &&
                               rect.right==desktop.Right && rect.bottom==desktop.Bottom)full++;
                        }
                        owners.Add(pid); count++;
                    }
                    return true;
                };
                var sw=Stopwatch.StartNew();
                long prev=0;
                while(!stop.WaitOne(100)){
                    count=0;tid=0;min=0;max=0;full=helper=layered=redirect=width=height=0;owners.Clear();
                    if(!EnumWindows(visitor,IntPtr.Zero))count=-1;
                    if(count==0)helperPid=0;
                    long cycles;
                    long cpu=Cpu(tid,out cycles);
                    long now=sw.ElapsedMilliseconds;
                    log.WriteLine(string.Join(",",new object[]{
                        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),now-prev,GetForegroundWindow()==target?1:0,registered?1:0,
                        Interlocked.Exchange(ref raw,0),Interlocked.Exchange(ref moves,0),Interlocked.Exchange(ref wheels,0),
                        Interlocked.Exchange(ref maxAge,0),Interlocked.Exchange(ref largestGap,0)*1000000/Stopwatch.Frequency,
                        Interlocked.Exchange(ref over16,0),Interlocked.Exchange(ref over32,0),count,owners.Count,
                        tid!=0 && tid==prior && lastCpu>=0 && cpu>=lastCpu?(cpu-lastCpu).ToString(CultureInfo.InvariantCulture):"",min,max,full,
                        tid!=0 && tid==prior && lastCycles>=0 && cycles>=lastCycles?(cycles-lastCycles).ToString(CultureInfo.InvariantCulture):"",
                        helper,layered,redirect,width,height,desktop.Width,desktop.Height,
                        Interlocked.Exchange(ref moveGap,0)*1000000/Stopwatch.Frequency}));
                    prior=tid;lastCpu=cpu;lastCycles=cycles;prev=now;
                    log.Flush();
                }
            }
        } catch(IOException e) { Console.Error.WriteLine(e.GetType().Name); }
    }
    public void Dispose(){
        Application.RemoveMessageFilter(this);
        if(registered)RegisterRawInputDevices(new[]{new Device{page=1,usage=2,flags=1}},1,(uint)Marshal.SizeOf(typeof(Device)));
        stop.Set();
        bool joined=observer.Join(1500);
#if PACE
        joined &= pacer.Join(1500);
#endif
        if(joined)stop.Dispose();
    }
}
