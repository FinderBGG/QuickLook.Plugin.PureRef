using System;
using System.IO;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.PureRef
{
    // BitmapImage holds its StreamSource even with OnLoad. Disposing this wrapper severs
    // the final reference to encoded data, while WPF keeps the fully decoded bitmap.
    internal sealed class DetachedStream : Stream
    {
        Stream source;
        internal DetachedStream(byte[] bytes,int count=-1){source=new MemoryStream(bytes,0,count<0?bytes.Length:count,false,false);}
        internal DetachedStream(InputBuffer input){source=input.Open();}
        Stream Live
        {
            get
            {
                if(source==null)throw new ObjectDisposedException("DetachedStream");
                return source;
            }
        }
        public override bool CanRead {get{return source!=null;}}
        public override bool CanSeek {get{return source!=null;}}
        public override bool CanWrite {get{return false;}}
        public override void Flush(){}
        public override void Write(byte[] buffer,int offset,int count){throw new NotSupportedException();}
        public override void SetLength(long value){throw new NotSupportedException();}
        public override long Length {get{return Live.Length;}}
        public override long Position {get{return Live.Position;}set{Live.Position=value;}}
        public override long Seek(long offset,SeekOrigin origin){return Live.Seek(offset,origin);}
        public override int Read(byte[] b,int o,int c){return Live.Read(b,o,c);}
        protected override void Dispose(bool disposing)
        {
            if(disposing && source!=null){source.Dispose();source=null;}
            base.Dispose(disposing);
        }
    }
    internal static class WpfBitmapReader
    {
        // Header dimensions win over declared table metadata. Do not allow several
        // oversized source surfaces to be expanded at once by parallel workers.
        static readonly System.Threading.SemaphoreSlim Large=new System.Threading.SemaphoreSlim(1,1);
        internal static BitmapSource Decode(byte[] bytes,int desired,long allowance,LoadBudget budget,int length=-1,
            DecodedAsset record=null,bool refine=false)
        {
            return DecodeStream(new DetachedStream(bytes,length),desired,allowance,budget,record,refine);
        }
        internal static BitmapSource Decode(InputBuffer input,int desired,long allowance,LoadBudget budget,
            DecodedAsset record=null,bool refine=false)
        {
            return DecodeStream(new DetachedStream(input),desired,allowance,budget,record,refine);
        }
        static BitmapSource DecodeStream(DetachedStream stream,int desired,long allowance,LoadBudget budget,
            DecodedAsset record,bool refine)
        {
            using(stream)
            {
                budget.Check();
                var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
                if(decoder.Frames.Count==0 || decoder.Frames.Count>budget.Limits.MaxFrames)throw new FieldLimitException();
                BitmapFrame first=decoder.Frames[0];
                int w=first.PixelWidth,h=first.PixelHeight;
                int bpp=Math.Max(4,(first.Format.BitsPerPixel+7)/8);
                if(w<=0 || h<=0 || w>100000 || h>100000 || bpp>16 ||
                    (long)w*h>budget.Limits.OriginalPixels || (long)w*h*bpp>256L*PreviewLimits.MiB)
                    throw new FieldLimitException();
                if(record!=null){record.Width=w;record.Height=h;record.Bpp=bpp;}
                int edge=refine?DetailPlan.Edge(w,h,bpp,desired,allowance):Math.Min(desired,(int)Math.Sqrt(allowance/bpp));
                if(edge<=0)throw new FieldLimitException();
                stream.Position=0;
                budget.Check();
                var image=new BitmapImage();
                image.BeginInit();
                image.CacheOption=BitmapCacheOption.OnLoad;
                image.StreamSource=stream;
                if(Math.Max(w,h)>edge)
                {
                    if(w>=h)image.DecodePixelWidth=edge;
                    else image.DecodePixelHeight=edge;
                }
                long threshold=96L*PreviewLimits.MiB/Math.Max(3,budget.Limits.Parallelism);
                bool heavy=(long)w*h*bpp>threshold;
                if(heavy)
                {
                    long start=System.Diagnostics.Stopwatch.GetTimestamp();
                    if(!Large.Wait(budget.Remaining,budget.Token))throw new TimeoutException();
                    if(record!=null)record.GateWait=System.Diagnostics.Stopwatch.GetTimestamp()-start;
                }
                try{budget.Check();image.EndInit();}
                finally{if(heavy)Large.Release();}
                budget.Check();
                long stride=(((long)image.PixelWidth*image.Format.BitsPerPixel+31)/32)*4;
                if(image.PixelWidth>edge || image.PixelHeight>edge || stride*image.PixelHeight>allowance)
                    throw new FieldLimitException();
                image.Freeze();
                return image;
            }
        }
    }
}
