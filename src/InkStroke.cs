using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace QuickLook.Plugin.PureRef
{
    // Qt stream schema for items_drawings.strokes. Coordinates are local to
    // the drawing item. The point after the path is NOT a translation.
    internal sealed class InkStroke
    {
        const string ListName="QList<GraphicsDrawItem::Stroke>\0";
        internal int Style;
        internal bool Visible {get{return color.A!=0;}}
        double width;
        Point dot;
        CutPath path;
        Color color;

        internal static InkStroke[] Read(byte[] data,LoadBudget budget)
        {
            if(data.Length<13+ListName.Length || GeometryReader.I(data,0)!=1024 || data[4]!=0 ||
               GeometryReader.I(data,5)!=ListName.Length ||
               Encoding.ASCII.GetString(data,9,ListName.Length)!=ListName)throw new InvalidDataException();
            int p=9+ListName.Length;
            int count=GeometryReader.I(data,p);p+=4;
            if(count<1 || count>(data.Length-p)/39)throw new InvalidDataException();
            if(!budget.Strokes(count))throw new FieldLimitException();
            var list=new InkStroke[count];
            for(int i=0;i<count;i++)
            {
                if((i&63)==0)budget.Check();
                if(p>=data.Length)throw new InvalidDataException();
                bool tagged=data[p]==100;
                if(tagged)p++;
                if(p>data.Length-19 || data[p]!=1)throw new InvalidDataException();
                var s=new InkStroke();
                s.color=Color.FromArgb(Channel(data,p+1),Channel(data,p+3),Channel(data,p+5),Channel(data,p+7));
                s.width=GeometryReader.D(data,p+11);p+=19;
                if(s.width<=0 || s.width>100000)throw new InvalidDataException();
                s.path=GeometryReader.ReadPath(data,ref p,budget);
                s.dot=new Point(GeometryReader.D(data,p),GeometryReader.D(data,p+8));p+=16;
                if(tagged){s.Style=GeometryReader.I(data,p);p+=4;}
                list[i]=s;
            }
            if(p!=data.Length)throw new InvalidDataException();
            return list;
        }

        static byte Channel(byte[] b,int p){return (byte)(((b[p]<<8)+b[p+1]+128)/257);}

        internal static Drawing Draw(InkStroke[] items,LoadBudget budget)
        {
            var result=new DrawingGroup();
            using(var dc=result.Open())
            {
                foreach(var s in items)
                {
                    budget.Check();
                    if(!s.Visible)continue;
                    var brush=new SolidColorBrush(s.color);
                    var path=s.path==null?null:s.path.Segments;
                    if(path==null || path.Length==1 || (path.Length==2 && path[0].Point==path[1].Point))
                    {
                        dc.DrawEllipse(brush,null,s.dot,s.width*.5,s.width*.5);
                        continue;
                    }
                    var pen=new Pen(brush,s.width){LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,
                        EndLineCap=PenLineCap.Round,DashCap=PenLineCap.Round};
                    if(s.Style==1)pen.DashStyle=new DashStyle(new double[]{3,2},0);
                    dc.DrawGeometry(null,pen,WpfRenderer.PathGeometry(s.path,s));
                }
            }
            return result;
        }

        // Sample a cubic's tangent about one pen width before its end. Flattening
        // only here keeps the actual path fully vector-based when zooming.
        static double Length(Segment[] e,int end)
        {
            Point a=e[end-3].Point,b=e[end-2].Point,c=e[end-1].Point,d=e[end].Point,last=a;
            double length=0;
            for(int i=1;i<=24;i++)
            {
                double t=i/24.0,k=1-t;
                var next=a+(b-a)*(3*k*k*t)+(c-a)*(3*k*t*t)+(d-a)*(t*t*t);
                length+=(next-last).Length;
                last=next;
            }
            return length;
        }
        internal void Arrow(StreamGeometryContext context)
        {
            var e=path.Segments;
            int n=e.Length-1;
            Point tip=e[n].Point;
            if(n<1 || e[0].Point==tip || e[n].Kind==0)return;
            Vector tangent=tip-e[n-1].Point;
            if(n>=3 && e[n].Kind==3)
            {
                double length=Length(e,n),back=width;
                if(back>length && n>=6 && e[n-3].Kind==3)
                {
                    back-=length;n-=3;length=Length(e,n);
                }
                if(length>0)
                {
                    double k=Math.Min(1,back/length),t=1-k;
                    tangent=(e[n-2].Point-e[n-3].Point)*(k*k)+(e[n-1].Point-e[n-2].Point)*(2*k*t)
                        +(e[n].Point-e[n-1].Point)*(t*t);
                }
            }
            if(tangent.Length<1e-9)return;
            tangent.Normalize();
            Vector normal=new Vector(-tangent.Y,tangent.X);
            Vector offset=tangent*(Math.Cos(2.4)*width*2.5),side=normal*(Math.Sin(2.4)*width*2.5);
            context.LineTo(tip+offset+side,true,false);
            context.BeginFigure(tip,false,false);
            context.LineTo(tip+offset-side,true,false);
        }
    }
}
