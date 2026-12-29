using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.PureRef;

internal static class ClassicTests
{
    static int count;
    static void Check(bool ok,string message)
    {
        if(!ok)throw new Exception("FAIL "+message);
        count++;Console.WriteLine("PASS "+message);
    }
    static void Pump(int ms)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=delegate{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    static void Click(Button b)
    {
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
        Pump(50);
    }
    static uint Pixel(BitmapSource bmp,double x,double y)
    {
        var bytes=new byte[4];
        bmp.CopyPixels(new Int32Rect((int)(bmp.PixelWidth*x),(int)(bmp.PixelHeight*y),1,1),bytes,4,0);
        return BitConverter.ToUInt32(bytes,0);
    }
    static void Background(Grid pane,uint color,uint board)
    {
        pane.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)pane.ActualWidth,(int)pane.ActualHeight,96,96,PixelFormats.Pbgra32);
        bmp.Render(pane);
        for(int y=2;y<15;y++)for(int x=2;x<96;x++)
            if(Pixel(bmp,x*.01,y*.01)!=color)throw new Exception("Wrong outer background");
        Check(Pixel(bmp,180.0/560,.5)==board && Pixel(bmp,380.0/560,.5)==board &&
            Pixel(bmp,.7,.95)==color && board!=color,"outer field and board gaps #"+color.ToString("X8")+" / #"+board.ToString("X8"));
        Check(Pixel(bmp,.1,.5)==0xffff0000 && Pixel(bmp,.5,.5)==0xff00ff00 && Pixel(bmp,.9,.5)==0xff0000ff,
            "theme preserves RGB tiles");
    }
    [STAThread] static int Main(string[] args)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var window=new Window{Width=840,Height=600,ShowActivated=false,ShowInTaskbar=false,
            Left=-30000,Top=-30000,WindowStyle=WindowStyle.None};
        try
        {
            var path=Path.Combine(args[0],"empty21.pur");
            IDataObject transferred=null;
            int attempts=0;
            var context=new ContextObject();
            using(var pane=new PreviewPane(path,context,value=>{
                attempts++;if(attempts==2)throw new IOException("simulated clipboard busy");
                transferred=value;
            }))
            {
                context.ViewerContent=pane;window.Content=pane;window.Show();
                for(int i=0;i<250 && pane.State!=Stage.Full;i++)Pump(25);
                Pump(100);
                Check(pane.State==Stage.Full && context.Title=="560×160: empty21.pur","content bounds and file title");
                var area=pane.Children.OfType<Grid>().Single();
                var image=area.Children.OfType<Image>().Single();
                var initial=image.Source;
                var bar=pane.Children.OfType<StackPanel>().Single();
                var buttons=bar.Children.OfType<Button>().ToArray();
                var info=pane.Children.OfType<TextBlock>().Single();
                Check(area.RenderSize==pane.RenderSize && pane.RowDefinitions.Count==0 && !pane.Children.OfType<DockPanel>().Any(),"no footer or reserved height");
                Check(buttons.Length==3 && buttons.Select(b=>b.Content).SequenceEqual(new object[]{"\uE8C8","\uE946","\uEF1F"}),"copy, info and background glyph order");
                Check(buttons.All(b=>b.Margin==new Thickness(0,0,8,0) && b.Height==24 && b.Width==24 &&
                    !string.IsNullOrEmpty(AutomationProperties.GetName(b)) && b.ToolTip==null) &&
                    bar.Margin.Top==8 && bar.HorizontalAlignment==HorizontalAlignment.Right && bar.VerticalAlignment==VerticalAlignment.Top,"24 DIP commands aligned with host");
                Check(!info.IsVisible && !area.Children.OfType<TextBlock>().Any(t=>t.IsVisible) && attempts==0,"no passive prompts or clipboard writes");
                // Sample the actual canvas layer, without the three overlaid glyphs.
                Background(area,0xff181818,0xff1d1d1d);
                Click(buttons[2]);
                Check(context.Theme==Themes.Light && image.Source==initial,"switch to light without decode");
                Background(area,0xffdcdcdc,0xffe7e7e7);
                Click(buttons[2]);
                Check(context.Theme==Themes.Dark && image.Source==initial,"restore dark without decode");
                Background(area,0xff181818,0xff1d1d1d);
                var live=(MatrixTransform)image.RenderTransform;
                var fitted=live.Matrix;
                live.Matrix=new Matrix(.5,0,0,.5,image.ActualWidth*.35,image.ActualHeight*.25);
                Pump(40);
                var shifted=new RenderTargetBitmap((int)area.ActualWidth,(int)area.ActualHeight,96,96,PixelFormats.Pbgra32);
                shifted.Render(area);
                Check(Pixel(shifted,.321,.5)==0xff181818 && Pixel(shifted,.35+.5*180/560,.5)==0xff1d1d1d &&
                      Pixel(shifted,.4,.5)==0xffff0000,"canvas follows zoom and pan without tinting original");
                live.Matrix=fitted;Pump(35);
                Click(buttons[1]);
                Check(info.IsVisible && info.Text.Contains("560×160") && !info.IsHitTestVisible,"info on demand");
                Click(buttons[1]);
                Check(!info.IsVisible,"second click dismisses info");
                Click(buttons[0]);
                for(int i=0;i<500 && attempts<1;i++)Pump(10);
                Check(attempts==1 && transferred!=null && transferred.GetDataPresent("PNG") &&
                    transferred.GetDataPresent(DataFormats.Bitmap),"copy command provides PNG and bitmap to isolated sink");
                var stream=(Stream)transferred.GetData("PNG");
                var png=new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                var pixels=new FormatConvertedBitmap(png.Frames.Single(),PixelFormats.Bgra32,null,0);
                Check(Pixel(pixels,.1,.5)==0xffff0000 && Pixel(pixels,180.0/560,.5)==0 && Pixel(pixels,.95,.05)==0xff0000ff,
                    "clipboard pixels have transparency and exclude overlays");
                var large=PreviewTools.Snapshot(image.Source,new Size(16000,9000),2,2);
                Check(large.PixelWidth==2048 && large.PixelHeight<=2048,"clipboard allocation bounded");
                Click(buttons[0]);
                for(int i=0;i<500 && attempts<2;i++)Pump(10);
                Check(attempts==2 && pane.State==Stage.Full && image.Source==initial,"clipboard contention leaves image intact");
                Check(buttons[0].ToolTip!=null,"clipboard failure temporarily indicated on the copy button");
                Pump(1750);
                Check(buttons[0].ToolTip==null && (string)buttons[0].Content=="\uE8C8","failure indicator clears automatically");
                window.Width=270;window.Height=230;Pump(90);
                Check(area.RenderSize==pane.RenderSize && bar.ActualWidth<=pane.ActualWidth && buttons.All(b=>b.IsVisible),
                    "narrow preview retains canvas and three actions");
                Click(buttons[1]);
                pane.Dispose();Pump(60);
                Check(!info.IsVisible && !bar.IsVisible && image.Source==null,"dismiss and detach on disposal");
            }
            Console.WriteLine("Classic checks: "+count);return 0;
        }
        catch(Exception e){Console.WriteLine(e);return 1;}
        finally{window.Close();app.Shutdown();}
    }
}
