using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using QuickLook.Plugin.PureRef;

internal static class BranchTests
{
    static int count;
    static void Check(bool ok,string key){if(!ok)throw new Exception(key);Console.WriteLine("PASS "+key);count++;}
    static string TextOf(Drawing drawing)
    {
        var glyph=drawing as GlyphRunDrawing;
        if(glyph!=null)return new string(glyph.GlyphRun.Characters.ToArray());
        var group=drawing as DrawingGroup;
        return group==null?"":string.Concat(group.Children.Select(TextOf));
    }
    static string Render(string markup)
    {
        var g=(DrawingGroup)RichNote.Render(markup,null,null,-1);
        return TextOf(g);
    }
    static void Pump()
    {
        var f=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(35)};
        timer.Tick+=delegate{timer.Stop();f.Continue=false;};timer.Start();Dispatcher.PushFrame(f);
    }
    [STAThread] static int Main(string[] args)
    {
        // These fixtures assert the exact original Chinese diagnostics.
        System.Threading.Thread.CurrentThread.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("zh-CN");
        try
        {
            string dir=args[0],scene=Path.Combine(dir,"extended.pur");
            Check(Render("<body><span>alpha</span> <span>beta</span></body>")=="alpha beta","T02/T03 inline whitespace");
            Check(Render("<body><p>x<br>y</p><style>no</style><script>no</script></body>")=="xy","T02/T03 nodes excluded");
            Check(Render("<body><p>x & y</p><style>no</style></body>")=="x & y","T02/T03 tolerant fallback");
            Check(RichNote.Render("x",null,null,double.PositiveInfinity).Bounds.Width<1000,"T01 width normalized");
            var malformed=SceneLoader.Load(Path.Combine(dir,"note-size-unsupported.pur"),CancellationToken.None);
            Check(malformed.Notes==1 && malformed.Images==1,"T01 bad width isolated");
            bool correct=false;
            try{SceneLoader.Load(Path.Combine(dir,"full-linked.pur"),CancellationToken.None);}catch(PreviewFailure e){correct=e.Message.Contains("外链 1");}
            Check(correct,"G02 empty board has cause");
            var app=new Application();
            var pane=new PreviewPane(scene);
            var win=new Window{Width=900,Height=500,ShowActivated=false,ShowInTaskbar=false,Left=-30000,Top=-30000,Content=pane};
            win.Show();
            for(int n=0;n<200 && pane.State!=Stage.Full;n++)Pump();
            Check(pane.State==Stage.Full && !pane.Children.OfType<DockPanel>().Any() &&
                pane.Board.Skipped==1 && pane.Board.Detail.Contains("外链 1"),"linked image omitted, no status bar");
            pane.Dispose();
            pane=new PreviewPane(scene);
            win.Content=pane;
            for(int n=0;n<200 && pane.State!=Stage.Full;n++)Pump();
            Check(pane.State==Stage.Full && pane.Board.Images==1 && pane.Board.Notes==1 &&
                pane.Children.OfType<TextBlock>().All(x=>!x.IsVisible),"no passive content notices");
            pane.Dispose();win.Close();app.Shutdown();
            Console.WriteLine("Branch checks: "+count);return 0;
        }
        catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
