using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using QuickLook.Plugin.PureRef;
using QuickLook.Common.Plugin;

static class MaintenanceTests {
 const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
 static string dir;
 static string PathOf(string key){return Path.Combine(dir,key+".pur");}
 static Window Open(){
  var w=new Window{Width=1040,Height=660,Left=-30000,Top=-30000,Opacity=0,ShowActivated=false,ShowInTaskbar=false,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize};
  w.Show();return w;
 }
 static void Pump(int ms){
  var f=new DispatcherFrame();
  var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
  timer.Tick+=delegate{timer.Stop();f.Continue=false;};timer.Start();Dispatcher.PushFrame(f);
 }
 static void Until(Func<bool> ok){
  var sw=Stopwatch.StartNew();
  while(!ok() && sw.ElapsedMilliseconds<10000)Pump(12);
  if(!ok())throw new TimeoutException("wait for view");
 }
 sealed class Pane : IDisposable {
  public Window W;
  public ContextObject C=new ContextObject();
  public PreviewPane P;
  public Grid Area;
  public Image Im;
  public Button[] Buttons;
  public IDataObject Data;
  public int Writes;
  public string FilePath;
  public TextBlock Info;
  public uint Stamp=1;
  public bool Fail;
  public Pane(Window w,string key){
   FilePath=PathOf(key);W=w;C.Title=Path.GetFileName(FilePath);
   P=new PreviewPane(FilePath,C,d=>{if(Fail)throw new IOException();Data=d;Writes++;},()=>Stamp);
   C.ViewerContent=P;w.Content=P;
   Area=P.Children.OfType<Grid>().Single();
   Im=Area.Children.OfType<Image>().Single();
   Info=P.Children.OfType<TextBlock>().Single();
   Buttons=P.Children.OfType<StackPanel>().Single().Children.OfType<Button>().ToArray();
   Until(()=>P.State==Stage.Full);Pump(70);
  }
  public void Click(int i){Buttons[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent,Buttons[i]));}
  public string BG(){return ((SolidColorBrush)Area.Background).Color.ToString();}
  public void Dispose(){P.Dispose(); W.Content=null;Pump(30);}
  public void Scale(int delta){
   var v=(ViewportState)typeof(PreviewPane).GetField("view",Flags).GetValue(P);
   if(delta==0)v.Fit();
   else v.Wheel(delta,new Point(Area.ActualWidth*.5,Area.ActualHeight*.5),Area.RenderSize,Im.RenderSize);
   typeof(PreviewPane).GetMethod("Apply",Flags).Invoke(P,null);
  }
  public byte[] Copy(string label){
   Data=null;
   var sw=Stopwatch.StartNew();Click(0);sw.Stop();
   double ui=sw.Elapsed.TotalMilliseconds;sw.Start();Until(()=>Data!=null);sw.Stop();
   var s=(Stream)Data.GetData("PNG");
   var png=new PngBitmapDecoder(s,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
   var b=new FormatConvertedBitmap(png.Frames.Single(),PixelFormats.Bgra32,null,0);
   byte[] a=new byte[b.PixelWidth*b.PixelHeight*4];b.CopyPixels(a,b.PixelWidth*4,0);
   int n=0;for(int i=3;i<a.Length;i+=4)if(a[i]!=0)n++;
   Console.WriteLine("COPY {0} {1}x{2} nonzero_alpha={3}/{4} click_ms={5:F3} delivered_ms={6:F2}",label,b.PixelWidth,b.PixelHeight,n,a.Length/4,ui,sw.Elapsed.TotalMilliseconds);
   return a;
  }
 }

 static int checks;
 static void Check(bool ok,string label) {
  if(!ok)throw new Exception("FAILED "+label);
  checks++;Console.WriteLine("PASS "+label);
 }
 static Scene Load(string name) {return SceneLoader.Load(PathOf(name),CancellationToken.None);}
 static LoadBudget Budget(SnapshotCache cache=null,bool map=true){
  return new LoadBudget(CancellationToken.None,new PreviewLimits{MapLocal=map}){Snapshots=cache};
 }
 static byte[] Pixels(BitmapSource b){
  var data=new byte[b.PixelWidth*b.PixelHeight*4];b.CopyPixels(data,b.PixelWidth*4,0);return data;
 }
 static System.Collections.Generic.IEnumerable<Drawing> Walk(Drawing d){
  yield return d;
  var group=d as DrawingGroup;
  if(group!=null)foreach(var x in group.Children)foreach(var y in Walk(x))yield return y;
 }

