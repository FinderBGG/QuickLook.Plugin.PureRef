using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Media.Imaging;
using QuickLook.Plugin.PureRef;

internal static class MemoryTests
{
    static int checks;
    static string root;
    static void Check(bool ok,string label)
    {
        if(!ok)throw new Exception("FAIL "+label);
        Console.WriteLine("PASS "+label);checks++;
    }
    static LoadBudget Budget(){return new LoadBudget(CancellationToken.None,new PreviewLimits());}
    static string FileOf(string key){return Path.Combine(root,key+".pur");}
    static void Buffers()
    {
        var input=new InputBuffer();
        var data=new byte[280377];new Random(1536).NextBytes(data);
        var mem=Marshal.AllocHGlobal(data.Length);
        try
        {
            Marshal.Copy(data,0,mem,data.Length);
            input.Fill(mem,data.Length);
            using(var s=input.Open())
            {
                var read=new byte[data.Length];
                Check(!s.CanWrite && s.Read(read,0,read.Length)==read.Length && data.SequenceEqual(read),"bounded unmanaged stream roundtrip");
            }
            input.Recycle();input.Fill(mem,91);
            using(var s=input.Open())
            {
                var read=new byte[512];
                Check(s.Length==91 && s.Read(read,0,512)==91 && s.ReadByte()==-1 && read.Take(91).SequenceEqual(data.Take(91)),"shorter image cannot see slot tail");
            }
            bool rejected=false;
            try{input.Fill(IntPtr.Zero,50);}catch(InvalidDataException){rejected=true;}
            Check(rejected,"absent data refused");
            input.Dispose();input.Dispose();
            bool closed=false;
            try{input.Open();}catch(ObjectDisposedException){closed=true;}
            Check(closed,"double disposal and no stale stream");
        }
        finally{input.Dispose();Marshal.FreeHGlobal(mem);}
    }
    static void Views()
    {
        string path=FileOf("photos");
        var budget=Budget();
        byte[] original;
        using(var first=File.OpenRead(path))
        using(var snapshot=PurReader.RestoreChecked(first,PurReader.Header(first),budget))
        using(var db=new SqliteDb(snapshot.Database,budget))
        {
            original=null;
            db.Visit("SELECT data FROM images WHERE id=1",1,x=>original=x.Geometry(0,128*PreviewLimits.MiB));
        }
        budget=Budget();
        using(var fs=SceneLoader.Open(path,budget))
        using(var db=BoardStore.Open(fs,PurReader.Header(fs),budget))
        using(var first=new InputBuffer())
        using(var other=new InputBuffer())
        {
            var repo=new SceneRepository(db,budget);
            repo.Inspect();
            repo.ReadInput(1,first);
            bool mapped=db.TemporaryBytes==0;
            for(int i=2;i<=24;i++)repo.ReadInput(i,other);
            if(mapped)Check(db.Rotations>=4,"mapping rotated between completed statements "+db.Rotations);
            long safe=-1;
            db.Database.Visit("PRAGMA query_only",1,x=>safe=x.Id(0));
            Check(safe==1,"rotation preserves query_only");
            db.Database.Visit("PRAGMA trusted_schema",1,x=>safe=x.Id(0));
            Check(safe==0,"rotation preserves untrusted schema");
            repo.FinishInputs();
            Check(db.Database==null,"SQLite and mapping closed before final decode");
            using(var s=first.Open())
            using(var sha=new SHA256Cng())
                Check(sha.ComputeHash(s).SequenceEqual(sha.ComputeHash(original)),"old slot valid after all rotations");
            var bmp=WpfBitmapReader.Decode(first,1024,8L*PreviewLimits.MiB,budget);
            Check(bmp.IsFrozen && bmp.PixelWidth==1024 && !((BitmapImage)bmp).StreamSource.CanRead,"decode after releasing store");
        }
        using(File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
        Check(true,"no source lock");
        var single=SceneLoader.Run(path,CancellationToken.None,new PreviewLimits{Parallelism=1,MapLocal=false},null);
        Check(single.Images==24 && single.Timing.TemporaryBytes>0,"unmapped fallback still decodes every image");
        using(var c=new CancellationTokenSource())
        {
            c.CancelAfter(8);
            bool stopped=false;
            try{SceneLoader.Load(path,c.Token);}catch(OperationCanceledException){stopped=true;}
            Check(stopped && WorkQueue.Available==1,"cancelled worker set drained");
        }
    }
    static Scene Read(string path,bool allow,out bool reused)
    {
        bool flag=false;
        var result=SceneLoader.Read(path,Budget(),null,()=>flag=true,allow);
        reused=flag;
        return result;
    }
    static Scene Reopen(string path,Scene prior,bool allow,bool mustReuse,string label)
    {
        RecentScene.Offer(prior);
        bool hit;var next=Read(path,allow,out hit);
        Check(hit==mustReuse && object.ReferenceEquals(prior,next)==mustReuse,label);
        GC.KeepAlive(prior);
        return next;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference OfferOnly(string path)
    {
        bool reused;
        var scene=Read(path,false,out reused);
        RecentScene.Offer(scene);
        return new WeakReference(scene);
    }
    static void Identity()
    {
        bool hit;
        string file=FileOf("photos");
        var first=Read(file,true,out hit);
        Check(!hit && first.Images==24,"first open performs complete decode");
        if(first.Reusable)
        {
            var second=Reopen(file,first,true,true,"unchanged recent scene reuses frozen drawing");
            var fresh=Reopen(file,second,false,false,"direct uncached request bypasses reuse");
            var alternate=Reopen(FileOf("alpha"),fresh,true,false,"different board cannot reuse previous image");
            Check(alternate.Images==16 && fresh.Images==24,"different counts on mixed boards");
            Reopen(file,fresh,true,true,"return to a live recent board");
            var thread=Thread.CurrentThread;
            var saved=thread.CurrentCulture;
            try
            {
                thread.CurrentCulture=CultureInfo.GetCultureInfo(saved.Name=="ja-JP"?"fr-FR":"ja-JP");
                Reopen(file,fresh,true,false,"culture change requires new drawing");
            }
            finally{thread.CurrentCulture=saved;}
            RecentScene.Offer(fresh);
            Thread.Sleep(1610);
            var expired=Read(file,true,out hit);
            Check(!hit && expired!=fresh,"expired scene rejected");
            var tmp=FileOf("in-place");
            File.Copy(file,tmp);
            var before=Read(tmp,false,out hit);
            var modified=File.GetLastWriteTimeUtc(tmp);
            Thread.Sleep(30);
            using(var f=File.Open(tmp,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                // Flip a reserved byte, keeping the file usable and length identical.
                f.Position=11;int v=f.ReadByte();f.Position=11;f.WriteByte((byte)(v^1));
            }
            File.SetLastWriteTimeUtc(tmp,modified);
            var edited=Reopen(tmp,before,true,false,"in-place save with restored timestamp detected");
            var replacement=FileOf("replacement");
            File.Copy(tmp,replacement);File.SetLastWriteTimeUtc(replacement,modified);
            File.Replace(replacement,tmp,null);
            Reopen(tmp,edited,true,false,"atomic replacement with matching length and time detected");
            GC.KeepAlive(first);
        }
        var stale=OfferOnly(file);
        GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
        Check(!stale.IsAlive,"recent entries own no scene lifetime");
        var small=Read(FileOf("small"),true,out hit);
        Check(!hit && !small.Reusable,"small files bypass reuse");
    }
    [STAThread]static int Main(string[] args)
    {
        try{root=args[0];Buffers();Views();Identity();Console.WriteLine("Memory checks: "+checks);return 0;}
        catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
