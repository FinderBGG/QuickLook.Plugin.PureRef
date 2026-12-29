using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;

namespace QuickLook.Plugin.PureRef
{
    // Per-open times. Worker CPU and wait spans can overlap. No paths, decoded
    // pixels or per-frame event stream are retained by these counters.
    internal sealed class PipelineMetrics
    {
        internal long Wait,Read,Decode,Slowest,GateWait;
        internal int Items,DecodedGen2,StartGen2,Request=-1;
        internal double ReclaimMs,RetiredAgeMs;
        internal long MatureBytes,SurvivedBytes;
        internal bool OlderDrawing;
        internal string Decision="none";
        internal static double Ms(long ticks){return 1000.0*ticks/Stopwatch.Frequency;}
        internal void Worker(long elapsed,long gate)
        {
            Interlocked.Add(ref Decode,elapsed);
            Interlocked.Add(ref GateWait,gate);
            Interlocked.Increment(ref Items);
            long previous;
            while((previous=Interlocked.Read(ref Slowest))<elapsed &&
                Interlocked.CompareExchange(ref Slowest,elapsed,previous)!=previous){}
        }
    }

    // A large board can have several independently promoted surfaces. Sampling
    // only its largest bitmap can miss most of the surviving pixel bytes.
    internal sealed class SurfaceSamples
    {
        struct Entry { internal WeakReference Pixel; internal long Bytes; }
        readonly List<Entry> samples=new List<Entry>();
        internal void Add(DecodedAsset asset,long bytes)
        {
            if(bytes<256*1024)return;
            samples.Add(new Entry{Pixel=new WeakReference(asset.Bitmap),Bytes=bytes});
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal long Mature()
        {
            long total=0;
            foreach(var s in samples)
            {
                var target=s.Pixel.Target;
                if(target!=null && GC.GetGeneration(target)==GC.MaxGeneration)total+=s.Bytes;
            }
            return total;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Older(WeakReference reference)
        {
            var target=reference.Target;
            return target!=null && GC.GetGeneration(target)>0;
        }
    }
}