 static void Replace(string path,string scene){
  string next=path+".swap";
  File.Copy(PathOf(scene),next,true);
  File.Replace(next,path,null);
 }
 static readonly Dispatcher Ui=Dispatcher.CurrentDispatcher;
 static void Queued(){
  var start=new ManualResetEventSlim();var end=new ManualResetEventSlim();
  var work=WorkQueue.RunAsync(Budget(),()=>{start.Set();end.Wait(15000);return 0;});
  if(!start.Wait(6000))throw new TimeoutException("gate");
  var results=new PreviewResult[5];var thumbs=new int[5];
  var paths=Enumerable.Range(0,5).Select(i=>PathOf("waiting"+i)).ToArray();
  var sessions=paths.Select((path,i)=>{
   File.Copy(PathOf("thumb-good"),path);
   return new PreviewSession(path,Ui,r=>{results[i]=r;if(r.Stage==Stage.Thumbnail)thumbs[i]++;});
  }).ToArray();
  try{
   foreach(var session in sessions)session.Attach();
   Until(()=>thumbs.All(n=>n==1));
   Check(WorkQueue.Available==0 && results.All(r=>r.Stage==Stage.Thumbnail),"A11 all five headers available while composition blocked");
   Check(SceneLoader.QueuedThumbnailBytes>0 && SceneLoader.QueuedThumbnailBytes<=48L*1048576,"A11 queue accounts for thumbnail surfaces");
   foreach(var path in paths)using(File.Open(path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){}
   Check(true,"A02 write opens succeed for all queued files");
   Replace(paths[0],"empty21");
   File.WriteAllBytes(paths[1],File.ReadAllBytes(PathOf("empty21")));
   File.WriteAllBytes(paths[2],new byte[20]);
   sessions[3].Dispose();var saved=results[3];
   var when=File.GetLastWriteTimeUtc(paths[4]);string other=paths[4]+".tmp";
   File.Copy(paths[4],other);File.SetLastWriteTimeUtc(other,when);
   var before=new FileInfo(paths[4]).Length;
   File.Replace(other,paths[4],null);
   Check(File.GetLastWriteTimeUtc(paths[4])==when && before==new FileInfo(paths[4]).Length,"A01 identical size and time replacement prepared");
   end.Set();
   Until(()=>sessions.All(s=>s.Pending.IsCompleted) && work.IsCompleted);
   Check(SceneLoader.QueuedThumbnailBytes==0,"A11 thumbnail leases released after delivery and cancellation");
   Check(results[0].Stage==Stage.Full && results[0].Scene.Images==3 && thumbs[0]==1,"A01 atomic replacement without thumbnail");
   Check(results[1].Stage==Stage.Full && results[1].Scene.Images==3,"A02 in-place overwrite reads newer file");
   Check(results[2].Stage==Stage.Error && results[2].Source==null,"A01 invalid replacement cannot return stale thumbnail");
   Check(results[3]==saved,"A01 queued detach drops all later callbacks");
   Check(results[4].Stage==Stage.Full && thumbs[4]==2,"A01 changed identity invalidates equal length and time");
  }finally{end.Set();foreach(var s in sessions)s.Dispose();}
 }
 static void ThumbPressure(){
  int fallback=0,early=0;
  var start=new ManualResetEventSlim();var end=new ManualResetEventSlim();
  var work=WorkQueue.RunAsync(Budget(),()=>{start.Set();end.Wait(15000);return 0;});
  if(!start.Wait(6000))throw new TimeoutException();
  var all=Enumerable.Range(0,14).Select(i=>new PreviewSession(PathOf("large-thumb"),Ui,r=>{
   if(r.Stage==Stage.Thumbnail && !end.IsSet)early++;
   if(r.Stage==Stage.Fallback && r.Source!=null)fallback++;
  })).ToArray();
  try{
   foreach(var s in all)s.Attach();
   Until(()=>SceneLoader.QueuedThumbnailBytes>=48L*1048576);
   Pump(120);
   Check(early==12 && SceneLoader.QueuedThumbnailBytes==48L*1048576,"A11 14 large thumbnails respect 48 MiB prefetch cap");
   end.Set();Until(()=>all.All(s=>s.Pending.IsCompleted)&&work.IsCompleted);
   Check(fallback==14 && SceneLoader.QueuedThumbnailBytes==0,"A11 deferred thumbnails still support fallback");
  }finally{end.Set();foreach(var s in all)s.Dispose();}
 }
 static void LongQueue(){
  var path=PathOf("long-wait");File.Copy(PathOf("thumb-good"),path);
  PreviewResult last=null;
  using(var previous=new PreviewSession(PathOf("highlight-queue"),Ui,r=>{}))
  using(var s=new PreviewSession(path,Ui,r=>last=r)){
   previous.Attach();Until(()=>WorkQueue.Available==0);
   s.Attach();Until(()=>last.Stage==Stage.Thumbnail);
   using(File.Open(path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){}
   Check(!previous.Pending.IsCompleted,"A02 writable during real composition of another file");
   Replace(path,"empty21");Until(()=>s.Pending.IsCompleted);
   Check(last.Stage==Stage.Full && last.Scene.Images==3,"A01 newer file delivered after natural queue");
  }
  var first=PathOf("compose");File.Copy(PathOf("highlight-queue"),first);
  int old=0,loads=0;
  using(var s=new PreviewSession(first,Ui,r=>{last=r;if(r.Stage==Stage.Loading)loads++;if(r.Stage==Stage.Full && r.Scene.Images!=3)old++;})){
   s.Attach();Until(()=>WorkQueue.Available==0);Pump(40);
   Check(!s.Pending.IsCompleted,"A01 still composing before replacement");
   Replace(first,"empty21");Until(()=>s.Pending.IsCompleted);
   Check(last.Stage==Stage.Full && last.Scene.Images==3 && old==0 && loads==2,"A01 change during composition reloads once without old delivery");
  }
  var twice=PathOf("compose-twice");File.Copy(PathOf("highlight-queue"),twice);
  loads=0;
  using(var s=new PreviewSession(twice,Ui,r=>{last=r;if(r.Stage==Stage.Loading)loads++;})){
   s.Attach();Until(()=>WorkQueue.Available==0);Pump(40);Replace(twice,"highlight-queue");
   Until(()=>loads==2 && WorkQueue.Available==0);Pump(40);Replace(twice,"empty21");
   Until(()=>s.Pending.IsCompleted);
   Check(last.Stage==Stage.Error && last.Reload && last.Source==null && loads==2,"A01 two successive replacements request manual reload");
  }
  int late=0;
  using(var s=new PreviewSession(PathOf("highlight-queue"),Ui,r=>{if(r.Stage==Stage.Full)late++;})){
   s.Attach();Until(()=>WorkQueue.Available==0);Pump(50);
   Check(!s.Pending.IsCompleted,"A09 cancel while laying out");
   s.Detach();Until(()=>s.Pending.IsCompleted);
   Check(late==0 && WorkQueue.Available==1,"A09 canceled text yields slot and suppresses post-close delivery");
  }
 }
 static byte[] Bgra(BitmapSource b){return Pixels(new FormatConvertedBitmap(b,PixelFormats.Bgra32,null,0));}
 static byte[] Shot(string key){
  var board=Load(key);
  return Bgra(PreviewTools.Snapshot(board.Image,new Size(480,480),1,1));
 }
 static void Images(){
  var rect=Shot("crop-small");var clear=Shot("clear-tiny");
  Check(rect.Where((b,i)=>i%4==3 && b!=0).Count()==82944,"A07 main image has expected coverage");
  foreach(string k in new[]{"lead","last","near","sign1","sign-1"})
   Check(Shot("crop-"+k).SequenceEqual(rect),"A07 empty crop position and order "+k);
  foreach(string k in new[]{"far","neg","off"})
   Check(Shot("clear-"+k).SequenceEqual(clear),"A07 invisible ink "+k);
  foreach(var key in new[]{"metasize0","metasize1","metasize2"}){
   var b=Load(key);
   var widths=Walk(b.Image.Drawing).OfType<ImageDrawing>().Select(d=>((BitmapSource)d.ImageSource).PixelWidth).ToArray();
   Check(widths.Count(x=>x==2048)==2 && widths.Count(x=>x==24)==98 && b.PixelBytes<=192L*1048576,"A08 actual image size wins within budget "+key);
  }
  var s=Load("pair4k");
  foreach(int direction in new[]{1,-1}){
   DetailFrame frame=null;int decodes=0,lowest=int.MaxValue;long max=0;
   for(int i=0;i<=6;i++){
    int needed=direction==1?2130+i:2136-i;
    var plan=DetailPlan.Choose(s,new Rect(2296,600,3600,2100),needed/4096.0);
    if(frame==null||!frame.Matches(plan)){
     frame=DetailFrame.Load(PathOf("pair4k"),s,plan,frame,Budget());decodes+=frame.Decodes;
    }
    lowest=Math.Min(lowest,frame.Pixels.Values.Min(b=>b.PixelWidth));
    max=Math.Max(max,frame.Pixels.Values.Sum(b=>(long)b.PixelWidth*b.PixelHeight*4));
    if(frame.Pixels.Count!=2 || lowest<needed || plan.Reserved>PreviewLimits.DetailBytes)throw new Exception("A06 insufficient result");
   }
   Check(max<=PreviewLimits.DetailBytes && decodes==2,"A06 bidirectional "+direction+" decodes="+decodes+" min="+lowest+" peak="+max);
   var single=DetailPlan.Choose(s,new Rect(100,200,3200,2500),.7);
   Check(single.Targets.Count==1 && !frame.Matches(single),"A06 single-visible switches plan "+direction);
  }
  foreach(string k in new[]{"highlight-32","highlight-128","highlight-512","alternating-12","alternating-96","alternating-256"}){
   var b=Load(k);
   Check(b.Notes==1 && b.Skipped==0 && Walk(b.Image.Drawing).OfType<GlyphRunDrawing>().Any(),"A09 rich note renders "+k);
  }
 }

 static void Copies(Window a,Window b){
  var surface=typeof(PreviewCopy).GetField("SurfaceLock",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
  using(var pa=new Pane(a,"thumb-good"))
  using(var pb=new Pane(b,"empty21")){
   lock(surface){pa.Click(0);pa.Stamp++;}
   Pump(420);Check(pa.Writes==0,"A03 later external sequence suppresses stale write");
   lock(surface){pa.Click(0);pb.Click(0);}
   Until(()=>pb.Writes==1);Pump(40);Check(pa.Writes==0 && pb.Writes==1,"A03 newest across windows wins");
   pa.Fail=true;pa.Click(0);Until(()=>pa.Buttons[0].ToolTip!=null);
   pa.Fail=false;Until(()=>pa.Buttons[0].ToolTip==null);
   pa.Click(0);Until(()=>pa.Writes==1);
   Check(pa.Buttons[0].ToolTip==null,"A05 clipboard error feedback resets");
   int index=-1,total=0;
   var copier=new PreviewCopy();
   lock(surface){
    for(int i=0;i<12;i++){
     int captured=i;
     copier.Request(Ui,pa.P.Board.Image,new Size(800+i,600),1,1,d=>{total++;index=captured;},null,null,null,null,()=>1u);
    }
   }
   Until(()=>total>0);Pump(100);
   Check(index==11 && total==1,"A10 varying sizes share latest pending request");
  }
  a.Width=1280;a.Height=1024;Pump(100);
  using(var px=new Pane(a,"stripes")){
   Until(()=>px.Im.Source!=px.P.Board.Image);
   var dpi=VisualTreeHelper.GetDpi(px.Im);
   var reference=Bgra(PreviewTools.Snapshot(px.Im.Source,px.Area.RenderSize,dpi.DpiScaleX,dpi.DpiScaleY));
   var overview=Bgra(PreviewTools.Snapshot(px.P.Board.Image,px.Area.RenderSize,dpi.DpiScaleX,dpi.DpiScaleY));
   Check(!reference.SequenceEqual(overview),"A04 stripe fixture distinguishes refinement");
   Check(px.Copy("fit").SequenceEqual(reference),"A04 fitted copy matches refined pixels");
   px.Scale(360);
   var view=(ViewportState)typeof(PreviewPane).GetField("view",Flags).GetValue(px.P);
   view.Pan(new Vector(-63,29),px.Im.RenderSize);
   typeof(PreviewPane).GetMethod("Apply",Flags).Invoke(px.P,null);Pump(480);
   Check(px.Copy("zoom-pan").SequenceEqual(reference),"A04 zoomed panned copy is whole board");
   px.Scale(0);
   Check(px.Copy("immediate").SequenceEqual(reference),"A04 immediate fit matches refined pixels");
   Pump(450);Check(px.Copy("settled").SequenceEqual(reference),"A04 settled fit matches refined pixels");
   int before=px.Writes;
   lock(surface){px.Click(0);px.P.Dispose();a.Content=new Grid();}
   Until(()=>px.Writes==before+1);Pump(100);
   Check(px.Writes==before+1,"A05 whole-board copy survives close and switch once");
  }
 }
 static void Stability(){
  long unique=long.Parse(File.ReadAllText(Path.Combine(dir,"unique.txt")));
  foreach(var side in new[]{"metasize","reverse-"})
   foreach(int n in new[]{0,1,2})
    foreach(long limit in new[]{unique-1,unique,unique+1,unique*2}){
     var board=SceneLoader.Run(PathOf(side+n),CancellationToken.None,new PreviewLimits{TotalInput=limit},null);
     var skins=Walk(board.Image.Drawing).OfType<ImageDrawing>().Select(x=>(BitmapSource)x.ImageSource);
     int count=limit<unique?99:100;
     Check(board.Images==count && board.Skipped==100-count && board.PixelBytes<=192L*1048576 &&
       (limit<unique || skins.Count(x=>x.PixelWidth==2048)==2),"B01 "+side+n+" input "+limit+" count "+count);
    }
  foreach(string tag in new[]{"layer","crop","group","parent"}){
   var origin=Shot("frame-"+tag+"-0-1");
   foreach(int t in new[]{0,500000000,-500000000})
    foreach(int id in new[]{1,2}){
     var key="frame-"+tag+"-"+t+"-"+id;
     Check(Load(key).Images==2 && origin.SequenceEqual(Shot(key)) && origin.Any(x=>x!=0),"B06 pixels "+key);
    }
  }
  var empty=Load("alpha-far-0");
  Check(empty.Images==1 && empty.Image.Drawing.Bounds.Width==20 && Shot("alpha-far-0").Any(x=>x!=0),"B06 transparent outlier");
  Check(Load("alpha-far-1").Images==2,"B06 preserve one alpha unit");
  foreach(int n in new[]{6,7,63,64}){
   var s=Load("threshold-"+n);
   Check(s.Notes==1 && s.Skipped==0 && s.Image.IsFrozen && Shot("threshold-"+n).SequenceEqual(Shot("threshold-"+n)),
     "threshold styles "+n);
  }
  var pair=Load("pair4k");DetailFrame prev=null;int total=0;
  for(int demand=2497;demand<=2503;demand++){
   var plan=DetailPlan.Choose(pair,new Rect(2296,600,3600,2100),demand/4096.0);
   if(prev==null || !prev.Matches(plan)){
    prev=DetailFrame.Load(PathOf("pair4k"),pair,plan,prev,Budget());
    total+=prev.Decodes;
   }
   Check(plan.Reserved<=PreviewLimits.DetailBytes && prev.Pixels.Count==2 &&
     prev.Pixels.Values.All(x=>x.PixelWidth>=demand) &&
     prev.Pixels.Values.Sum(x=>(long)x.PixelWidth*x.PixelHeight*4)<=PreviewLimits.DetailBytes,
     "B04 two sufficient detail surfaces "+demand);
  }
  Check(total==2,"B04 seven sizes two decodes");
  foreach(bool unrelated in new[]{false,true}){
   string path=PathOf("dispatch-"+unrelated);
   File.Copy(PathOf("empty21"),path,true);
   int count=0,loads=0;
   PreviewResult final=null;
   DispatcherHookEventHandler swap=(sender,e)=>{
    if(e.Operation.Priority!=DispatcherPriority.Normal || ++count!=2)return;
    if(unrelated)File.WriteAllText(path+".other","other");
    else Replace(path,"thumb-good");
   };
   using(var session=new PreviewSession(path,Ui,r=>{if(r.Stage==Stage.Loading)loads++;final=r;})){
    Ui.Hooks.OperationStarted+=swap;
    try{session.Attach();Until(()=>session.Pending.IsCompleted);}
    finally{Ui.Hooks.OperationStarted-=swap;}
    Check(count>=2 && final.Stage==Stage.Full && final.Scene.Images==(unrelated?3:1) && loads==(unrelated?1:2),
      "B05 delivery matches disk, unrelated="+unrelated);
   }
  }
  string source=PathOf("saving");
  File.Copy(PathOf("stripes"),source,true);
  var scene=Load("saving");
  Size size=new Size(1280,1024);
  var planCopy=DetailPlan.Choose(scene,scene.Image.Drawing.Bounds,PreviewTools.FitScale(scene.Image,size,1,1));
  var detail=DetailFrame.Load(source,scene,planCopy,null,Budget(),true);
  var reference=Bgra(PreviewTools.Snapshot(detail.Image,size,1,1));
  int failed=0,writes=0,changed=0;
  var copier=new PreviewCopy();uint stamp=123;
  byte[] last=null;
  Action<DetailFrame> request=cached=>copier.Request(Ui,scene.Image,size,1,1,data=>{
   var png=new PngBitmapDecoder((Stream)data.GetData("PNG"),BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
   last=Bgra(png.Frames[0]);writes++;
  },()=>failed++,scene,source,cached,()=>stamp,()=>changed++);
  using(var locked=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.None)){
   request(detail);Until(()=>writes==1);
   Check(last.SequenceEqual(reference),"B02 same-version exact cache copies with busy source");
   request(null);Pump(1150);
   Check(writes==1 && failed==0 && WorkQueue.Available==1,"B02 retries yield board gate");
  }
  Until(()=>writes==2);
  Check(last.SequenceEqual(reference) && failed==0,"B02 save unlock preserves whole-board pixels");
  Replace(source,"empty21");request(null);
  Until(()=>changed==1);
  Check(writes==2 && failed==0,"B02 replaced bytes report reload");
  // Test each cancellation path using the actual timer source with a shorter deadline.
  var owner=typeof(PreviewCopy);
  var shell=owner.GetField("SurfaceLock",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
  Action expire=()=>{
   var j=owner.GetField("latest",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
   ((CancellationTokenSource)j.GetType().GetField("Stop",Flags).GetValue(j)).CancelAfter(70);
  };
  lock(shell){
   request(null);expire();Pump(230);
   Check(failed==1 && writes==2,"B03 exactly one live deadline feedback while renderer busy");
   request(null);expire();stamp++;Pump(230);
   Check(failed==1 && writes==2,"B03 external sequence suppresses timeout");
   request(null);expire();copier.Detach();Pump(230);
   Check(failed==1 && writes==2,"B03 detached timeout silent");
  }
  Pump(120);
  request(detail);expire();Thread.Sleep(300);Pump(200);
  Check(failed==2 && writes==2,"B03 dispatcher backlog expires without stale write");
  request(detail);Until(()=>writes==3);
  Check(failed==2 && last.SequenceEqual(reference),"B03 retry succeeds once");
 }


 [STAThread] static int Main(string[] args){
  Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
  dir=Path.Combine(args[0],"checks");
  var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
  try{
   Queued();ThumbPressure();LongQueue();Images();
   var a=Open();var b=Open();
   try{Copies(a,b);}finally{a.Close();b.Close();}
   Console.WriteLine("CHECK maintenance assertions="+checks);
   int before=checks;
   Stability();
   Console.WriteLine("CHECK stability assertions="+(checks-before));
   return 0;
  }catch(Exception e){Console.WriteLine(e);return 1;}
  finally{app.Shutdown();}
 }
}
