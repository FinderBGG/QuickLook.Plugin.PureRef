using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using QuickLook.Common.Helpers;
using QuickLook.Common.Plugin;
using Forms=System.Windows.Forms;
[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.6.2")]

internal static class HostWindow
{
    static Application app;
    static Type type;
    static Window window;
    static int checks;
    static Exception failure;
    static readonly BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int hgt,uint flags);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    static void Check(bool ok,string what)
    {
        if(!ok)throw new Exception(what);
        Console.WriteLine("PASS "+what);checks++;
    }
    static void Pump(int milliseconds)
    {
        var f=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(milliseconds)};
        timer.Tick+=delegate{timer.Stop();f.Continue=false;};
        timer.Start();Dispatcher.PushFrame(f);
        if(failure!=null)throw failure;
    }
    static void Until(Func<bool> cond)
    {
        var timer=Stopwatch.StartNew();
        while(!cond() && timer.ElapsedMilliseconds<20000)Pump(30);
        if(!cond())throw new TimeoutException("Host window not ready");
    }
    // Exercise the installed ViewerWindow in a private layout without
    // starting a second tray instance or changing any user preference.
    sealed class Preview : IViewer
    {
        readonly IViewer plugin;
        internal Grid Pane;
        public Preview(IViewer p){plugin=p;}
        public int Priority{get{return plugin.Priority;}}
        public void Init(){plugin.Init();}
        public bool CanHandle(string path){return plugin.CanHandle(path);}
        public void Prepare(string path,ContextObject context){plugin.Prepare(path,context);}
        public void View(string path,ContextObject context){
            plugin.View(path,context);
            Pane=(Grid)context.ViewerContent;
            if(Pane.Children.OfType<DockPanel>().Any())throw new Exception("unexpected footer");
        }
        public void Cleanup(){plugin.Cleanup();}
    }
    static Image Pic(Grid p){return p.Children.OfType<Grid>().Single().Children.OfType<Image>().Single();}
    static Preview Show(Assembly plugin,string path)
    {
        var p=new Preview((IViewer)Activator.CreateInstance(plugin.GetExportedTypes().Single(t=>typeof(IViewer).IsAssignableFrom(t))));
        p.Init();if(!p.CanHandle(path))throw new Exception("unhandled");
        Action<string,ExceptionDispatchInfo> error=(s,e)=>failure=e.SourceException;
        type.GetMethod("BeginShow",Flags).Invoke(window,new object[]{p,path,error});
        Until(()=>p.Pane!=null && p.Pane.IsLoaded && Pic(p.Pane).Source is DrawingImage);
        Check(window.IsVisible && ((ContextObject)type.GetProperty("ContextObject",Flags).GetValue(window,null)).ViewerContent==p.Pane,"real ViewerWindow.BeginShow -> IViewer -> full drawing");
        Pump(60);
        var tools=p.Pane.Children.OfType<StackPanel>().Single();
        var buttons=tools.Children.OfType<Button>().Where(b=>b.IsVisible).ToArray();
        Check(buttons.Length==3 && buttons.All(b=>b.ActualWidth==24 && b.ActualHeight==24 && b.Style!=null &&
              b.Style==b.TryFindResource("CaptionButtonStyle")),"three native caption templates");
        Check(!p.Pane.Children.OfType<TextBlock>().Any(b=>b.IsVisible) &&
              p.Pane.Children.OfType<Grid>().Single().RenderSize==p.Pane.RenderSize,"full client area without labels");
        return p;
    }
    static void NewWindow(bool visible)
    {
        window=(Window)Activator.CreateInstance(type,true);
        window.ShowActivated=false;window.ShowInTaskbar=false;window.Topmost=false;
        if(!visible)window.Opacity=0;
    }
    static void Install(string root,string package,string version)
    {
        var lib=Assembly.LoadFrom(Path.Combine(root,"QuickLook.Plugin","QuickLook.Plugin.PluginInstaller","QuickLook.Plugin.PluginInstaller.dll"));
        var path=(string)lib.GetType("QuickLook.Plugin.PluginInstaller.App",true)
            .GetProperty("UserPluginPath",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).GetValue(null,null);
        string target=Path.Combine(root,"UserData","QuickLook.Plugin");
        Check(string.Equals(Path.GetFullPath(path).TrimEnd('\\'),target,StringComparison.OrdinalIgnoreCase),"installer uses private portable plugin path");
        var control=(IViewer)Activator.CreateInstance(lib.GetType("QuickLook.Plugin.PluginInstaller.Plugin",true));
        control.Init();
        Check(control.CanHandle(package),"QuickLook.Plugin.PluginInstaller accepts "+version);
        NewWindow(false);
        var context=(ContextObject)type.GetProperty("ContextObject",Flags).GetValue(window,null);
        Action<string,ExceptionDispatchInfo> error=(s,e)=>failure=e.SourceException;
        type.GetMethod("BeginShow",Flags).Invoke(window,new object[]{control,package,error});
        Until(()=>context.ViewerContent!=null && context.ViewerContent.GetType().Name=="PluginInfoPanel");
        var panel=context.ViewerContent;
        var pt=panel.GetType();
        Check((string)pt.GetField("_namespace",Flags).GetValue(panel)=="QuickLook.Plugin.PureRef","installer parsed expected namespace");
        var install=(Button)pt.GetField("btnInstall",Flags).GetValue(panel);
        var restart=(Button)pt.GetField("btnRestart",Flags).GetValue(panel);
        if(!install.IsEnabled)throw new Exception("Install was disabled");
        install.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,install));
        Until(()=>restart.Visibility==Visibility.Visible);
        var plugin=Path.Combine(target,"QuickLook.Plugin.PureRef","QuickLook.Plugin.PureRef.dll");
        Check(File.Exists(plugin) && AssemblyName.GetAssemblyName(plugin).Version.ToString()==version,"installer wrote "+version);
        window.Close();Pump(150);
    }
    static void CheckScreen(Forms.Screen s,Grid pane,bool text=false)
    {
        var h=new WindowInteropHelper(window).Handle;
        var r=s.WorkingArea;
        int w=Math.Min(760,r.Width-40),height=Math.Min(480,r.Height-40);
        if(!SetWindowPos(h,IntPtr.Zero,r.Left+(r.Width-w)/2,r.Top+(r.Height-height)/2,w,height,0x14))throw new Exception("Move test window");
        Pump(450);
        var actual=Forms.Screen.FromHandle(h);
        var dpi=GetDpiForWindow(h);
        var scale=VisualTreeHelper.GetDpi(pane);
        var screen=new RenderTargetBitmap((int)Math.Ceiling(pane.ActualWidth*scale.DpiScaleX),(int)Math.Ceiling(pane.ActualHeight*scale.DpiScaleY),dpi,dpi,PixelFormats.Pbgra32);
        screen.Render(pane);
        var buffer=new byte[screen.PixelWidth*screen.PixelHeight*4];
        screen.CopyPixels(buffer,screen.PixelWidth*4,0);
        int colored=0;
        for(int i=0;i<buffer.Length;i+=4)
            if(text?(buffer[i]>180 && buffer[i+1]>180 && buffer[i+2]>180):(buffer[i]>200 && buffer[i+2]<80))colored++;
        Check(actual.DeviceName==s.DeviceName && Math.Abs(dpi-scale.DpiScaleX*96)<1 && colored>200 && Pic(pane).Source is DrawingImage,
            "monitor "+(s.Primary?"primary":"secondary")+" correct="+(actual.DeviceName==s.DeviceName)+" dpi="+dpi+" wpf="+(scale.DpiScaleX*96)+(text?" bright_pixels=":" blue_pixels=")+colored+" layout="+screen.PixelWidth+"x"+screen.PixelHeight);
    }
    static void Run(string[] args)
    {
        string cwd=AppDomain.CurrentDomain.BaseDirectory;
        if(!File.Exists(Path.Combine(cwd,"portable.lock")))throw new Exception("Require portable test layout");
        var host=Assembly.LoadFrom(Path.Combine(cwd,"QuickLook.exe"));
        Check(SettingHelper.IsPortableVersion() && Path.GetFullPath(SettingHelper.LocalDataPath).StartsWith(cwd,StringComparison.OrdinalIgnoreCase),"isolated QuickLook UserData");
        app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.DispatcherUnhandledException+=(o,e)=>{e.Handled=true;failure=e.Exception;};
        foreach(var lib in new[]{"Wpf.Ui","Wpf.Ui.Violeta"})
        {
            var a=Assembly.LoadFrom(Path.Combine(cwd,lib+".dll"));
            foreach(var key in new[]{"ThemesDictionary","ControlsDictionary"})
                app.Resources.MergedDictionaries.Add((ResourceDictionary)Activator.CreateInstance(a.GetType(lib+".Markup."+key,true)));
        }
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/QuickLook.Common;component/Styles/ScrollBarStyleDictionary.xaml",UriKind.Relative)});
        var fontRoot=new Uri("pack://application:,,,/QuickLook;component/");
        app.Resources["SegoeFluent"]=new FontFamily(fontRoot,"./Fonts/#Segoe Fluent Icons");
        app.Resources["SegoeMDL2"]=new FontFamily(fontRoot,"./Fonts/#Segoe MDL2 Assets");
        type=host.GetType("QuickLook.ViewerWindow",true);
        if(args.Length==4 && args[1]=="install"){
            Install(cwd,args[2],args[3]);return;
        }
        var plugin=Assembly.LoadFrom(Path.Combine(cwd,"UserData","QuickLook.Plugin","QuickLook.Plugin.PureRef","QuickLook.Plugin.PureRef.dll"));
        Check(plugin.GetName().Version.ToString()=="1.2.8.0","delivery DLL "+plugin.GetName().Version+" / QuickLook "+host.GetName().Version);
        bool show=args.Length>1 && args[1]=="visible";
        NewWindow(show);
        var p=Show(plugin,Path.Combine(args[0],"ties.pur"));
        var screens=Forms.Screen.AllScreens.OrderBy(s=>!s.Primary).ToList();
        foreach(var s in screens)CheckScreen(s,p.Pane);
        if(screens.Count>1)CheckScreen(screens[0],p.Pane);
        var next=Show(plugin,Path.Combine(args[0],"ties-group.pur"));
        Pump(100);
        Check(!p.Pane.IsLoaded && Pic(p.Pane).Source==null,"previous file unloaded");
        var strokes=Show(plugin,Path.Combine(args[0],"ink.pur"));
        var art=(DrawingImage)Pic(strokes.Pane).Source;
        Check(art.IsFrozen && art.Drawing.Bounds==new Rect(0,0,400,380) && !next.Pane.IsLoaded,"drawings only and saved extent");
        var notes=Show(plugin,Path.Combine(args[0],"note-geometry.pur"));
        foreach(var s in screens)CheckScreen(s,notes.Pane,true);
        window.Close();Pump(200);
        Check(!next.Pane.IsLoaded && Pic(next.Pane).Source==null && Pic(notes.Pane).Source==null &&
            Pic(strokes.Pane).Source==null,"close releases viewer including vector-only scene");
        NewWindow(show);
        var last=Show(plugin,Path.Combine(args[0],"cultures.pur"));
        foreach(var s in screens)CheckScreen(s,last.Pane,true);
        if(screens.Count>1)CheckScreen(screens[0],last.Pane,true);
        window.Close();Pump(180);
        Check(!last.Pane.IsLoaded && Pic(last.Pane).Source==null,"reopen and close");
        Console.WriteLine("Window checks: "+checks);
    }
    [STAThread]static int Main(string[] args)
    {
        try{Run(args);return 0;}
        catch(Exception e){Console.WriteLine(e.GetBaseException());return 1;}
        finally{if(app!=null)app.Shutdown();}
    }
}
