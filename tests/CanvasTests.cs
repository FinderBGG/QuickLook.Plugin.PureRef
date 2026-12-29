using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickLook.Plugin.PureRef;

internal static class CanvasTests
{
    static int count;
    static string dir;
    static void Check(bool condition,string what)
    {
        if(!condition)throw new Exception("FAIL "+what);
        Console.WriteLine("PASS "+what);count++;
    }
    static Scene Open(string name)
    {
        return SceneLoader.Load(Path.Combine(dir,name+".pur"),CancellationToken.None);
    }
    static IEnumerable<Drawing> Descend(Drawing d)
    {
        yield return d;
        var g=d as DrawingGroup;if(g==null)yield break;
        foreach(var child in g.Children)foreach(var inner in Descend(child))yield return inner;
    }
    static RenderTargetBitmap Paint(Drawing d)
    {
        var v=new DrawingVisual();using(var dc=v.RenderOpen())dc.DrawDrawing(d);
        var target=new RenderTargetBitmap(780,500,96,96,PixelFormats.Pbgra32);target.Render(v);
        return target;
    }
    static uint Pixel(BitmapSource bmp,int x,int y)
    {
        var data=new byte[4];bmp.CopyPixels(new Int32Rect(x,y,1,1),data,4,0);
        return BitConverter.ToUInt32(data,0);
    }
    static void Canvas()
    {
        foreach(string label in new[]{"padded","padded-blob"})
        {
            var board=Open(label);
            Check(board.Image.Drawing.Bounds==new Rect(-60,-35,680,230) && board.Images==3 && board.Skipped==0,label+" negative origin and stored margins");
            var image=PreviewTools.Snapshot(board.Image,new Size(680,230),1,1);
            Check(image.PixelWidth==680 && image.PixelHeight==230 && Pixel(image,5,5)==0 && Pixel(image,67,51)==0xffff0000,label+" transparent clipboard padding");
        }
        Check(Open("partial").Image.Drawing.Bounds==new Rect(0,0,560,230),"extend stale canvas while preserving every image");
        foreach(string name in new[]{"no-area","bad-rect","negative","infinite","offscreen","huge"})
            Check(Open(name).Image.Drawing.Bounds==new Rect(0,0,560,160),name+" canvas falls back to content");
        if(File.Exists(Path.Combine(dir,"empty21-saved.pur")))
            Check(Open("empty21-saved").Image.Drawing.Bounds==new Rect(-80,-80,640,240),"PureRef round-trip margins");
    }
    static void Notes()
    {
        var board=Open("note-geometry");
        Check(board.Notes==5 && board.Skipped==0,"blank colored frame with fixed dimensions survives");
        var image=Paint(board.Image.Drawing);
        Check(Pixel(image,90,45)==0xff121212 && Pixel(image,83,70)==0xff121212 && Pixel(image,81,70)==0,"default note background and anchor");
        Check(Pixel(image,266,70)==0xffdd6047 && Pixel(image,262,70)==0,"compact inset and anchor");
        Check(Pixel(image,458,50)==0 && Pixel(image,452,70)==0,"transparent note stays transparent");
        Check((Pixel(image,60,170)>>24)==129 && Pixel(image,399,199)==0xff407060,"alpha frame and explicit swatch");
        var frames=Descend(board.Image.Drawing).OfType<GeometryDrawing>().Select(g=>g.Geometry).OfType<RectangleGeometry>().ToList();
        Check(frames.Any(r=>r.Rect==new Rect(-38,-32.5,76,65) && r.RadiusX==4),"native regular CJK box 76x65");
        Check(frames.Any(r=>r.Rect==new Rect(-26,-20.5,52,41) && r.RadiusX==8),"native compact CJK box 52x41");
        Check(frames.Any(r=>r.Rect==new Rect(-105,-82,210,164)),"native fixed box 210x164");
        Check(frames.Any(r=>r.Rect==new Rect(-75,-41,150,82)),"empty fixed frame body");
        int ink=0;
        for(int x=178;x<237;x++)for(int y=153;y<204;y++)if((Pixel(image,x,y)>>24)>195)ink++;
        Check(ink>60 && (Pixel(image,90,174)>>24)==129,"fixed width right alignment is top anchored");
        var latin=RichNote.Render("<body><p>Test 10</p></body>",null,null,-1);
        Check(Math.Abs(latin.Bounds.Width-106)<1 && latin.Bounds.Height==62,"native default Latin box 106x62");
        var families=Descend(latin).OfType<GlyphRunDrawing>().Select(x=>x.GlyphRun.GlyphTypeface.FontUri.ToString().ToLowerInvariant()).ToArray();
        Check(families.Length>0 && families.All(s=>s.Contains("pureref;component/fonts/opensans-regular.ttf")),"Open Sans resolved from viewer resources");
        var styled=RichNote.Render("<body><p><b>Header</b></p><p align='center'><span style='background-color:rgba(10,30,100,0.5)'>label</span></p></body>",null,null,206,100);
        Check(Descend(styled).OfType<GlyphRunDrawing>().Any(x=>x.GlyphRun.GlyphTypeface.FontUri.ToString().ToLowerInvariant().Contains("opensans-bold.ttf")),"embedded bold typeface");
        Check(Descend(styled).OfType<GeometryDrawing>().Any(x=>x.Brush is SolidColorBrush && ((SolidColorBrush)x.Brush).Color==Color.FromArgb(128,10,30,100)),"CSS rgba highlight");
        Check(RichNote.Render("<p>图像</p><p>Test</p>",null,null,175,78).Bounds.Height==95,"fixed height expands to multiline content");
        Check(RichNote.Render("<p>图像</p><p>Test</p>",null,null,175,130).Bounds.Height==130,"fixed height larger than text retained");
    }
    static void Ink()
    {
        foreach(string name in new[]{"ink","ink-blob"})
        {
            var board=Open(name);
            Check(board.Drawings==1 && board.Strokes==6 && board.Images==0 && board.Notes==0 && board.Skipped==0 && board.Image.IsFrozen,name+" all-vector board");
            var image=Paint(board.Image.Drawing);
            Check(Pixel(image,64,55)==0xffff723d && Pixel(image,46,55)==0xffff723d && Pixel(image,42,55)==0,name+" solid and round cap");
            Check(Pixel(image,65,115)==0xff3ecfc8 && Pixel(image,90,115)==0 && Pixel(image,110,115)==0xff3ecfc8,name+" dash 3:2");
            Check(Pixel(image,302,191)==0xffffd064 && Pixel(image,302,159)==0xffffd064,name+" arrow wings");
            Check(Pixel(image,285,255)==0xffc293ff && Pixel(image,274,256)==0xffc293ff,name+" cubic arrow");
            Check(Pixel(image,340,255)==0xff68daa0 && Pixel(image,353,255)==0,name+" empty path renders dot at stored point");
            Check(Pixel(image,77,330)>>24==136,name+" untagged stroke alpha");
        }
        Check(Open("ink-legacy").Strokes==1 && Open("dot").Strokes==1,"standalone legacy and dot-only boards");
        var group=Open("ink-group");
        var px=Paint(group.Image.Drawing);
        Check(group.Groups==1 && group.Drawings==1 && (Pixel(px,142,115)>>24)>=190 && Pixel(px,65,55)==0,"group transform and separate pen opacity");
        for(int i=0;i<7;i++)
        {
            var scene=Open("ink-invalid-"+i);
            Check(scene.Images==3 && scene.Skipped==1 && scene.Drawings==0,"invalid stroke isolated "+i);
        }
        try
        {
            SceneLoader.Run(Path.Combine(dir,"ink.pur"),CancellationToken.None,new PreviewLimits{TotalPoints=3},null);
            throw new Exception("point budget ignored");
        }
        catch(PreviewFailure){Check(true,"stroke points share the per-scene geometry limit");}
    }
    [STAThread]static int Main(string[] args)
    {
        try{dir=args[0];Canvas();Notes();Ink();Console.WriteLine("Canvas checks: "+count);return 0;}
        catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
