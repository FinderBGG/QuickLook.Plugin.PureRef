using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuickLook.Plugin.PureRef;

internal static class UiTests
{
    static void Fit(PreviewPane p)
    {
        var twice=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
            Environment.TickCount,System.Windows.Input.MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonDownEvent};
        typeof(System.Windows.Input.MouseButtonEventArgs).GetProperty("ClickCount").SetValue(twice,2,null);
        p.Children.OfType<Grid>().Single().RaiseEvent(twice);
        if(!twice.Handled)throw new Exception("reset gesture ignored");
    }
    [STAThread]
    static int Main(string[] args)
    {
        int result = 1, phase = 0; DateTime started = DateTime.UtcNow;
        var app = new Application();
        var pane = new PreviewPane(args[0]);
        var window = new Window { Content = pane, Width = 1080, Height = 760, Left = -30000, Top = -30000, ShowInTaskbar = false, ShowActivated=false, WindowStyle = WindowStyle.None };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += delegate {
            try
            {
                if ((DateTime.UtcNow - started).TotalSeconds > 30) throw new Exception("UI load timed out");
                if (phase == 0 && pane.State==Stage.Full && pane.Board.Images==51 && pane.Board.Notes==9)
                {
                    Console.WriteLine("PASS: async preview finishes on WPF dispatcher");
                    var shot = new RenderTargetBitmap(1080, 760, 96, 96, PixelFormats.Pbgra32); shot.Render(pane);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(shot));
                    using (var output = File.Create(args[1])) encoder.Save(output);
                    var viewport = pane.Children.OfType<Grid>().Single();
                    var image = viewport.Children.OfType<Image>().Single();
                    var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 120) { RoutedEvent = UIElement.MouseWheelEvent };
                    viewport.RaiseEvent(wheel);
                    if (((MatrixTransform)image.RenderTransform).Matrix.M11 <= 1) throw new Exception("Zoom did not change scale");
                    Fit(pane);
                    if (!((MatrixTransform)image.RenderTransform).Matrix.IsIdentity) throw new Exception("Fit did not reset scale");
                    Console.WriteLine("PASS: wheel zoom and double click reset");
                    pane.Dispose(); pane = new PreviewPane(args[2]); window.Content = pane; phase = 1;
                }
                else if (phase == 1 && pane.State==Stage.Fallback)
                {
                    Console.WriteLine("PASS: thumbnail fallback for invalid database");
                    pane.Dispose(); pane = new PreviewPane(args[3]); window.Content = pane; phase = 2;
                }
                else if (phase == 2 && pane.State==Stage.Error)
                {
                    Console.WriteLine("PASS: clear error state for corrupt file");
                    pane.Dispose(); pane = new PreviewPane(args[0]); window.Content = pane;
                    // Cancel while thumbnail/full-board work is pending, then leave dispatcher alive.
                    pane.Dispose(); phase = 3; started = DateTime.UtcNow;
                }
                else if (phase == 3 && (DateTime.UtcNow - started).TotalSeconds > 1)
                {
                    Console.WriteLine("PASS: close/cancel during async load"); result = 0; timer.Stop(); window.Close(); app.Shutdown();
                }
            }
            catch (Exception ex) { Console.WriteLine(ex); timer.Stop(); pane.Dispose(); window.Close(); app.Shutdown(); }
        };
        window.Show(); timer.Start(); app.Run(); return result;
    }
}
