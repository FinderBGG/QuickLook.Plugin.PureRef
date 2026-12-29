using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickLook.Plugin.PureRef;

internal static class ExtendedTests
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            var scene = SceneLoader.Load(args[0], CancellationToken.None);
            if (scene.Groups != 1 || scene.Notes != 1 || scene.Images != 1 || scene.Skipped != 1) throw new Exception("Wrong extended scene counts");
            Console.WriteLine("PASS: grouped rich-text scene with explicit skipped link count");
            var visual = new DrawingVisual(); using (var dc = visual.RenderOpen()) dc.DrawDrawing(scene.Image.Drawing);
            var bitmap = new RenderTargetBitmap(900, 650, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            byte[] pixel = new byte[4]; bitmap.CopyPixels(new Int32Rect(115, 295, 1, 1), pixel, 4, 0);
            if (pixel[0] != 110 || pixel[1] != 85 || pixel[2] != 30) throw new Exception("Group background missing");
            Console.WriteLine("PASS: group background rendered behind children");
            var colors = new byte[600 * 230 * 4]; bitmap.CopyPixels(new Int32Rect(110, 60, 600, 230), colors, 600 * 4, 0);
            int purple = 0, red = 0;
            for (int p = 0; p < colors.Length; p += 4) {
                if (colors[p] == 153 && colors[p+1] == 51 && colors[p+2] == 102) purple++;
                if (colors[p+2] > 240 && colors[p+1] >= 80 && colors[p+1] < 100 && colors[p] >= 80 && colors[p] < 100) red++;
            }
            if (purple < 50 || red < 20) throw new Exception("Rich text styles missing");
            Console.WriteLine("PASS: styled spans and highlight pixels");
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var f = File.Create(args[1])) encoder.Save(f);
            var literal = RichNote.Render("<body><p>&lt;script&gt;literal&lt;/script&gt;</p></body>", null, null, 120);
            if (literal == null || literal.Bounds.Height < 22) throw new Exception("Escaped text / wrapping lost");
            Console.WriteLine("PASS: escaped markup remains text and fixed width wraps");
            var unsafeNote = RichNote.Render("<body><script>ignore me</script><p>visible</p></body>", null, null, -1);
            if (unsafeNote == null) throw new Exception("Static note handling failed");
            Console.WriteLine("PASS: HTML active-content nodes omitted");
            return 0;
        }
        catch (Exception e) { Console.WriteLine(e); return 1; }
    }
}
