using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using QuickLook.Common.Plugin;

internal static class PackageLoad
{
    [STAThread] static int Main(string[] args)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try
        {
            var dll=Directory.GetFiles(args[0],"QuickLook.Plugin.*.dll",SearchOption.AllDirectories).Single();
            var assembly=Assembly.LoadFrom(dll);
            var version=assembly.GetName().Version.ToString();
            if(version!=args[1])throw new InvalidDataException("wrong assembly");
            Type t=assembly.GetExportedTypes().Single(type=>typeof(IViewer).IsAssignableFrom(type));
            var viewer=(IViewer)Activator.CreateInstance(t);
            var context=new ContextObject();
            viewer.Init();
            if(!viewer.CanHandle(args[2]))throw new InvalidOperationException("not selected");
            viewer.Prepare(args[2],context);
            viewer.View(args[2],context);
            var p=(Grid)context.ViewerContent;
            if(version=="1.2.8.0" && (p.Children.OfType<DockPanel>().Any() ||
                p.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Count()!=3))
                throw new InvalidDataException("Unexpected preview actions");
            var window=new Window {Width=700,Height=400,ShowInTaskbar=false,ShowActivated=false,WindowStyle=WindowStyle.None,Left=-30000,Top=-30000,Content=p};
            window.Show();
            var img=p.Children.OfType<Grid>().Single().Children.OfType<Image>().Single();
            for(int i=0;i<300 && !(img.Source is DrawingImage);i++)
            {
                var frame=new DispatcherFrame();
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(25)};
                timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);
            }
            if(!(img.Source is DrawingImage))throw new InvalidOperationException("no full scene");
            viewer.Cleanup();viewer.Cleanup();
            if(img.Source!=null)throw new InvalidOperationException("not cleaned");
            window.Close();
            Console.WriteLine("PASS isolated IViewer discovery / full image / cleanup "+version);
            return 0;
        }
        catch(Exception ex){Console.WriteLine(ex);return 1;}
        finally{app.Shutdown();}
    }
}
