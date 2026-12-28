using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

class Fixture {
    [STAThread]
    public static void Main(string[] args) {
        string path=args[0];
        int seconds=int.Parse(args[1]);
        if(seconds<65 || seconds>300) throw new ArgumentOutOfRangeException();
        if(args.Length==2){Trial.Run(path,seconds);return;}
        using(var ack=System.Threading.EventWaitHandle.OpenExisting(args[3]))
        using(var log=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read))){
            var w=new Window{Title="DesktopLab - Native Test",Width=340,Height=160,Left=36,Top=70,ShowActivated=false};
            var field=new TextBox{MaxLength=3,Width=90,FontSize=18};
            var button=new Button{Content="Count",Width=90};
            var status=new TextBlock{Text="Background test",Margin=new Thickness(10)};
            var bar=new ProgressBar{Height=9,Maximum=1000};
            var panel=new StackPanel{Margin=new Thickness(8)};
            panel.Children.Add(field);panel.Children.Add(button);panel.Children.Add(status);panel.Children.Add(bar);
            w.Content=panel;
            log.WriteLine("epoch_ms,event,value,focus");
            Action<string,string> record=(kind,val)=>{
                log.WriteLine("{0},{1},{2},{3}",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),kind,val,w.IsActive||w.IsKeyboardFocusWithin?1:0);
                if(kind!="tick")log.Flush();
            };
            Func<string> token=()=>Regex.IsMatch(field.Text,@"\A[AB][0-9]{2}\z")?field.Text:"other";
            int count=0;
            w.Activated+=delegate{File.WriteAllText(path+".activated","1");record("activated","");};
            w.Deactivated+=delegate{record("deactivated","");};
            w.Loaded+=delegate{record("shown","");};
            field.TextChanged+=delegate{record("value",token());};
            button.Click+=delegate{record("click",(++count).ToString());record("delivered",token());ack.Set();status.Text="Delivered "+count;};
            var watch=Stopwatch.StartNew();
            long last=0;
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};
            timer.Tick+=delegate{
                long now=watch.ElapsedMilliseconds;
                record("tick",(now-last).ToString());last=now;bar.Value=now%1000;
                if(now>=seconds*1000)w.Close();
            };
            w.Closed+=delegate{timer.Stop();record("closed","");};
            timer.Start();
            new Application().Run(w);
        }
    }
}
