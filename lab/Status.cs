using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Threading;

sealed class Status : Form {
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int cx,int cy,uint flags);
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x21){m.Result=(IntPtr)3;return;}
        base.WndProc(ref m);
    }
    public void Run(){
        using(var context=new ApplicationContext()){
            FormClosed+=delegate{context.ExitThread();};
            if(!SetWindowPos(Handle,(IntPtr)(-1),Left,Top,Width,Height,0x50))throw new InvalidOperationException();
            RefreshStatus();timer.Start();
            Application.Run(context);
        }
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { var p=base.CreateParams; p.ExStyle|=0x08000080; return p; }
    }
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly string folder;
    readonly int limit;
    readonly Font heading=new Font("Segoe UI",10,FontStyle.Bold);
    readonly Font detail=new Font("Segoe UI",9);
    string title="",line="",action="";
    Color tone;
    int last=-1;
    long next;
    public static volatile int Count=0;
    public static volatile string Phase="Preparing";
    public static volatile bool Cancel;
    static readonly Color green=Color.FromArgb(91,227,179), amber=Color.FromArgb(255,198,109);
    public Status(string path,int seconds) {
        folder=path;limit=seconds;
        Text="Desktop activity";
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
        DoubleBuffered=true;StartPosition=FormStartPosition.Manual;
        ClientSize=new Size(324,64);
        var area=Screen.PrimaryScreen.WorkingArea;
        Location=new Point(area.Right-Width-18,area.Bottom-Height-18);
        BackColor=Color.FromArgb(24,29,37);
        timer.Interval=250;
        timer.Tick+=delegate{ RefreshStatus(); };
        Activated+=delegate{if(folder!=null){File.AppendAllText(Path.Combine(folder,"activated.txt"),"1");Cancel=true;}};
        FormClosing+=delegate{timer.Stop();Cancel=true;};
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    int helpers;
    long refreshAt;
    string NativeStatus(out Color color){
        color=amber;
        try {
            IntPtr h=IntPtr.Zero;
            for(int i=0;i<32;i++){
                h=FindWindowEx(IntPtr.Zero,h,"CodexComputerUseCursorOverlay",null);
                if(h==IntPtr.Zero)break;
                if(!IsWindowVisible(h))continue;
                int pid;
                if(GetWindowThreadProcessId(h,out pid)==0)continue;
                using(var p=Process.GetProcessById(pid)){
                    if(String.Equals(p.ProcessName,"codex-computer-use",StringComparison.OrdinalIgnoreCase)){
                        refreshAt=0;
                        return "Control overlay visible";
                    }
                }
            }
            if(clock.ElapsedMilliseconds>=refreshAt){
                int session;
                using(var me=Process.GetCurrentProcess())session=me.SessionId;
                var processes=Process.GetProcessesByName("codex-computer-use");
                int k=0;
                try { foreach(var p in processes)if(p.SessionId==session)k++; }
                finally { foreach(var p in processes)p.Dispose(); }
                helpers=k;
                refreshAt=clock.ElapsedMilliseconds+900;
            }
            color=helpers==0?Color.LightSteelBlue:green;
            return helpers==0?"No helper running":"Helpers running  ·  "+helpers;
        } catch(ArgumentException){} catch(InvalidOperationException){} catch(System.ComponentModel.Win32Exception){}
        refreshAt=0;
        return "Status unavailable";
    }
    void RefreshStatus(){
        if(clock.Elapsed.TotalSeconds>=limit){Close();return;}
        string a,b,c;
        Color color;
        int n=Count;
        if(folder==null) {
            a="Computer Use";b=NativeStatus(out color);c="Hide";
        } else {
            string state=Phase;
            if(n!=last || aPhase!=state){next=clock.ElapsedMilliseconds+1800;aPhase=state;}
            bool stalled=state=="Input" && clock.ElapsedMilliseconds>next;
            a="DesktopLab   ·   UIA";
            b=(Cancel?"Stopped":stalled?"Waiting":state)+"   ·   "+n+" of 144";
            c=Cancel || state=="Done" || state=="Error"?"Close":"Stop";
            color=Cancel||stalled||state=="Error"?amber:green;
        }
        if(a==title && b==line && c==action && n==last)return;
        title=a;line=b;action=c;tone=color;last=n;
        AccessibleName=title+". "+line+". "+action;
        Invalidate();
#if MONITOR
        if(folder==null && diagnostics!=null){
            File.AppendAllText(Path.Combine(diagnostics,"monitor.txt"),DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+" "+line+Environment.NewLine);
            using(var bmp=new Bitmap(Width,Height)){
                DrawToBitmap(bmp,ClientRectangle);
                bmp.Save(Path.Combine(diagnostics,"monitor"+(++seq)+".png"),System.Drawing.Imaging.ImageFormat.Png);
            }
        }
#endif
        if(folder!=null){
            File.AppendAllText(Path.Combine(folder,"status.txt"),line+Environment.NewLine);
            if(n>0 && n<144 && !sampled){Save("running");sampled=true;}
            if(Phase=="Done"||Cancel||Phase=="Error")Save("end");
        }
    }
    string aPhase;
    bool sampled;
    void Save(string name){
        using(var bitmap=new Bitmap(Width,Height)){
            DrawToBitmap(bitmap,ClientRectangle);
            bitmap.Save(Path.Combine(folder,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using(var pen=new Pen(Color.FromArgb(63,73,87)))g.DrawRectangle(pen,0,0,Width-1,Height-1);
        using(var brush=new SolidBrush(tone)){
            g.FillEllipse(brush,15,18,9,9);
            if(folder!=null && last>0)g.FillRectangle(brush,1,Height-3,(Width-2)*last/144,2);
        }
        TextRenderer.DrawText(g,title,heading,new Rectangle(30,8,210,24),Color.White,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g,line,detail,new Rectangle(31,32,209,23),Color.FromArgb(196,208,221),TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
        g.FillRectangle(Brushes.DarkSlateGray,245,16,66,32);
        TextRenderer.DrawText(g,action,detail,new Rectangle(245,16,66,32),Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
    }
    protected override void OnMouseUp(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left || !new Rectangle(245,16,66,32).Contains(e.Location))return;
        if(action=="Stop"){Cancel=true;RefreshStatus();}else Close();
    }
    protected override void Dispose(bool disposing){
        if(disposing){timer.Dispose();heading.Dispose();detail.Dispose();}
        base.Dispose(disposing);
    }
#if MONITOR
    static string diagnostics;
    static int seq;
    [STAThread]
    static void Main(string[] args){
        using(var mutex=new Mutex(false,"Local\\DesktopLabStatus")){
            try{if(!mutex.WaitOne(0)) return;}catch(AbandonedMutexException){}
            if(args.Length==2 && args[1]=="--diagnostics")diagnostics=AppDomain.CurrentDomain.BaseDirectory;
            using(var f=new Status(null,args.Length>0?Math.Max(5,Math.Min(14400,int.Parse(args[0]))):14400))f.Run();
        }
    }
#endif
}
