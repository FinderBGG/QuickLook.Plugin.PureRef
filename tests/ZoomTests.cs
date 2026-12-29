using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using QuickLook.Plugin.PureRef;

internal static class ZoomTests
{
    static Window window;
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static readonly List<WeakReference> bases=new List<WeakReference>(),details=new List<WeakReference>(),panels=new List<WeakReference>();
    static void Pump(int ms)
    {
        var f=new DispatcherFrame();
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=delegate{timer.Stop();f.Continue=false;};timer.Start();Dispatcher.PushFrame(f);
    }
    static void Wait(Func<bool> ready)
    {
        var t=Stopwatch.StartNew();
        while(!ready() && t.ElapsedMilliseconds<15000)Pump(3);
        if(!ready())throw new TimeoutException("Timed out waiting for preview");
    }
    static void Fit(PreviewPane p)
    {
        var twice=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
            Environment.TickCount,System.Windows.Input.MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonDownEvent};
        typeof(System.Windows.Input.MouseButtonEventArgs).GetProperty("ClickCount").SetValue(twice,2,null);
        p.Children.OfType<Grid>().Single().RaiseEvent(twice);
        if(!twice.Handled)throw new Exception("reset gesture ignored");
    }
    static void Mark(int n,string stage,double elapsed)
    {
        using(var p=Process.GetCurrentProcess())
            Console.WriteLine("SAMPLE,{0},{1},{2:F2},{3:F2},{4:F2},{5:F2}",n,stage,elapsed,p.PrivateMemorySize64/1048576.0,p.WorkingSet64/1048576.0,p.PeakWorkingSet64/1048576.0);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string path,int iteration)
    {
        var clock=Stopwatch.StartNew();
        var pane=new PreviewPane(path);
        window.Content=pane;
        var area=pane.Children.OfType<Grid>().Single();
        var image=area.Children.OfType<Image>().Single();
        var view=(ViewportState)typeof(PreviewPane).GetField("view",Flags).GetValue(pane);
        Wait(()=>pane.State==Stage.Full);
        Mark(iteration,"full",clock.Elapsed.TotalMilliseconds);
        Pump(160);
        var initial=image.Source;
        panels.Add(new WeakReference(pane));
        bases.Add(new WeakReference(initial));
        clock.Restart();
        view.Wheel(1825,new Point(area.ActualWidth/2,area.ActualHeight/2),area.RenderSize,image.RenderSize);
        typeof(PreviewPane).GetMethod("Apply",Flags).Invoke(pane,null);
        Wait(()=>image.Source!=initial && image.Source is DrawingImage);
        Mark(iteration,"detail",clock.Elapsed.TotalMilliseconds);
        details.Add(new WeakReference(image.Source));
        Pump(85);
        clock.Restart();
        Fit(pane);
        Wait(()=>image.Source==initial);
        Mark(iteration,"fit",clock.Elapsed.TotalMilliseconds);
        if(!((MatrixTransform)image.RenderTransform).Matrix.IsIdentity)throw new Exception("fit did not reset the view");
        pane.Dispose();window.Content=null;Pump(170);
        if(image.Source!=null || pane.State!=Stage.Closed || WorkQueue.Available!=1)throw new Exception("stale image or worker");
        Mark(iteration,"closed",0);
    }
    static void Check(List<WeakReference> items,string name)
    {
        int held=items.Count(r=>r.IsAlive);
        Console.WriteLine("CHECK "+name+" "+held+"/"+items.Count+" retained after diagnostic GC");
        if(held!=0)throw new Exception("old "+name+" still held");
        Console.WriteLine("PASS "+name+" collectible");
    }
    [STAThread]static int Main(string[] args)
    {
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        window=new Window{Width=1080,Height=760,Left=-30000,Top=-30000,ShowActivated=false,ShowInTaskbar=false,WindowStyle=WindowStyle.None};
        try
        {
            window.Show();Pump(160);
            Console.WriteLine("SAMPLE,iteration,stage,ms,private_mib,working_set_mib,peak_ws_mib");
            Mark(0,"start",0);
            for(int i=1;i<=12;i++)Run(args[0],i);
            Console.WriteLine("PASS 12 complete open, center zoom, fit and dispose cycles");
            Pump(1500);Mark(12,"idle",0);
            // Test-only probe for strong references. No forcing collection between iterations.
            for(int i=0;i<3;i++){GC.Collect();GC.WaitForPendingFinalizers();Pump(180);}
            Mark(12,"collected",0);
            Check(details,"details");Check(bases,"bases");Check(panels,"panels");
            return 0;
        }
        catch(Exception e){Console.WriteLine(e);return 1;}
        finally{window.Close();app.Shutdown();}
    }
}
