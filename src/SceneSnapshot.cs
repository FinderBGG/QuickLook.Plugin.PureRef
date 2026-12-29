using System;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace QuickLook.Plugin.PureRef
{
    // Capture the open handle, never just a path. A new save must not supply details
    // to a preview of the previous file.
    internal sealed class SourceRevision
    {
        [StructLayout(LayoutKind.Sequential)]
        struct FileInfo
        {
            internal uint Attributes,CreatedLow,CreatedHigh,AccessLow,AccessHigh,WriteLow,WriteHigh;
            internal uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
        }
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileInfo info);
        [StructLayout(LayoutKind.Sequential)]
        struct BasicInfo
        {
            internal long Created,Access,Write,Change;
            internal uint Attributes;
        }
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandleEx(SafeFileHandle file,int kind,out BasicInfo info,uint size);
        readonly FileInfo saved;
        long changed;
        internal bool Cacheable(FileStream file)
        {
            if(changed==0)return false;
            try
            {
                string root=Path.GetPathRoot(file.Name);
                if(root.Length!=3 || file.Name.IndexOf(':',2)>=0)return false;
                var drive=new DriveInfo(root);
                return drive.DriveType==DriveType.Fixed && drive.DriveFormat=="NTFS";
            }
            catch(IOException){return false;}
            catch(UnauthorizedAccessException){return false;}
            catch(ArgumentException){return false;}
        }
        internal bool HasChangeTime {get{return changed!=0;}}
        internal bool Same(SourceRevision other)
        {
            return other!=null && changed!=0 && changed==other.changed && SameFile(other.saved);
        }
        bool SameFile(FileInfo b)
        {
            return saved.Volume==b.Volume && saved.IndexHigh==b.IndexHigh && saved.IndexLow==b.IndexLow &&
                saved.SizeHigh==b.SizeHigh && saved.SizeLow==b.SizeLow && saved.WriteHigh==b.WriteHigh &&
                saved.WriteLow==b.WriteLow && saved.CreatedHigh==b.CreatedHigh && saved.CreatedLow==b.CreatedLow;
        }
        SourceRevision(FileInfo value){saved=value;}
        internal static SourceRevision Capture(FileStream source)
        {
            FileInfo value;
            if(source==null || !GetFileInformationByHandle(source.SafeFileHandle,out value) ||
               (value.IndexLow==0 && value.IndexHigh==0))return null;
            var result=new SourceRevision(value);
            BasicInfo basic;
            if(GetFileInformationByHandleEx(source.SafeFileHandle,0,out basic,(uint)Marshal.SizeOf(typeof(BasicInfo))))
                result.changed=basic.Change;
            return result;
        }
        internal void Verify(FileStream source)
        {
            var current=Capture(source);
            if(current==null || !SameFile(current.saved) || (changed!=0 && changed!=current.changed))
                throw new SourceChangedException();
        }
        internal void VerifyPath(string path)
        {
            try
            {
                using(var current=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                    Verify(current);
            }
            catch(IOException e)
            {
                if((e.HResult&65535)==32 || (e.HResult&65535)==33)throw new SourceBusyException();
                throw;
            }
        }
    }
    // Only this namespace, fixed file names, and owned directories. Never recursively delete a directory.
    internal sealed class SceneSnapshot : IDisposable
    {
        const string Marker = "ql-pur-v1.owner";
        readonly string folder;
        FileStream lease;
        static int swept;
        internal string Database { get { return Path.Combine(folder,"scene.db"); } }
        internal static string Root { get { return Path.Combine(Path.GetTempPath(), "QuickLook.PureRef.Fast-v1"); } }

        internal SceneSnapshot()
        {
            string root = Root;
            var security = PrivateAccess();
            Directory.CreateDirectory(root,security);
            if (Link(root)) throw new UnauthorizedAccessException();
            if (Interlocked.Exchange(ref swept,1)==0) Sweep(root);
            folder = Path.Combine(root,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder,security);
            if (Link(folder)) throw new UnauthorizedAccessException();
            lease = new FileStream(Path.Combine(folder,Marker),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
        }
        internal static DirectorySecurity PrivateAccess()
        {
            SecurityIdentifier user;
            using (var identity=WindowsIdentity.GetCurrent()) user=identity.User;
            var acl=new DirectorySecurity();
            acl.SetAccessRuleProtection(true,false);
            acl.AddAccessRule(new FileSystemAccessRule(user,FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
            return acl;
        }
        static bool Link(string path) { return (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0; }
        static void Sweep(string root)
        {
            try
            {
                int scan = 0;
                foreach (string dir in Directory.EnumerateDirectories(root))
                {
                    if (++scan > 128) break;
                    Guid g;
                    if (!Guid.TryParseExact(Path.GetFileName(dir),"N",out g) || Link(dir)) continue;
                    string marker = Path.Combine(dir,Marker);
                    if (!File.Exists(marker) || Link(marker) ||
                        File.GetLastWriteTimeUtc(marker) > DateTime.UtcNow.AddDays(-1)) continue;
                    Cleanup(dir);
                }
            }
            catch (Exception) { Trace.WriteLine("PureRef: temporary folder inspection deferred."); }
        }
        static void Cleanup(string dir)
        {
            string marker = Path.Combine(dir,Marker);
            for (int i=0;i<3;i++)
            {
                try
                {
                    if (Link(Path.GetDirectoryName(dir)) || Link(dir) || Link(marker)) return;
                    using (var ownership = new FileStream(marker,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                    {
                        foreach(string name in new[]{"scene.db-journal","scene.db-wal","scene.db-shm","scene.db"})
                        {
                            string path=Path.Combine(dir,name);
                            if (File.Exists(path) && !Link(path)) File.Delete(path);
                        }
                    }
                    File.Delete(marker);
                    Directory.Delete(dir,false);
                    return;
                }
                catch (IOException) { if (i < 2) Thread.Sleep(15); }
                catch (Exception) { break; }
            }
            Trace.WriteLine("PureRef: snapshot cleanup deferred.");
        }
        public void Dispose()
        {
            var file = Interlocked.Exchange(ref lease,null);
            if (file == null) return;
            try { file.Dispose(); } catch (IOException) { Trace.WriteLine("PureRef: lease close failed."); }
            Cleanup(folder);
        }
    }
}
