using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Runtime;
using System.Collections.Generic;

namespace QuickLook.Plugin.PureRef
{
    // Each entry is only an opportunity to reuse an already live frozen drawing.
    // No control, file handle, path or decoded bitmap is kept alive by the list.
    internal static class RecentScene
    {
        sealed class Entry
        {
            internal WeakReference Board;
            internal long Offered;
        }
        static readonly List<Entry> Items=new List<Entry>();
        internal static void Offer(Scene board)
        {
            if(board==null || !board.Reusable)return;
            lock(Items)
            {
                if(Items.Count>=3)Items.RemoveAt(0);
                Items.Add(new Entry{Board=new WeakReference(board),Offered=Stopwatch.GetTimestamp()});
            }
        }
        internal static Scene Take(FileStream file,SourceRevision revision,bool allow)
        {
            Scene result=null;
            lock(Items)
            {
                for(int i=Items.Count-1;i>=0;i--)
                {
                    var scene=Items[i].Board.Target as Scene;
                    if(scene==null || Stopwatch.GetTimestamp()-Items[i].Offered>Stopwatch.Frequency*3/2)
                    {
                        Items.RemoveAt(i);
                        continue;
                    }
                    if(!scene.Revision.Same(revision))continue;
                    Items.RemoveAt(i);
                    if(allow && result==null && scene.Culture==CultureInfo.CurrentCulture.Name &&
                       scene.UICulture==CultureInfo.CurrentUICulture.Name)result=scene;
                }
            }
            return result!=null && revision.Cacheable(file)?result:null;
        }
    }

