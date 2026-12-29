using System;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace QuickLook.Plugin.PureRef
{
    internal static class GeometryReader
    {
        internal static bool Finite(double n) { return !double.IsNaN(n) && !double.IsInfinity(n) && Math.Abs(n)<=1e9; }
        internal static bool Valid(Matrix m)
        {
            return Finite(m.M11) && Finite(m.M12) && Finite(m.M21) && Finite(m.M22) &&
                   Finite(m.OffsetX) && Finite(m.OffsetY) && m.HasInverse;
        }
        internal static bool Valid(Rect r)
        {
            return !r.IsEmpty && r.Width>0 && r.Height>0 && Finite(r.Width) && Finite(r.Height)
                && Finite(r.Left) && Finite(r.Right) && Finite(r.Top) && Finite(r.Bottom);
        }
        internal static int I(byte[] b,int p)
        {
            if(p<0 || p>b.Length-4)throw new InvalidDataException();
            return b[p]<<24 | b[p+1]<<16 | b[p+2]<<8 | b[p+3];
        }
        internal static double D(byte[] b,int p)
        {
            double value=BitConverter.Int64BitsToDouble(((long)I(b,p)<<32) | (uint)I(b,p+4));
            if(!Finite(value))throw new InvalidDataException();
            return value;
        }
        internal static Rect CanvasOf(byte[] b)
        {
            // QVariant(QRectF), expressed in the same scene coordinates as item transforms.
            if(b.Length!=37 || I(b,0)!=20 || b[4]!=0)return Rect.Empty;
            double width=D(b,21),height=D(b,29);
            if(width<=0 || height<=0)return Rect.Empty;
            var rect=new Rect(D(b,5),D(b,13),width,height);
            return Valid(rect)?rect:Rect.Empty;
        }
        internal static Matrix MatrixOf(byte[] b)
        {
            if(b.Length!=77 || I(b,0)!=80 || b[4]!=0 || D(b,21)!=0 || D(b,45)!=0 || D(b,69)!=1)
                throw new InvalidDataException();
            var m=new Matrix(D(b,5),D(b,13),D(b,29),D(b,37),D(b,53),D(b,61));
            if(!Valid(m))throw new InvalidDataException();
            return m;
        }
        static Point PointAt(byte[] b,int p) { return new Point(D(b,p+4),D(b,p+12)); }
        internal static CutPath Clip(byte[] b,LoadBudget budget)
        {
            if(b.Length<26 || I(b,0)!=1024 || b[4]!=0 || I(b,5)!=13 ||
               System.Text.Encoding.ASCII.GetString(b,9,13)!="QPainterPath\0")throw new InvalidDataException();
            int n=I(b,22);
            if(n==0 && (b.Length==26 || (b.Length==34 && I(b,26)==0 && I(b,30)==0)))return null;
            int p=22;
            var result=ReadPath(b,ref p,budget);
            if(result==null || p!=b.Length)throw new InvalidDataException();
            return result;
        }
        // Nested QPainterPath has no QVariant prefix. Empty paths omit the last
        // move and fill fields. The next field in a stroke is then the dot centre.
        internal static CutPath ReadPath(byte[] b,ref int cursor,LoadBudget budget)
        {
            int n=I(b,cursor);cursor+=4;
            if(n==0)return null;
            int start=cursor;
            if(n<0 || n>10000 || n>(b.Length-start-8)/20 || I(b,start)!=0)throw new InvalidDataException();
            if(!budget.PathPoints(n))throw new FieldLimitException();
            int first=I(b,start+n*20),fill=I(b,start+4+n*20);
            if(first<0 || first>=n || I(b,start+first*20)!=0 || (fill!=0 && fill!=1))throw new InvalidDataException();
            cursor=start+n*20+8;
            var elements=new Segment[n];
            for(int i=0;i<n;i++)
            {
                if((i&255)==0)budget.Check();
                int p=start+i*20,t=I(b,p);
                if(t==2)
                {
                    if(i+2>=n || I(b,p+20)!=3 || I(b,p+40)!=3)throw new InvalidDataException();
                }
                else if(t==3)
                {
                    if(i==0 || (elements[i-1].Kind!=2 && (i<2 || elements[i-2].Kind!=2)))throw new InvalidDataException();
                }
                else if(t!=0 && t!=1)throw new InvalidDataException();
                elements[i]=new Segment { Kind=t, Point=PointAt(b,p) };
            }
            return new CutPath { Nonzero=fill==1, Segments=elements };
        }
    }
    internal struct Segment { internal int Kind; internal Point Point; }
    internal sealed class CutPath { internal bool Nonzero; internal Segment[] Segments; }
}
