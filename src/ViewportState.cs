using System;
using System.Windows;
using System.Windows.Media;

namespace QuickLook.Plugin.PureRef
{
    // The offset is a fraction of the fitted image extent, not the viewport extent.
    internal sealed class ViewportState
    {
        internal double Scale=1;
        double x,y;
        internal void Fit(){Scale=1; x=y=0;}
        internal Matrix MatrixFor(Size image)
        {
            return new Matrix(Scale,0,0,Scale,((1-Scale)/2+x)*image.Width,((1-Scale)/2+y)*image.Height);
        }
        internal Rect Visible(Size viewport,Rect bounds,double fit)
        {
            double scale=Scale*fit;
            return new Rect(bounds.X+bounds.Width*.5-(viewport.Width*.5+x*bounds.Width*fit)/scale,
                            bounds.Y+bounds.Height*.5-(viewport.Height*.5+y*bounds.Height*fit)/scale,
                            viewport.Width/scale,viewport.Height/scale);
        }
        internal void Wheel(int delta,Point pointer,Size viewport,Size image)
        {
            if(delta==0 || image.Width<=0 || image.Height<=0)return;
            double next=Math.Max(.2,Math.Min(32,Scale*Math.Pow(1.2,delta/120.0)));
            double ratio=next/Scale;
            x=x*ratio+(1-ratio)*(pointer.X-viewport.Width/2)/image.Width;
            y=y*ratio+(1-ratio)*(pointer.Y-viewport.Height/2)/image.Height;
            Scale=next;
        }
        internal void Pan(Vector shift,Size image)
        {
            if(image.Width<=0 || image.Height<=0)return;
            x+=shift.X/image.Width;
            y+=shift.Y/image.Height;
        }
    }
}
