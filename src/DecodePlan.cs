using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.PureRef
{
    internal sealed class DecodePlan
    {
        internal readonly List<Asset> Requested;
        internal readonly long Allowance;
        internal long Incoming,Retired,HighWater;
        internal readonly PipelineMetrics Metrics=new PipelineMetrics();
        internal int WindowBytes=16*PreviewLimits.MiB;
        internal bool Deferred;
        internal DecodePlan(SceneModel model,LoadBudget budget)
        {
            Requested=model.Ordered.Where(x=>x.Picture!=null)
                .Select(x=>x.Picture.Resource).Distinct().Select(id=>model.Assets[id]).ToList();
            Allowance=budget.Limits.DecodedBytes/Math.Max(1,Requested.Count);
            // Preserve the established whole-board sampling grid.
            int edge=Math.Min(2048,(int)Math.Sqrt(Allowance/4));
            foreach(Asset asset in Requested){asset.Edge=edge;asset.PixelAllowance=Allowance;}
            if(edge>=2048 || edge<1)return;
            // Reserve even 128-bit formats for small assets. Redistribute only
            // material savings, keeping the established grid on homogeneous boards.
            long spare=0;
            int large=0;
            foreach(var asset in Requested)
            {
                long major=(long)Math.Ceiling(Math.Max(asset.Width,asset.Height));
                long cost=16L*major*major;
                if(cost<Allowance)spare+=Allowance-cost;
                else large++;
            }
            if(spare/Math.Max(1,large)<Allowance/16)return;
            // Declarations only determine read order. No bitmap loses its
            // original share before WIC confirms the actual source dimensions.
            Donors=Requested.Where(a=>{
                long major=(long)Math.Ceiling(Math.Max(a.Width,a.Height));
                return 16L*major*major<Allowance;
            }).ToList();
        }
        internal readonly List<Asset> Donors;
        internal IEnumerable<Asset> Schedule(Dictionary<long,DecodedAsset> result,Action drain)
        {
            if(Donors==null)
            {
                foreach(var a in Requested)yield return a;
                yield break;
            }
            long refund=0;
            int count=Requested.Count;
            // Cheap blob lengths are a scheduling hint only. Defer unlikely
            // donors until we can spend confirmed savings on their first read.
            // Keep one full share for every still unprobed asset.
            foreach(var batch in Donors.GroupBy(a=>a.EncodedBytes>=Allowance ||
                a.EncodedBytes>Math.Max(4096,16*a.Width*a.Height)).OrderBy(g=>g.Key))
            {
                long first=Allowance+refund/Math.Max(1,count);
                foreach(var a in batch)
                {
                    a.PixelAllowance=first;
                    a.Edge=(int)Math.Min(2048,Math.Sqrt(first/4));
                    yield return a;
                }
                drain();
                foreach(var asset in batch)
                {
                    var probe=result[asset.Id];
                    if(probe.Bitmap==null){count--;continue;}
                    var b=probe.Bitmap;
                    if(probe.Width>b.PixelWidth || probe.Height>b.PixelHeight)continue;
                    // A full frame will never be upgraded. Settle its measured
                    // stride against its original share, even in a later batch.
                    // A negative refund pays back any extra bytes it consumed.
                    long stride=((long)b.PixelWidth*Math.Max(32,b.Format.BitsPerPixel)+31)/32*4;
                    long retained=stride*b.PixelHeight;
                    asset.PixelAllowance=retained;
                    refund+=Allowance-retained;
                    count--;
                }
            }
            long share=Allowance+refund/Math.Max(1,count);
            int next=(int)Math.Min(2048,Math.Sqrt(share/4));
            // A second read must never consume input reserved for a first read.
            // Keep upgrades in source order, with the original bitmap as fallback.
            var upgrades=new List<Asset>();
            foreach(var a in Requested)
            {
                DecodedAsset seen;
                if(result.TryGetValue(a.Id,out seen))
                {
                    // Re-read only a misdeclared large source that can actually
                    // improve. The first pass stays valid if no input budget remains.
                    if(seen.Bitmap==null || Math.Max(seen.Width,seen.Height)<=Math.Max(seen.Bitmap.PixelWidth,seen.Bitmap.PixelHeight)
                        || a.Edge>=next)continue;
                }
                a.PixelAllowance=share;
                a.Edge=next;
                if(seen==null)yield return a;
                else upgrades.Add(a);
            }
            foreach(var a in upgrades)yield return a;
        }
    }
    internal sealed class DecodedAsset
    {
        internal Asset Asset;
        internal BitmapSource Bitmap;
        internal int Width,Height,Bpp;
        internal long GateWait;
        internal string Problem;
    }
    internal static class ImagePipeline
    {
        sealed class Slot
        {
            internal readonly InputBuffer Buffer=new InputBuffer();
            internal int Count;
            internal Task Worker;
        }
        // Only the producer touches SQLite. A worker owns its slot until OnLoad has
        // detached the stream. Bound in-flight input as well as the worker count.
        internal static Dictionary<long,DecodedAsset> Decode(SceneRepository repo,DecodePlan plan,LoadBudget budget)
        {
            var result=new Dictionary<long,DecodedAsset>();
            int capacity=Math.Max(1,Math.Min(plan.Requested.Count,budget.Limits.Parallelism));
            var slots=Enumerable.Range(0,capacity).Select(i=>new Slot()).ToArray();
            int firstWave=capacity;
            try
            {
                foreach(var asset in plan.Schedule(result,()=>{
                    long barrier=Stopwatch.GetTimestamp();
                    foreach(var pending in slots)Finish(pending);
                    plan.Metrics.Wait+=Stopwatch.GetTimestamp()-barrier;
                }))
                {
                    budget.Check();
                    if(firstWave--==0)PreviewMemory.CheckRelease(plan);
                    var output=new DecodedAsset{Asset=asset};
                    DecodedAsset existing;
                    bool upgrade=result.TryGetValue(asset.Id,out existing);
                    if(upgrade && asset.EncodedBytes>budget.InputRemaining)continue;
                    if(!upgrade)result.Add(asset.Id,output);
                    long wait=Stopwatch.GetTimestamp();
                    var slot=slots.FirstOrDefault(x=>x.Worker==null || x.Worker.IsCompleted);
                    if(slot==null)slot=slots[Task.WaitAny(slots.Select(x=>x.Worker).ToArray())];
                    Finish(slot);
                    // Retire completed payloads and make room before SQLite
                    // materializes the next blob. A lone large input runs alone.
                    bool serial=upgrade || capacity==1 || asset.EncodedBytes>8*PreviewLimits.MiB ||
                        asset.Width*asset.Height>8000000;
                    long active=0;
                    foreach(var other in slots)
                    {
                        if(other.Worker==null)continue;
                        if(serial || other.Worker.IsCompleted)Finish(other);
                        else active+=other.Count;
                    }
                    while(active>0 && active+asset.EncodedBytes>plan.WindowBytes)
                    {
                        var busy=slots.Where(s=>s.Worker!=null).ToArray();
                        var done=busy[Task.WaitAny(busy.Select(s=>s.Worker).ToArray())];
                        active-=done.Count;
                        Finish(done);
                    }
                    long read=Stopwatch.GetTimestamp();
                    plan.Metrics.Wait+=read-wait;
                    try
                    {
                        if(asset.Edge<=0)throw new FieldLimitException();
                        repo.ReadInput(asset.Id,slot.Buffer);
                        slot.Count=slot.Buffer.Count;
                        plan.HighWater=Math.Max(plan.HighWater,active+slot.Count);
                    }
                    catch(FieldLimitException){output.Problem=UiText.AssetLimit;continue;}
                    catch(InvalidDataException){output.Problem=UiText.Damaged;continue;}
                    finally{plan.Metrics.Read+=Stopwatch.GetTimestamp()-read;}
                    if(serial)
                    {
                        DecodeOne(slot,output,asset.PixelAllowance,budget,plan.Metrics);
                        if(upgrade && output.Bitmap!=null)result[asset.Id]=output;
                        slot.Buffer.Recycle();slot.Count=0;
                    }
                    else
                    {
                        slot.Worker=Task.Run(()=>{
                            using(new UiText.Scope(budget.UILanguage))
                                DecodeOne(slot,output,output.Asset.PixelAllowance,budget,plan.Metrics);
                        });
                    }
                }
                // All SQLite statements have finished. Release the view before
                // waiting for the last independent decoders.
                repo.FinishInputs();
                long tail=Stopwatch.GetTimestamp();
                foreach(var slot in slots){Finish(slot);slot.Buffer.Dispose();}
                plan.Metrics.Wait+=Stopwatch.GetTimestamp()-tail;
                return result;
            }
            finally
            {
                // On cancellation or a failed read, drain every previously launched
                // worker before freeing the shared preview queue for another board.
                foreach(var slot in slots)
                {
                    if(slot.Worker!=null)try{Finish(slot);}catch(Exception){}
                    slot.Buffer.Dispose();
                }
            }
        }
        static void Finish(Slot slot)
        {
            if(slot.Worker==null)return;
            var worker=slot.Worker;
            slot.Worker=null;
            worker.GetAwaiter().GetResult();
            slot.Count=0;
            slot.Buffer.Recycle();
        }
        static void DecodeOne(Slot slot,DecodedAsset output,long allowance,LoadBudget budget,PipelineMetrics metrics)
        {
            long start=Stopwatch.GetTimestamp();
            try {output.Bitmap=WpfBitmapReader.Decode(slot.Buffer,output.Asset.Edge,allowance,budget,output);}
            catch(FieldLimitException){output.Problem=UiText.ImageLimit;}
            catch(Exception e)
            {
                if(e is OperationCanceledException || !PreviewFailure.Local(e))throw;
                output.Problem=UiText.Damaged;
            }
            finally{metrics.Worker(Stopwatch.GetTimestamp()-start,output.GateWait);}
        }
    }
}
