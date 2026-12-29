using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
namespace QuickLook.Plugin.PureRef
{
    internal sealed class SqliteDb : IDisposable
    {
        const string Library = "winsqlite3.dll";
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Progress(IntPtr arg);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_db_readonly(IntPtr db,byte[] schema);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_deserialize(IntPtr db,byte[] schema,IntPtr data,long bytes,long capacity,uint flags);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int n,out IntPtr stmt,IntPtr tail);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_bind_int64(IntPtr stmt,int index,long value);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_column_type(IntPtr s,int i);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern long sqlite3_column_int64(IntPtr s,int i);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern double sqlite3_column_double(IntPtr s,int i);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_blob(IntPtr s,int i);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text(IntPtr s,int i);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_column_bytes(IntPtr s,int i);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_limit(IntPtr db,int kind,int value);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern void sqlite3_progress_handler(IntPtr db,int steps,Progress callback,IntPtr user);
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        readonly Progress progress;
        readonly LoadBudget budget;
        IntPtr handle;
        bool subscribed;
        static byte[] CString(string s) { return Utf8.GetBytes(s + "\0"); }
        internal SqliteDb(string path, LoadBudget budget) : this(path,budget,IntPtr.Zero,0) {}
        internal SqliteDb(string path,LoadBudget budget,IntPtr data,long length)
        {
            this.budget=budget;
            progress=delegate { return budget.Token.IsCancellationRequested || budget.TimedOut ? 1 : 0; };
            budget.Check();
            try
            {
                if(data!=IntPtr.Zero)
                {
                    // SQLITE_DESERIALIZE_READONLY. BoardStore owns the view until close.
                    if(sqlite3_open_v2(CString(":memory:"),out handle,6,IntPtr.Zero)!=0 ||
                       sqlite3_deserialize(handle,CString("main"),data,length,length,4)!=0)
                        throw new NotSupportedException();
                }
                else if(sqlite3_open_v2(CString(path),out handle,1,IntPtr.Zero)!=0 ||
                        sqlite3_db_readonly(handle,CString("main"))!=1)
                    throw new PreviewFailure(UiText.DatabaseOpen);
                sqlite3_limit(handle,0,budget.Limits.AssetBytes + 65536);
                sqlite3_limit(handle,1,65536);
                sqlite3_limit(handle,2,128);
                sqlite3_limit(handle,3,64);
                sqlite3_limit(handle,7,0);
                sqlite3_progress_handler(handle,2048,progress,IntPtr.Zero);
                subscribed=true;
                Visit("PRAGMA query_only=ON",1,delegate { });
                bool readOnly=false;
                Visit("PRAGMA query_only",1,delegate(Row row){readOnly=row.Id(0)==1;});
                if(!readOnly)throw new PreviewFailure(UiText.ReadOnly);
                Visit("PRAGMA trusted_schema=OFF",1,delegate { });
                bool disabled=false;
                Visit("PRAGMA trusted_schema",1,delegate(Row row) { disabled=row.Id(0)==0; });
                if (!disabled) throw new PreviewFailure(UiText.UpdateWindows);
            }
            catch { Dispose(); throw; }
        }
        // Rows live only for the duration of the callback. Copy only fields admitted by the budget.
        internal sealed class Row
        {
            readonly LoadBudget budget;
            internal IntPtr Statement;
            internal Row(IntPtr statement,LoadBudget budget) { Statement=statement; this.budget=budget; }
            int Type(int index)
            {
                if(Statement==IntPtr.Zero) throw new ObjectDisposedException("Row");
                return sqlite3_column_type(Statement,index);
            }
            internal bool Null(int index) { return Type(index)==5; }
            internal long Id(int index)
            {
                if(Type(index)!=1) throw new InvalidDataException();
                return sqlite3_column_int64(Statement,index);
            }
            internal double Number(int index)
            {
                int t=Type(index);
                double v;
                if(t==1||t==2) v=sqlite3_column_double(Statement,index);
                else if(t!=3 || !double.TryParse(Text(index,64),NumberStyles.Float,CultureInfo.InvariantCulture,out v))
                    throw new InvalidDataException();
                if(double.IsInfinity(v)||double.IsNaN(v))throw new InvalidDataException();
                return v;
            }
            byte[] Copy(int index,int max,bool data)
            {
                int type=Type(index);
                if(type!=4 && type!=3 || (data && type!=4))throw new InvalidDataException();
                IntPtr ptr=type==4?sqlite3_column_blob(Statement,index):sqlite3_column_text(Statement,index);
                int size=sqlite3_column_bytes(Statement,index);
                if(size>max || !budget.ChargeBytes(size,data))throw new FieldLimitException();
                if(size>0 && ptr==IntPtr.Zero)throw new InvalidDataException();
                byte[] bytes=new byte[size];
                if(size!=0)Marshal.Copy(ptr,bytes,0,size);
                return bytes;
            }
            internal string Text(int index,int max)
            {
                if(Type(index)!=3)throw new InvalidDataException();
                return Utf8.GetString(Copy(index,max,false));
            }
            internal byte[] Geometry(int index,int max)
            {
                if(Type(index)==4)return Copy(index,max,false);
                string s=Text(index,checked(max*2));
                if(s.Length>max)throw new FieldLimitException();
                var b=new byte[s.Length];
                for(int i=0;i<b.Length;i++)
                {
                    if(s[i]>255)throw new InvalidDataException();
                    b[i]=(byte)s[i];
                }
                return b;
            }
            internal void Asset(int index,InputBuffer destination)
            {
                if(Type(index)!=4)throw new InvalidDataException();
                int size=sqlite3_column_bytes(Statement,index);
                if(size==0)throw new InvalidDataException();
                if(!budget.ChargeBytes(size,true))throw new FieldLimitException();
                IntPtr ptr=sqlite3_column_blob(Statement,index);
                if(ptr==IntPtr.Zero)throw new InvalidDataException();
                destination.Fill(ptr,size);
            }
        }
        internal void Visit(string sql,int max,Action<Row> callback,long? key=null)
        {
            budget.Check();
            if(handle==IntPtr.Zero)throw new ObjectDisposedException("SqliteDb");
            IntPtr stmt;
            if(sqlite3_prepare_v2(handle,CString(sql),-1,out stmt,IntPtr.Zero)!=0)
            {
                budget.Check();
                throw new PreviewFailure(UiText.Incompatible);
            }
            try
            {
                if(key.HasValue && sqlite3_bind_int64(stmt,1,key.Value)!=0)throw new InvalidDataException();
                int code,seen=0;
                while((code=sqlite3_step(stmt))==100)
                {
                    budget.Check();
                    if(++seen>max)throw new PreviewFailure(UiText.RecordLimit);
                    var row=new Row(stmt,budget);
                    try {callback(row);} finally {row.Statement=IntPtr.Zero;}
                }
                budget.Check();
                if(code!=101)throw new PreviewFailure(UiText.DataLimit);
            }
            finally { sqlite3_finalize(stmt); }
        }
        public void Dispose()
        {
            if(handle==IntPtr.Zero)return;
            try { if(subscribed)sqlite3_progress_handler(handle,0,null,IntPtr.Zero); }
            finally
            {
                if(sqlite3_close_v2(handle)!=0) Trace.WriteLine("PureRef: SQLite close failed.");
                handle=IntPtr.Zero;
                GC.KeepAlive(progress);
            }
        }
    }
    internal sealed class FieldLimitException : Exception {}
}
