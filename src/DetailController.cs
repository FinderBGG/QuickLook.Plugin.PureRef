using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace QuickLook.Plugin.PureRef
{
    // All scheduling and publication belongs to the UI dispatcher. Discard stale
    // completions, even if a decoder finished only after its cancellation.
    internal sealed class DetailController
    {
        readonly Dispatcher dispatcher;
        readonly DispatcherTimer timer;
        readonly string path;
        readonly Action<DrawingImage> publish;
        Scene board;
        DetailFrame current;
        internal DetailFrame Current {get{return current;}}
        Rect visible;
        double density;
        CancellationTokenSource active;
        internal SnapshotCache Snapshots {get;set;}
        int retries;
        internal DetailController(string file,Dispatcher ui,Action<DrawingImage> update)
        {
            path=file;
            dispatcher=ui;
            publish=update;
            timer=new DispatcherTimer(DispatcherPriority.Background,ui){Interval=TimeSpan.FromMilliseconds(120)};
            timer.Tick+=Tick;
        }
        internal void Clear()
        {
            Stop();
            board=null;
            Snapshots=null;
            Replace(null);
        }
        void Replace(DetailFrame frame)
        {
            PreviewMemory.ReleasedDetails(current,frame);
            current=frame;
        }
        void Stop()
        {
            timer.Stop();
            var old=active;
            active=null;
            if(old!=null)try{old.Cancel();}catch(ObjectDisposedException){}
        }
        internal void Schedule(Scene scene,Rect area,double scale)
        {
            Stop();
            if(board!=scene)Replace(null);
            retries=0;
            timer.Interval=TimeSpan.FromMilliseconds(120);
            board=scene;
            visible=area;
            density=scale;
            if(scene.Revision!=null && scene.Placements.Count!=0)timer.Start();
        }
        void Tick(object sender,EventArgs args)
        {
            timer.Stop();
            if(board==null)return;
            var plan=DetailPlan.Choose(board,visible,density);
            if(plan.Targets.Count==0)
            {
                if(current!=null){Replace(null);publish(null);}
                return;
            }
            if(current!=null && current.Matches(plan))return;
            active=new CancellationTokenSource();
            Load(active,board,plan,current);
        }
        async void Load(CancellationTokenSource owner,Scene scene,DetailPlan plan,DetailFrame last)
        {
            DetailFrame frame=null;
            bool busy=false;
            try
            {
                var budget=new LoadBudget(owner.Token,new PreviewLimits{Deadline=TimeSpan.FromSeconds(15)});
                budget.Snapshots=Snapshots;
                frame=await WorkQueue.RunAsync(budget,()=>DetailFrame.Load(path,scene,plan,last,budget)).ConfigureAwait(false);
            }
            catch(OperationCanceledException){}
            catch(SourceBusyException){busy=true;}
            catch(Exception e){System.Diagnostics.Trace.WriteLine("PureRef detail: "+e.GetType().Name);}
            try
            {
                if(!dispatcher.HasShutdownStarted)
                    await dispatcher.InvokeAsync(new Action(delegate{
                        if(active!=owner || board!=scene)return;
                        active=null;
                        if(busy)
                        {
                            // Keep the last coherent detail while the writer is active.
                            if(retries++==0)
                            {
                                timer.Interval=TimeSpan.FromMilliseconds(320);
                                timer.Start();
                            }
                            return;
                        }
                        Replace(frame);
                        publish(frame==null?null:frame.Image);
                    }),DispatcherPriority.Background).Task.ConfigureAwait(false);
            }
            catch(OperationCanceledException){}
            catch(InvalidOperationException){}
            finally{owner.Dispose();}
        }
    }
}
