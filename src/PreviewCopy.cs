using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QuickLook.Plugin.PureRef
{
    // One process-wide STA, at most one active render and one queued request.
    // The job owns frozen data and a destination. Closing a pane disconnects
    // feedback, without revoking an explicit copy accepted from the user.
    internal sealed class PreviewCopy
    {
        sealed class Job
        {
            internal ImageSource Source;
            internal Scene Board;
            internal DetailFrame Details;
            internal string Path;
            internal Size Size;
            internal double X,Y;
            internal Dispatcher Ui;
            internal Action<IDataObject> Put;
            internal Func<uint> Sequence;
            internal uint Stamp;
            internal long Serial;
            internal PreviewCopy Owner;
            internal Notice Status;
            internal bool Changed;
            internal readonly CancellationTokenSource Stop=new CancellationTokenSource();
            internal readonly Stopwatch Clock=Stopwatch.StartNew();
        }
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        static readonly object Sync=new object();
        static readonly object SurfaceLock=new object();
        static readonly AutoResetEvent Wake=new AutoResetEvent(false);
        static Job latest,pending;
        static long issued;
        static bool started;
        internal static bool InProgress {get{lock(Sync)return latest!=null;}}
        // The deadline can expire while the worker is blocked or the job is
        // still pending. Queue only a small notification, never a frozen board.
        sealed class Notice
        {
            internal long Serial;
            internal uint Stamp;
            internal Func<uint> Sequence;
            internal PreviewCopy Owner;
            internal Dispatcher Ui;
            enum State { Waiting, Committing, Finished }
            State state;
            internal void BeginCommit(){state=State.Committing;}
            internal void Succeeded(){state=State.Finished;}
            internal void Expire()
            {
                if(Serial!=Interlocked.Read(ref issued) || Ui.HasShutdownStarted)return;
                try {Ui.BeginInvoke(DispatcherPriority.Normal,new Action(delegate{
                    if(state==State.Waiting)Fail(false);
                }));}
                catch(InvalidOperationException){}
            }
            // Even a reentrant destination owns the outcome once Put begins.
            internal void Fail(bool changed)
            {
                if(state==State.Finished || Serial!=Interlocked.Read(ref issued))return;
                state=State.Finished;
                var callback=changed && Owner.reload!=null?Owner.reload:Owner.feedback;
                if(callback==null)return;
                try {if(Sequence()==Stamp && Serial==Interlocked.Read(ref issued))callback();}
                catch(Exception e){Trace.WriteLine("PureRef notification: "+e.GetType().Name);}
            }
        }
        Action feedback,reload;
        internal void Detach(){feedback=reload=null;}
        internal void Request(Dispatcher ui,ImageSource source,Size size,double x,double y,Action<IDataObject> put,Action failed,
            Scene board=null,string path=null,DetailFrame details=null,Func<uint> sequence=null,Action changed=null)
        {
            ui.VerifyAccess();
            if(source==null || !source.IsFrozen || size.Width<=0 || size.Height<=0)return;
            sequence=sequence??GetClipboardSequenceNumber;
            uint stamp=sequence();
            feedback=failed;
            reload=changed;
            // Only the exceptional second click with a new frame needs a plan.
            // Do not traverse a board under the process-wide worker lock.
            Job observed;
            lock(Sync)observed=latest;
            bool improved=false;
            if(observed!=null && observed.Owner==this && observed.Source==source && observed.Board==board &&
                board!=null && details!=null && details!=observed.Details && observed.Size==size &&
                observed.X==x && observed.Y==y && observed.Stamp==stamp)
            {
                var plan=DetailPlan.WholeBoard(board,PreviewTools.FitScale(source,size,x,y));
                improved=details.CoversExactly(plan) &&
                    (observed.Details==null || !observed.Details.CoversExactly(plan));
            }
            lock(Sync)
            {
                var old=latest;
                if(old!=null && !(old==observed && improved) && old.Owner==this && old.Source==source && old.Size==size && old.X==x && old.Y==y &&
                    old.Stamp==stamp && old.Clock.ElapsedMilliseconds<15000 && !old.Stop.IsCancellationRequested)return;
                long serial=Interlocked.Increment(ref issued);
                if(old!=null)old.Stop.Cancel();
                if(pending!=null)pending.Stop.Dispose();
                pending=latest=new Job{Owner=this,Serial=serial,Ui=ui,Source=source,Size=size,X=x,Y=y,Put=put,
                    Board=board,Path=path,Details=details,Stamp=stamp,Sequence=sequence};
                pending.Status=new Notice{Serial=serial,Stamp=stamp,Sequence=sequence,Owner=this,Ui=ui};
                pending.Stop.Token.Register(pending.Status.Expire);
                pending.Stop.CancelAfter(15000);
                if(!started)
                {
                    try
                    {
                        var worker=new Thread(Run){IsBackground=true,Name="PureRef clipboard"};
                        worker.SetApartmentState(ApartmentState.STA);
                        started=true;worker.Start();
                    }
                    catch(Exception e)
                    {
                        started=false;
                        pending.Stop.Dispose();
                        pending=latest=null;
                        Trace.WriteLine("PureRef copy: "+e.GetType().Name);
                        if(failed!=null)failed();
                        return;
                    }
                }
                Wake.Set();
            }
        }
        static void Run()
        {
            for(;;)
            {
                bool signaled=Wake.WaitOne(8000);
                Job job;
                lock(Sync)
                {
                    job=pending;
                    pending=null;
                    if(job==null && !signaled){started=false;break;}
                }
                if(job!=null)Render(job);
            }
            var local=Dispatcher.FromThread(Thread.CurrentThread);
            if(local!=null && !local.HasShutdownStarted)local.InvokeShutdown();
        }
        static ImageSource WholeBoard(Job job)
        {
            var scene=job.Board;
            if(scene==null || scene.Revision==null || scene.Placements.Count==0)return job.Source;
            double density=PreviewTools.FitScale(job.Source,job.Size,job.X,job.Y);
            var plan=DetailPlan.WholeBoard(scene,density);
            if(plan.Targets.Count==0)return job.Source;
            var left=TimeSpan.FromSeconds(15)-job.Clock.Elapsed;
            if(left<=TimeSpan.Zero)throw new TimeoutException();
            var budget=new LoadBudget(job.Stop.Token,new PreviewLimits{Deadline=left});
            // Reuse only identical resolutions. A previous zoom is never allowed
            // to change the sampling grid of the output.
            for(int delay=60;;delay=Math.Min(480,delay*2))
            {
                try
                {
                    var frame=WorkQueue.Run(budget,()=>DetailFrame.Load(job.Path,scene,plan,job.Details,budget,true));
                    if(frame.Image==null || frame.Pixels.Count!=plan.Targets.Count)throw new InvalidDataException();
                    return frame.Image;
                }
                catch(SourceBusyException)
                {
                    // The saved path may be replaced during this wait. Each retry
                    // verifies the original revision, without holding the board gate.
                    if(job.Sequence()!=job.Stamp)throw new OperationCanceledException();
                    budget.Token.WaitHandle.WaitOne(Math.Min(delay,(int)Math.Ceiling(budget.Remaining.TotalMilliseconds)));
                    budget.Check();
                }
            }
        }
        static void Render(Job job)
        {
            BitmapSource pixels=null;
            MemoryStream encoded=null;
            try
            {
                lock(SurfaceLock)
                {
                    job.Stop.Token.ThrowIfCancellationRequested();
                    var source=WholeBoard(job);
                    job.Stop.Token.ThrowIfCancellationRequested();
                    pixels=PreviewTools.Snapshot(source,job.Size,job.X,job.Y);
                    job.Stop.Token.ThrowIfCancellationRequested();
                    if(pixels!=null)
                    {
                        var png=new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create(pixels));
                        var bytes=new MemoryStream();
                        png.Save(bytes);
                        bytes.Position=0;encoded=bytes;
                    }
                }
            }
            catch(SourceChangedException){job.Changed=true;}
            catch(FileNotFoundException){job.Changed=true;}
            catch(DirectoryNotFoundException){job.Changed=true;}
            catch(OperationCanceledException){}
            catch(Exception e){Trace.WriteLine("PureRef encode: "+e.GetType().Name);}
            try
            {
                if(!job.Stop.IsCancellationRequested && !job.Ui.HasShutdownStarted)
                {
                    // A blocked dispatcher must not grow an unbounded queue of
                    // encoded images. Wait here, never on the QuickLook UI.
                    var dispatch=job.Ui.InvokeAsync(()=>Commit(job,pixels,encoded),
                        DispatcherPriority.Normal,job.Stop.Token);
                    dispatch.Task.GetAwaiter().GetResult();
                }
            }
            catch(OperationCanceledException){}
            catch(Exception e){Trace.WriteLine("PureRef clipboard: "+e.GetType().Name);}
            finally
            {
                lock(Sync)
                {
                    if(latest==job)latest=null;
                    job.Stop.Dispose();
                }
            }
        }
        static void Commit(Job job,BitmapSource pixels,MemoryStream encoded)
        {
            try
            {
                if(encoded==null || job.Clock.ElapsedMilliseconds>=15000)throw new IOException();
                var data=new DataObject();
                data.SetData("PNG",encoded,false);
                data.SetImage(pixels);
                lock(Sync)
                {
                    if(job.Serial!=issued || latest!=job || job.Stop.IsCancellationRequested)return;
                    // End coalescing before invoking the destination: the next
                    // click may legitimately request a second copy.
                    latest=null;
                }
                if(job.Sequence()!=job.Stamp || Interlocked.Read(ref issued)!=job.Serial)return;
                if(job.Stop.IsCancellationRequested || job.Clock.ElapsedMilliseconds>=15000)throw new TimeoutException();
                job.Status.BeginCommit();
                job.Put(data);
                job.Status.Succeeded();
            }
            catch(Exception e)
            {
                Trace.WriteLine("PureRef copy: "+e.GetType().Name);
                job.Status.Fail(job.Changed);
            }
        }
    }
}
