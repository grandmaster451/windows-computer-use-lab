using System;
using System.Windows.Forms;
using System.Reflection;
using System.IO;
using System.Runtime.InteropServices;
class StatusCheck {
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [STAThread]
    static void Main(string[] args){
        string dir=Directory.CreateDirectory(args[0]).FullName;
        Status.Phase="Input";
        using(var s=new Status(dir,6))
        using(var t=new Timer{Interval=2300}){
            t.Tick+=delegate{
                t.Stop();
                Console.WriteLine("visible={0} foreground={1}",IsWindowVisible(s.Handle),GetForegroundWindow()==s.Handle);
                var hit=typeof(Status).GetMethod("OnMouseUp",BindingFlags.Instance|BindingFlags.NonPublic);
                hit.Invoke(s,new object[]{new MouseEventArgs(MouseButtons.Left,1,15,12,0)});
                Console.WriteLine("outside={0}",Status.Cancel);
                hit.Invoke(s,new object[]{new MouseEventArgs(MouseButtons.Left,1,270,30,0)});
                Console.WriteLine("stop={0}",Status.Cancel);
                s.Close();
            };
            t.Start();
            s.Run();
        }
    }
}
