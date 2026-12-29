using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Security.Cryptography;
using QuickLook.Plugin.PureRef;

internal static class ParityTests
{
    static int count;
    static MethodInfo previous;
    static string dir;
    static void Check(bool ok,string name)
    {
        if(!ok)throw new Exception(name);
        Console.WriteLine("PASS "+name);count++;
    }
    // Retain transforms, clipping and opacity, and compare only common bitmap layers.
    // Note boxes and saved board margins have independent native reference tests.
    static Drawing Pictures(Drawing source)
    {
        if(source is ImageDrawing)return source;
        var group=source as DrawingGroup;
        if(group==null)return null;
        var result=new DrawingGroup {Transform=group.Transform,Opacity=group.Opacity,ClipGeometry=group.ClipGeometry};
        foreach(var child in group.Children)
        {
            var drawing=Pictures(child);
            if(drawing!=null)result.Children.Add(drawing);
        }
        return result.Children.Count==0?null:result;
    }
    static DrawingImage Artwork(DrawingImage image)
    {
        var art=new DrawingImage(Pictures(image.Drawing));art.Freeze();
        return art;
    }
    static DrawingImage Read(string name,bool old)
    {
        string path=Path.Combine(dir,name+".pur");
        if(!old)return SceneLoader.Load(path,CancellationToken.None).Image;
        var result=previous.Invoke(null,new object[]{path,CancellationToken.None});
        return (DrawingImage)result.GetType().GetField("Image",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).GetValue(result);
    }
    static RenderTargetBitmap Paint(DrawingImage image,int dpi)
    {
        var v=new DrawingVisual();
        using(var dc=v.RenderOpen())dc.DrawDrawing(image.Drawing);
        var result=new RenderTargetBitmap(1024*dpi/96,600*dpi/96,dpi,dpi,PixelFormats.Pbgra32);
        result.Render(v);
        return result;
    }
    static void Tiles(string name,string expected)
    {
        foreach(var tag in new[]{"","-saved"})
        {
            if(tag!="" && !File.Exists(Path.Combine(dir,name+tag+".pur")))continue;
            var b=Paint(Read(name+tag,false),96);
            string code="";
            for(int i=0;i<expected.Length;i++){
                var data=new byte[4];
                b.CopyPixels(new Int32Rect(80+200*i,80,1,1),data,4,0);
                code+=data[3]==255 && data[2]==255 && data[1]+data[0]==0?"R":
                      data[3]==255 && data[1]==255 && data[2]+data[0]==0?"G":
                      data[3]==255 && data[0]==255 && data[1]+data[2]==0?"B":"?";
            }
            Check(code==expected,name+tag+" center colors="+code);
        }
    }
    static string Fingerprint(DrawingImage image,int dpi,bool whiteText)
    {
        var b=Paint(image,dpi);
        var data=new byte[b.PixelWidth*b.PixelHeight*4];b.CopyPixels(data,b.PixelWidth*4,0);
        int solid=0,white=0;
        for(int i=0;i<data.Length;i+=4){
            if(data[i+3]>0)solid++;
            if(data[i]>180 && data[i+1]>180 && data[i+2]>180)white++;
        }
        if(solid<200 || (whiteText && white<50))throw new Exception("empty text or image "+solid+" / "+white);
        using(var hash=new SHA256Cng())return BitConverter.ToString(hash.ComputeHash(data)).Replace("-","");
    }
    static void Language()
    {
        Check(!Fonts.SystemFontFamilies.Any(f=>f.Source=="FontFallbackProbeMissing"),"font fallback probe is absent");
        var thread=Thread.CurrentThread;
        var before=thread.CurrentCulture;var ui=thread.CurrentUICulture;
        try{
            foreach(string id in new[]{"zh-CN","en-US","ja-JP","ar-SA","de-DE","fr-FR"}){
                thread.CurrentCulture=thread.CurrentUICulture=CultureInfo.GetCultureInfo(id);
                foreach(var key in new[]{"cultures","extended"}){
                    var a=Read(key,false);var b=Read(key,false);
                    foreach(int dpi in new[]{96,120,144}){
                        string hash=Fingerprint(b,dpi,key=="cultures");
                        Check(a.Drawing.Bounds==b.Drawing.Bounds && hash==Fingerprint(a,dpi,key=="cultures"),
                            key+" "+id+" "+dpi+" dpi repeat=identical "+hash);
                    }
                }
            }
        }finally{thread.CurrentCulture=before;thread.CurrentUICulture=ui;}
    }
    [STAThread]static int Main(string[] args)
    {
        try{
            dir=args[0];var old=Assembly.Load(File.ReadAllBytes(args[1]));
            previous=old.GetType("QuickLook.Plugin.PureRef.SceneLoader",true).GetMethod("Load",BindingFlags.Static|BindingFlags.NonPublic);
            Check(old.GetName().Version.ToString()=="1.2.7.0" && typeof(Plugin).Assembly.GetName().Version.ToString()=="1.2.8.0","archived baseline and candidate");

            Tiles("empty21","RGB");Tiles("ties","BBBRB");Tiles("ties-group","BBBRB");
            Language();
            foreach(string key in new[]{"photos","alpha","small","stripes","stripes-four","stripes-rotated","extended","fixture","gif"})
            {
                var a=Read(key,true);
                var b=Read(key,false);
                var bitmapA=Artwork(a);var bitmapB=Artwork(b);
                Check(bitmapA.Drawing.Bounds==bitmapB.Drawing.Bounds && HashBoard(bitmapA)==HashBoard(bitmapB),key+" image-layer canvas pixels match");
                CompareImages(key,a,b);
            }
            if(File.Exists(Path.Combine(dir,"converted.pur"))){
                var full=Fingerprint(Read("converted",false),96,false);
                foreach(int n in new[]{26,34})
                    Check(Fingerprint(Read("converted"+n,false),96,false)==full,
                        "converted full path equals empty "+n+" bytes");
            }
            if(args.Length>2)
            {
                var scene=SceneLoader.Load(args[2],CancellationToken.None);
                var oldScene=previous.Invoke(null,new object[]{args[2],CancellationToken.None});
                var baseline=Artwork((DrawingImage)oldScene.GetType().GetField("Image").GetValue(oldScene));
                var before=HashBoard(baseline);
                var updated=Artwork(scene.Image);var after=HashBoard(updated);
                Check(updated.Drawing.Bounds==baseline.Drawing.Bounds && before==after,"real image layers 1600x1120 identical "+after);
                Check(scene.Image.Drawing.Bounds==new Rect(-5760,-5076,16128,10876),"real scene_rect with native margins");
                Check(scene.Images==51 && scene.Notes==9,"board counts");
                CompareImages("real",baseline,scene.Image);
                Check(PaintControl(baseline)==PaintControl(updated),"real preview high quality picture-layer parity");
                Console.WriteLine("TEMP_BYTES="+scene.Timing.TemporaryBytes);
            }
            Console.WriteLine("Parity checks: "+count);return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
    static IEnumerable<BitmapSource> Walk(Drawing drawing)
    {
        var bitmap=drawing as ImageDrawing;
        if(bitmap!=null)yield return (BitmapSource)bitmap.ImageSource;
        var group=drawing as DrawingGroup;
        if(group!=null)foreach(var child in group.Children)
            foreach(var image in Walk(child))yield return image;
    }
    static void CompareImages(string label,DrawingImage a,DrawingImage b)
    {
        var x=Walk(a.Drawing).ToList();
        var y=Walk(b.Drawing).ToList();
        Check(x.Count>0 && x.Count==y.Count,label+" same image count "+x.Count);
        for(int i=0;i<x.Count;i++)
        {
            int stride=(x[i].PixelWidth*x[i].Format.BitsPerPixel+7)/8;
            int width=x[i].PixelWidth,height=x[i].PixelHeight;
            if(x[i].Format!=y[i].Format || width!=y[i].PixelWidth || height!=y[i].PixelHeight)
                throw new Exception(label+" bitmap format or dimensions changed");
            var left=new byte[stride*16];var right=new byte[left.Length];
            for(int pos=0;pos<height;pos+=16)
            {
                int rows=Math.Min(16,height-pos);
                var rect=new Int32Rect(0,pos,width,rows);
                x[i].CopyPixels(rect,left,stride,0);
                y[i].CopyPixels(rect,right,stride,0);
                for(int j=0;j<stride*rows;j++)
                    if(left[j]!=right[j])throw new Exception(label+" bitmap mismatch "+i+" row "+(pos+j/stride));
            }
            Check(true,label+" bitmap "+i+" identical "+width+"x"+height);
        }
    }
    static string PaintControl(DrawingImage src)
    {
        var view=new System.Windows.Controls.Image{Source=src,Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(view,BitmapScalingMode.HighQuality);
        view.Measure(new Size(1080,760));view.Arrange(new Rect(0,0,1080,760));view.UpdateLayout();
        var surface=new RenderTargetBitmap(1080,760,96,96,PixelFormats.Pbgra32);
        surface.Render(view);
        var data=new byte[1080*760*4];
        surface.CopyPixels(data,1080*4,0);
        using(var hash=new SHA256Cng())return BitConverter.ToString(hash.ComputeHash(data));
    }
    static string HashBoard(DrawingImage source)
    {
        var v=new DrawingVisual();
        double r=Math.Min(1600/source.Width,1120/source.Height);
        using(var dc=v.RenderOpen())dc.DrawImage(source,new Rect((1600-source.Width*r)*.5,(1120-source.Height*r)*.5,source.Width*r,source.Height*r));
        var b=new RenderTargetBitmap(1600,1120,96,96,PixelFormats.Pbgra32);
        b.Render(v);
        var data=new byte[b.PixelWidth*b.PixelHeight*4];
        b.CopyPixels(data,b.PixelWidth*4,0);
        using(var hash=new SHA256Cng())return BitConverter.ToString(hash.ComputeHash(data)).Replace("-","");
    }
}
