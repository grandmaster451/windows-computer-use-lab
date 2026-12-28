using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using UiaLab;
using System.Runtime.InteropServices;

// Integration test. The only target is the child fixture started here.
static class Trial {
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    static long Now() { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
    static void WaitUntil(long deadline) {
        while(Now()<deadline) {
            if(Status.Cancel)throw new Exception("cancelled");
            Thread.Sleep((int)Math.Max(1,Math.Min(100,deadline-Now())));
        }
    }
    static IUIAutomationElement Child(IUIAutomation2 client,IUIAutomationElement root,int type,int pid) {
        var items=root.FindAll((TreeScope)2,client.CreatePropertyCondition(30003,type));
        if(items.Length!=1 || items.GetElement(0).CurrentProcessId!=pid) throw new Exception("ambiguous_control");
        return items.GetElement(0);
    }
    public static void Run(string path,int seconds) {
        string folder=Path.GetDirectoryName(path);
        string name="Local\\DesktopLab"+Guid.NewGuid().ToString("N");
        var info=new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,
            "\""+path+"\" "+seconds+" fixture "+name){UseShellExecute=false};
        using(var ack=new EventWaitHandle(false,EventResetMode.AutoReset,name))
        using(var display=new Status(folder,seconds+5))
        using(var child=Process.Start(info)){
            var heartbeat=new System.Windows.Forms.Timer{Interval=250};
            heartbeat.Tick+=delegate{
                if(child.HasExited)display.Close();
                else if(Status.Cancel)display.Close();
            };
            heartbeat.Start();
            Thread test=new Thread(delegate(){
                using(var log=new StreamWriter(Path.Combine(folder,"calls.csv"))){
                    log.AutoFlush=true;
                    log.WriteLine("epoch_ms,phase,token,elapsed_ms,foreground_changed");
                    try {
                        if(!child.WaitForInputIdle(5000)) throw new Exception("startup");
                        long start=Now();
                        WaitUntil(start+12000);
                        child.Refresh();
                        var hwnd=child.MainWindowHandle;
                        if(hwnd==IntPtr.Zero || child.HasExited) throw new Exception("missing_target");
                        Action guard=delegate {
                            if(Status.Cancel || child.HasExited || GetForegroundWindow()==hwnd || File.Exists(path+".activated")) throw new Exception("stop_focus_or_exit");
                        };
                        guard();
                        log.WriteLine(Now()+",setup,,,");
                        IUIAutomation2 client=new CUIAutomation8Class();
                        client.AutoSetFocus=0;
                        if(client.AutoSetFocus!=0)throw new Exception("autofocus");
                        var root=client.ElementFromHandle(hwnd);
                        if(root.CurrentProcessId!=child.Id || root.CurrentName!="DesktopLab - Native Test") throw new Exception("wrong_target");
                        var field=(IUIAutomationValuePattern)Child(client,root,50004,child.Id).GetCurrentPattern(10002);
                        var button=(IUIAutomationInvokePattern)Child(client,root,50000,child.Id).GetCurrentPattern(10000);
                        foreach(string block in new[]{"A","B"}){
                            int pace=block=="A"?500:100;
                            int n=block=="A"?24:120;
                            WaitUntil(start+(block=="A"?15000:37000));
                            Status.Phase="Input";
                            long begin=Now();
                            for(int i=0;i<n;i++){
                                WaitUntil(begin+i*pace);
                                guard();
                                string token=block+(i%100).ToString("00");
                                var front=GetForegroundWindow();
                                long t=Now();
                                if(t>begin+i*pace+1500) throw new Exception("timeout");
                                var sw=Stopwatch.StartNew();
                                field.SetValue(token);
                                guard();
                                if(field.CurrentValue!=token) throw new Exception("readback");
                                guard();
                                button.Invoke();
                                if(!ack.WaitOne(2500))throw new Exception("no_receipt");
                                Status.Count++;
                                sw.Stop();
                                log.WriteLine("{0},{1},{2},{3},{4}",t,block,token,sw.ElapsedMilliseconds,front==GetForegroundWindow()?0:1);
                                guard();
                            }
                            Status.Phase=block=="A"?"Paused":"Done";
                            WaitUntil(begin+12000);
                            log.WriteLine(Now()+",idle,,,");
                        }
                    } catch(Exception e) {
                        Status.Phase="Error";
                        log.WriteLine(Now()+",error,"+(e.GetType()==typeof(Exception)?e.Message:e.GetType().Name)+",,");
                    }
                }
            });
            test.IsBackground=true;
            test.SetApartmentState(ApartmentState.MTA);
            test.Start();
            display.Run();
            heartbeat.Dispose();
            if(!child.HasExited && !child.WaitForExit(500)) child.Kill();
            child.WaitForExit(2000);
            test.Join(1500);
        }
    }
}
