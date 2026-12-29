using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Linq;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.PureRef
{
    internal sealed class StageTimes
    {
        internal long QueueMs,SnapshotMs,ModelMs,DecodeMs,DrawMs,TemporaryBytes,TextMs;
        internal bool DiskBacked;
        internal SourceRevision Version;
        readonly long start=Stopwatch.GetTimestamp();
        internal double Now {get{return (Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;}}
        internal double HeaderQueue,Header,Thumb,Lookup,Ready,Handoff,Paint=-1,TextDuration,Join;
        internal bool TextParallel;
        internal double ClipMs,PaintCheckMs,GroupMs,FreezeMs;
        internal int RectClips,ExactClips;
        internal long IncomingBytes,RetiredBytes,InFlightBytes;
        internal bool HintDeferred;
        internal PipelineMetrics Pipeline;
        internal string DrawingDetails
        {
            get{return string.Format(CultureInfo.InvariantCulture,"{0:F3},{1:F3},{2:F3},{3:F3},{4},{5}",
                ClipMs,PaintCheckMs,GroupMs,FreezeMs,RectClips,ExactClips);}
        }
        internal string Details
        {
            get{return string.Format(CultureInfo.InvariantCulture,"{0:F3},{1:F3},{2:F3},{3:F3},{4:F3},{5:F3},{6:F3},{7:F3},{8:F3},{9}",
                    HeaderQueue,Header,Thumb,Lookup,Ready,Handoff,Paint,TextDuration,Join,TextParallel?1:0);}
        }
    }
    internal static class SceneLoader
    {
        internal static Scene Load(string path,CancellationToken token)
        {
            return Run(path,token,new PreviewLimits(),null);
        }
        internal static Scene Run(string path,CancellationToken token,PreviewLimits limits,Action<BitmapSource> thumbnail)
        {
            var budget=new LoadBudget(token,limits);
            return WorkQueue.Run(budget,()=>Read(path,budget,thumbnail));
        }
        internal static Scene Read(string path,LoadBudget budget,Action<BitmapSource> thumbnail,Action hit=null,bool allowReuse=false)
        {
            var times=new StageTimes{QueueMs=budget.ElapsedMs};
            using(var file=Open(path,budget))
            {
                var revision=SourceRevision.Capture(file);
                var header=ReadHeader(file,budget,thumbnail,times);
                return Finish(file,revision,header,budget,hit,allowReuse,times);
            }
        }
        // Limit simultaneous header reads and thumbnail decodes, never the
        // time spent waiting for composition. No source handle crosses the wait.
        // Cap previews waiting for a full slot across all windows. Beyond
        // the cap, fetch the thumbnail on admission to retain fallback support.
        const long ThumbLimit=48L*PreviewLimits.MiB;
        static readonly object ThumbSync=new object();
        static long queuedThumbBytes;
        internal static long QueuedThumbnailBytes {get{lock(ThumbSync)return queuedThumbBytes;}}
        static readonly SemaphoreSlim Headers=new SemaphoreSlim(3,3);
        internal static async Task<Scene> ReadAsync(string path,LoadBudget budget,Action<BitmapSource> thumbnail,Action hit,StageTimes times)
        {
            PurHeader header=null;
            BitmapSource preview=null;
            if(!await Headers.WaitAsync(budget.Remaining,budget.Token).ConfigureAwait(false))throw new TimeoutException();
            try
            {
                await Task.Run(()=>{
                    times.HeaderQueue=times.Now;
                    using(new UiText.Scope(budget.UILanguage))
                    using(var file=Open(path,budget))
                    {
                        times.Version=SourceRevision.Capture(file);
                        header=PurReader.Header(file);
                    }
                    times.Header=times.Now-times.HeaderQueue;
                    double before=times.Now;
                    if(thumbnail!=null)Thumbnail(header,b=>preview=b,budget);
                    header.Thumbnail=null;
                    times.Thumb=times.Now-before;
                },budget.Token).ConfigureAwait(false);
            }
            finally{Headers.Release();}
            long charge=0;
            bool deferred=false;
            if(preview!=null)
            {
                long size=(long)preview.PixelHeight*((preview.PixelWidth*Math.Max(32,preview.Format.BitsPerPixel)+31)/32*4);
                lock(ThumbSync)
                {
                    if(size+queuedThumbBytes<=ThumbLimit){queuedThumbBytes+=size;charge=size;}
                    else {preview=null;deferred=true;}
                }
            }
            try
            {
                budget.Check();
                if(preview!=null)thumbnail(preview);
                double queued=times.Now;
                return await WorkQueue.RunAsync(budget,()=>{
                    times.QueueMs=(long)(times.Now-queued);
                    using(var file=Open(path,budget))
                    {
                        var revision=SourceRevision.Capture(file);
                        if(deferred || revision==null || !revision.Same(times.Version))
                        {
                            // An old thumbnail is no longer a valid fallback, even
                            // if the new file cannot be parsed or has no thumbnail.
                            if(preview!=null)thumbnail(null);
                            times.Version=revision;
                            double before=times.Now;
                            header=PurReader.Header(file);
                            times.Header+=times.Now-before;
                            before=times.Now;
                            if(thumbnail!=null)Thumbnail(header,thumbnail,budget);
                            header.Thumbnail=null;
                            times.Thumb+=times.Now-before;
                        }
                        return Finish(file,revision,header,budget,hit,true,times);
                    }
                }).ConfigureAwait(false);
            }
            finally
            {
                if(charge>0)lock(ThumbSync)queuedThumbBytes-=charge;
            }
        }
        static PurHeader ReadHeader(FileStream file,LoadBudget budget,Action<BitmapSource> thumbnail,StageTimes times)
        {
            budget.Check();
            var header=PurReader.Header(file);
            times.Header=times.Now-times.HeaderQueue;
            double before=times.Now;
            if(thumbnail!=null)Thumbnail(header,thumbnail,budget);
            header.Thumbnail=null;
            times.Thumb=times.Now-before;
            return header;
        }
        static Scene Finish(FileStream file,SourceRevision revision,PurHeader header,LoadBudget budget,Action hit,bool allowReuse,StageTimes times)
        {
            if(hit!=null)
            {
                double before=times.Now;
                var previous=RecentScene.Take(file,revision,allowReuse && budget.Limits.MapLocal);
                times.Lookup=times.Now-before;
                if(previous!=null)
                {
                    budget.Check();
                    PreviewMemory.Activity(previous);
                    hit();
                    return previous;
                }
            }
            var scene=Compose(file,header,budget,times.QueueMs,hit!=null,times);
            scene.Culture=CultureInfo.CurrentCulture.Name;
            scene.UICulture=CultureInfo.CurrentUICulture.Name;
            scene.Reusable=hit!=null && scene.Skipped==0 && !scene.Timing.DiskBacked &&
                scene.PixelBytes>=16L*PreviewLimits.MiB && revision!=null && revision.Cacheable(file);
            scene.Revision=revision;
            scene.Header=header;
            return scene;
        }
        internal static void Thumbnail(PurHeader header,Action<BitmapSource> publish,LoadBudget budget)
        {
            if(header.Thumbnail==null || header.Thumbnail.Length==0)return;
            BitmapSource bitmap=null;
            try {bitmap=WpfBitmapReader.Decode(header.Thumbnail,1024,16L*PreviewLimits.MiB,budget);}
            catch(FieldLimitException) {}
            catch(Exception e){if(!PreviewFailure.Local(e))throw;}
            finally{header.Thumbnail=null;}
            budget.Check();
            if(bitmap!=null)publish(bitmap);
        }
        internal static Scene Compose(Stream file,PurHeader header,LoadBudget budget,long wait,bool viewer=false,StageTimes times=null)
        {
            budget.Check();
            if(times==null)times=new StageTimes{QueueMs=wait};
            var clock=Stopwatch.StartNew();
            using(var store=BoardStore.Open(file,header,budget))
            {
                times.TemporaryBytes=store.TemporaryBytes;
                times.SnapshotMs=clock.ElapsedMilliseconds;
                clock.Restart();
                var repo=new SceneRepository(store,budget);
                var model=repo.Read();
                var plan=new DecodePlan(model,budget);
                times.Pipeline=plan.Metrics;
                if(viewer)PreviewMemory.BeforeDecode(plan);
                times.ModelMs=clock.ElapsedMilliseconds;
                clock.Restart();
                Task text=null;
                if(model.Ordered.Any(n=>n.Note!=null))
                {
                    Action prepare=()=>{
                        var elapsed=Stopwatch.StartNew();
                        WpfRenderer.PrepareNotes(model,budget);
                        times.TextDuration=elapsed.Elapsed.TotalMilliseconds;
                        times.TextMs=(long)Math.Ceiling(times.TextDuration);
                    };
                    times.TextParallel=plan.Requested.Count>1 && budget.Limits.Parallelism>1;
                    if(times.TextParallel)text=Task.Run(()=>{
                        using(new UiText.Scope(budget.UILanguage))prepare();
                    });
                    else prepare();
                }
                clock.Restart();
                Dictionary<long,DecodedAsset> assets;
                try
                {
                    plan.Metrics.StartGen2=GC.CollectionCount(2);
                    assets=ImagePipeline.Decode(repo,plan,budget);
                    plan.Metrics.DecodedGen2=GC.CollectionCount(2)-plan.Metrics.StartGen2;
                    times.IncomingBytes=plan.Incoming;
                    times.RetiredBytes=plan.Retired;
                    times.InFlightBytes=plan.HighWater;
                    times.HintDeferred=plan.Deferred;
                    times.DecodeMs=clock.ElapsedMilliseconds;
                }
                finally
                {
                    if(text!=null)
                    {
                        double waiting=times.Now;
                        text.GetAwaiter().GetResult();
                        times.Join=times.Now-waiting;
                    }
                }
                clock.Restart();
                var scene=WpfRenderer.Compose(model,assets,budget,times);
                times.TemporaryBytes=store.TemporaryBytes;
                times.DrawMs=clock.ElapsedMilliseconds;
                times.DiskBacked=store.DiskBacked;
                scene.Timing=times;
                return scene;
            }
        }
        internal static FileStream Open(string path,LoadBudget budget,bool waitForSave=true)
        {
            for(int attempt=0;;attempt++)
            {
                budget.Check();
                try
                {
                    // One stable handle. Permit atomic replacement without mixing old and new bytes.
                    return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,65536);
                }
                catch(IOException ex)
                {
                    int code=ex.HResult&65535;
                    if(code!=32 && code!=33)throw;
                    if(!waitForSave || attempt==3)throw new SourceBusyException();
                    if(budget.Token.WaitHandle.WaitOne(50*(attempt+1)))budget.Check();
                }
            }
        }
    }
}
