using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.PureRef
{
    // World bounds use the clipped picture. Pixel density uses the transformed
    // uncut axes, so a tiny crop of a large picture can still need more pixels.
    internal sealed class Placement
    {
        internal readonly DecodedAsset Asset;
        internal readonly Rect Bounds;
        internal readonly double X,Y;
        internal Placement(DecodedAsset asset,Item node,Rect local)
        {
            Asset=asset;
            Bounds=Rect.Transform(local,node.World);
            Matrix m=node.Picture.Local;
            m.Append(node.World);
            X=node.Picture.Width*Math.Sqrt(m.M11*m.M11+m.M12*m.M12);
            Y=node.Picture.Height*Math.Sqrt(m.M21*m.M21+m.M22*m.M22);
        }
    }
    internal sealed class DetailPlan
    {
        internal sealed class Target
        {
            internal DecodedAsset Asset;
            internal double Priority,NearCenterArea;
            internal int Edge,Needed;
            internal long Bytes;
        }
        internal readonly List<Target> Targets=new List<Target>();
        internal long Reserved;
        internal static long Cost(int w,int h,int bpp,int edge)
        {
            int major=Math.Max(w,h);
            long minor=((long)Math.Min(w,h)*edge+major-1)/major;
            long width=w>=h?edge:minor;
            long height=w>=h?minor:edge;
            return ((width*bpp+3)&~3L)*height;
        }
        internal static int Edge(int w,int h,int bpp,int desired,long allowance)
        {
            int lo=0,hi=Math.Min(Math.Max(w,h),desired);
            while(lo<hi)
            {
                int mid=(lo+hi+1)/2;
                if(Cost(w,h,bpp,mid)<=allowance)lo=mid;else hi=mid-1;
            }
            return lo;
        }
        internal static DetailPlan Choose(Scene scene,Rect visible,double density)
        {
            return Allocate(scene,visible,density,true);
        }
        internal static DetailPlan WholeBoard(Scene scene,double density)
        {
            return Allocate(scene,scene.Image.Drawing.Bounds,density,false);
        }
        static DetailPlan Allocate(Scene scene,Rect visible,double density,bool viewport)
        {
            var plan=new DetailPlan();
            var choices=new Dictionary<long,Target>();
            var center=new Point(visible.X+visible.Width*.5,visible.Y+visible.Height*.5);
            foreach(var p in scene.Placements)
            {
                Rect hit=Rect.Intersect(p.Bounds,visible);
                if(hit.IsEmpty || hit.Width<=0 || hit.Height<=0)continue;
                var a=p.Asset;
                if(p.X*density<=a.Bitmap.PixelWidth && p.Y*density<=a.Bitmap.PixelHeight)continue;
                Target target;
                if(!choices.TryGetValue(a.Asset.Id,out target))
                {
                    target=new Target{Asset=a};
                    choices.Add(a.Asset.Id,target);
                }
                double score=hit.Width*hit.Height;
                if(viewport && density>0)
                {
                    double dx=Math.Max(hit.Left-center.X,center.X-hit.Right);
                    double dy=Math.Max(hit.Top-center.Y,center.Y-hit.Bottom);
                    // Only placements whose edge is within four physical pixels
                    // of the centre participate in the shared boundary tie.
                    if(Math.Abs(Math.Max(dx,dy))*density<=4)
                        target.NearCenterArea=Math.Max(target.NearCenterArea,score);
                }
                if(hit.Contains(center))score*=2;
                target.Priority=Math.Max(target.Priority,score);
                double scale=Math.Max(p.X*density/a.Width,p.Y*density/a.Height);
                target.Needed=Math.Max(target.Needed,(int)Math.Ceiling(
                    Math.Min(1,scale)*Math.Max(a.Width,a.Height)));
            }
            if(viewport && choices.Count>1 && choices.Values.Sum(t=>Cost(t.Asset.Width,t.Asset.Height,
                t.Asset.Bpp,t.Needed))>PreviewLimits.DetailBytes)
            {
                double top=choices.Values.Max(t=>t.NearCenterArea);
                if(top>0 && choices.Values.Count(t=>t.NearCenterArea>=top*.98)>1)
                    foreach(var t in choices.Values)
                        if(t.NearCenterArea>=top*.98)t.Priority=Math.Max(t.Priority,2*top);
            }
            foreach(var t in choices.Values.OrderByDescending(t=>t.Priority).ThenBy(t=>t.Asset.Asset.Id))
            {
                var a=t.Asset;
                long remaining=PreviewLimits.DetailBytes-plan.Reserved;
                t.Edge=Edge(a.Width,a.Height,a.Bpp,t.Needed,remaining);
                if(t.Edge<=Math.Max(a.Bitmap.PixelWidth,a.Bitmap.PixelHeight))continue;
                t.Bytes=Cost(a.Width,a.Height,a.Bpp,t.Edge);
                plan.Reserved+=t.Bytes;
                plan.Targets.Add(t);
            }
            // Protect every visible minimum before rounding to stable steps.
            // When a complete 64px step cannot fit, maximize the common
            // headroom instead of spending it all on the first bitmap.
            if(plan.Targets.Count>1)
            {
                long rounded=0;
                foreach(var t in plan.Targets)
                {
                    var a=t.Asset;
                    int edge=Math.Min(Math.Max(a.Width,a.Height),(t.Edge+63)&~63);
                    rounded+=Cost(a.Width,a.Height,a.Bpp,edge);
                }
                if(rounded<=PreviewLimits.DetailBytes)
                {
                    foreach(var t in plan.Targets)
                    {
                        var a=t.Asset;
                        t.Edge=Math.Min(Math.Max(a.Width,a.Height),(t.Edge+63)&~63);
                        t.Bytes=Cost(a.Width,a.Height,a.Bpp,t.Edge);
                    }
                    plan.Reserved=rounded;
                }
                else
                {
                    int lo=0,hi=63;
                    while(lo<hi)
                    {
                        int extra=(lo+hi+1)/2;
                        long bytes=0;
                        foreach(var t in plan.Targets)
                        {
                            var a=t.Asset;
                            bytes+=Cost(a.Width,a.Height,a.Bpp,Math.Min(Math.Max(a.Width,a.Height),t.Edge+extra));
                        }
                        if(bytes<=PreviewLimits.DetailBytes)lo=extra;else hi=extra-1;
                    }
                    if(lo>0)
                    {
                        plan.Reserved=0;
                        foreach(var t in plan.Targets)
                        {
                            var a=t.Asset;
                            t.Edge=Math.Min(Math.Max(a.Width,a.Height),t.Edge+lo);
                            t.Bytes=Cost(a.Width,a.Height,a.Bpp,t.Edge);
                            plan.Reserved+=t.Bytes;
                        }
                    }
                }
            }
            // Allocate the display requirement to everyone first. Only then
            // spend the remainder on originals, retaining resource sharing.
            // Use a stable tie-break after fitting the visible set. Panning a few
            // pixels across the centre must not swap both decode resolutions.
            foreach(var t in plan.Targets.OrderByDescending(x=>x.Needed).ThenBy(x=>x.Asset.Asset.Id))
            {
                var a=t.Asset;
                long left=PreviewLimits.DetailBytes-plan.Reserved+t.Bytes;
                int best=Edge(a.Width,a.Height,a.Bpp,Math.Max(a.Width,a.Height),left);
                if(best<=t.Edge)continue;
                plan.Reserved-=t.Bytes;
                t.Edge=best;
                t.Bytes=Cost(a.Width,a.Height,a.Bpp,best);
                plan.Reserved+=t.Bytes;
            }
            return plan;
        }
    }

    // A single retained viewport. A newly visible placement shares the same
    // decoded bitmap as all other references to its resource.
    internal sealed class DetailFrame
    {
        internal readonly Dictionary<ImageSource,BitmapSource> Pixels=new Dictionary<ImageSource,BitmapSource>();
        internal DrawingImage Image;
        internal int Decodes;
        internal bool Matches(DetailPlan plan)
        {
            if(Pixels.Count!=plan.Targets.Count)return false;
            if(Pixels.Count==1)return Find(plan.Targets[0])!=null;
            long bytes=0;
            foreach(var target in plan.Targets)
            {
                BitmapSource live;
                if(!Pixels.TryGetValue(target.Asset.Bitmap,out live))return false;
                int edge=Math.Max(live.PixelWidth,live.PixelHeight);
                if(edge<Math.Min(target.Needed,target.Edge))return false;
                bytes+=CostOf(live,target.Asset.Bpp);
                if(bytes>PreviewLimits.DetailBytes)return false;
            }
            return true;
        }
        static long CostOf(BitmapSource bitmap,int bpp)
        {
            return ((long)bitmap.PixelWidth*Math.Max(bpp,(bitmap.Format.BitsPerPixel+7)/8)+3&~3L)*bitmap.PixelHeight;
        }
        internal bool CoversExactly(DetailPlan plan)
        {
            return plan.Targets.Count!=0 && plan.Targets.All(t=>Find(t)!=null);
        }
        BitmapSource Find(DetailPlan.Target target)
        {
            BitmapSource live;
            if(!Pixels.TryGetValue(target.Asset.Bitmap,out live))return null;
            return Math.Max(live.PixelWidth,live.PixelHeight)==target.Edge?live:null;
        }
        internal static DetailFrame Load(string path,Scene scene,DetailPlan plan,DetailFrame previous,LoadBudget budget,bool exact=false)
        {
            budget.Check();
            var frame=new DetailFrame();
            var missing=new List<DetailPlan.Target>();
            long spare=PreviewLimits.DetailBytes-plan.Reserved;
            foreach(var target in plan.Targets)
            {
                var cached=previous==null?null:previous.Find(target);
                if(cached==null && previous!=null && !exact && plan.Targets.Count>1)
                {
                    BitmapSource old;
                    if(previous.Pixels.TryGetValue(target.Asset.Bitmap,out old) &&
                       Math.Max(old.PixelWidth,old.PixelHeight)>=Math.Min(target.Edge,target.Needed))
                    {
                        long difference=CostOf(old,target.Asset.Bpp)-target.Bytes;
                        if(difference<=spare){spare-=difference;cached=old;}
                    }
                }
                if(cached!=null)frame.Pixels.Add(target.Asset.Bitmap,cached);
                else missing.Add(target);
            }
            if(missing.Count>0)
            {
                using(var file=SceneLoader.Open(path,budget,!exact))
                {
                    scene.Revision.Verify(file);
                    using(var store=BoardStore.Open(file,scene.Header,budget))
                    {
                        var repo=new SceneRepository(store,budget);
                        repo.Inspect();
                        using(var buffer=new InputBuffer())
                        foreach(var target in missing)
                        {
                            budget.Check();
                            try
                            {
                                repo.ReadInput(target.Asset.Asset.Id,buffer);
                                var image=WpfBitmapReader.Decode(buffer,target.Edge,target.Bytes,budget,null,true);
                                if(image.PixelWidth>=target.Asset.Bitmap.PixelWidth && image.PixelHeight>=target.Asset.Bitmap.PixelHeight)
                                    frame.Pixels.Add(target.Asset.Bitmap,image);
                                frame.Decodes++;
                                buffer.Recycle();
                            }
                            catch(FieldLimitException){}
                            catch(Exception e)
                            {
                                if(e is OperationCanceledException || e is PreviewFailure || !PreviewFailure.Local(e))throw;
                            }
                        }
                    }
                    scene.Revision.VerifyPath(path);
                }
            }
            budget.Check();
            if(frame.Pixels.Count>0)
            {
                frame.Image=new DrawingImage(frame.Replace(scene.Image.Drawing,budget));
                frame.Image.Freeze();
            }
            return frame;
        }
        // Copy only changed paths in the frozen drawing tree. Notes, layer order,
        // clip geometries, transforms, opacity and unaffected subtrees are shared.
        Drawing Replace(Drawing source,LoadBudget budget)
        {
            budget.Check();
            var leaf=source as ImageDrawing;
            BitmapSource replacement;
            if(leaf!=null && Pixels.TryGetValue(leaf.ImageSource,out replacement))
                return new ImageDrawing(replacement,leaf.Rect);
            var group=source as DrawingGroup;
            if(group==null)return source;
            DrawingGroup copy=null;
            for(int i=0;i<group.Children.Count;i++)
            {
                var child=group.Children[i];
                var updated=Replace(child,budget);
                if(copy==null && updated!=child)
                {
                    copy=new DrawingGroup{Transform=group.Transform,Opacity=group.Opacity,ClipGeometry=group.ClipGeometry,
                        OpacityMask=group.OpacityMask,GuidelineSet=group.GuidelineSet};
                    for(int j=0;j<i;j++)copy.Children.Add(group.Children[j]);
                }
                if(copy!=null)copy.Children.Add(updated);
            }
            return copy??source;
        }
    }
}
