using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuickLook.Plugin.PureRef;

internal static class DetailTests
{
    static int passes;
    static string root;
    static string PathTo(string key){return Path.Combine(root,key+".pur");}
    static void Check(bool ok,string message)
    {
        if(!ok)throw new Exception("FAIL "+message);
        passes++;Console.WriteLine("PASS "+message);
    }
    static LoadBudget Budget(){return new LoadBudget(CancellationToken.None,new PreviewLimits());}
    static Scene Read(string path){return SceneLoader.Load(path,CancellationToken.None);}
    static Scene Fixture(string key){return Read(PathTo(key));}
    static DetailFrame Refine(Scene scene,string key,Rect area,double scale)
    {
        var plan=DetailPlan.Choose(scene,area,scale);
        return DetailFrame.Load(PathTo(key),scene,plan,null,Budget());
    }
    static int Errors(DrawingImage scene)
    {
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen())dc.DrawDrawing(scene.Drawing);
        var bm=new RenderTargetBitmap(512,256,96,96,PixelFormats.Pbgra32);
        bm.Render(visual);
        var bytes=new byte[512*256*4];
        bm.CopyPixels(bytes,512*4,0);
        int different=0;
        for(int i=0;i<bytes.Length;i+=4)
        {
            int expected=(i/4)%2==0?0:255;
            if(bytes[i]!=expected || bytes[i+1]!=expected || bytes[i+2]!=expected || bytes[i+3]!=255)different++;
        }
        return different;
    }
    static double AliasError(DrawingImage drawing,BitmapScalingMode quality)
    {
        const int width=336,height=189;
        var image=new Image{Source=drawing,Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(image,quality);
        image.Measure(new Size(width,height));image.Arrange(new Rect(0,0,width,height));image.UpdateLayout();
        var bm=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bm.Render(image);
        var raw=new byte[width*height*4];
        bm.CopyPixels(raw,width*4,0);
        double sum=0;
        int count=0;
        for(int y=height/10;y<height*9/10;y++)
            for(int x=width/10;x<width*9/10;x++)
            {
                sum+=Math.Abs(raw[(y*width+x)*4]-127.5);
                count++;
            }
        return sum/count;
    }
    static void Optics()
    {
        var scene=Fixture("stripes");
        var basis=scene.Placements.Single().Asset;
        var bounds=scene.Image.Drawing.Bounds;
        Check(basis.Bitmap.PixelWidth==2048 && basis.Width==3200,"overview preserves established sampling");
        Check(DetailPlan.Choose(scene,bounds,.3).Targets.Count==0,"no enlargement for fit");
        Check(DetailPlan.Choose(scene,bounds,.7).Targets.Count==1,"display density matters");
        Check(DetailPlan.Choose(scene,new Rect(-90,-5,50,50),2).Targets.Count==0,"no offscreen work");
        var frame=Refine(scene,"stripes",bounds,1);
        var pic=frame.Pixels.Values.Single();
        Check(pic.PixelWidth==3200 && pic.PixelHeight==1800 && pic.IsFrozen,"decoded original dimensions");
        Check(!((BitmapImage)pic).StreamSource.CanRead,"refined stream detached");
        Check(frame.Image.IsFrozen && frame.Image.Drawing.Bounds==bounds,"same geometry and frozen publication");
        double basic=AliasError(scene.Image,BitmapScalingMode.Unspecified);
        double best=AliasError(scene.Image,BitmapScalingMode.HighQuality);
        Check(best<basic*.5,"minification 336x189 stripe error "+basic.ToString("F3")+" -> "+best.ToString("F3"));
        int initial=Errors(scene.Image),final=Errors(frame.Image);
        Check(initial>50000 && final==0,"one-pixel lines 512x256 mismatches "+initial+" -> "+final);
        var again=DetailFrame.Load(PathTo("stripes"),scene,DetailPlan.Choose(scene,bounds,2),frame,Budget());
        Check(again.Decodes==0 && again.Pixels.Values.Single()==pic,"unchanged target reuses immutable pixels");
        var board=Fixture("stripes-four");
        var one=new Rect(20,20,120,120);
        var two=new Rect(3500,20,120,120);
        var first=Refine(board,"stripes-four",one,1);
        Check(first.Decodes==1 && first.Pixels.Count==1,"two placements share a single resource");
        var next=DetailFrame.Load(PathTo("stripes-four"),board,DetailPlan.Choose(board,two,1),first,Budget());
        Check(next.Decodes==1 && !next.Pixels.ContainsKey(first.Pixels.Keys.Single()),"pan replaces previous detail");
        var wide=DetailPlan.Choose(board,board.Image.Drawing.Bounds,1);
        Check(wide.Targets.Count==2 && wide.Reserved<=PreviewLimits.DetailBytes,"48 MiB new pixel budget with duplicate references");
        var clipped=Fixture("stripes-rotated");
        var area=clipped.Placements.Single().Bounds;
        Check(area==new Rect(350,-100,850,1000),"rotated clipped bounds");
        var rotated=Refine(clipped,"stripes-rotated",area,1);
        Check(rotated.Pixels.Count==1 && rotated.Image.Drawing.Bounds==clipped.Image.Drawing.Bounds,"axis density before clipping, same final bounds");
        foreach(var dim in new[]{new[]{100000,2,4},new[]{3501,2501,5},new[]{2300,5503,8},new[]{6144,6144,4},new[]{5000,4096,4}})
        {
            int edge=DetailPlan.Edge(dim[0],dim[1],dim[2],100000,PreviewLimits.DetailBytes);
            Check(DetailPlan.Cost(dim[0],dim[1],dim[2],edge)<=PreviewLimits.DetailBytes &&
               (edge==dim.Max() || DetailPlan.Cost(dim[0],dim[1],dim[2],edge+1)>PreviewLimits.DetailBytes),"stride and rounding "+string.Join("x",dim));
        }
    }
    static void Isolation()
    {
        if(File.Exists(PathTo("legacy")))
        {
            bool rejected=false;
            try{Fixture("legacy");}catch(PreviewFailure e){rejected=e.Message.Contains("2.1");}
            Check(rejected,"old layout rejected with version guidance");
        }
        string[] absent={"NativeRenderer","NativeJob","NativeCache","RawExport","ExportPlan","NativeOutput","ProgramLocator","ExportProgress","PreviewPolicy"};
        Check(absent.All(n=>typeof(Plugin).Assembly.GetType("QuickLook.Plugin.PureRef."+n)==null),"no export, locator, job or mode types");
        var path=PathTo("stripes-replaced");
        var original=Read(path);
        string replacement=PathTo("same-size");
        File.Copy(path,replacement);
        File.SetLastWriteTimeUtc(replacement,File.GetLastWriteTimeUtc(path));
        File.Replace(replacement,path,null);
        bool blocked=false;
        try{Refine(original,"stripes-replaced",original.Image.Drawing.Bounds,1);}
        catch(PreviewFailure){blocked=true;}
        Check(blocked,"same length/time atomic save cannot mix revisions");
        var b=Budget();
        byte[] data=File.ReadAllBytes(path);
        using(var input=new MemoryStream(data))
        using(var store=BoardStore.Open(input,PurReader.Header(input),b))
        {
            Check(store.TemporaryBytes>0,"fallback snapshot for non-file streams");
            var repo=new SceneRepository(store.Database,b);
            Check(repo.Read().Ordered.Count==1,"fallback database readable");
        }
        using(var f=SceneLoader.Open(path,b))
        using(var store=BoardStore.Open(f,PurReader.Header(f),b))
        {
            Console.WriteLine("file temporary database bytes "+store.TemporaryBytes);
            long read=-1;
            store.Database.Visit("PRAGMA query_only",1,row=>read=row.Id(0));
            Check(read==1,"database query-only protection");
            store.Database.Visit("PRAGMA trusted_schema",1,row=>read=row.Id(0));
            Check(read==0,"mapped untrusted schema");
            bool denied=false;
            try{store.Database.Visit("UPDATE items SET opacity=0",1,delegate{});}catch(PreviewFailure){denied=true;}
            Check(denied,"database rejects write");
        }
        var disk=new PreviewLimits{MapLocal=false,Parallelism=1};
        var fromDisk=SceneLoader.Run(path,CancellationToken.None,disk,null);
        Check(fromDisk.Timing.TemporaryBytes>0 && Errors(fromDisk.Image)==Errors(original.Image),"sequential file fallback preserves sampling");
        Check(File.ReadAllBytes(path).SequenceEqual(data),"source bytes unchanged");
        using(File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
        Check(true,"no input handle held after preview");
        var loaded=Read(path);
        var plan=DetailPlan.Choose(loaded,loaded.Image.Drawing.Bounds,1);
        bool cancelled=false;
        try{DetailFrame.Load(path,loaded,plan,null,new LoadBudget(new CancellationToken(true),new PreviewLimits()));}
        catch(OperationCanceledException){cancelled=true;}
        Check(cancelled,"cancel before detail read");
        var file=PathTo("stripes-four");
        for(int i=0;i<3;i++)
        using(var c=new CancellationTokenSource())
        {
            c.CancelAfter(12);
            try{SceneLoader.Load(file,c.Token);}catch(OperationCanceledException){}
            Check(WorkQueue.Available==1,"work queue restored after interrupted decode "+i);
        }
    }
    static void RealScene(string file)
    {
        var scene=Read(file);
        var bounds=scene.Image.Drawing.Bounds;
        var v=new ViewportState();
        var viewport=new Size(1080,716);
        double fit=Math.Min(viewport.Width/bounds.Width,viewport.Height/bounds.Height);
        var fitted=new Size(bounds.Width*fit,bounds.Height*fit);
        Check(DetailPlan.Choose(scene,v.Visible(viewport,bounds,fit),fit).Targets.Count==0,"no duplicate decode at real fit");
        v.Wheel(1825,new Point(540,358),viewport,fitted);
        var visible=v.Visible(viewport,bounds,fit);
        var plan=DetailPlan.Choose(scene,visible,fit*v.Scale);
        var timer=Stopwatch.StartNew();
        var frame=DetailFrame.Load(file,scene,plan,null,Budget());
        long elapsed=timer.ElapsedMilliseconds;
        Check(plan.Targets.Count>0 && frame.Pixels.Count==plan.Targets.Count && frame.Pixels.Count<51,
            "real visible-only "+frame.Pixels.Count+" images in "+elapsed+" ms");
        foreach(var target in plan.Targets)
        {
            BitmapSource decoded=frame.Pixels[target.Asset.Bitmap];
            var b=Budget();
            using(var fs=SceneLoader.Open(file,b))
            using(var snapshot=PurReader.RestoreChecked(fs,PurReader.Header(fs),b))
            using(var db=new SqliteDb(snapshot.Database,b))
            {
                var repo=new SceneRepository(db,b);
                repo.Inspect();
                byte[] bytes=null;
                db.Visit("SELECT data FROM images WHERE id=?1",1,row=>bytes=row.Geometry(0,PreviewLimits.MiB*128),target.Asset.Asset.Id);
                using(var input=new MemoryStream(bytes,false))
                {
                    var pixels=BitmapDecoder.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
                    Check(pixels.PixelWidth==decoded.PixelWidth && pixels.PixelHeight==decoded.PixelHeight && BufferOf(pixels).SequenceEqual(BufferOf(decoded)),
                        "embedded source matches refined bitmap "+target.Asset.Bitmap.PixelWidth+"x"+target.Asset.Bitmap.PixelHeight+" to "+decoded.PixelWidth+"x"+decoded.PixelHeight);
                }
            }
        }
    }
    static byte[] BufferOf(BitmapSource b)
    {
        var converted=new FormatConvertedBitmap(b,PixelFormats.Bgra32,null,0);
        byte[] raw=new byte[b.PixelWidth*b.PixelHeight*4];
        converted.CopyPixels(raw,b.PixelWidth*4,0);
        return raw;
    }
    static void Pump(int ms)
    {
        var f=new DispatcherFrame();
        var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        t.Tick+=delegate{t.Stop();f.Continue=false;};t.Start();Dispatcher.PushFrame(f);
    }
    static void Wait(Func<bool> done)
    {
        var sw=Stopwatch.StartNew();
        while(!done() && sw.ElapsedMilliseconds<8000)Pump(10);
        if(!done())throw new TimeoutException("Detail UI test timed out");
    }
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    static void Zoom(PreviewPane p,int delta)
    {
        var v=(ViewportState)typeof(PreviewPane).GetField("view",Flags).GetValue(p);
        var area=p.Children.OfType<Grid>().Single();
        var image=area.Children.OfType<Image>().Single();
        v.Wheel(delta,new Point(area.ActualWidth/2,area.ActualHeight/2),area.RenderSize,image.RenderSize);
        typeof(PreviewPane).GetMethod("Apply",Flags).Invoke(p,null);
    }
    static void Fit(PreviewPane p)
    {
        var twice=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
            Environment.TickCount,System.Windows.Input.MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonDownEvent};
        typeof(System.Windows.Input.MouseButtonEventArgs).GetProperty("ClickCount").SetValue(twice,2,null);
        p.Children.OfType<Grid>().Single().RaiseEvent(twice);
        if(!twice.Handled)throw new Exception("reset gesture ignored");
    }
    static void Interaction()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var pane=new PreviewPane(PathTo("stripes"));
        var w=new Window{Content=pane,Width=1080,Height=760,ShowActivated=false,ShowInTaskbar=false,Left=-30000,Top=-30000,WindowStyle=WindowStyle.None};
        try
        {
            w.Show();Wait(()=>pane.State==Stage.Full);Pump(180);
            var image=pane.Children.OfType<Grid>().Single().Children.OfType<Image>().Single();
            Check(RenderOptions.GetBitmapScalingMode(image)==BitmapScalingMode.HighQuality,"high quality preview resampling enabled");
            var initial=image.Source;
            var timer=Stopwatch.StartNew();
            Zoom(pane,960);
            Wait(()=>image.Source!=initial);
            Check(Errors((DrawingImage)image.Source)==0,"WPF detail after zoom including debounce "+timer.ElapsedMilliseconds+" ms");
            Fit(pane);
            Wait(()=>image.Source==initial);
            Check(((MatrixTransform)image.RenderTransform).Matrix.IsIdentity,"fit restores the base source");
            for(int n=0;n<18;n++){Zoom(pane,960);Pump(3);Fit(pane);}
            Pump(330);
            Check(image.Source==initial,"rapid zoom and reset discard stale work");
            Zoom(pane,960);Pump(128);
            w.Content=null;Wait(()=>pane.State==Stage.Idle);
            w.Content=pane;Wait(()=>pane.State==Stage.Full && image.Source!=null);
            Wait(()=>Errors((DrawingImage)image.Source)==0);
            Check(image.Source!=initial,"reattach during refinement owns the new drawing and preserves zoom");
            Fit(pane);Pump(200);
            Zoom(pane,960);Pump(130);pane.Dispose();Pump(350);
            Check(image.Source==null && pane.State==Stage.Closed && WorkQueue.Available==1,"close during detail decode drains and clears");
        }finally{pane.Dispose();w.Close();app.Shutdown();}
    }
    [STAThread]static int Main(string[] args)
    {
        try
        {
            root=args[0];
            Optics();Isolation();if(args.Length>1)RealScene(args[1]);
            Interaction();
            Console.WriteLine("Detail checks: "+passes);
            return 0;
        }
        catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
