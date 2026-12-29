using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using QuickLook.Plugin.PureRef;
using QuickLook.Common.Plugin;

static class AuditTests {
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
  public Pane(Window w,string key){
   FilePath=PathOf(key);W=w;C.Title=Path.GetFileName(FilePath);
   P=new PreviewPane(FilePath,C,d=>{Data=d;Writes++;});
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
 static string Glyphs(Drawing d){
  return string.Concat(Walk(d).OfType<GlyphRunDrawing>().Select(x=>new string(x.GlyphRun.Characters.ToArray())));
 }
 static void Drawings(){
  foreach(var align in new[]{"left","center","right"}){
   var result=RichNote.Render("<p align='"+align+"'>R<b>EF_2026</b>_0143_final</p>",null,null,114,35);
   Check(Glyphs(result)=="REF_2026_0143_final" && result.Bounds.Height>80,"F02 full mixed glyphs "+align);
  }
  foreach(var pair in new[]{"latin:ABCDEF:92","sku:REF_2026_0143_final:92","numeric:12345678901234:122","rich:REF_2026_0143_final:92"}){
   var arg=pair.Split(':');var s=Load("label-"+arg[0]);
   Check(Glyphs(s.Image.Drawing)==arg[1] && s.Image.Height==int.Parse(arg[2]),"F02 untrimmed "+arg[0]);
  }
  foreach(var key in new[]{"space","inline","prewrap","tight"}){
   string expected=key=="tight"?"redblue":key=="prewrap"?"red   blue":"red blue";
   Check(Glyphs(Load("text-"+key).Image.Drawing)==expected,"F05 whitespace "+key);
  }
  var nb=RichNote.Render("<body><p>A<span>&nbsp;</span>B</p>\r\n  <p>C</p></body>",null,null,160);
  // WPF emits a normal space glyph for NBSP. Compare the final drawing
  // with numeric NBSP and check there is no extra paragraph.
  var numeric=RichNote.Render("<p>A<span>&#160;</span>B</p><p>C</p>",null,null,160);
  Check(Glyphs(nb).Replace('\u00a0',' ')=="A BC" && Glyphs(nb)==Glyphs(numeric) && nb.Bounds==numeric.Bounds &&
     Math.Abs(nb.Bounds.Height-92)<.001,"F05 nonbreaking space and paragraph indent");
  foreach(var pair in new[]{"copy:169","reg:174","euro:8364","hellip:8230","mdash:8212"}){
   var v=pair.Split(':');string mark="<p><span style='color:#E58140;font-size:24px;font-weight:700'>X &{0}; Y</span></p>";
   Func<string,Drawing> render=name=>RichNote.Render(string.Format(mark,name),null,null,220);
   Drawing a=render(v[0]),b=render("#"+v[1]);
   var glyph=Walk(a).OfType<GlyphRunDrawing>().First();
   Check(Glyphs(a)==Glyphs(b) && Glyphs(a).Contains(((char)int.Parse(v[1])).ToString())
      && glyph.GlyphRun.FontRenderingEmSize==24 && glyph.GlyphRun.GlyphTypeface.Weight==FontWeights.Bold
      && glyph.ForegroundBrush.ToString()=="#FFE58140" && a.Bounds==b.Bounds,"F06 named/numeric style "+v[0]);
  }
  Check(Load("unknown-entity").Notice.Contains("纯文本"),"F06 fallback visible in metadata");
  foreach(bool compact in new[]{false,true}){
   foreach(string txt in new[]{"","<p></p>","<p><br/></p>","<br>x","x<br/>","x<br/><br/>y"}){
    int lines=txt.Contains("<br/><br/>")?3:txt.Contains("<br")?2:1;
    var d=RichNote.Render(txt,null,null,180,1,compact);
    Check(Math.Abs(d.Bounds.Height-30*lines-(compact?8:32))<.001 && Math.Abs(d.Bounds.Top+d.Bounds.Height/2)<.001,
      "F07 line count "+lines+" compact="+compact+" "+txt);
   }
  }
  var group=Load("groups");
  Check(group.Images==24 && group.Groups==12 && group.Skipped==0,"F01 all 12 group children and controls");
  var older=Load("groups-20");
  Check(older.Images==23 && older.Groups==11,"F01 preserve 2.0 historical group inheritance");
  var canvas=PreviewTools.Snapshot(group.Image,new Size(1280,960),1,1);
  var bytes=Pixels(canvas);
  uint[] fills={0xff121212,0xff121212,0,0xff50a0de};
  for(int i=0;i<4;i++)foreach(int y in new[]{85,250,415}){
   int k=4*(y*1280+160+i*320);
   Check(BitConverter.ToUInt32(bytes,k)==0xffef7540 && BitConverter.ToUInt32(bytes,k-55*4)==fills[i],
     "F01 F08 child and background column="+i+" row="+y);
  }
  var half=Pixels(PreviewTools.Snapshot(Load("groups-half").Image,new Size(1280,960),1,1));
  Check(new[]{85,250,415}.All(y=>Math.Abs(half[(y*1280+800)*4+3]-128)<=1),"F01 child opacity independent");
  foreach(string prefix in new[]{"translate-","pan-"}){
   var origin=Pixels(PreviewTools.Snapshot(Load(prefix+"0").Image,new Size(480,480),1,1));
   foreach(var dist in new[]{"-500000000","500000000"}){
    var s=Load(prefix+dist);
    Check(s.Origin.Length>1e8 && Pixels(PreviewTools.Snapshot(s.Image,new Size(480,480),1,1)).SequenceEqual(origin)
      && origin.Any(v=>v!=0),"F09 translated RGBA "+prefix+dist);
   }
  }
  foreach(var key in new[]{"clear-note","clear-ink","clip-corner"}){
   var s=Load(key);Check(s.Image.Drawing.Bounds==new Rect(0,0,200,140)&&s.Images==1&&s.Notes+s.Drawings==0,"F10 ignore "+key);
  }
  Check(Load("half-ink").Image.Width>5000 && Load("padded").Image.Width==680,"F10 keep translucent ink and deliberate margins");
  foreach(int n in new[]{2,3,562,563}){
   Check(PreviewTools.Extent(n+.49)==n && PreviewTools.Extent(n+.5)==n+1 && PreviewTools.Extent(n+.51)==n+1,"F15 rounding near "+n);
  }
  Check(PreviewTools.Extent(.0001)==1,"F15 minimum extent");
  foreach(string key in new[]{"159","160","161","corner"})
   Check(Load("contact-"+key).Image.Width==(key=="159"?2659:160),"F16 contact "+key);
 }
 static void Quality(){
  var s=Load("stripes");
  foreach(int w in new[]{336,800,1088,1536,1920,2048}){
   var size=new Size(w,w*9.0/16);
   var view=new Image{Source=s.Image,Stretch=Stretch.Uniform};
   RenderOptions.SetBitmapScalingMode(view,BitmapScalingMode.HighQuality);
   view.Measure(size);view.Arrange(new Rect(size));view.UpdateLayout();
   var target=new RenderTargetBitmap(w,(int)size.Height,96,96,PixelFormats.Pbgra32);
   target.Render(view);
   Check(Pixels(PreviewTools.Snapshot(s.Image,size,1,1)).SequenceEqual(Pixels(target)),"F04 WPF overview pixel parity "+w);
  }
  var m=Load("mixed-scale");
  Check(m.Images==100 && m.Placements.Single().Asset.Bitmap.PixelWidth==2048 && m.PixelBytes<=192L*1048576,"T04 redistribute to large source");
  var pair=Load("pair4k");
  DetailFrame last=null;
  foreach(int offset in new[]{0,-2,2,0}){
   var plan=DetailPlan.Choose(pair,new Rect(2296+offset,600,3600,2100),.52);
   Check(plan.Targets.Count==2 && plan.Targets.All(t=>t.Edge>=2130)&&plan.Reserved<=48L*1048576,"T05 two targets in budget "+offset);
   if(last!=null)Check(last.Matches(plan),"T05 no resolution swaps on pan "+offset);
   last=DetailFrame.Load(PathOf("pair4k"),pair,plan,last,Budget());
   Check(last.Pixels.Count==2 && last.Pixels.Values.All(b=>b.PixelWidth>=2130),"T05 decoded edges "+offset);
  }
  var pure=Load("many-notes-160");
  Check(pure.Notes==160 && pure.Timing.TextDuration>0 && pure.Timing.TextMs>0&&!pure.Timing.TextParallel,"T07 serial text timing");
  var mixed=Load("compare");
  Check(mixed.Notes==20 && mixed.Timing.TextDuration>0 && mixed.Timing.Join>=0 && mixed.Timing.TextParallel==(new PreviewLimits().Parallelism>1),"T07 mixed text and join");
 }

 static void CacheTest(string key,bool map){
  string file=PathOf(key);
  int before=CountSnapshots();
  using(var cache=new SnapshotCache()){
   var first=Budget(cache,map);
   // A full 192 MiB pass fits all 24 photos at original size. Lower the
   // test budget here so there is actual detail I/O on this board.
   if(key=="photos")first.Limits.DecodedBytes=96L*1048576;
   var scene=SceneLoader.Read(file,first,null);
   long bytes=scene.Timing.TemporaryBytes;
   Check(bytes>0 && (!map || bytes>128L*1048576) && cache.Writes==1 && CountSnapshots()==before+1,"T06 single restore "+key);
   DetailFrame last=null;
   foreach(int x in new[]{21,4117,21}){
    var plan=DetailPlan.Choose(scene,new Rect(x,300,1800,1800),key=="photos"?1:.52);
    last=DetailFrame.Load(file,scene,plan,last,Budget(cache,map));
    Check(last.Decodes>0 && last.Image!=null,"T06 fresh viewport "+key+" x="+x);
   }
   Console.WriteLine("CACHE key={0} first_write={1} restores={2} hits={3} repeated_write={4}",key,bytes,cache.Writes,cache.Hits,(cache.Writes-1)*bytes);
   Check(cache.Writes==1 && cache.Hits==3,"T06 no repeated snapshot "+key);
  }
  Until(()=>CountSnapshots()==before);
  Check(true,"T06 close cleanup "+key);
 }
 static int CountSnapshots(){
  return Directory.Exists(SceneSnapshot.Root)?Directory.GetFiles(SceneSnapshot.Root,"scene.db",SearchOption.AllDirectories).Length:0;
 }
 static void MoreCache(){
  int before=CountSnapshots();
  using(var cache=new SnapshotCache(150)){
   var s=SceneLoader.Read(PathOf("small"),Budget(cache,false),null);
   Until(()=>CountSnapshots()==before);
   Check(s.Images==1 && cache.Writes==1,"T06 idle expiry");
   SceneLoader.Read(PathOf("small"),Budget(cache,false),null);
   Check(cache.Hits==0 && cache.Writes==2,"T06 rebuild after idle");
  }
  Until(()=>CountSnapshots()==before);
  using(var cache=new SnapshotCache()){
   var a=SceneLoader.Read(PathOf("translate-0"),Budget(cache,false),null);
   var b=SceneLoader.Read(PathOf("empty21"),Budget(cache,false),null);
   Check(cache.Hits==0 && cache.Writes==2 && a.Images==1 && b.Images==3,"T06 mismatched identity never reuses a snapshot");
  }
  Until(()=>CountSnapshots()==before);
 }
 static void Queue(){
  using(var busy=new ManualResetEventSlim())using(var done=new ManualResetEventSlim())using(var thumb=new ManualResetEventSlim()){
   var task=WorkQueue.RunAsync(Budget(),()=>{busy.Set();return done.Wait(6000);});
   try{
    Check(busy.Wait(2500),"T03 occupy composition gate");
    var timing=new StageTimes();
    var small=SceneLoader.ReadAsync(PathOf("small"),Budget(),b=>thumb.Set(),null,timing);
    Check(thumb.Wait(3000)&&!small.IsCompleted&&!task.IsCompleted,"T03 thumbnail before prior composition drains");
    done.Set();var scene=small.GetAwaiter().GetResult();
    Check(scene.Images==1 && timing.Thumb>0 && timing.Header>0,"T03 T07 bounded foreground stage");
   }finally{done.Set();task.GetAwaiter().GetResult();}
  }
  Check(WorkQueue.Available==1,"T03 queue released");
 }
 static void Windows(Window a,Window b){
  using(var p=new Pane(a,"empty21"))using(var q=new Pane(b,"empty21")){
   var left=p.P.Board;var right=q.P.Board;
   for(int i=0;i<4;i++){
    string x=p.BG(),y=q.BG();
    p.Click(2);Check(p.BG()!=x && q.BG()==y,"F11 local A "+i);
    string x2=p.BG();q.Click(2);Check(p.BG()==x2 && q.BG()!=y,"F11 local B "+i);
   }
   Check(left==p.P.Board && right==q.P.Board,"F11 preserve frozen boards");
  }
  foreach(var pair in new[]{"optional-note:部分数据","hidden:隐藏","linked:外链","unknown-entity:纯文本","empty21:"}){
   var arg=pair.Split(':');
   using(var p=new Pane(a,arg[0])){
    bool quiet=!p.Info.IsVisible;
    p.Click(1);Check(quiet && p.Info.IsVisible && (arg[1]==""?string.IsNullOrEmpty(p.P.Board.Notice):p.Info.Text.Contains(arg[1])),"F13 on demand "+arg[0]);
   }
  }
  using(var p=new Pane(a,"round-half")){
   Check(p.C.Title=="563×188: round-half.pur" && p.Info.Text.Contains("563×188"),"F15 title matches information");
   p.Scale(720);double scale=((MatrixTransform)p.Im.RenderTransform).Matrix.M11;
   a.Content=null;Until(()=>p.P.State==Stage.Idle);
   using(File.Open(p.FilePath,FileMode.Open,FileAccess.Read,FileShare.None)){
    a.Content=p.P;Until(()=>p.P.State==Stage.Loading);
    Check(p.C.Title=="round-half.pur","F14 loading clears extent");
    Until(()=>p.P.State==Stage.Error);
    Check(p.C.Title=="round-half.pur" && p.Im.Source==null,"F14 load failure clears extent");
   }
   a.Content=null;Until(()=>p.P.State==Stage.Idle);
   a.Content=p.P;Until(()=>p.P.State==Stage.Full);Pump(50);
   Check(p.C.Title.StartsWith("563×188") && Math.Abs(((MatrixTransform)p.Im.RenderTransform).Matrix.M11-scale)<.0001,"F14 extent and zoom restored");
   p.C.ViewerContent=new Grid();p.C.Title="new.pur";p.P.Dispose();
   Check(p.C.Title=="new.pur","F14 stale pane cannot change title");
  }
  var context=new ContextObject{Title="fallback.pur"};int fallback=0;
  using(var p=new PreviewPane(PathOf("fallback"),context,data=>fallback++)){
   context.ViewerContent=p;a.Content=p;Until(()=>p.State==Stage.Fallback);
   var button=p.Children.OfType<StackPanel>().Single().Children.OfType<Button>().First();
   button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));Until(()=>fallback==1);
   Check(context.Title=="fallback.pur","F03 F14 thumbnail fallback copy and title");
   a.Content=null;
  }
  using(var p=new Pane(a,"photos")){
   var t=p.P.TimingDetails.Split(',').Select(double.Parse).ToArray();
   Check(t.Length==10 && t[1]>0 && t[4]>0 && t[5]>=t[4] && t[6]>=t[5],"T07 ready, handoff, first OnRender");
   var hold=p.P.Board;
   p.P.Dispose();a.Content=null;
   using(var q=new Pane(a,"photos")){
    var raw=q.P.TimingDetails.Split(',').Select(double.Parse).ToArray();
    if(hold.Reusable)Check(q.P.LastTiming.EndsWith(",1") && raw[1]>0 && raw[2]>0 && raw[3]>0 && raw[6]>0,"T07 warm reopen reports work");
    else Console.WriteLine("SKIP T07 scene not eligible for reuse on this volume");
   }
   GC.KeepAlive(hold);
  }
 }
 static void Copies(Window w){
  var dpi=VisualTreeHelper.GetDpi(w);
  w.Width=800/dpi.DpiScaleX;w.Height=540/dpi.DpiScaleY;Pump(80);
  using(var p=new Pane(w,"stripes")){
   var fit=p.Im.Source;var bytes=p.Copy("fit");
   p.Scale(960);Until(()=>p.Im.Source!=fit);
   Check(bytes.SequenceEqual(p.Copy("zoom")),"F03 zoom independent overview");
   var view=(ViewportState)typeof(PreviewPane).GetField("view",Flags).GetValue(p.P);
   view.Pan(new Vector(50,-10),p.Im.RenderSize);
   typeof(PreviewPane).GetMethod("Apply",Flags).Invoke(p.P,null);Pump(250);
   Check(bytes.SequenceEqual(p.Copy("pan")),"F03 pan independent overview");
   p.Scale(0);Check(bytes.SequenceEqual(p.Copy("immediate")),"F03 immediate reset");
   Pump(250);Check(p.Im.Source==fit && bytes.SequenceEqual(p.Copy("settled")),"F03 settled reset");
   p.Writes=0;
   for(int i=0;i<12;i++)p.Click(0);
   Until(()=>p.Writes!=0);Pump(120);
   Check(p.Writes==1,"T01 12 duplicate clicks coalesce");
   p.Click(0);p.P.Dispose();Until(()=>p.Writes==2);Pump(120);
   Check(p.Writes==2,"A05 accepted copy survives close exactly once");
  }
 }
 static void DetailFallback(){
  string file=PathOf("stripes-four");
  var board=SceneLoader.Load(file,CancellationToken.None);
  DrawingImage last=null;int n=0;
  var controller=new DetailController(file,Dispatcher.CurrentDispatcher,im=>{last=im;n++;});
  var left=new Rect(0,0,2400,1500);var both=new Rect(1800,0,2600,1500);
  controller.Schedule(board,left,1);Until(()=>n==1);Console.WriteLine("DETAIL first=refined:{0}",last!=null);
  using(File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None)){
   var saved=last;controller.Schedule(board,both,1);Pump(570);
   if(n!=1||last==null||last!=saved)throw new Exception("lost detail on busy");
   Console.WriteLine("DETAIL second=refined:{0} while source busy; overlap={1}",last!=null,Rect.Intersect(board.Placements[0].Bounds,both));
  }
  Until(()=>n==2);Console.WriteLine("DETAIL after unlock updates={0} refined:{1}",n,last!=null);
  controller.Schedule(board,both,1);Pump(300);if(n!=2||last==null)throw new Exception("wrong detail retry");Console.WriteLine("DETAIL after reschedule=refined:{0}",last!=null);
  Check(n==2 && last!=null,"F12 keep existing frame then retry after busy");
  // Clear the preceding two-image frame. Shrinking to the left tile alone
  // could otherwise be satisfied immediately from that frame with no I/O.
  controller.Clear();
  using(File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None)){
   controller.Schedule(board,left,1);
   Until(()=>WorkQueue.Available==0);
   using(var early=new ManualResetEventSlim()){
    var tiny=SceneLoader.ReadAsync(PathOf("small"),Budget(),b=>early.Set(),null,new StageTimes());
    Check(early.Wait(1500)&&!tiny.IsCompleted && WorkQueue.Available==0,"T03 thumbnail during detail I/O");
    Until(()=>tiny.IsCompleted);
    Check(tiny.GetAwaiter().GetResult().Images==1,"T03 complete small scene after detail I/O");
   }
   Until(()=>(int)typeof(DetailController).GetField("retries",Flags).GetValue(controller)==1);
   controller.Clear();
  }
  Pump(530);Check(n==2 && WorkQueue.Available==1,"F12 closing cancels retry");
 }
 [STAThread]static int Main(string[] args){
        // These fixtures assert the exact original Chinese diagnostics.
        System.Threading.Thread.CurrentThread.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("zh-CN");
  Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
  dir=args[0];
  var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
  var a=Open();var b=Open();Pump(160);
  try{
   Drawings();Quality();Queue();CacheTest("pair4k",false);CacheTest("photos",false);
   if(File.Exists(PathOf("large-disk")))CacheTest("large-disk",true);
   MoreCache();Windows(a,b);DetailFallback();Copies(a);
   Console.WriteLine("Audit checks: "+checks);return 0;
  }catch(Exception e){Console.WriteLine(e);return 1;}
  finally{a.Close();b.Close();app.Shutdown();}
 }
}
