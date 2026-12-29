using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.PureRef
{
    // WPF narrows individual transforms for display. Cancel opposing translations
    // in double precision first. Keep clip coordinates in the item's new frame.
    internal static class LocalCoordinates
    {
        internal static bool Far(double x,double y){return Math.Max(Math.Abs(x),Math.Abs(y))>=1048576;}
        static void MoveOrigin(Item node,Vector delta)
        {
            var shift=new Matrix(1,0,0,1,delta.X,delta.Y);
            node.Local=shift*node.Local;
            node.World=shift*node.World;
            if(node.Children!=null)
                foreach(var child in node.Children)
                    child.Local.Translate(-delta.X,-delta.Y);
        }
        internal static void Fold(Item node)
        {
            var spec=node.Picture;
            var delta=new Vector(spec.Local.OffsetX,spec.Local.OffsetY);
            if(!Far(delta.X,delta.Y))return;
            MoveOrigin(node,delta);
            spec.Local.OffsetX=spec.Local.OffsetY=0;
            if(spec.Clip==null)return;
            var points=spec.Clip.Segments;
            for(int i=0;i<points.Length;i++)points[i].Point-=delta;
        }
        internal static void CenterGroup(Item node,ref Rect area)
        {
            if(!Far(area.X,area.Y))return;
            var delta=new Vector(area.X,area.Y);
            MoveOrigin(node,delta);
            area.Offset(-delta.X,-delta.Y);
        }
    }

    // Only prove transparency from original, unscaled alpha samples. A reduced
    // thumbnail can lose fine strokes. Keep group members that size a background.
    internal sealed class OutlierCheck
    {
        readonly HashSet<long> clearAssets=new HashSet<long>();
        int remaining=16*PreviewLimits.MiB;
        byte[] strip;
        // Identify outliers in the board's own frame. Moving the entire board
        // or reordering siblings must not change which assets get inspected.
        internal void Inspect(SceneModel model,Dictionary<long,DecodedAsset> assets,LoadBudget budget)
        {
            if(model.Ordered.Count<2)return;
            var span=Rect.Empty;
            foreach(var n in model.Ordered)
            {
                var m=n.Picture==null?n.World:n.Picture.Local*n.World;
                span.Union(new Point(m.OffsetX,m.OffsetY));
            }
            if(!LocalCoordinates.Far(span.Width,span.Height))return;
            var candidates=model.Ordered.Where(n=>n.Parent<0 && n.Picture!=null)
                .Select(n=>n.Picture.Resource).Distinct().Select(id=>assets[id])
                .Where(a=>a.Bitmap!=null).OrderBy(a=>(long)a.Width*a.Height).ThenBy(a=>a.Asset.Id);
            foreach(var a in candidates)
            {
                if(remaining==0)break;
                if(Scan(a,budget))clearAssets.Add(a.Asset.Id);
            }
        }
        internal bool IsClear(Item node)
        {
            return node.Parent<0 && clearAssets.Contains(node.Picture.Resource);
        }
        bool Scan(DecodedAsset asset,LoadBudget budget)
        {
            var b=asset.Bitmap;
            if(b.PixelWidth!=asset.Width || b.PixelHeight!=asset.Height ||
               (b.Format!=PixelFormats.Bgra32 && b.Format!=PixelFormats.Pbgra32))return false;
            int stride=b.PixelWidth*4;
            if(stride>65536 || (long)stride*b.PixelHeight>remaining)return false;
            if(strip==null)strip=new byte[65536];
            try
            {
                int rows=strip.Length/stride;
                for(int y=0;y<b.PixelHeight;y+=rows)
                {
                    budget.Check();
                    int height=Math.Min(rows,b.PixelHeight-y);
                    remaining-=height*stride;
                    b.CopyPixels(new Int32Rect(0,y,b.PixelWidth,height),strip,stride,0);
                    for(int i=3;i<height*stride;i+=4)if(strip[i]!=0)return false;
                }
            }
            catch(Exception e){if(!PreviewFailure.Local(e))throw;return false;}
            return true;
        }
    }
}
