using System;
using System.IO;
using System.Windows;
using QuickLook.Common.Plugin;

[assembly: System.Reflection.AssemblyTitle("PureRef Preview for QuickLook")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("QuickLookPureRef.Tests")]
namespace QuickLook.Plugin.PureRef
{
    public sealed class Plugin : IViewer
    {
        PreviewPane pane;
        public int Priority { get { return 10; } }
        public void Init() {}
        public bool CanHandle(string path)
        {
            if(string.IsNullOrWhiteSpace(path) || !path.EndsWith(".pur",StringComparison.OrdinalIgnoreCase))return false;
            try
            {
                return path.IndexOfAny(Path.GetInvalidPathChars())<0 &&
                       string.Equals(Path.GetExtension(path),".pur",StringComparison.OrdinalIgnoreCase) &&
                       !Directory.Exists(path);
            }
            catch(ArgumentException){return false;}
            catch(NotSupportedException){return false;}
            catch(PathTooLongException){return false;}
        }
        public void Prepare(string path,ContextObject context)
        {
            context.PreferredSize=new Size(1080,760);
            context.Theme=PreviewTools.Theme;
            context.CanResize=true;
            context.FullWindowDragging=false;
        }
        public void View(string path,ContextObject context)
        {
            Cleanup();
            pane=new PreviewPane(path,context,null);
            context.ViewerContent=pane;
            context.Title=Path.GetFileName(path);
            context.IsBusy=false;
        }
        public void Cleanup()
        {
            var old=pane;
            pane=null;
            if(old!=null)
            {
                if(old.Dispatcher.CheckAccess())old.Dispose();
                else if(!old.Dispatcher.HasShutdownStarted)old.Dispatcher.BeginInvoke(new Action(old.Dispose));
            }
        }
    }
}
