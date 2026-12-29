using System.Linq;
using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickLook.Plugin.PureRef;

internal static class SmokeTests
{
    static int checks;
    static void Check(bool condition, string label) { if (!condition) throw new Exception("FAIL: " + label); checks++; Console.WriteLine("PASS: " + label); }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            var plugin = new Plugin();
            Check(plugin.CanHandle("example.PUR"), "case insensitive extension");
            Check(!plugin.CanHandle("example.png") && !plugin.CanHandle(null), "other formats rejected");
            string sample = args[0]; var timer = Stopwatch.StartNew();
            PurHeader header;
            using (var s = File.OpenRead(sample)) header = PurReader.Header(s);
            Check(header.Version == "2.1", "sample version");
            var thumb = PurReader.Decode(header.Thumbnail, 1024);
            Check(thumb.PixelWidth == 256 && thumb.PixelHeight == 256, "sample thumbnail decoded");
            var scene = SceneLoader.Load(sample, CancellationToken.None);
            Check(scene.Images == 51 && scene.Notes == 9 && scene.Skipped == 0, "sample: all 51 images and 9 notes rendered");
            Check(scene.Image.IsFrozen && scene.Image.Width > 0, "thread-safe drawing");
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                double ratio = Math.Min(1600 / scene.Image.Width, 1120 / scene.Image.Height);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(25, 25, 25)), null, new Rect(0, 0, 1600, 1120));
                dc.DrawImage(scene.Image, new Rect((1600 - scene.Image.Width * ratio) / 2, (1120 - scene.Image.Height * ratio) / 2, scene.Image.Width * ratio, scene.Image.Height * ratio));
            }
            var bitmap = new RenderTargetBitmap(1600, 1120, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var output = File.Create(args[1])) encoder.Save(output);
            Console.WriteLine("Sample parse and render: " + timer.ElapsedMilliseconds + " ms");
            var cancellation = new CancellationTokenSource(); cancellation.Cancel(); bool cancelled = false;
            try { SceneLoader.Load(sample, cancellation.Token); } catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "cancelled load stops before copying");
            foreach (var data in new[] { new byte[0], new byte[] { 127, 255, 255, 255 }, new byte[] { 0, 0, 0, 3, 0, 50, 0 } })
            {
                bool rejected = false;
                try { using (var s = new MemoryStream(data)) PurReader.Header(s); } catch (IOException) { rejected = true; } catch (InvalidDataException) { rejected = true; }
                Check(rejected, "invalid/truncated header rejected");
            }
            using (var stream = new MemoryStream(new byte[4096]))
            {
                bool rejected = false;
                try { PurReader.Restore(stream, new PurHeader { DatabaseEnd = long.MaxValue }, CancellationToken.None); } catch (InvalidDataException) { rejected = true; }
                Check(rejected, "out-of-range database offset rejected");
            }
            if (args.Length > 2)
            {
                var fixture = SceneLoader.Load(args[2], CancellationToken.None);
                Check(fixture.Images == 1 && fixture.Skipped == 1 && fixture.Groups == 1, "linked image omitted and group rendered");
                var fixtureVisual = new DrawingVisual();
                using (var dc = fixtureVisual.RenderOpen()) dc.DrawDrawing(fixture.Image.Drawing);
                var rendered = new RenderTargetBitmap(300, 300, 96, 96, PixelFormats.Pbgra32); rendered.Render(fixtureVisual);
                byte[] pixel = new byte[4]; rendered.CopyPixels(new Int32Rect(140, 210, 1, 1), pixel, 4, 0);
                Check(pixel[2] >= 127 && pixel[2] <= 129 && pixel[1] == 0 && pixel[3] == pixel[2], "rotated child inherits parent transform and opacity");
                rendered.CopyPixels(new Int32Rect(140, 230, 1, 1), pixel, 4, 0);
                Check(pixel.All(x=>x==0), "cropped blue half does not leak outside path");
            }
            Console.WriteLine("Checks: " + checks); return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
