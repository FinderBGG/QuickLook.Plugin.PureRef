using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuickLook.Common.Plugin;

// One live window, direct IViewer switches and no collection between samples.
internal static class SwitchBench
{
    static Window win;
    static double previous,worst;
    static int reused;
    static void Pulse()
    {
        var ms=clock.Elapsed.TotalMilliseconds;
        if(previous!=0)worst=Math.Max(worst,ms-previous);
        previous=ms;
    }
    static IViewer plugin;
    static ContextObject context;
    static string version;
    static List<WeakReference> panes=new List<WeakReference>(),bases=new List<WeakReference>();
    static Stopwatch clock=new Stopwatch();
    static Process proc=Process.GetCurrentProcess();
    static void Pump(int ms)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);
    }
    static void Mark(int n,string key,string stage,double elapsed)
    {
        proc.Refresh();
        Console.WriteLine("{0},{1},{2},{3},{4:F2},{5:F2},{6:F2},{7:F2},{8:F2},{9:F2},{10},{11},{12},{13},{14},{15},{16:F2}",
            version,n,key,stage,clock.Elapsed.TotalMilliseconds,elapsed,proc.PrivateMemorySize64/1048576.0,
            proc.WorkingSet64/1048576.0,proc.PeakWorkingSet64/1048576.0,GC.GetTotalMemory(false)/1048576.0,
            proc.HandleCount,GC.CollectionCount(0),GC.CollectionCount(2),panes.Count(x=>x.IsAlive),bases.Count(x=>x.IsAlive),reused,worst);
        worst=0;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Open(int n,string key,string file,int count,int hold)
    {
        var t=Stopwatch.StartNew();
        plugin.Prepare(file,context);plugin.View(file,context);
        var pane=(Grid)context.ViewerContent;
        var img=pane.Children.OfType<Grid>().Single().Children.OfType<Image>().Single();
        Func<bool> complete=delegate{
            var board=pane.GetType().GetField("board",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(pane);
            return img.Source is DrawingImage && board!=null && (int)board.GetType().GetField("Images").GetValue(board)==count;
        };
        panes.Add(new WeakReference(pane));
        win.Content=pane;
        if(hold<0){Pump(-hold);return;}
        while(!(img.Source is DrawingImage) && t.ElapsedMilliseconds<20000)Pump(4);
        var elapsed=t.Elapsed.TotalMilliseconds;
        if(!complete())throw new Exception("Mismatch "+key);
        bases.Add(new WeakReference(img.Source));
        var info=(string)pane.GetType().GetProperty("LastTiming",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(pane,null);
        reused=info.Split(',').Length==8 && info.EndsWith(",1")?1:0;
        Mark(n,key,"ready",elapsed);Pump(hold);
        if(!complete())throw new Exception("Late update "+key);
        Mark(n,key,"visible",elapsed);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Close()
    {
        plugin.Cleanup();win.Content=null;context.ViewerContent=null;
    }
    [STAThread]static int Main(string[] args)
    {
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try
        {
            var a=Assembly.LoadFrom(args[0]);version=a.GetName().Version.ToString();
            plugin=(IViewer)Activator.CreateInstance(a.GetType("QuickLook.Plugin.PureRef.Plugin",true));
            plugin.Init();context=new ContextObject();
            win=new Window{Width=1080,Height=760,Left=-30000,Top=-30000,ShowInTaskbar=false,ShowActivated=false,WindowStyle=WindowStyle.None};
            win.Show();Pump(170);
            var keys=new[]{"real","photos","alpha","small"};
            var counts=new[]{51,24,16,1};
            var paths=keys.Select(k=>k=="real"?args[1]:Path.Combine(args[2],k+".pur")).ToArray();
            Console.WriteLine("version,index,board,phase,clock_ms,open_ms,private_mib,working_mib,peak_mib,managed_mib,handles,gen0,gen2,panes,drawings,reused,max_tick_gap_ms");
            clock.Start();Mark(0,"none","start",0);
            var tick=new DispatcherTimer(DispatcherPriority.Normal){Interval=TimeSpan.FromMilliseconds(12)};
            tick.Tick+=delegate{Pulse();};tick.Start();
            int rounds=int.Parse(args[3]);
            for(int i=0;i<rounds*4;i++)Open(i+1,keys[i%4],paths[i%4],counts[i%4],110);
            Pump(1600);Mark(0,"small","holdSmall",0);
            for(int i=0;i<24;i++)Open(i+1,keys[i%3],paths[i%3],counts[i%3],-24);
            Open(0,"small",paths[3],1,400);Mark(0,"small","burst",0);
            Open(0,"real",paths[0],51,150);
            Close();Mark(0,"none","close",0);
            Pump(1500);Mark(0,"none","idle1500",0);
            Pump(2300);Mark(0,"none","idle3800",0);
            if(args.Length>4 && args[4]=="1"){
                Pump(1200);Mark(0,"none","idle5000",0);
                Pump(25000);Mark(0,"none","idle30000",0);
            }
            tick.Stop();
            // Only after all performance measurements establish whether references are collectible.
            for(int i=0;i<3;i++){GC.Collect();GC.WaitForPendingFinalizers();Pump(120);}
            Mark(0,"none","diagnosticGC",0);
            if(panes.Any(x=>x.IsAlive)||bases.Any(x=>x.IsAlive))throw new Exception("unreleased viewer or drawing");
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e.GetBaseException().Message);return 1;}
        finally{win.Close();app.Shutdown();}
    }
}
