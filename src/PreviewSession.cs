using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QuickLook.Plugin.PureRef
{
    internal enum Stage { Idle, Loading, Thumbnail, Full, Fallback, Error, Closed }
    internal sealed class PreviewResult
    {
        internal Stage Stage;
        internal ImageSource Source;
        internal Scene Scene;
        internal bool Reused,Reload;
        internal StageTimes Times;
    }
    internal sealed class PreviewSession : IDisposable
    {
        readonly Dispatcher dispatcher;
        readonly string path;
        readonly Action<PreviewResult> update;
        CancellationTokenSource current;
        bool attached,closed;
        long generation;
        static int cold;
        bool starting;
        internal SnapshotCache Cache {get;private set;}
        internal Task Pending {get;private set;}

        internal PreviewSession(string path,Dispatcher dispatcher,Action<PreviewResult> update)
        {
            this.path=path;
            this.dispatcher=dispatcher;
            this.update=update;
        }
        // On the cold open, overlap first-use WPF control construction with
        // header and model work. Only an attached pane can receive callbacks.
        // Abandon a pane that did not join the control tree on this UI turn.
        internal void Prime()
        {
            if(Interlocked.Exchange(ref cold,1)!=0 || dispatcher.HasShutdownStarted)return;
            starting=true;
            dispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(delegate{
                if(starting)Detach();
            }));
            Begin();
        }
        void Begin()
        {
            Cancel();
            current=new CancellationTokenSource();
            Cache=new SnapshotCache();
            Pending=Execute(generation,current);
        }
        internal void Attach()
        {
            dispatcher.VerifyAccess();
            if(closed || attached)return;
            attached=true;
            if(!starting)Begin();
            starting=false;
            update(new PreviewResult{Stage=Stage.Loading});
        }
        bool Active(long n,CancellationTokenSource owner)
        {
            return !closed && attached && generation==n && current==owner;
        }
        async Task VerifyAvailable(SourceRevision version,LoadBudget budget)
        {
            // A short exclusive save doesn't consume the single revision retry.
            // Wait without owning a file, header lease or composition slot.
            for(int i=0;;i++)
            {
                budget.Token.ThrowIfCancellationRequested();
                int delay=50<<Math.Min(3,i);
                try{version.VerifyPath(path);return;}
                catch(SourceBusyException)
                {
                    if(i>=6 || budget.ElapsedMs+delay>=budget.Limits.Deadline.TotalMilliseconds)throw;
                }
                await Task.Delay(delay,budget.Token).ConfigureAwait(false);
            }
        }
        async Task<bool> Deliver(long n,CancellationTokenSource owner,SourceRevision version,PreviewResult result,LoadBudget budget)
        {
            // Never post a known dirty result. Bound retries for noisy folders.
            for(int pass=0;;pass++)
            {
                owner.Token.ThrowIfCancellationRequested();
                using(var guard=DeliveryGuard.Begin(path))
                {
                    await VerifyAvailable(version,budget).ConfigureAwait(false);
                    bool posted=await dispatcher.InvokeAsync(()=>{
                        if(!Active(n,owner))return false;
                        if(guard!=null && guard.Changed)return false;
                        update(result);
                        return true;
                    },DispatcherPriority.Normal,owner.Token).Task.ConfigureAwait(false);
                    owner.Token.ThrowIfCancellationRequested();
                    if(!posted)
                    {
                        if(pass>=4 || budget.TimedOut)throw new SourceBusyException();
                        continue;
                    }
                    // Change notifications can arrive late. Check the path once
                    // more off the dispatcher, even if the guard appeared clean.
                    await Task.Run(()=>VerifyAvailable(version,budget),owner.Token).ConfigureAwait(false);
                    return true;
                }
            }
        }
        async Task Execute(long n,CancellationTokenSource owner)
        {
            var budget=new LoadBudget(owner.Token,new PreviewLimits()){Snapshots=Cache};
            try
            {
                // A replace can happen even while the old handle is being read.
                // Validate both full and fallback results, including reuse hits.
                int busyRetries=0;
                for(int attempt=0;attempt<2;attempt++)
                {
                    var times=new StageTimes();
                    PreviewResult result;
                    BitmapSource thumb=null;
                    bool reused=false,waitForWriter=false;
                    try
                    {
                        var scene=await SceneLoader.ReadAsync(path,budget,bitmap=>{
                            thumb=bitmap;
                            if(!dispatcher.HasShutdownStarted)dispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(delegate{
                                if(Active(n,owner) && thumb==bitmap)
                                    update(new PreviewResult{Stage=bitmap==null?Stage.Loading:Stage.Thumbnail,Source=bitmap});
                            }));
                        },()=>reused=true,times).ConfigureAwait(false);
                        times.Ready=times.Now;
                        result=new PreviewResult{Stage=Stage.Full,Source=scene.Image,Scene=scene,Reused=reused,Times=times};
                    }
                    catch(OperationCanceledException){return;}
                    catch(SourceBusyException)
                    {
                        thumb=null;
                        waitForWriter=busyRetries++<2 && budget.ElapsedMs+200<budget.Limits.Deadline.TotalMilliseconds;
                        result=new PreviewResult{Stage=Stage.Error,Reload=true};
                    }
                    catch(Exception e)
                    {
                        Trace.WriteLine("PureRef preview: "+e.GetType().Name);
                        result=new PreviewResult{Stage=thumb==null?Stage.Error:Stage.Fallback,Source=thumb};
                    }
                    if(dispatcher.HasShutdownStarted || owner.IsCancellationRequested)return;
                    if(waitForWriter)
                    {
                        await Task.Delay(180,owner.Token).ConfigureAwait(false);
                        attempt--;
                        continue;
                    }
                    bool outdated=false;
                    if(times.Version!=null)
                    {
                        // Drain queued presentation callbacks before the last path
                        // check. Never perform filesystem I/O on the dispatcher.
                        if(!await dispatcher.InvokeAsync(()=>Active(n,owner),DispatcherPriority.Normal).Task.ConfigureAwait(false))return;
                        try
                        {
                            await Task.Run(()=>Deliver(n,owner,times.Version,result,budget),owner.Token).ConfigureAwait(false);
                            return;
                        }
                        catch(SourceBusyException)
                        {
                            result=new PreviewResult{Stage=Stage.Error,Reload=true};
                        }
                        catch(System.IO.IOException){outdated=true;}
                        catch(UnauthorizedAccessException){outdated=true;}
                    }
                    bool retry=outdated && attempt==0 && !budget.TimedOut;
                    if(outdated)
                    {
                        thumb=null;
                        budget.Snapshots.Invalidate();
                        result=new PreviewResult{Stage=retry?Stage.Loading:Stage.Error,Reload=!retry};
                    }
                    if(dispatcher.HasShutdownStarted)return;
                    await dispatcher.InvokeAsync(new Action(delegate{
                        if(!Active(n,owner))return;
                        if(!retry)current=null;
                        update(result);
                    }),DispatcherPriority.Normal).Task.ConfigureAwait(false);
                    if(!retry || owner.IsCancellationRequested)return;
                    var next=new PreviewLimits{Deadline=budget.Limits.Deadline-TimeSpan.FromMilliseconds(budget.ElapsedMs)};
                    budget=new LoadBudget(owner.Token,next){Snapshots=budget.Snapshots};
                }
            }
            catch(OperationCanceledException){}
            catch(Exception){Trace.WriteLine("PureRef: display update interrupted.");}
            finally
            {
                Interlocked.CompareExchange(ref current,null,owner);
                owner.Dispose();
            }
        }
        void Cancel()
        {
            generation++;
            var old=current;
            current=null;
            if(old!=null)try{old.Cancel();}catch(ObjectDisposedException){}
        }
        internal void Detach()
        {
            dispatcher.VerifyAccess();
            if(!attached && !starting)return;
            starting=attached=false;
            Cancel();
            Cache.Dispose();
            Cache=null;
        }
        public void Dispose(){if(closed)return;closed=true;Detach();}
    }
}
