using System;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

public sealed class DesktopLab : Form {
    protected override bool ShowWithoutActivation { get { return true; } }
    readonly Stopwatch watch = Stopwatch.StartNew();
    readonly StreamWriter log;
    readonly Timer timer = new Timer { Interval=15 };
    readonly TextBox input = new TextBox { Name="Sample", AccessibleName="Sample", MaxLength=3, Left=16, Top=14, Width=95 };
    readonly Button add = new Button { Text="Count", Left=125, Top=12, Width=85, Height=30 };
    readonly Label count = new Label { Text="Total 0", Left=230, Top=18, Width=130 };
    int total;
    bool finished;
#if MEASURE
    InputProbe probe;
    int scrollRows;
    protected override void OnMouseWheel(MouseEventArgs e) {
        base.OnMouseWheel(e);
        if(e.Delta==0 || finished)return;
        int steps=Math.Sign(e.Delta)*Math.Max(1,Math.Abs(e.Delta)/120);
        scrollRows=(scrollRows-steps+1000)%1000;
        Record("wheel",steps.ToString());
        Invalidate(new Rectangle(0,50,405,216));
    }
#endif
    long last;
    void Record(string kind, string data) {
        if(finished)return;
        log.WriteLine("{0},{1},{2},{3}", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), kind, data, ContainsFocus ? 1 : 0);
        if(kind!="tick") log.Flush();
    }
    public DesktopLab(string path, int seconds) {
        Text="DesktopLab - Native Test";
        Font=new Font("Segoe UI",11);
        ClientSize=new Size(405,266);
        StartPosition=FormStartPosition.Manual;
        Location=new Point(38,72);
        if(Environment.GetEnvironmentVariable("DESKTOPLAB_VISIBLE_TEST")=="1")TopMost=true;
        DoubleBuffered=true;
        log = new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read));
        log.WriteLine("epoch_ms,event,value,focus");
        Controls.AddRange(new Control[]{input,add,count});
        Shown += delegate { Record("shown",""); };
        Activated += delegate { if(!finished){File.WriteAllText(path+".activated","1"); Record("activated","");} };
        Deactivate += delegate { Record("deactivated",""); };
        input.TextChanged += delegate {
            Record("value", Regex.IsMatch(input.Text,@"\A[AB][0-9]{2}\z") ? input.Text : "other");
        };
        add.Click += delegate {
            count.Text="Total "+(++total);
            Record("click",total.ToString());
            Record("delivered",Regex.IsMatch(input.Text,@"\A[AB][0-9]{2}\z") ? input.Text : "other");
        };
        timer.Tick += delegate {
            long now=watch.ElapsedMilliseconds;
            Record("tick",(now-last).ToString());
            last=now;
#if !STILL
            Invalidate(new Rectangle(0,50,405,216));
#endif
            if (now>=seconds*1000) Close();
        };
        FormClosed += delegate { Finish(); };
        timer.Start();
    }
    void Finish() {
        if(finished)return;
        timer.Stop();
#if MEASURE
        if(probe!=null)probe.Dispose();
#endif
        try { Record("closed",""); }
        finally { finished=true; timer.Dispose(); log.Dispose(); }
    }
    protected override void Dispose(bool disposing) {
        if(disposing && log!=null)Finish();
        base.Dispose(disposing);
    }
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        e.Graphics.SetClip(new Rectangle(0,50,405,216));
        e.Graphics.Clear(Color.FromArgb(17,36,60));
#if STILL
        long pos=0;
#else
        long pos=watch.ElapsedMilliseconds/5;
#endif
#if MEASURE
        pos+=28L*scrollRows;
#endif
        for(int i=0;i<10;i++) e.Graphics.DrawString(String.Format("{0:0000}    Desktop scroll test",(pos/28+i)%1000),Font,Brushes.White,16,50+i*28-pos%28);
    }
    [STAThread]
    public static void Main(string[] args) {
        string path=args[0];
        int seconds=int.Parse(args[1]);
        if(seconds<30 || seconds>300) throw new ArgumentOutOfRangeException();
#if UIATEST
        if(args.Length==2) { Trial.Run(path,seconds); return; }
#endif
        using(var window=new DesktopLab(path,seconds)){
#if MEASURE
            var screen=Screen.PrimaryScreen;
            if(args[2]=="secondary"){
                screen=Array.Find(Screen.AllScreens,s=>!s.Primary);
                if(screen==null)throw new InvalidOperationException("No second monitor");
            }
            window.Location=new Point(screen.WorkingArea.Left+38,screen.WorkingArea.Top+72);
            window.TopMost=true;
            window.Shown+=delegate{window.probe=new InputProbe(window,Path.GetDirectoryName(path));};
#endif
            Application.Run(window);
        }
    }
}