    // WPF owns the decoded surfaces. Detach immediately but never pull a WIC
    // handle out of a frozen drawing. Only track retired images weakly.
    internal static class PreviewMemory
    {
        sealed class Ticket
        {
            internal WeakReference Owner,Surface;
            internal long Bytes;
            internal bool Detail;
            internal SurfaceSamples Samples;
            internal long Detached;
        }
        static readonly object Sync=new object();
        static readonly List<Ticket> Retired=new List<Ticket>();
        static readonly Timer Wake=new Timer(OnIdle,null,Timeout.Infinite,Timeout.Infinite);
        const int IdleMs=850,SpacingMs=750;
        static long lastAction,lastHint,lastEphemeral;
        static void Prune(Scene showing)
        {
            for(int i=Retired.Count-1;i>=0;i--)
            {
                var item=Retired[i];
                if((!item.Owner.IsAlive && !item.Surface.IsAlive) ||
                   (showing!=null && item.Surface==showing.Surface))Retired.RemoveAt(i);
            }
        }
        internal static void Released(Scene scene)
        {
            if(scene==null || scene.Surface==null || scene.PixelBytes<=0)return;
            lock(Sync)
            {
                Prune(scene);
                if(Retired.Count>=64)Retired.RemoveAt(0);
                Retired.Add(new Ticket{Owner=new WeakReference(scene.Image),Surface=scene.Surface,Bytes=scene.PixelBytes,
                    Detached=Stopwatch.GetTimestamp(),Samples=scene.Samples});
                Postpone();
            }
        }
        // The new frame may share a frozen bitmap with the one it replaces.
        // Track only displaced surfaces and never retain the rendering tree here.
        internal static void ReleasedDetails(DetailFrame prior,DetailFrame next)
        {
            if(prior==null || prior==next || prior.Pixels.Count==0)return;
            lock(Sync)
            {
                Prune(null);
                foreach(var pair in prior.Pixels)
                {
                    var b=pair.Value;
                    System.Windows.Media.Imaging.BitmapSource kept;
                    if(next!=null && next.Pixels.TryGetValue(pair.Key,out kept) && b==kept)continue;
                    long bytes=(((long)b.PixelWidth*Math.Max(32,b.Format.BitsPerPixel)+31)/32)*4*b.PixelHeight;
                    if(Retired.Count>=64)Retired.RemoveAt(0);
                    var weak=new WeakReference(b);
                    Retired.Add(new Ticket{Owner=weak,Surface=weak,Bytes=bytes,Detail=true});
                }
                if(Retired.Count>0)Postpone();
            }
        }
        internal static void Activity(Scene showing)
        {
            lock(Sync)
            {
                if(Retired.Count==0)return;
                Prune(showing);
                if(Retired.Count!=0)Postpone();
            }
        }
        static void Postpone()
        {
            lastAction=Stopwatch.GetTimestamp();
            Wake.Change(IdleMs,Timeout.Infinite);
        }
        static double Since(long tick){return (Stopwatch.GetTimestamp()-tick)*1000.0/Stopwatch.Frequency;}
        // The first worker sample sees releases that have reached the CLR,
        // not necessarily those still in the WPF render queue.
        static void Describe(DecodePlan plan)
        {
            foreach(var item in Retired)
            {
                plan.Retired+=item.Bytes;
                if(item.Samples!=null)plan.Metrics.MatureBytes+=item.Samples.Mature();
                if(!item.Detail && item.Bytes>=16L*PreviewLimits.MiB && SurfaceSamples.Older(item.Owner))
                    plan.Metrics.OlderDrawing=true;
                if(item.Detached!=0)plan.Metrics.RetiredAgeMs=Math.Max(plan.Metrics.RetiredAgeMs,Since(item.Detached));
            }
        }
        static bool pending;
        static int Decide(DecodePlan plan,long total,bool followUp)
        {
            long mb=PreviewLimits.MiB;
            // Never force full collections on ordinary rapid young-board churn.
            // A genuinely promoted board may need a full pass sooner than idle.
            bool mature=plan.Metrics.OlderDrawing || plan.Metrics.MatureBytes>0;
            bool backlog=total>=160*mb;
            if(plan.Incoming<64*mb || total<96*mb || total+plan.Incoming<208*mb)return -1;
            if(!followUp && (mature || backlog) && Since(lastHint)>=(mature?160:385))
                return GC.MaxGeneration;
            if(Since(lastEphemeral)>=(followUp?8:100) && Since(lastHint)>=95)
                return Math.Min(1,GC.MaxGeneration);
            return -1;
        }
        static void OnIdle(object unused){TryReclaim(null);}
        internal static void BeforeDecode(DecodePlan plan)
        {
            long incoming=0;
            foreach(var asset in plan.Requested)
            {
                double ratio=Math.Min(1,asset.Edge/Math.Max(asset.Width,asset.Height));
                incoming+=(long)(4*asset.Width*asset.Height*ratio*ratio);
            }
            plan.Incoming=incoming;
            if(PreviewCopy.InProgress)plan.WindowBytes=8*PreviewLimits.MiB;
            TryReclaim(plan);
        }
        // Slot progress provides a second observation point, without a stall
        // or timer. A second young pass is allowed only on measured survival.
        internal static void CheckRelease(DecodePlan plan)
        {
            if(plan.Metrics.Request!=1 || plan.Retired<96L*PreviewLimits.MiB)return;
            TryReclaim(plan,true);
        }
        static void TryReclaim(DecodePlan plan,bool followUp=false)
        {
            bool switching=plan!=null;
            int generation=GC.MaxGeneration;
            lock(Sync)
            {
                if(pending || Retired.Count==0)return;
                Prune(null);
                long total=0;int boards=0;
                foreach(var item in Retired){total+=item.Bytes;if(!item.Detail)boards++;}
                if(switching)
                {
                    if(followUp)plan.Metrics.SurvivedBytes=total;
                    else Describe(plan);
                    generation=Decide(plan,total,followUp);
                    if(!followUp && total>=96L*PreviewLimits.MiB && total+plan.Incoming>=208L*PreviewLimits.MiB)
                    {
                        plan.Deferred=generation!=GC.MaxGeneration;
                        if(total>=160L*PreviewLimits.MiB)plan.WindowBytes=Math.Min(plan.WindowBytes,12*PreviewLimits.MiB);
                    }
                    if(generation<0)
                    {
                        if(!followUp)plan.Metrics.Decision=total<96L*PreviewLimits.MiB ||
                            plan.Incoming<64L*PreviewLimits.MiB || total+plan.Incoming<208L*PreviewLimits.MiB?
                            "below-threshold":"rate-limited";
                        return;
                    }
                }
                else
                {
                    bool small=total<48L*PreviewLimits.MiB;
                    if(small && (boards<2 || total<16L*PreviewLimits.MiB))return;
                    double delay=Math.Max(SpacingMs-Since(lastHint),(small?3500:IdleMs)-Since(lastAction));
                    if(delay>0 || WorkQueue.Available==0)
                    {
                        Wake.Change((int)Math.Max(180,Math.Ceiling(delay)),Timeout.Infinite);
                        return;
                    }
                }
                pending=true;
            }
            Request(generation,plan,followUp);
        }
        static void Request(int generation,DecodePlan plan,bool followUp)
        {
            bool sent=false;
            long start=Stopwatch.GetTimestamp();
            try
            {
                if(GCSettings.LatencyMode!=GCLatencyMode.Interactive || GCSettings.IsServerGC)
                {
                    if(plan!=null)plan.Metrics.Decision="host-mode";
                    return;
                }
                GC.Collect(generation,GCCollectionMode.Default,false);
                sent=true;
                if(plan!=null)
                {
                    plan.Metrics.Request=generation;
                    plan.Metrics.ReclaimMs+=Since(start);
                    plan.Metrics.Decision=followUp?"young-recheck":generation==GC.MaxGeneration?"mature":"young";
                }
            }
            catch(InvalidOperationException){if(plan!=null)plan.Metrics.Decision="unavailable";}
            finally
            {
                lock(Sync)
                {
                    pending=false;
                    if(sent)
                    {
                        if(generation==GC.MaxGeneration)lastHint=start;
                        else lastEphemeral=start;
                        // Do not forget a surviving drawing or a simultaneous release.
                        Prune(null);
                    }
                }
            }
        }
    }
}
