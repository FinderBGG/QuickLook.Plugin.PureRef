using System;
using System.IO;
using System.Threading;
namespace QuickLook.Plugin.PureRef
{
    // A single attached pane owns this slot. While SQLite is reading a snapshot,
    // BoardStore (not the timer or the UI thread) has exclusive ownership of it.
    internal sealed class SnapshotCache : IDisposable
    {
        readonly object sync=new object();
        readonly Timer expiry;
        readonly int lifetime;
        SceneSnapshot idle;
        SourceRevision key;
        long expires;
        bool closed;
        internal int Writes {get;private set;}
        internal int Hits {get;private set;}
        internal SnapshotCache(int idleMilliseconds=8000)
        {
            lifetime=idleMilliseconds;
            expiry=new Timer(Expire,null,Timeout.Infinite,Timeout.Infinite);
        }
        static long Millis()
        {
            return (long)(System.Diagnostics.Stopwatch.GetTimestamp()*1000.0/System.Diagnostics.Stopwatch.Frequency);
        }
        internal SceneSnapshot Take(SourceRevision source)
        {
            lock(sync)
            {
                if(closed || idle==null)return null;
                if(source==null || !source.Same(key) || expires<=Millis())
                {
                    var stale=idle;idle=null;key=null;
                    expiry.Change(Timeout.Infinite,Timeout.Infinite);
                    ThreadPool.QueueUserWorkItem(_=>stale.Dispose());
                    return null;
                }
                var result=idle;idle=null;key=null;
                expiry.Change(Timeout.Infinite,Timeout.Infinite);
                Hits++;
                return result;
            }
        }
        internal void Created(){lock(sync)Writes++;}
        internal bool Return(SceneSnapshot value,SourceRevision source)
        {
            if(source==null || !source.HasChangeTime)return false;
            lock(sync)
            {
                if(closed || idle!=null)return false;
                idle=value;key=source;
                expires=Millis()+lifetime;
                expiry.Change(lifetime,Timeout.Infinite);
                return true;
            }
        }
        void Expire(object state)
        {
            SceneSnapshot retired;
            lock(sync)
            {
                if(closed || idle==null)return;
                int delay=(int)(expires-Millis());
                if(delay>0){expiry.Change(delay,Timeout.Infinite);return;}
                retired=idle;idle=null;key=null;
            }
            retired.Dispose();
        }
        internal void Invalidate()
        {
            SceneSnapshot retired;
            lock(sync)
            {
                if(closed || idle==null)return;
                expiry.Change(Timeout.Infinite,Timeout.Infinite);
                retired=idle;idle=null;key=null;
            }
            retired.Dispose();
        }
        public void Dispose()
        {
            SceneSnapshot retired;
            lock(sync)
            {
                if(closed)return;
                closed=true;
                expiry.Dispose();
                retired=idle;idle=null;key=null;
            }
            if(retired!=null)ThreadPool.QueueUserWorkItem(_=>retired.Dispose());
        }
    }
}
