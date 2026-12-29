using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Receives only the fixture's own messages. Store the test sequence index, never positions.
sealed class Tagged : IMessageFilter {
    [DllImport("user32.dll")] static extern IntPtr GetMessageExtraInfo();
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, IntPtr p, ref uint size, uint header);
    const int tag = 0x36000000;
    readonly StreamWriter log;
    readonly IntPtr header = Marshal.AllocHGlobal(24);
    public Tagged(StreamWriter log) { this.log=log; }
    public bool PreFilterMessage(ref Message m) {
        long now=Stopwatch.GetTimestamp();
        if (m.Msg==0xff && m.WParam==IntPtr.Zero) {
            uint size=24;
            if (GetRawInputData(m.LParam,0x10000005,header,ref size,24)==24 && Marshal.ReadInt32(header)==0) {
                log.WriteLine("{0},raw,{1}",now,Marshal.ReadIntPtr(header,8)==IntPtr.Zero ? 0 : 1);
            }
        } else if(m.Msg==0x200 || m.Msg==0x8009) {
            long value=m.Msg==0x200?GetMessageExtraInfo().ToInt64():m.WParam.ToInt64();
            if ((value & 0xff000000)==tag) {
                log.WriteLine("{0},{1},{2}",now,m.Msg==0x200?"move":"ping",value-tag);
                if(m.Msg==0x8009)return true;
            }
        }
        return false;
    }
    [STAThread] static void Main(string[] args) {
        if(!SetProcessDpiAwarenessContext(new IntPtr(-4)))throw new InvalidOperationException("DPI");
        string dir=Path.GetFullPath(args[0]);
        using (var window=new DesktopLab(Path.Combine(dir,"events.csv"),int.Parse(args[1])))
        using (var log=new StreamWriter(new FileStream(Path.Combine(dir,"recv.csv"),FileMode.CreateNew,FileAccess.Write,FileShare.Read)))
        using (var timer=new Timer{Interval=200}){
            window.TopMost=true;
            log.WriteLine("tick,event,value");
            log.WriteLine("0,freq,{0}",Stopwatch.Frequency);
            var tagged=new Tagged(log);
            Application.AddMessageFilter(tagged);
            InputProbe probe=null;
            window.Shown+=delegate {
                probe=new InputProbe(window,dir);
                window.Activate();
            };
            timer.Tick+=delegate {
                log.Flush();
                if(File.Exists(Path.Combine(dir,"finish")))window.Close();
            };
            timer.Start();
            try {Application.Run(window);}
            finally {
                timer.Stop();
                Application.RemoveMessageFilter(tagged);
                Marshal.FreeHGlobal(tagged.header);
                if(probe!=null)probe.Dispose();
            }
        }
    }
}
