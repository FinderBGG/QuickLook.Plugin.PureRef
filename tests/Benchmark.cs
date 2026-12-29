using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// A WPF host with the same dimensions for both builds. Measure source handoff
// (not monitor scanout) in each fresh process and in subsequent opens.
internal static class Benchmark
{
    static Window window;
    static Type paneType;
    static string version;
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Pump(int ms)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=delegate{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    static void Run(string path,int run,int sample)
    {
        var process=Process.GetCurrentProcess();
        var start=process.TotalProcessorTime;
        var timer=Stopwatch.StartNew();
        var pane=(Grid)Activator.CreateInstance(paneType,new object[]{path});
        var surface=pane.Children.OfType<Grid>().Single();
        var image=surface.Children.OfType<Image>().Single();
        double thumb=-1,full=-1;
        var descriptor=DependencyPropertyDescriptor.FromProperty(Image.SourceProperty,typeof(Image));
        EventHandler changed=delegate{
            double now=timer.Elapsed.TotalMilliseconds;
            if(image.Source is BitmapSource && thumb<0)thumb=now;
            if(image.Source is DrawingImage && full<0)full=now;
        };
        descriptor.AddValueChanged(image,changed);
        window.Content=pane;
        while(full<0 && timer.ElapsedMilliseconds<20000)Pump(5);
        descriptor.RemoveValueChanged(image,changed);
        var board=paneType.GetField("board",Flags).GetValue(pane);
        if(thumb<0 || full<0 || board==null || (int)board.GetType().GetField("Images").GetValue(board)!=51 ||
           (int)board.GetType().GetField("Notes").GetValue(board)!=9)throw new Exception("Reference board incomplete");
        double cpu=(process.TotalProcessorTime-start).TotalMilliseconds;
        process.Refresh();
        long priv=process.PrivateMemorySize64,peak=process.PeakWorkingSet64;
        var fields=(string)paneType.GetProperty("LastTiming",Flags).GetValue(pane,null);
        Pump(190);
        var timing=paneType.GetProperty("TimingDetails",Flags);
        fields+=","+(timing==null?",,,,,,,,,":(string)timing.GetValue(pane,null));
        var draw=paneType.GetProperty("DrawingTiming",Flags);
        fields+=","+(draw==null?",,,,,":(string)draw.GetValue(pane,null));
        process.Refresh();
        long ready=process.WorkingSet64;
        ((IDisposable)pane).Dispose();
        window.Content=null;
        if(image.Source!=null)throw new Exception("source retained");
        Pump(120);
        Console.WriteLine("{0},{1},{2},{3:F2},{4:F2},{5:F2},{6:F2},{7:F2},{8:F2},{9}",run,version,sample,thumb,full,cpu,
            priv/1048576.0,peak/1048576.0,ready/1048576.0,fields);
    }
    [STAThread]static int Main(string[] args)
    {
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try
        {
            var assembly=Assembly.LoadFrom(args[0]);
            version=assembly.GetName().Version.ToString();
            if(version!="1.2.7.0" && version!="1.2.8.0")return 3;
            paneType=assembly.GetType("QuickLook.Plugin.PureRef.PreviewPane",true);
            window=new Window{Width=1080,Height=760,Left=-30000,Top=-30000,ShowInTaskbar=false,
                               ShowActivated=false,WindowStyle=WindowStyle.None};
            window.Show();Pump(180);
            int count=int.Parse(args[3]);
            for(int i=0;i<count;i++)Run(args[1],int.Parse(args[2]),i);
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
        finally{if(window!=null)window.Close();app.Shutdown();}
    }
}
