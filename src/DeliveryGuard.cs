using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace QuickLook.Plugin.PureRef
{
    // One change generation between verification and delivery. Folder changes
    // are hints only: the source handle decides whether to reload the board.
    // Keep no watcher outside this interval, and never block a writer.
    internal sealed class DeliveryGuard : SafeHandleZeroOrMinusOneIsInvalid
    {
        DeliveryGuard():base(true){}
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern DeliveryGuard FindFirstChangeNotification(string path,bool tree,uint filter);
        [DllImport("kernel32.dll")]
        static extern bool FindCloseChangeNotification(IntPtr handle);
        [DllImport("kernel32.dll")]
        static extern uint WaitForSingleObject(DeliveryGuard handle,uint timeout);
        protected override bool ReleaseHandle(){return FindCloseChangeNotification(handle);}
        internal bool Changed {get{return WaitForSingleObject(this,0)!=258;}} // WAIT_TIMEOUT
        internal static DeliveryGuard Begin(string path)
        {
            try
            {
                string root=Path.GetPathRoot(path);
                if(root==null || root.Length!=3 || new DriveInfo(root).DriveType!=DriveType.Fixed)return null;
                // FILE_NAME | SIZE | LAST_WRITE
                var guard=FindFirstChangeNotification(Path.GetDirectoryName(path),false,1|8|16);
                if(!guard.IsInvalid)return guard;
                guard.Dispose();
            }
            catch(IOException){}
            catch(UnauthorizedAccessException){}
            catch(ArgumentException){}
            catch(NotSupportedException){}
            return null;
        }
    }
}
