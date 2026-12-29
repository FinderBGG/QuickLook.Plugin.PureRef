using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using QuickLook.Plugin.PureRef;

internal static class FollowUpTests
{
    static string root;
    static int checks;
    static Dispatcher Ui {get{return Dispatcher.CurrentDispatcher;}}
    static string Extra(string name){return Path.Combine(root,"followup",name+".pur");}
    static string Case(string name){return Path.Combine(root,"checks",name+".pur");}
    static Scene Read(string path){return SceneLoader.Load(path,CancellationToken.None);}
    static void Check(bool ok,string label)
    {
        if(!ok)throw new Exception(label);
        checks++;Console.WriteLine("PASS "+label);
    }
    static void Pump(int ms)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);
    }
    static void Until(Func<bool> test)
    {
        var start=Stopwatch.StartNew();
        while(!test()){if(start.ElapsedMilliseconds>12000)throw new TimeoutException();Pump(8);}
    }
    static byte[] Pixels(BitmapSource img)
    {
        var pixels=new byte[img.PixelWidth*img.PixelHeight*4];
        img.CopyPixels(pixels,img.PixelWidth*4,0);return pixels;
    }
    static void Art()
    {
        foreach(string key in new[]{"boundary-2046-64","boundary-2047-63","boundary-2047-64","boundary-2048-64",
            "clear-2047-0","clear-2047-1","clear-2048-0","clear-2048-1","shift-0","shift-500000000"})
        {
            Scene board=Read(Extra(key));
            var shot=PreviewTools.Snapshot(board.Image,new Size(480,480),1,1);
            var data=Pixels(shot);
            int visible=0;
            for(int i=3;i<data.Length;i+=4)if(data[i]>0)visible++;
            Check(visible==230400 && board.Images==1 && board.Skipped==1,"C01 visible "+key);
        }
        var src=Read(Extra("grid-compact"));
        var second=Read(Extra("grid-large"));
        Check(src.Images==100 && second.Images==100 && src.Placements.Count==0 && second.Placements.Count==0 &&
            src.PixelBytes==second.PixelBytes && src.PixelBytes<=192L*1048576,"C02 complete resources, no supplemental read");
        foreach(int w in new[]{1000,1600})
        {
            var size=new Size(w,w);
            var a=Pixels(PreviewTools.Snapshot(src.Image,size,1,1));
            var b=Pixels(PreviewTools.Snapshot(second.Image,size,1,1));
            Check(a.SequenceEqual(b),"C02 equal detail across PNG encodings "+w);
        }
        var actual=Read(Extra("grid-honest"));
        Check(actual.Images==100 && actual.PixelBytes<=192L*1048576,"C02 accurate dimensions stay in budget");
    }
    static LoadBudget Budget(){return new LoadBudget(CancellationToken.None,new PreviewLimits());}
    static void Pan()
    {
        var b=Read(Case("pair4k"));
        foreach(int need in new[]{2508,2509,2520})
        {
            int total=0;DetailFrame frame=null;
            for(int i=0;i<7;i++)
            {
                var plan=DetailPlan.Choose(b,new Rect(2296+(i%2==0?-1:1),600,3600,2100),need/4096.0);
                if(frame==null || !frame.Matches(plan))
                {
                    frame=DetailFrame.Load(Case("pair4k"),b,plan,frame,Budget());total+=frame.Decodes;
                }
                if(plan.Reserved>PreviewLimits.DetailBytes || frame.Pixels.Count!=2 ||
                    frame.Pixels.Values.Max(x=>x.PixelWidth)<need)throw new Exception("bad plan");
            }
            Check(total==2,"C05 seam stays at two decodes "+need);
        }
        var left=DetailPlan.Choose(b,new Rect(2200,600,3600,2100),2520/4096.0);
        var right=DetailPlan.Choose(b,new Rect(2392,600,3600,2100),2520/4096.0);
        Check(left.Targets.First().Asset!=right.Targets.First().Asset && left.Targets.First().Edge==2520 &&
            right.Targets.First().Edge==2520,"C05 significant pan moves resolution");
    }
    static void Deliver(bool blank,bool sibling,int busyMs)
    {
        string path=Extra("receive"),next=Extra("update");
        File.Copy(blank?Extra("blank"):Case("empty21"),path,true);
        File.Copy(Case("thumb-good"),next,true);
        int normal=0,bad=0,ok=0;bool changed=false;Thread thread=null;
        DispatcherHookEventHandler before=(sender,e)=>{
            if(changed || e.Operation.Priority!=DispatcherPriority.Normal)return;
            normal++;
            if(sibling && normal==2)File.WriteAllText(path+".neighbor",DateTime.UtcNow.Ticks.ToString());
            if(normal!=(blank?1:sibling?3:2))return;
            File.Replace(next,path,null);changed=true;
            if(busyMs>0)
            {
                var held=File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                thread=new Thread(()=>{Thread.Sleep(busyMs);held.Dispose();});
                thread.Start();
            }
        };
        using(var session=new PreviewSession(path,Ui,r=>{
            if(r.Stage==Stage.Error || r.Stage==Stage.Full && r.Scene.Images!=1)bad++;
            if(r.Stage==Stage.Full && r.Scene.Images==1)ok++;
        }))
        {
            Ui.Hooks.OperationStarted+=before;
            try{session.Attach();Until(()=>session.Pending.IsCompleted);}
            finally{Ui.Hooks.OperationStarted-=before;if(thread!=null)thread.Join();}
            Check(changed && bad==0 && ok==1,"C04 publish latest only blank="+blank+" neighbor="+sibling+" busy="+busyMs);
        }
    }
    static void Copy()
    {
        var c=new PreviewCopy();string path=Extra("copy");
        File.Copy(Case("stripes"),path,true);
        var b=Read(path);var size=new Size(1280,1024);
        var plan=DetailPlan.WholeBoard(b,PreviewTools.FitScale(b.Image,size,1,1));
        var frame=DetailFrame.Load(path,b,plan,null,Budget(),true);
        int writes=0,failed=0;
        object gate=typeof(PreviewCopy).GetField("SurfaceLock",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
        Action<DetailFrame> click=f=>c.Request(Ui,b.Image,size,1,1,data=>writes++,()=>failed++,b,path,f,()=>9);
        lock(gate)
        {
            click(null);
            File.Copy(Case("empty21"),Extra("new"),true);File.Replace(Extra("new"),path,null);
            click(frame);
        }
        Until(()=>writes+failed>0);Pump(90);
        Check(writes==1 && failed==0,"C03 second click can supply exact cached board");
        var image=Read(Case("thumb-good")).Image;
        foreach(bool throws in new[]{false,true})
        {
            CancellationTokenSource deadline=null;bool done=false;
            lock(gate)
            {
                c.Request(Ui,image,new Size(400,300),1,1,data=>{
                    deadline.CancelAfter(25);Pump(180);done=true;
                    if(throws)throw new IOException();
                    writes++;
                },()=>failed++,null,null,null,()=>9);
                var job=typeof(PreviewCopy).GetField("latest",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
                deadline=(CancellationTokenSource)job.GetType().GetField("Stop",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(job);
            }
            Until(()=>done);Pump(70);
            Check(writes==2 && failed==(throws?1:0),"C06 reentrant destination single outcome throws="+throws);
        }
    }
    [STAThread]static int Main(string[] args)
    {
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        root=args[0];var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try
        {
            Art();Pan();Deliver(true,false,0);Deliver(false,true,0);Deliver(false,false,150);Deliver(false,false,650);Copy();
            Console.WriteLine("Follow-up checks: "+checks);return 0;
        }
        catch(Exception e){Console.WriteLine(e);return 1;}
        finally{app.Shutdown();}
    }
}
