using System;
using System.IO;
using System.Runtime.InteropServices;

namespace QuickLook.Plugin.PureRef
{
    // A worker borrows only its own slot. Detaching the WIC stream before
    // reusing or releasing the slot also handles corrupt images and cancellation.
    internal sealed class InputBuffer : IDisposable
    {
        sealed class Storage : SafeBuffer
        {
            internal Storage(int bytes):base(true)
            {
                SetHandle(Marshal.AllocHGlobal(bytes));
                Initialize((ulong)bytes);
            }
            protected override bool ReleaseHandle(){Marshal.FreeHGlobal(handle);return true;}
        }
        [DllImport("kernel32.dll",EntryPoint="RtlMoveMemory")]
        static extern void Copy(Storage destination,IntPtr source,UIntPtr count);
        Storage buffer;
        internal int Count {get;private set;}
        internal void Fill(IntPtr source,int count)
        {
            if(count<=0 || source==IntPtr.Zero)throw new InvalidDataException();
            if(buffer==null || (ulong)count>buffer.ByteLength)
            {
                Dispose();
                int size=count>=262144 && count<=2*PreviewLimits.MiB?(count+262143)&~262143:count;
                buffer=new Storage(size);
            }
            Copy(buffer,source,(UIntPtr)(uint)count);
            Count=count;
        }
        internal Stream Open()
        {
            if(buffer==null)throw new ObjectDisposedException("InputBuffer");
            return new UnmanagedMemoryStream(buffer,0,Count,FileAccess.Read);
        }
        internal void Recycle()
        {
            if(Count>2*PreviewLimits.MiB)Dispose();
            Count=0;
        }
        public void Dispose()
        {
            if(buffer!=null){buffer.Dispose();buffer=null;}
            Count=0;
        }
    }
}
