using System;
using System.IO;
using System.IO.MemoryMappedFiles;

namespace QuickLook.Plugin.PureRef
{
    // In a .pur only the database prefix is displaced to the tail. Restore those
    // few pages privately. No mapped bytes or SQLite handles escape this scope.
    internal sealed class BoardStore : IDisposable
    {
        MemoryMappedFile map;
        MemoryMappedViewAccessor view;
        SceneSnapshot disk;
        SnapshotCache cache;
        SourceRevision key;
        bool canReturn;
        internal SqliteDb Database {get;private set;}
        internal long TemporaryBytes {get;private set;}
        internal string Format {get;private set;}
        internal bool DiskBacked {get;private set;}
        // Keep the file and mapping stable, but retire the view (and its resident
        // pages) between statements. Workers only see independent compressed data.
        internal long ReadBytes;
        internal int Rotations;
        FileStream original;
        PurHeader header;
        byte[] head;
        BoardStore(){}
        internal static BoardStore Open(Stream input,PurHeader header,LoadBudget budget)
        {
            bool ordinary=PurReader.Validate(input,header,budget);
            var file=input as FileStream;
            long end=header.DatabaseEnd;
            var store=new BoardStore{Format=header.Version};
            try
            {
                if(file!=null && budget.Snapshots!=null)
                {
                    store.cache=budget.Snapshots;
                    store.key=SourceRevision.Capture(file);
                    store.disk=store.cache.Take(store.key);
                    if(store.disk!=null)
                    {
                        store.Database=new SqliteDb(store.disk.Database,budget);
                        store.canReturn=store.DiskBacked=true;
                        return store;
                    }
                }
                if(ordinary && file!=null && budget.Limits.MapLocal && file.Length<=128L*PreviewLimits.MiB)
                {
                    try
                    {
                        if(Local(file))
                        {
                            store.Map(file,header,budget);
                            return store;
                        }
                    }
                    catch(Exception e)
                    {
                        if(!(e is EntryPointNotFoundException || e is NotSupportedException ||
                             e is UnauthorizedAccessException || e is OutOfMemoryException ||
                             e is IOException && !(e is PreviewFailure)))throw;
                        store.Dispose();
                    }
                }
                budget.Check();
                store.disk=PurReader.WriteSnapshot(input,header,budget);
                store.TemporaryBytes=end;
                store.Database=new SqliteDb(store.disk.Database,budget);
                if(store.cache!=null)store.cache.Created();
                store.canReturn=store.DiskBacked=true;
                return store;
            }
            catch {store.Dispose();throw;}
        }
        static bool Local(FileStream file)
        {
            string root=Path.GetPathRoot(file.Name);
            if(root.Length!=3 || new DriveInfo(root).DriveType!=DriveType.Fixed)return false;
            const FileAttributes skip=FileAttributes.ReparsePoint|FileAttributes.Offline;
            for(string p=file.Name;p!=null;p=Path.GetDirectoryName(p))
                if((File.GetAttributes(p)&skip)!=0)return false;
            return true;
        }
        void Map(FileStream file,PurHeader source,LoadBudget budget)
        {
            long end=source.DatabaseEnd;
            const MemoryMappedFileAccess mode=MemoryMappedFileAccess.CopyOnWrite;
            map=MemoryMappedFile.CreateFromFile(file,null,0,mode,null,HandleInheritability.None,true);
            view=map.CreateViewAccessor(0,end,mode);
            long prefix=file.Length-end;
            if(end>=16L*PreviewLimits.MiB && prefix<=262144)
            {
                original=file;
                header=source;
                head=new byte[(int)prefix];
            }
            byte[] scratch=head??new byte[(int)Math.Min(65536,prefix)];
            file.Position=end;
            for(long pos=0;pos<prefix;)
            {
                budget.Check();
                int offset=head==null?0:(int)pos;
                int n=file.Read(scratch,offset,(int)Math.Min(scratch.Length,prefix-pos));
                if(n==0)throw new EndOfStreamException();
                view.WriteArray(pos,scratch,offset,n);
                pos+=n;
            }
            Database=new SqliteDb(null,budget,view.SafeMemoryMappedViewHandle.DangerousGetHandle(),end);
        }
        internal void BeforeRead(LoadBudget budget)
        {
            if(head==null || ReadBytes<4L*PreviewLimits.MiB)return;
            budget.Check();
            long end=header.DatabaseEnd;
            Database.Dispose();Database=null;
            view.Dispose();view=null;
            ReadBytes=0;
            try
            {
                view=map.CreateViewAccessor(0,end,MemoryMappedFileAccess.CopyOnWrite);
                view.WriteArray(0,head,0,head.Length);
                Database=new SqliteDb(null,budget,view.SafeMemoryMappedViewHandle.DangerousGetHandle(),end);
                Rotations++;
            }
            catch(Exception ex)
            {
                if(!(ex is IOException || ex is NotSupportedException || ex is UnauthorizedAccessException || ex is OutOfMemoryException))throw;
                // Reopen from the same handle if another view cannot be created.
                var input=original;
                var layout=header;
                Dispose();
                disk=PurReader.WriteSnapshot(input,layout,budget);
                TemporaryBytes=end;
                Database=new SqliteDb(disk.Database,budget);
                if(cache!=null)cache.Created();
                canReturn=DiskBacked=true;
            }
        }
        public void Dispose()
        {
            original=null;header=null;head=null;
            if(Database!=null){Database.Dispose();Database=null;}
            if(view!=null){view.Dispose();view=null;}
            if(map!=null){map.Dispose();map=null;}
            if(disk!=null)
            {
                var done=disk;disk=null;
                if(!canReturn || cache==null || !cache.Return(done,key))done.Dispose();
                canReturn=false;
            }
        }
    }
}
