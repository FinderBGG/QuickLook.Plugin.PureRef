using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickLook.Common.Plugin;

namespace QuickLook.Plugin.PureRef
{
    // The board moves with the artwork but is excluded from the transparent clipboard image.
    internal sealed class CanvasImage : Image
    {
        internal Brush BoardBrush;
        internal Action FirstPaint;
        protected override void OnRender(DrawingContext dc)
        {
            if(Source is DrawingImage && BoardBrush!=null)
                dc.DrawRectangle(BoardBrush,null,new Rect(RenderSize));
            base.OnRender(dc);
            var notify=FirstPaint;FirstPaint=null;
            if(notify!=null)notify();
        }
    }

    // Only the three image commands live here. The window caption and file
    // commands always belong to QuickLook. Nothing below measures the canvas.
    internal sealed class PreviewTools
    {
        static readonly Brush Dark=Gray(0x18),DarkBoard=Gray(0x1D),Light=Gray(0xDC),LightBoard=Gray(0xE7);
        // Session preference, independent of the ImageViewer settings file.
        internal static Themes Theme=Themes.Dark;
        readonly ContextObject context;
        readonly Grid viewport;
        readonly CanvasImage image;
        readonly TextBlock error;
        readonly string fileName;
        readonly StackPanel actions;
        readonly TextBlock info;
        readonly Button metadata,copy;
        readonly System.Windows.Threading.DispatcherTimer feedback=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1.6)};
        readonly Action<IDataObject> put;
        bool pinned;
        Themes localTheme;
        ImageSource overview;
        Scene boardSource;
        readonly string sourcePath;
        readonly Func<DetailFrame> currentDetail;
        readonly Func<uint> clipboardVersion;
        readonly PreviewCopy copier=new PreviewCopy();
        internal PreviewTools(Grid pane,Grid area,CanvasImage source,TextBlock failure,string path,ContextObject host,Action<IDataObject> writer,Func<DetailFrame> detail,Func<uint> sequence)
        {
            fileName=Path.GetFileName(path);
            sourcePath=path;currentDetail=detail;
            clipboardVersion=sequence;
            if(writer!=null && sequence==null)clipboardVersion=()=>0;
            context=host;
            image=source;
            viewport=area;
            error=failure;
            put=writer??(data=>Clipboard.SetDataObject(data,true));
            actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,
                VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,8,0,0),Visibility=Visibility.Collapsed};
            info=new TextBlock{Margin=new Thickness(0,40,8,0),Padding=new Thickness(5),FontSize=11,
                HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,
                TextWrapping=TextWrapping.Wrap,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
            feedback.Tick+=delegate{EndFeedback();};
            copy=Add("buttonCopy","\uE8C8",UiText.Copy);
            metadata=Add("buttonMeta","\uE946",UiText.Information);
            var theme=Add("buttonBackgroundColour","\uEF1F",UiText.Background);
            copy.Click+=delegate{Copy();};
            metadata.MouseEnter+=delegate{info.Visibility=Visibility.Visible;};
            metadata.MouseLeave+=delegate{if(!pinned)Dismiss();};
            metadata.Click+=delegate{
                pinned=!pinned;
                info.Visibility=pinned?Visibility.Visible:Visibility.Collapsed;
            };
            theme.Click+=delegate{SetTheme(localTheme==Themes.Dark?Themes.Light:Themes.Dark);};
            pane.Children.Add(actions);
            pane.Children.Add(info);
            SetTheme(Theme);
        }
        Button Add(string name,string glyph,string label)
        {
            var b=new Button{Name=name,Content=glyph,Width=24,Height=24,Margin=new Thickness(0,0,8,0)};
            // Resolve the current host version's real caption template and font.
            b.SetResourceReference(FrameworkElement.StyleProperty,"CaptionButtonStyle");
            AutomationProperties.SetName(b,label);
            actions.Children.Add(b);
            return b;
        }
        static Brush Gray(byte value)
        {
            var brush=new SolidColorBrush(Color.FromRgb(value,value,value));
            brush.Freeze();
            return brush;
        }
        void SetTheme(Themes value)
        {
            localTheme=Theme=value;
            if(context!=null)context.Theme=value;
            bool dark=value==Themes.Dark;
            viewport.Background=dark?Dark:Light;
            image.BoardBrush=dark?DarkBoard:LightBoard;
            image.InvalidateVisual();
            error.Foreground=info.Foreground=dark?Brushes.WhiteSmoke:Brushes.Black;
            info.Background=viewport.Background;
        }
        internal void Dismiss(){pinned=false;info.Visibility=Visibility.Collapsed;}
        internal void Clear()
        {
            Dismiss();
            info.Text="";
            overview=null;
            boardSource=null;
            copier.Detach();
            EndFeedback();
            if(context!=null && context.ViewerContent==viewport.Parent)context.Title=fileName;
            actions.Visibility=Visibility.Collapsed;
        }
        internal void Show(Scene board)
        {
            boardSource=board;
            overview=board==null?image.Source:board.Image;
            actions.Visibility=Visibility.Visible;
            metadata.Visibility=board==null?Visibility.Collapsed:Visibility.Visible;
            if(board==null)
            {
                Dismiss();
                if(context!=null && context.ViewerContent==viewport.Parent)context.Title=fileName;
                return;
            }
            // This extent is in scene units, including the stored canvas margins.
            Rect r=board.Image.Drawing.Bounds;
            string extent=Extent(r.Width)+"×"+Extent(r.Height);
            if(context!=null && context.ViewerContent==viewport.Parent)context.Title=extent+": "+fileName;
            info.Text=UiText.Extent+"  "+extent+"\n"+UiText.Images+"  "+board.Images+"\n"+UiText.Notes+"  "+board.Notes+"\n"+UiText.Groups+"  "+board.Groups;
            if(board.Drawings>0)info.Text+="\n"+UiText.Drawings+"  "+board.Drawings+"   "+UiText.Strokes+"  "+board.Strokes;
            if(board.Skipped>0)info.Text+="\n"+UiText.Skipped+"  "+board.Skipped;
            if(!string.IsNullOrEmpty(board.Notice))info.Text+="\n"+board.Notice;
        }
        internal static double Extent(double units)
        {
            return Math.Max(1,Math.Round(units,MidpointRounding.AwayFromZero));
        }
        void EndFeedback()
        {
            if(!feedback.IsEnabled)return;
            feedback.Stop();
            copy.Content="\uE8C8";
            copy.ToolTip=null;
            AutomationProperties.SetName(copy,UiText.Copy);
        }
        void CopyFailed(bool changed)
        {
            copy.Content="\uE7BA";
            copy.ToolTip=changed?UiText.CopyChanged:UiText.CopyFailed;
            AutomationProperties.SetName(copy,(string)copy.ToolTip);
            feedback.Start();
        }
        void Copy()
        {
            if(overview==null || !image.IsLoaded)return;
            EndFeedback();
            var dpi=VisualTreeHelper.GetDpi(image);
            copier.Request(image.Dispatcher,overview,viewport.RenderSize,dpi.DpiScaleX,dpi.DpiScaleY,put,
                ()=>CopyFailed(false),boardSource,sourcePath,currentDetail(),clipboardVersion,()=>CopyFailed(true));
        }
        // Copy the fitted, transparent preview, never the overlay or an unbounded scene surface.
        internal static double FitScale(ImageSource source,Size size,double dx,double dy)
        {
            return Math.Min(Math.Min(size.Width*dx/source.Width,size.Height*dy/source.Height),
                2048/Math.Max(source.Width,source.Height));
        }
        internal static BitmapSource Snapshot(ImageSource source,Size size,double dx,double dy)
        {
            double w=source.Width,h=source.Height;
            if(!(w>0 && h>0 && size.Width>0 && size.Height>0))return null;
            double scale=FitScale(source,size,dx,dy);
            int width=Math.Max(1,(int)Math.Round(w*scale)),height=Math.Max(1,(int)Math.Round(h*scale));
            var visual=new Image{Source=source,Stretch=Stretch.Fill};
            RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
            visual.Measure(new Size(width,height));
            visual.Arrange(new Rect(0,0,width,height));
            visual.UpdateLayout();
            var pixels=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            pixels.Render(visual);
            pixels.Freeze();
            return pixels;
        }
    }
}
