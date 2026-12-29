using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.PureRef
{
    internal sealed class Scene
    {
        public DrawingImage Image;
        public int Images,Notes,Skipped,Groups,Drawings,Strokes;
        public string Detail;
        internal string Notice;
        internal Vector Origin;
        internal StageTimes Timing;
        internal SourceRevision Revision;
        internal PurHeader Header;
        internal long PixelBytes;
        internal WeakReference Surface;
        internal SurfaceSamples Samples;
        internal bool Reusable;
        internal string Culture,UICulture;
        internal readonly List<Placement> Placements=new List<Placement>();
    }
    internal static class WpfRenderer
    {
        internal static Geometry PathGeometry(CutPath path,InkStroke ink)
        {
            if(path==null)return null;
            var geometry=new StreamGeometry {FillRule=path.Nonzero?FillRule.Nonzero:FillRule.EvenOdd};
            var elements=path.Segments;
            using(var ctx=geometry.Open())
            {
                for(int i=0;i<elements.Length;i++)
                {
                    var s=elements[i];
                    if(s.Kind==0)ctx.BeginFigure(s.Point,ink==null,false);
                    else if(s.Kind==1)ctx.LineTo(s.Point,true,false);
                    else if(s.Kind==2)
                    {
                        ctx.BezierTo(s.Point,elements[i+1].Point,elements[i+2].Point,true,false);
                        i+=2;
                    }
                    else throw new InvalidDataException();
                }
                if(ink!=null && ink.Style==2)ink.Arrow(ctx);
            }
            geometry.Freeze();
            return geometry;
        }
        // Only strictly axis-aligned four-corner contours are rectangles.
        // Curves, rotated images, holes and multiple figures use WPF intersections.
        static bool RectangleClip(ImageBinding spec,out Rect bounds)
        {
            bounds=Rect.Empty;
            if(spec.Local.M12!=0 || spec.Local.M21!=0)return false;
            var e=spec.Clip.Segments;
            if((e.Length!=4 && e.Length!=5) || e[0].Kind!=0)return false;
            for(int i=1;i<e.Length;i++)if(e[i].Kind!=1)return false;
            Point a=e[0].Point,b=e[1].Point,c=e[2].Point,d=e[3].Point;
            if(e.Length==5 && e[4].Point!=a)return false;
            if(a.X==c.X || a.Y==c.Y)return false;
            if(!((a.X==b.X && b.Y==c.Y && c.X==d.X && d.Y==a.Y) ||
                 (a.Y==b.Y && b.X==c.X && c.Y==d.Y && d.X==a.X)))return false;
            bounds=new Rect(a,c);
            return true;
        }
        static Drawing DrawImage(ImageBinding spec,BitmapSource bitmap,StageTimes timing)
        {
            var pixels=new DrawingGroup {Transform=new MatrixTransform(spec.Local)};
            pixels.Children.Add(new ImageDrawing(bitmap,new Rect(0,0,spec.Width,spec.Height)));
            var clipped=new DrawingGroup {ClipGeometry=PathGeometry(spec.Clip,null)};
            if(clipped.ClipGeometry!=null)
            {
                double start=timing.Now;
                bool empty;
                Rect bounds;
                var source=new Rect(0,0,spec.Width,spec.Height);
                if(RectangleClip(spec,out bounds))
                {
                    timing.RectClips++;
                    var overlap=Rect.Intersect(bounds,Rect.Transform(source,spec.Local));
                    empty=overlap.IsEmpty || overlap.Width<=0 || overlap.Height<=0;
                }
                else
                {
                    timing.ExactClips++;
                    Geometry shape=new RectangleGeometry(source,0,0,pixels.Transform);
                    empty=clipped.ClipGeometry.FillContainsWithDetail(shape)==IntersectionDetail.Empty;
                }
                timing.ClipMs+=timing.Now-start;
                if(empty)return null;
            }
            clipped.Children.Add(pixels);
            return clipped;
        }
        sealed class Layer
        {
            internal readonly DrawingGroup Group=new DrawingGroup();
            internal Rect Area=Rect.Empty;
        }
        static Drawing Note(Item node,LoadBudget budget)
        {
            try{return RichNote.Render(node.Html,node.Note.Color,node.NoteBackground,node.NoteWidth,node.NoteHeight,node.Compact,()=>node.PlainFallback=true,budget)
                ??RichNote.Fallback(node);}
            catch(Exception e)
            {
                if(!PreviewFailure.Local(e) && !(e is System.Text.RegularExpressions.RegexMatchTimeoutException))throw;
                node.PlainFallback=true;
                return RichNote.Fallback(node);
            }
        }
        static bool Painted(Brush brush)
        {
            var solid=brush as SolidColorBrush;
            return brush!=null && brush.Opacity>0 && (solid==null || solid.Color.A>0);
        }
        static bool HasPaint(Drawing d)
        {
            var g=d as DrawingGroup;
            if(g!=null)
            {
                if(g.Opacity>0)foreach(var child in g.Children)if(HasPaint(child))return true;
                return false;
            }
            var shape=d as GeometryDrawing;
            if(shape!=null)return Painted(shape.Brush) || (shape.Pen!=null && Painted(shape.Pen.Brush));
            var glyph=d as GlyphRunDrawing;
            if(glyph==null)return true;
            var chars=glyph.GlyphRun.Characters;
            if(chars!=null && chars.Count>0)
            {
                bool ink=false;
                foreach(var c in chars)if(!char.IsWhiteSpace(c)){ink=true;break;}
                if(!ink)return false;
            }
            return Painted(glyph.ForegroundBrush);
        }
        // Text layout (including first-use font discovery) can overlap image
        // decoding. Cross the task boundary with frozen drawings only.
        internal static void PrepareNotes(SceneModel model,LoadBudget budget)
        {
            foreach(var node in model.Ordered)
            {
                if(node.Note==null || node.Picture!=null || node.Group)continue;
                budget.Check();
                try
                {
                    var drawing=Note(node,budget);
                    drawing.Freeze();
                    node.PreparedNote=drawing;
                }
                catch(Exception e){if(!PreviewFailure.Local(e))throw;}
            }
        }
        // Accumulate bounds bottom-up in the same local coordinates as the children.
        // Applying an axis-aligned background after flattening would lose group rotation.
        internal static Scene Compose(SceneModel model,Dictionary<long,DecodedAsset> assets,LoadBudget budget,StageTimes timing=null)
        {
            if(timing==null)timing=new StageTimes();
            var content=new DrawingGroup();
            var result=new Scene();
            Rect painted=Rect.Empty;
            var outliers=new OutlierCheck();
            outliers.Inspect(model,assets,budget);
            long largest=0;
            foreach(var decoded in assets.Values)
            {
                var b=decoded.Bitmap;
                if(b==null)continue;
                long size=(((long)b.PixelWidth*Math.Max(32,b.Format.BitsPerPixel)+31)/32)*4*b.PixelHeight;
                result.PixelBytes+=size;
                if(size>=256*1024)
                {
                    if(result.Samples==null)result.Samples=new SurfaceSamples();
                    result.Samples.Add(decoded,size);
                }
                if(size>largest){largest=size;result.Surface=new WeakReference(b);}
            }
            var issues=model.Issues;
            var layers=new Dictionary<long,Layer>();
            foreach(var node in model.Hierarchy)
            {
                var layer=new Layer();
                layer.Group.Opacity=node.GroupOwnsBackground?1:node.Opacity;
                layers.Add(node.Id,layer);
            }
            foreach(Item node in model.Ordered)
            {
                budget.Check();
                if(node.Group)continue;
                try
                {
                    Drawing child;
                    if(node.Picture!=null)
                    {
                        DecodedAsset asset=assets[node.Picture.Resource];
                        if(asset.Bitmap==null){issues.Skip(asset.Problem);continue;}
                        LocalCoordinates.Fold(node);
                        if(outliers.IsClear(node))
                        {issues.Skip(UiText.Transparent);continue;}
                        child=DrawImage(node.Picture,asset.Bitmap,timing);
                    }
                    else if(node.Ink!=null)child=InkStroke.Draw(node.Ink,budget);
                    else
                    {
                        child=node.PreparedNote??Note(node,budget);
                        if(node.PlainFallback)issues.PlainTextFallback=true;
                    }
                    bool visible=true;
                    if(child!=null && node.Note!=null)
                    {
                        double start=timing.Now;
                        visible=HasPaint(child);
                        timing.PaintCheckMs+=timing.Now-start;
                    }
                    if(child==null || !visible)
                    {issues.Skip(child==null?UiText.EmptyCrop:UiText.Transparent);continue;}
                    Rect local=child.Bounds;
                    if(!GeometryReader.Valid(local) || !GeometryReader.Valid(Rect.Transform(local,node.World)))
                    {issues.Skip(UiText.OutOfBounds);continue;}
                    var layer=layers[node.Id];
                    layer.Group.Children.Add(child);
                    layer.Area=local;
                    painted.Union(Rect.Transform(local,node.World));
                    if(node.Picture!=null)
                    {
                        result.Images++;
                    }
                    else if(node.Ink!=null){result.Drawings++;result.Strokes+=node.Ink.Length;}
                    else result.Notes++;
                }
                catch(Exception e)
                {
                    if(e is OperationCanceledException || !PreviewFailure.Local(e))throw;
                    issues.Skip(UiText.DrawFailed);
                }
            }
            // Only accepted, nonempty drawings can determine the origin. An
            // invisible item cannot relocate the remaining board via Z order.
            model.Rebase(painted);
            result.Origin=model.Origin;
            foreach(var node in model.Ordered)
            {
                var layer=layers[node.Id];
                if(node.Picture==null || layer.Area.IsEmpty)continue;
                var asset=assets[node.Picture.Resource];
                if(asset.Width>asset.Bitmap.PixelWidth || asset.Height>asset.Bitmap.PixelHeight)
                    result.Placements.Add(new Placement(asset,node,layer.Area));
            }
            double grouping=timing.Now;
            for(int i=model.Hierarchy.Count-1;i>=0;i--)
            {
                budget.Check();
                var node=model.Hierarchy[i];
                var layer=layers[node.Id];
                if(layer.Area.IsEmpty)continue;
                if(node.Group)
                {
                    LocalCoordinates.CenterGroup(node,ref layer.Area);
                    Rect bg=layer.Area;bg.Inflate(10,10);
                    if(GeometryReader.Valid(bg) && GeometryReader.Valid(Rect.Transform(bg,node.World)))
                    {
                        var brush=RichNote.ColorBrush(node.Background,node.GroupOwnsBackground?RichNote.DefaultPanel:Colors.Transparent);
                        if(node.GroupOwnsBackground && !node.ModernGroup)brush.Opacity=node.Opacity;
                        layer.Group.Children.Add(new GeometryDrawing(brush,null,new RectangleGeometry(bg,8,8)));
                        layer.Area=bg;
                        result.Groups++;
                    }
                    else issues.Skip(UiText.GroupBounds);
                }
                if(node.Parent>=0)layers[node.Parent].Area.Union(Rect.Transform(layer.Area,node.Local));
            }
            // Preorder preserves the sibling ordering already resolved by the model.
            foreach(var node in model.Hierarchy)
            {
                var layer=layers[node.Id];
                if(layer.Area.IsEmpty)continue;
                layer.Group.Transform=new MatrixTransform(node.Local);
                var target=node.Parent<0?content:layers[node.Parent].Group;
                target.Children.Add(layer.Group);
            }
            timing.GroupMs=timing.Now-grouping;
            string reasons=issues.Summary();
            if(result.Images+result.Notes+result.Drawings==0)
                throw new PreviewFailure(UiText.NoContent+reasons);
            Rect bounds=content.Bounds;
            if(!GeometryReader.Valid(bounds))throw new PreviewFailure(UiText.InvalidBounds);
            // DrawingImage uses the union of its children's bounds. Preserve the saved
            // margins without allocating a board-sized bitmap or clipping newer items.
            var saved=model.SavedCanvas;
            Rect overlap=Rect.Intersect(saved,bounds);
            if(!overlap.IsEmpty && overlap.Width>0 && overlap.Height>0 && !bounds.Contains(saved) &&
                Math.Max(saved.Width,saved.Height)<=4096*Math.Max(bounds.Width,bounds.Height) &&
                GeometryReader.Valid(Rect.Union(saved,bounds)))
                content.Children.Insert(0,new GeometryDrawing(Brushes.Transparent,null,new RectangleGeometry(saved)));
            double freezing=timing.Now;
            content.Freeze();
            result.Image=new DrawingImage(content);
            result.Image.Freeze();
            timing.FreezeMs=timing.Now-freezing;
            result.Skipped=issues.Skipped;
            result.Detail=reasons;
            result.Notice=issues.UserSummary();
            budget.Check();
            return result;
        }
    }
}
