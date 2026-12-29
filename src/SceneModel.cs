using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace QuickLook.Plugin.PureRef
{
    internal sealed class Item
    {
        internal long Id, Parent;
        internal double Z, Opacity, EffectiveOpacity;
        internal Matrix Local,World;
        internal bool Group, ModernGroup, GroupOwnsBackground, Blocked, Valid;
        internal int Depth;
        internal ImageBinding Picture;
        internal InkStroke[] Ink;
        internal PlainNote Note;
        internal Drawing PreparedNote;
        internal bool PlainFallback;
        internal string Background,Html,NoteBackground;
        internal double NoteWidth=-1,NoteHeight=-1;
        internal bool Compact;
        internal List<Item> Children;
        internal bool HasContent { get {return Note!=null || Picture!=null || Ink!=null;} }
    }
    internal sealed class ImageBinding
    {
        internal long Resource;
        internal Matrix Local;
        internal CutPath Clip;
        internal double Width,Height;
    }
    internal sealed class Asset
    {
        internal long Id;
        internal double Width,Height;
        internal int Edge;
        internal long PixelAllowance,EncodedBytes;
    }
    internal sealed class Diagnostics
    {
        readonly SortedDictionary<string,int> reasons=new SortedDictionary<string,int>(StringComparer.Ordinal);
        internal int Skipped;
        internal bool Partial,OptionalTablesMissing,PlainTextFallback;
        internal string UserSummary()
        {
            string msg=string.Join(UiText.Separator,reasons.Take(5).Select(p=>p.Key+" "+p.Value));
            if(reasons.Count>5)msg+="…";
            if(PlainTextFallback)msg+=(msg.Length==0?"":"\n")+UiText.PlainText;
            if(Partial)msg+=(msg.Length==0?"":"\n")+UiText.Partial;
            return msg;
        }
        internal void Skip(string reason)
        {
            int count;
            reasons.TryGetValue(reason,out count);
            reasons[reason]=count+1;
            Skipped++;
        }
        internal string Summary()
        {
            string msg=string.Join(UiText.Separator,reasons.Select(pair=>pair.Key+" "+pair.Value));
            if(PlainTextFallback)msg+=(msg.Length==0?"":" · ")+UiText.PlainText;
            if(Partial || OptionalTablesMissing)msg+=(msg.Length==0?"":" · ")+UiText.Optional;
            return msg;
        }
    }
    internal sealed class SceneModel
    {
        internal Rect SavedCanvas=Rect.Empty;
        internal readonly Dictionary<long,Item> Items=new Dictionary<long,Item>();
        internal readonly List<Item> Ordered=new List<Item>();
        internal readonly List<Item> Hierarchy=new List<Item>();
        internal readonly Dictionary<long,Asset> Assets=new Dictionary<long,Asset>();
        internal readonly Diagnostics Issues=new Diagnostics();
        static IOrderedEnumerable<Item> Sort(IEnumerable<Item> nodes)
        {
            return nodes.OrderBy(x=>x.Z).ThenBy(x=>x.Id);
        }
        internal void Resolve(LoadBudget budget)
        {
            var roots=new List<Item>();
            foreach(var item in Items.Values)
            {
                budget.Check();
                if(item.Parent<0)roots.Add(item);
                else
                {
                    Item parent;
                    if(!Items.TryGetValue(item.Parent,out parent))continue;
                    if(parent.Children==null)parent.Children=new List<Item>();
                    parent.Children.Add(item);
                }
            }
            foreach(var root in Sort(roots))ResolveTree(root,null,budget);
            foreach(var node in Items.Values)
            {
                if(!node.Valid && node.HasContent)Issues.Skip(UiText.InvalidHierarchy);
                else if(!node.Valid && !node.Blocked)Issues.Partial=true;
            }
        }
        void ResolveTree(Item node,Item parent,LoadBudget budget)
        {
            budget.Check();
            node.Depth=parent==null?1:parent.Depth+1; // 1.1 allows 128 parent edges.
            if(node.Blocked || node.Depth>budget.Limits.MaxDepth)return;
            var m=node.Local;
            if(parent!=null)m.Append(parent.World);
            if(!GeometryReader.Valid(m))return;
            node.World=m;
            // In a 2.1.6 group, opacity does not attenuate the children. Retain the
            // original inheritance for ordinary parents and minimal legacy schemas.
            double alpha=node.GroupOwnsBackground?1:node.Opacity;
            node.EffectiveOpacity=alpha*(parent==null?1:parent.EffectiveOpacity);
            node.Valid=true;
            if(node.Group || node.HasContent || node.Children!=null)Hierarchy.Add(node);
            if(node.Group)Ordered.Add(node);
            else if(node.HasContent)
            {
                if(node.EffectiveOpacity<=0)Issues.Skip(UiText.Hidden);
                else if(node.Picture==null || CheckPicture(node))Ordered.Add(node);
                else Issues.Skip(UiText.TransformLimit);
            }
            if(node.Children!=null)
                foreach(var child in Sort(node.Children))ResolveTree(child,node,budget);
        }
        internal Vector Origin;
        // Keep local artwork and viewport coordinates small before WPF narrows
        // transform values. A root translation is applied only once per branch.
        internal void Rebase(Rect painted)
        {
            if(painted.IsEmpty)return;
            var point=painted.TopLeft;
            if(Math.Max(Math.Abs(point.X),Math.Abs(point.Y))<1048576)return;
            Origin=new Vector(point.X,point.Y);
            foreach(var n in Hierarchy)
            {
                n.World.Translate(-Origin.X,-Origin.Y);
                if(n.Parent<0)n.Local=n.World;
            }
            if(!SavedCanvas.IsEmpty)SavedCanvas.Offset(-Origin.X,-Origin.Y);
        }
        static bool CheckPicture(Item item)
        {
            var binding=item.Picture;
            var world=binding.Local;
            world.Append(item.World);
            return GeometryReader.Valid(world) && GeometryReader.Valid(Rect.Transform(
                new Rect(0,0,binding.Width,binding.Height),world));
        }
    }
}
