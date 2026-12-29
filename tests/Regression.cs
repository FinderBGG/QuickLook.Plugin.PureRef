using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickLook.Plugin.PureRef;

internal static class Regression
{
    static string dir;
    static int passed;
    static readonly HashSet<string> tested=new HashSet<string>();
    static void Check(bool ok,string message)
    {
        if(!ok)throw new Exception("FAIL "+message);
        passed++;Console.WriteLine("PASS "+message);
    }
    static string FileName(string key){return Path.Combine(dir,key+".pur");}
    static Scene Load(string key,PreviewLimits limits=null)
    {
        return SceneLoader.Run(FileName(key),CancellationToken.None,limits??new PreviewLimits(),null);
    }
    static IEnumerable<Drawing> Walk(Drawing d)
    {
        yield return d;
        var g=d as DrawingGroup;
        if(g!=null)foreach(var child in g.Children)foreach(var sub in Walk(child))yield return sub;
    }
    static void Accept(string keys,int images,int notes,int skipped)
    {
        foreach(string key in keys.Split(' '))
        {
            var s=Load(key);
            tested.Add(key);
            Check(s.Images==images && s.Notes==notes && s.Skipped==skipped &&
                Walk(s.Image.Drawing).OfType<ImageDrawing>().Count()==images && s.Image.IsFrozen,
                key+" exact drawing counts "+s.Images+"/"+s.Notes+"/"+s.Skipped);
        }
    }
    static void Reject(string keys,string reason,PreviewLimits limits=null)
    {
        foreach(string key in keys.Split(' '))
        {
            bool ok=false;
            try{Load(key,limits);}
            catch(Exception ex)
            {
                if(!(ex is IOException || ex is InvalidDataException || ex is TimeoutException)) throw;
                ok=PreviewFailure.Describe(ex).Contains(reason);
            }
            tested.Add(key);
            Check(ok,key+" expected failure "+reason);
        }
    }
    static void Cases()
    {
        Accept("depth-129 depth-128 extra-199-links extra-199-small header20-same-schema identity-clip-empty items-10000 qt-empty-path sample-portrait thumb-bad thumb-empty thumb-good without-items_drawings without-items_groups without-items_notes",1,0,0);
        Accept("note-break note-escaped note-plain note-size-unsupported note-space note-spans note-xml-break qt-empty-plus-note with-note",1,1,0);
        Accept("duplicate-binding-copy note-shared-id note-transform-missing orphan-note orphan-unsupported",1,0,1);
        Accept("bad-png-plus-note clip-null-flag type-id-in-mapping unavailable-width",0,1,1);
        Accept("note-only-no-images",0,1,0);
        Accept("two-uses",2,0,0);
        Reject("cycle-parent depth-130 orphan-parent","层级");
        Reject("hidden-opacity","隐藏");
        Reject("header22-same-schema","2.1");
        Reject("full-linked","外链 1");
        Reject("items-10001","记录数");
        Reject("missing-width","图片缺失");
        Reject("null-clip null-image-transform","数据异常");
        Reject("thumb-fallback","节点表");
        Reject("without-items_images","可选");
        Reject("thumb-only","不完整");
        Check(tested.Count==48,"all 48 audit inputs have explicit expectations");
        Accept("page-512 page-4096 page-65536 page-legacy gif",1,0,0);
        Accept("curve",1,1,0); Accept("bad-curve",0,1,1);
        Accept("layers group-control",5,0,0);
        Accept("fixture",1,0,1);
        Reject("corrupt fallback","不完整");
        Check(tested.Count==60,"base and auxiliary fixtures checked");
        Accept("fixed-8 fixed-9 fixed-120 fixed-100000 fixed-100001 fixed-no-value fixed-different-encoding whitespace-across-tags note-emphasis note-two-paragraphs body-less-than",1,1,0);
        Accept("unrelated-self-cycle unrelated-orphan legacy-note-table legacy-group-table",1,0,0);
        Accept("orphan-group unreferenced-drawing",1,0,1);
        Accept("raw-compressed",0,1,1);
        Reject("note-empty-only","空标注");
        Reject("no-thumbnail-no-items","没有可显示");
        Check(tested.Count==80,"68 audit files and 12 supplemental fixtures covered");
    }
    static byte[] Pixel(string key,int x,int y)
    {
        var scene=Load(key);
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen())dc.DrawDrawing(scene.Image.Drawing);
        var bitmap=new RenderTargetBitmap(800,300,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);
        byte[] bytes=new byte[4];bitmap.CopyPixels(new Int32Rect(x,y,1,1),bytes,4,0);
        return bytes;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static BitmapSource MakeBitmap(out WeakReference source)
    {
        using(var f=File.OpenRead(FileName("thumb-good")))
        {
            byte[] bytes=PurReader.Header(f).Thumbnail;
            source=new WeakReference(bytes);
            return PurReader.Decode(bytes,1024);
        }
    }
    static void Images()
    {
        WeakReference source;
        var retained=MakeBitmap(out source);
        GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
        var pixel=new byte[4];
        retained.CopyPixels(new Int32Rect(0,0,1,1),pixel,4,0);
        Check(!source.IsAlive && pixel[1]==128,"compressed array collectible and pixels still usable");
        var multi=Walk(Load("two-uses").Image.Drawing).OfType<ImageDrawing>().ToList();
        Check(ReferenceEquals(multi[0].ImageSource,multi[1].ImageSource),"one retained image for two placements");
        var first=(BitmapImage)multi[0].ImageSource;
        Check(first.StreamSource is DetachedStream && !first.StreamSource.CanRead,"decoded bitmap relinquishes input stream");
        Check(Pixel("gif",60,20)[2]==255,"GIF first frame");
        var color=Pixel("group-control",40,80);
        Check(color[2]==255,"zero group background opacity preserves child");
        color=Pixel("group-control",360,80);
        Check(color[2]>=63 && color[2]<=65 && color[1]==0 && color[3]>=63 && color[3]<=65,"child opacity once on transparent surface");
        color=Pixel("fixture",140,210);
        Check(color[2]>=127 && color[2]<=129 && color[3]==color[2],"minimal schema parent retains original inheritance");
        Check(Pixel("fixture",140,230)[3]==0,"clip does not expose blue half");
        var b=new LoadBudget(CancellationToken.None,new PreviewLimits());
        Check(PlainNote.Read("<p>一<br>二</p><style>hidden</style><p>三</p>","#fff",b).Text=="一\n二\n三","line breaks and style exclusion");
        Check(PlainNote.Read("<body><span>alpha</span> <span>beta</span></body>",null,b).Text=="alpha beta","inline whitespace");
        Check(PlainNote.Read("5 &lt; 7 and 9 &gt; 8",null,b).Text=="5 < 7 and 9 > 8","entities decoded once");
        Check(PlainNote.Read("<script>not shown</script>OK",null,b).Text=="OK","active content excluded");
        Check(Load("without-items_groups").Detail.Contains("缺少"),"partial schema visible");
        Check(!GeometryReader.Valid(new Matrix(1e9,0,0,1,1e10,0)) && !GeometryReader.Valid(new Matrix(0,0,0,0,0,0)),"bounds guard and singular matrix");
        Check(GeometryReader.Valid(new Matrix(-1,0,0,1,3,8)),"negative scale allowed");
    }
    static void Limits()
    {
        Reject("items-10000","记录数",new PreviewLimits{Rows=9999});
        Reject("thumb-good","大小",new PreviewLimits{MaxFile=256});
        Reject("thumb-empty","超限",new PreviewLimits{TotalInput=4});
        Reject("thumb-empty","超限",new PreviewLimits{DecodedBytes=3});
        Reject("gif","超限",new PreviewLimits{MaxFrames=1});
        Reject("thumb-empty","超限",new PreviewLimits{OriginalPixels=100});
        Reject("thumb-empty","超限",new PreviewLimits{TotalPoints=4});
        Reject("thumb-empty","超时",new PreviewLimits{Deadline=TimeSpan.Zero});
        Check(Load("with-note",new PreviewLimits{TotalChars=3}).Images==1,"text limit local");
        Check(Load("with-note",new PreviewLimits{AssetBytes=32}).Notes==1,"asset limit local");
        Check(Load("thumb-empty",new PreviewLimits{TotalPoints=5}).Images==1,"point boundary accepted");
        var bytes=File.ReadAllBytes(FileName("thumb-empty"));
        using(var stream=new MemoryStream(bytes))
        {
            var h=PurReader.Header(stream);int offset=(int)h.DatabaseEnd;
            bytes[offset+16]=3; bytes[offset+17]=0;
            bool denied=false;
            try{using(PurReader.Restore(stream,h,CancellationToken.None)){}}
            catch(InvalidDataException){denied=true;}
            Check(denied,"invalid page size");
            h.HeaderEnd=bytes.Length;
            denied=false;
            try{using(PurReader.Restore(stream,h,CancellationToken.None)){}}
            catch(InvalidDataException){denied=true;}
            Check(denied,"header cannot overlap restored body");
        }
    }
    static void Lifecycle()
    {
        Directory.CreateDirectory(SceneSnapshot.Root);
        using(var watcher=new FileSystemWatcher(SceneSnapshot.Root))
        {
            watcher.IncludeSubdirectories=true;
            int created=0;
            watcher.Created+=delegate{Interlocked.Increment(ref created);};
            watcher.EnableRaisingEvents=true;
            int cancelled=0;
            for(int i=0;i<3;i++)
                try{SceneLoader.Load(FileName("missing"),new CancellationToken(true));}
                catch(OperationCanceledException){cancelled++;}
            Thread.Sleep(100);
            Check(cancelled==3 && created==0,"pre-cancel before source or temporary I/O");
        }
        using(var c=new CancellationTokenSource())
        {
            bool cancelled=false;
            try{SceneLoader.Run(FileName("thumb-good"),c.Token,new PreviewLimits(),thumb=>c.Cancel());}
            catch(OperationCanceledException){cancelled=true;}
            Check(cancelled && !Directory.EnumerateDirectories(SceneSnapshot.Root).Any(),"cancel after thumbnail leaves no snapshot");
        }
        using(var fs=File.Open(FileName("thumb-good"),FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite|FileShare.Delete))
            Reject("thumb-good","占用");
        Check(Load("thumb-good").Images==1,"recover after writer leaves");
        using(var c=new CancellationTokenSource())
        using(var entered=new ManualResetEventSlim())
        using(var release=new ManualResetEventSlim())
        {
            var work=Task.Run(()=>SceneLoader.Run(FileName("thumb-good"),CancellationToken.None,new PreviewLimits(),
                thumb=>{entered.Set();release.Wait(5000);}));
            Check(entered.Wait(3000),"first preview started");
            c.CancelAfter(40);bool aborted=false;
            try{SceneLoader.Load(FileName("thumb-good"),c.Token);}catch(OperationCanceledException){aborted=true;}
            finally{release.Set();}
            Check(aborted && work.Result.Images==1,"cancel while queued, first task unaffected");
        }
        var file=FileName(Guid.NewGuid().ToString("N"));
        var saved=FileName(Guid.NewGuid().ToString("N"));
        File.Copy(FileName("thumb-good"),file);
        File.Copy(FileName("sample-portrait"),saved);
        var one=SceneLoader.Run(file,CancellationToken.None,new PreviewLimits(),thumb=>File.Replace(saved,file,null));
        var two=SceneLoader.Load(file,CancellationToken.None);
        Check(one.Image.Width>one.Image.Height && two.Image.Width<two.Image.Height,
            "atomic replacement cannot mix full and thumbnail source");
        var budget=new LoadBudget(CancellationToken.None,new PreviewLimits());
        using(var fs=File.OpenRead(file))
        using(var snapshot=PurReader.Restore(fs,PurReader.Header(fs),CancellationToken.None))
        {
            using(var db=new SqliteDb(snapshot.Database,budget))
            {
                long value=-1;
                db.Visit("PRAGMA trusted_schema",1,row=>value=row.Id(0));
                Check(value==0,"trusted schema protection read back");
                bool finalized=false;
                try{db.Visit("SELECT id FROM items",100,row=>{throw new FormatException();});}catch(FormatException){finalized=true;}
                db.Visit("SELECT id FROM items",100,row=>value=row.Id(0));
                Check(finalized && value==1,"early exit finalizes statement");
            }
            using(var c=new CancellationTokenSource())
            using(var db=new SqliteDb(snapshot.Database,new LoadBudget(c.Token,new PreviewLimits())))
            {
                bool stopped=false;
                try{db.Visit("SELECT id FROM items",10,row=>c.Cancel());}catch(OperationCanceledException){stopped=true;}
                Check(stopped,"SQL cancellation propagated");
            }
        }
        Check(!Directory.EnumerateDirectories(SceneSnapshot.Root).Any(),"owned temp database and lease removed");
        var busy=new SceneSnapshot();
        string path=busy.Database;
        using(File.Create(path))
        {
            busy.Dispose();
            Check(File.Exists(path),"busy snapshot cleanup deferred without throwing");
        }
        string parent=Path.GetDirectoryName(path);
        string marker=Path.Combine(parent,"ql-pur-v1.owner");
        var sweep=typeof(SceneSnapshot).GetMethod("Sweep",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
        using(var active=new SceneSnapshot())
        {
            File.WriteAllText(active.Database,"test");
            var foreign=Path.Combine(SceneSnapshot.Root,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(foreign);
            string sentinel=Path.Combine(foreign,"scene.db");
            try
            {
                File.WriteAllText(sentinel,"keep");
                sweep.Invoke(null,new object[]{SceneSnapshot.Root});
                Check(File.Exists(path),"recent inactive snapshot left untouched");
                File.SetLastWriteTimeUtc(marker,DateTime.UtcNow.AddDays(-2));
                sweep.Invoke(null,new object[]{SceneSnapshot.Root});
                Check(!Directory.Exists(parent) && File.Exists(active.Database) && File.ReadAllText(sentinel)=="keep",
                    "stale sweep restricted to owned snapshots");
            }
            finally{File.Delete(sentinel);Directory.Delete(foreign,false);}
        }
    }
    [STAThread] static int Main(string[] args)
    {
        // These fixtures assert the exact original Chinese diagnostics.
        System.Threading.Thread.CurrentThread.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("zh-CN");
        try
        {
            dir=args[0];
            Cases();Images();Limits();Lifecycle();
            Console.WriteLine("Regression passed: "+passed);
            return 0;
        }
        catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
