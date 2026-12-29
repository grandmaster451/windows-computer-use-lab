// Cross-thread dispatch to a message-only window in this process. No input hooks.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

partial class LayerBench {
    [DllImport("user32.dll",SetLastError=true)]
    static extern IntPtr SendMessageTimeoutW(IntPtr window,int msg,IntPtr value,IntPtr param,uint flags,uint ms,out IntPtr result);
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool PostMessageW(IntPtr window,int msg,IntPtr value,IntPtr param);
    [DllImport("user32.dll")]
    static extern uint MsgWaitForMultipleObjectsEx(uint count,IntPtr handles,uint ms,uint mask,uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();

    sealed class Probe : NativeWindow {
        const int Move=0x8010, Draw=0x8011, Control=0x8012, Invert=0x8013, Finish=0x8014;
        const int Count=3000;
        readonly List<long> waits=new List<long>(Count);
        readonly LayerBench bottom,top;
        readonly string mode;
        readonly CursorFrames frames;
        readonly IntPtr window;
        IntPtr inputWindow;
        volatile Exception failure;
        volatile bool stop;
        int posted,received,latest=-1,painted=-1,draws,raises,controls,ack,repairs,releases;
        bool finished;
        bool paced { get { return mode=="frame" || mode=="split"; } }

        public Probe(string mode,LayerBench bottom,LayerBench top) {
            this.mode=mode; this.bottom=bottom; this.top=top;
            frames=new CursorFrames(Paint,Repair,()=>releases++);
            CreateHandle(new CreateParams{Parent=new IntPtr(-3)});
            inputWindow=window=Handle;
        }
        void Repair() { raises+=MaintainPair(bottom,top,true); repairs++; }
        void Fail(Exception error) {
            failure=error;
            stop=true;
            frames.RequestStop();
        }
        void Paint(int slot,int ignored) {
            if(slot<=painted || slot>Volatile.Read(ref latest))throw new InvalidOperationException("Stale visual");
            if(mode=="pair")raises+=MaintainPair(bottom,top,false);
            if(mode=="guard")raises+=MaintainPair(bottom,top,true);
            // Move only our small marker. Keep its order and never take focus.
            var origin=top.position;
            if(!SetWindowPos(top.Handle,IntPtr.Zero,origin.X-32-slot%12,origin.Y,0,0,0x15))
                throw new Win32Exception();
            painted=slot; draws++;
        }
        void QueueDraw() {
            if(Interlocked.Exchange(ref posted,1)==0 && !PostMessageW(window,Draw,IntPtr.Zero,IntPtr.Zero))
                throw new Win32Exception();
        }
        // In split mode only the test input thread calls Receive. No visual work here.
        void Receive(ref Message m) {
            if(m.Msg==Move) {
                int slot=m.WParam.ToInt32();
                Volatile.Write(ref latest,slot);
                received++;
                frames.Move(slot,0);
                if(!paced)QueueDraw();
            } else if(m.WParam.ToInt32()!=++ack)throw new InvalidOperationException("Control sequence");
            m.Result=new IntPtr(1);
        }
        sealed class Inbox : NativeWindow {
            readonly Probe owner;
            public Inbox(Probe owner) {this.owner=owner;}
            public void Pump(ManualResetEvent ready) {
                try {
                    CreateHandle(new CreateParams{Parent=new IntPtr(-3)});
                    owner.inputWindow=Handle;
                    ready.Set();
                    while(!owner.stop)Poll();
                } catch(Exception e) { owner.Fail(e); ready.Set(); }
                finally { if(Handle!=IntPtr.Zero)DestroyHandle(); }
            }
            protected override void WndProc(ref Message m) {
                if(m.Msg==Move || m.Msg==Control)owner.Receive(ref m);
                else base.WndProc(ref m);
            }
        }
        static void Poll() {
            if(MsgWaitForMultipleObjectsEx(0,IntPtr.Zero,30,0x04ff,4)==uint.MaxValue)throw new Win32Exception();
            Application.DoEvents();
        }
        protected override void WndProc(ref Message m) {
            switch(m.Msg){
                case Move: case Control: Receive(ref m);return;
                case Draw:
                    Interlocked.Exchange(ref posted,0);
                    frames.Present();
                    break;
                case Invert:
                    bottom.Raise();
                    if(Ordered(bottom,top))throw new InvalidOperationException("Missing inversion");
                    frames.OnTopologyChanged();
                    if(!Ordered(bottom,top))throw new InvalidOperationException("Missing repair");
                    break;
                case Finish: finished=true;break;
                default: base.WndProc(ref m);return;
            }
            m.Result=new IntPtr(1);
        }
        void Send(int message,int value) {
            IntPtr result;
            IntPtr receiver=(message==Move || message==Control)?inputWindow:window;
            if(SendMessageTimeoutW(receiver,message,new IntPtr(value),IntPtr.Zero,0x23,750,out result)==IntPtr.Zero
               || result!=new IntPtr(1))throw new TimeoutException("Synchronous test dispatch");
        }
        void Produce() {
            IntPtr timer=CreateWaitableTimerExW(IntPtr.Zero,IntPtr.Zero,2,0x100002);
            try{
                if(timer==IntPtr.Zero)throw new Win32Exception();
                var clock=Stopwatch.StartNew();
                long freq=Stopwatch.Frequency;
                int next=0,disturb=1000,pulse=50;
                while(!stop && next<Count) {
                    long t=clock.ElapsedTicks;
                    long wait=next*freq/1000-t;
                    if(wait>0){
                        long due=-Math.Max(1,wait*10000000/freq);
                        if(!SetWaitableTimer(timer,ref due,0,IntPtr.Zero,IntPtr.Zero,false) || WaitForSingleObject(timer,500)!=0)
                            throw new Win32Exception();
                        continue;
                    }
                    int slot=(int)(t*1000/freq);
                    if(slot>=Count)break;
                    next=slot+1;
                    if(slot>=disturb){Send(Invert,slot);disturb+=1000;}
                    while(slot>=pulse){Send(Control,++controls);pulse+=50;}
                    long start=clock.ElapsedTicks;
                    Send(Move,slot);
                    waits.Add((clock.ElapsedTicks-start)*1000000/freq);
                }
                if(!stop)Send(Finish,0);
            } catch(Exception ex) { Fail(ex); }
            finally { if(timer!=IntPtr.Zero)CloseHandle(timer); }
        }
        void Pace() {
            try {
                while(!stop) {
                    long t=Stopwatch.GetTimestamp();
                    Marshal.ThrowExceptionForHR(DwmFlush());
                    if(!stop && paced)QueueDraw();
                    if((Stopwatch.GetTimestamp()-t)*2000<Stopwatch.Frequency)Thread.Sleep(1);
                }
            } catch(Exception ex) { Fail(ex); }
        }
        public void Run(int round) {
            var input=new Thread(Produce){IsBackground=true};
            var pacer=new Thread(Pace){IsBackground=true};
            Thread inbox=null;
            using(var ready=new ManualResetEvent(false))
            using(var app=Process.GetCurrentProcess()){
                var cpu=app.TotalProcessorTime;
                var deadline=Stopwatch.StartNew();
                try {
                    if(mode=="split"){
                        inbox=new Thread(()=>new Inbox(this).Pump(ready)){IsBackground=true};
                        inbox.Start();
                        if(!ready.WaitOne(1000))throw new TimeoutException("Inbox startup");
                        if(failure!=null)throw failure;
                    }
                    pacer.Start();input.Start();
                    while(!finished || painted!=Volatile.Read(ref latest)) {
                        if(failure!=null)throw failure;
                        if(deadline.ElapsedMilliseconds>5500)throw new TimeoutException("Message pump");
                        Poll();
                    }
                } finally {
                    stop=true;
                    frames.Stop();
                    bool joined=(!input.IsAlive || input.Join(1000)) & (!pacer.IsAlive || pacer.Join(1000));
                    if(inbox!=null && inbox.IsAlive)joined &= inbox.Join(1000);
                    DestroyHandle();
                    if(!joined)throw new TimeoutException("Thread did not exit");
                }
                if(failure!=null)throw failure;
                var focus=GetForegroundWindow();
                if(received!=waits.Count || painted<0 || ack!=controls || controls!=59 || repairs!=2 || releases!=1
                    || !Ordered(bottom,top) || focus==bottom.Handle || focus==top.Handle)
                    throw new InvalidOperationException("Phase verification");
                waits.Sort();
                Console.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11},{12}",round,mode,Count,received,draws,raises,
                    waits[(95*received-1)/100],waits[(99*received-1)/100],waits[received-1],waits.FindAll(v=>v>=1000).Count,
                    (long)(app.TotalProcessorTime-cpu).TotalMilliseconds,ack,releases);
            }
        }
    }
    static void DispatchCheck(){
        Console.WriteLine("round,mode,offered,sent,draws,order_calls,p95_us,p99_us,max_us,wait_ge_1ms,cpu_ms,controls,release");
        int n=0;
        foreach(string mode in new[]{"pair","guard","frame","split","split","frame","guard","pair"}){
            using(var a=new LayerBench(true,0))
            using(var b=new LayerBench(false,1)){
                Application.DoEvents();
                MaintainPair(a,b,true);
                new Probe(mode,a,b).Run(++n);
            }
        }
    }
}
