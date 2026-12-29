using System;
using QuickLook.Common.Plugin;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace QuickLook.Plugin.PureRef
{
    internal sealed class PreviewPane : Grid,IDisposable
    {
        readonly Grid viewport;
        readonly CanvasImage image;
        readonly MatrixTransform transform=new MatrixTransform();
        readonly ViewportState view=new ViewportState();
        readonly PreviewTools tools;
        readonly TextBlock error;
        readonly PreviewSession session;
        Point last;
        readonly DetailController detail;
        Scene board;
        bool dragging,disposed;
        internal Stage State { get; private set; }
        internal string DrawingTiming {get;private set;}
        internal string TimingDetails {get;private set;}
        internal string LastTiming {get;private set;}
        internal Scene Board { get { return board; } }
        public PreviewPane(string path):this(path,null,null){}
        internal PreviewPane(string path,ContextObject host,Action<IDataObject> writer,Func<uint> clipboardVersion=null)
        {
            session=new PreviewSession(path,Dispatcher,Show);
            session.Prime();
            viewport=new Grid{ClipToBounds=true};
            image=new CanvasImage{Stretch=Stretch.Uniform};
            error=new TextBlock{Text=UiText.Unavailable,IsHitTestVisible=false,FontSize=14,TextWrapping=TextWrapping.Wrap,
                MaxWidth=650,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,Visibility=Visibility.Collapsed};
            RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
            image.RenderTransform=transform;
            viewport.Children.Add(image);
            viewport.Children.Add(error);
            Children.Add(viewport);
            tools=new PreviewTools(this,viewport,image,error,path,host,writer,()=>detail.Current,clipboardVersion);
            viewport.MouseWheel+=Wheel;
            viewport.MouseLeftButtonDown+=Down;
            viewport.MouseMove+=Move;
            viewport.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e)
            {if(dragging){StopDrag();e.Handled=true;}};
            viewport.LostMouseCapture+=delegate{dragging=false;viewport.Cursor=null;};
            image.SizeChanged+=delegate{Apply();};
            viewport.SizeChanged+=delegate{Apply();};
            detail=new DetailController(path,Dispatcher,UpdateDetail);
            // Start from attachment to the presentation source, allowing file work
            // to overlap the first layout. Loaded remains the fallback path.
            PresentationSource.AddSourceChangedHandler(this,SourceChanged);
            Loaded+=delegate{session.Attach();};
            Unloaded+=delegate{
                session.Detach();
                StopDrag();
                tools.Clear();
                image.FirstPaint=null;
                image.Source=null;
                detail.Clear();
                ReleaseBoard();
                if(!disposed)State=Stage.Idle;
            };
        }
        void SourceChanged(object sender,SourceChangedEventArgs args)
        {
            if(!disposed && args.NewSource!=null)session.Attach();
        }
        void ReleaseBoard()
        {
            if(board==null)return;
            if(State==Stage.Full)RecentScene.Offer(board);
            PreviewMemory.Released(board);
            board=null;
        }
        void Show(PreviewResult result)
        {
            if(disposed)return;
            State=result.Stage;
            PreviewMemory.Activity(result.Scene);
            error.Visibility=State==Stage.Error?Visibility.Visible:Visibility.Collapsed;
            if(State==Stage.Loading || State==Stage.Error)
            {
                image.FirstPaint=null;
                image.Source=null;
                if(board!=null)
                {
                    detail.Clear();
                    ReleaseBoard();
                }
                error.Text=result.Reload?UiText.Reload:UiText.Unavailable;
                if(State==Stage.Error)session.Cache.Dispose();
                tools.Clear();
                LastTiming=TimingDetails=DrawingTiming=null;
                return;
            }
            board=result.Scene;
            image.Source=result.Source;
            if(board!=null)
            {
                var t=result.Times;
                t.Handoff=t.Now;
                LastTiming=string.Join(",",t.QueueMs,t.SnapshotMs,t.ModelMs,t.DecodeMs,t.DrawMs,t.TemporaryBytes,t.TextMs,result.Reused?1:0);
                TimingDetails=t.Details;
                DrawingTiming=t.DrawingDetails;
                image.FirstPaint=delegate{t.Paint=t.Now;TimingDetails=t.Details;};
                if(board.Placements.Count!=0)detail.Snapshots=session.Cache;
                else session.Cache.Dispose();
            }
            if(State==Stage.Fallback)session.Cache.Dispose();
            if(State==Stage.Full || State==Stage.Fallback)tools.Show(board);
            Apply();
        }
        void UpdateDetail(DrawingImage refined)
        {
            if(disposed || board==null || State!=Stage.Full)return;
            image.Source=refined??board.Image;
        }
        protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi,newDpi);
            if(detail!=null)Apply();
        }
        void Apply()
        {
            PreviewMemory.Activity(board);
            transform.Matrix=view.MatrixFor(image.RenderSize);
            if(disposed || board==null || State!=Stage.Full || viewport.ActualWidth<=0 || viewport.ActualHeight<=0)return;
            var dpi=VisualTreeHelper.GetDpi(image);
            Rect bounds=board.Image.Drawing.Bounds;
            double fit=Math.Min(viewport.ActualWidth/bounds.Width,viewport.ActualHeight/bounds.Height);
            var visible=view.Visible(viewport.RenderSize,bounds,fit);
            detail.Schedule(board,visible,fit*view.Scale*Math.Max(dpi.DpiScaleX,dpi.DpiScaleY));
        }
        void Reset(){StopDrag();view.Fit();Apply();}
        void Wheel(object sender,MouseWheelEventArgs e)
        {
            if(e.Delta==0 || disposed || image.Source==null)return;
            view.Wheel(e.Delta,e.GetPosition(viewport),viewport.RenderSize,image.RenderSize);
            Apply();
            e.Handled=true;
        }
        void Down(object sender,MouseButtonEventArgs e)
        {
            tools.Dismiss();
            if(disposed || image.Source==null)return;
            if(e.ClickCount>=2){Reset();e.Handled=true;return;}
            if(!viewport.CaptureMouse())return;
            last=e.GetPosition(viewport);
            dragging=true;
            viewport.Cursor=Cursors.Hand;
            e.Handled=true;
        }
        void Move(object sender,MouseEventArgs e)
        {
            if(!dragging)return;
            if(!viewport.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed){StopDrag();return;}
            var point=e.GetPosition(viewport);
            view.Pan(point-last,image.RenderSize);
            last=point;
            Apply();
        }
        void StopDrag()
        {
            dragging=false;
            if(viewport.IsMouseCaptured)viewport.ReleaseMouseCapture();
            viewport.Cursor=null;
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            tools.Clear();
            session.Dispose();
            detail.Clear();
            PresentationSource.RemoveSourceChangedHandler(this,SourceChanged);
            ReleaseBoard();
            StopDrag();
            image.FirstPaint=null;
            image.Source=null;
            State=Stage.Closed;
        }
    }
}
