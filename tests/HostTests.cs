using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.PureRef;

internal static class HostTests
{
    static int passes;
    static string dir;
    static Window window;
    static Application app;
    static Plugin plugin;
    static ContextObject context;
    static string Case(string key) {return Path.Combine(dir,key+".pur");}
    static void Check(bool match,string message)
    {
        if(!match)throw new Exception("FAIL "+message);
        passes++;Console.WriteLine("PASS "+message);
    }
    static void Pump(int ms)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=delegate{timer.Stop();frame.Continue=false;};
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
    static void Wait(Func<bool> until,string label)
    {
        var clock=Stopwatch.StartNew();
        while(!until() && clock.ElapsedMilliseconds<30000)Pump(15);
        if(!until())throw new Exception("Timeout: "+label);
    }
    static PreviewPane View(string file)
    {
        plugin.Prepare(file,context);
        plugin.View(file,context);
        var p=(PreviewPane)context.ViewerContent;
        window.Content=p;
        return p;
    }
    static Grid Viewport(PreviewPane p){return p.Children.OfType<Grid>().Single();}
    static Image Picture(PreviewPane p){return Viewport(p).Children.OfType<Image>().Single();}
    static StackPanel Actions(PreviewPane p){return p.Children.OfType<StackPanel>().Single();}
    static TextBlock Error(PreviewPane p){return Viewport(p).Children.OfType<TextBlock>().Single();}
    static Matrix Transform(PreviewPane p){return ((MatrixTransform)Picture(p).RenderTransform).Matrix;}
    static MouseWheelEventArgs Wheel(PreviewPane p,int delta)
    {
        var e=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta){RoutedEvent=UIElement.MouseWheelEvent};
        Viewport(p).RaiseEvent(e);
        return e;
    }
    static void Fit(PreviewPane p)
    {
        var twice=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
            Environment.TickCount,System.Windows.Input.MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonDownEvent};
        typeof(System.Windows.Input.MouseButtonEventArgs).GetProperty("ClickCount").SetValue(twice,2,null);
        p.Children.OfType<Grid>().Single().RaiseEvent(twice);
        if(!twice.Handled)throw new Exception("reset gesture ignored");
    }
    static bool Near(double a,double b){return Math.Abs(a-b)<0.00001;}
    static void DispatcherOwnership()
    {
        var dispatcher=window.Dispatcher;
        foreach(var key in new[]{"thumb-good","thumb-fallback","corrupt"})
        {
            var stage=Stage.Idle;
            bool allOnOwner=true;
            using(var session=new PreviewSession(Case(key),dispatcher,result=>{
                allOnOwner&=dispatcher.CheckAccess();
                stage=result.Stage;
            }))
            {
                var original=SynchronizationContext.Current;
                try
                {
                    SynchronizationContext.SetSynchronizationContext(null);
                    session.Attach();
                }
                finally{SynchronizationContext.SetSynchronizationContext(original);}
                Wait(()=>session.Pending.IsCompleted,"dispatcher handoff");
                session.Pending.GetAwaiter().GetResult();
                Pump(25);
                Stage wanted=key=="corrupt"?Stage.Error:(key=="thumb-good"?Stage.Full:Stage.Fallback);
                Check(allOnOwner && stage==wanted,"explicit UI dispatcher for "+key);
            }
        }
    }
    static int CheckStreams(Drawing source)
    {
        var group=source as DrawingGroup;
        if(group!=null)return group.Children.Sum(child=>CheckStreams(child));
        var draw=source as ImageDrawing;
        if(draw==null)return 0;
        var image=(System.Windows.Media.Imaging.BitmapImage)draw.ImageSource;
        if(!(image.StreamSource is DetachedStream) || image.StreamSource.CanRead)
            throw new Exception("compressed input retained");
        return 1;
    }
    static void Geometry()
    {
        foreach(double screen in new[]{1,1.25,1.5})
        foreach(var size in new[]{new Size(800,200),new Size(130,600),new Size(600,600)})
        {
            var v=new ViewportState();
            var frame=new Size(800,600);
            var mouse=new Point(650/screen,350/screen);
            var origin=new Vector((frame.Width-size.Width)/2,(frame.Height-size.Height)/2);
            v.Pan(new Vector(53,-14),size);
            var inverse=v.MatrixFor(size);
            inverse.Invert();
            var local=inverse.Transform(mouse-origin);
            double worst=0;
            foreach(var delta in new[]{60,60,120,120,-240,-120})
            {
                v.Wheel(delta,mouse,frame,size);
                worst=Math.Max(worst,((v.MatrixFor(size).Transform(local)+origin)-mouse).Length);
            }
            Check(worst<.01 && Near(v.Scale,1),"anchor and panning arithmetic "+size+" x"+screen);
        }
    }
    static void Interaction(string key)
    {
        var p=View(Case(key)); Wait(()=>p.State==Stage.Full,key);Pump(35);
        var v=Viewport(p);var im=Picture(p);
        var local=new Point(im.ActualWidth/2,im.ActualHeight/2);
        var before=im.TranslatePoint(local,v);
        var ev=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,120){RoutedEvent=UIElement.MouseWheelEvent};
        var anchor=ev.GetPosition(v);
        v.RaiseEvent(ev);
        var after=im.TranslatePoint(local,v);
        Check((after-(anchor+(before-anchor)*1.2)).Length<1 && ev.Handled,"live WPF zoom pivot "+key);
        Wheel(p,0); Check(Near(Transform(p).M11,1.2),"zero delta no change");
        Fit(p);Wheel(p,60);Wheel(p,60);Check(Near(Transform(p).M11,1.2),"two fractional wheel deltas");
        window.Width+=5;Pump(90);Check(Near(Transform(p).M11,1.2),"resize preserves manual zoom");
        Check(Wheel(p,12000).Handled && Wheel(p,120).Handled && Near(Transform(p).M11,32),"upper clamp");
        Check(Wheel(p,-12000).Handled && Wheel(p,-120).Handled && Near(Transform(p).M11,.2),"lower clamp");
        Fit(p);
        Check(Transform(p).IsIdentity,"fit reset");
        Wheel(p,120);
        var twice=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
            {RoutedEvent=UIElement.MouseLeftButtonDownEvent};
        typeof(MouseButtonEventArgs).GetProperty("ClickCount").SetValue(twice,2,null);
        v.RaiseEvent(twice);
        Check(twice.Handled && Transform(p).IsIdentity,"WPF double click reset");
        for(int i=0;i<10;i++)
        {
            window.Content=null;Wait(()=>p.State==Stage.Idle,"unloaded");
            if(im.Source!=null)throw new Exception("detached source retained");
            window.Content=p;Wait(()=>p.State==Stage.Full,"reattach");
            if(im.Source==null)throw new Exception("reattach blank");
        }
        Check(true,"ten unload / reload cycles "+key);
    }
    static void Run(string[] args)
    {
        Geometry();
        dir=args[0];
        app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        window=new Window {Width=900,Height=480,Left=-30000,Top=-30000,ShowInTaskbar=false,ShowActivated=false,WindowStyle=WindowStyle.None};
        window.Show();
        context=new ContextObject();
        plugin=new Plugin();plugin.Init();
        var p=View(Case("thumb-bad"));
        Wait(()=>p.State==Stage.Full,"bad thumbnail");
        Check(Picture(p).Source is DrawingImage && p.Board.Images==1,"bad thumbnail continues to scene");
        Check(context.Title.EndsWith(": thumb-bad.pur") && context.Theme==Themes.Dark && context.CanResize && !context.FullWindowDragging &&
            !context.IsBusy && context.PreferredSize.Width==1080 && context.PreferredSize.Height==760,"QuickLook context handoff");
        foreach(string key in new[]{"thumb-fallback","thumb-only","full-linked"})
        {
            p=View(Case(key));
            Wait(()=>p.State==Stage.Fallback,key);
            Check(Picture(p).Source!=null && !Error(p).IsVisible && p.Board==null &&
                !p.Children.OfType<TextBlock>().Any(b=>b.IsVisible),"quiet thumbnail fallback "+key);
        }
        p=View(Case("corrupt"));Wait(()=>p.State==Stage.Error,"corrupt");
        Check(Picture(p).Source==null && Error(p).Text=="无法预览" && Error(p).Visibility==Visibility.Visible,"no stale content on error");
        window.Width=305;Pump(80);
        Check(!Actions(p).IsVisible && !p.Children.OfType<DockPanel>().Any() && Error(p).ActualWidth>0,"narrow error state without controls");
        window.Width=900;Pump(50);
        Interaction("thumb-good");Interaction("sample-portrait");
        if(args.Length>1)
        {
            p=View(args[1]);Wait(()=>p.State==Stage.Thumbnail,"real thumbnail");Pump(40);
            Wheel(p,120);
            Wait(()=>p.State==Stage.Full,"HD replacement");Pump(80);
            Check(Near(Transform(p).M11,1.2) && p.Board.Images==51,"manual zoom survives real HD replacement");
            Check(CheckStreams(((DrawingImage)Picture(p).Source).Drawing)==51,"all 51 real compressed inputs disconnected");
            p=View(args[1]);Wait(()=>p.State==Stage.Full,"real reopen");
            Check(p.Board.Images==51,"immediate real reopen still complete");
            plugin.Cleanup();window.Content=null;Pump(1650);
            p=View(args[1]); Wait(()=>p.State==Stage.Thumbnail,"real thumbnail before cancel");
            window.Content=null;Wait(()=>p.State==Stage.Idle,"real load detached");
            window.Content=p;Wait(()=>p.State==Stage.Full,"real load attached");
            Check(Picture(p).Source is DrawingImage,"real in-flight unload and reattach");
        }
        var old=new System.Collections.Generic.List<PreviewPane>();
        for(int i=0;i<20;i++)
        {
            p=View(Case(i%2==0?"items-10000":"thumb-bad"));
            old.Add(p); Pump(4);
        }
        p=View(Case("sample-portrait"));Wait(()=>p.State==Stage.Full,"last state");Pump(100);
        Check(old.All(x=>x.State==Stage.Closed && Picture(x).Source==null) &&
            Picture(p).Source.Height>Picture(p).Source.Width,"20 rapid changes, last result wins");
        plugin.Cleanup();plugin.Cleanup();Pump(100);
        Check(p.State==Stage.Closed && Picture(p).Source==null,"idempotent host cleanup");
        var early=new PreviewPane(Case("thumb-good"));early.Dispose();window.Content=early;Pump(100);
        Check(early.State==Stage.Closed && Picture(early).Source==null,"no work after dispose");
        Wait(()=>!Directory.Exists(SceneSnapshot.Root) || !Directory.EnumerateDirectories(SceneSnapshot.Root).Any(),"database cleanup");
        Check(true,"no outstanding preview snapshots");
        DispatcherOwnership();
    }
    [STAThread] static int Main(string[] args)
    {
        // These fixtures assert the exact original Chinese diagnostics.
        System.Threading.Thread.CurrentThread.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("zh-CN");
        try{Run(args);Console.WriteLine("Host checks: "+passes);return 0;}
        catch(Exception e){Console.WriteLine(e);return 1;}
        finally{if(plugin!=null)plugin.Cleanup();if(window!=null)window.Close();if(app!=null)app.Shutdown();}
    }
}
