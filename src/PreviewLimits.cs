using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;

namespace QuickLook.Plugin.PureRef
{
    // One budget per request. Never change process-wide WPF or SQLite settings.
    internal sealed class PreviewLimits
    {
        public const int MiB = 1024 * 1024;
        internal int Rows = 10000, MaxDepth = 129, MaxFrames = 256;
        internal int MaxChars = 100000, TotalChars = 1000000, TotalLines = 32000;
        internal int MaxPoints = 10000, TotalPoints = 300000;
        internal int AssetBytes = 128 * MiB, MaxMetadataBytes = 48 * MiB;
        internal long MaxFile = 1024L * MiB, TotalInput = 768L * MiB;
        internal long OriginalPixels = 64L * MiB, DecodedBytes = 192L * MiB;
        internal const long DetailBytes=48L*MiB;
        internal TimeSpan Deadline = TimeSpan.FromSeconds(60);
        internal int Parallelism;
        internal bool MapLocal;
        internal PreviewLimits()
        {
            var memory=new MemoryStatus();
            memory.Length=(uint)Marshal.SizeOf(typeof(MemoryStatus));
            bool room=Environment.Is64BitProcess && GlobalMemoryStatusEx(ref memory) &&
                      memory.Available>=1024UL*MiB && memory.CommitFree>=768UL*MiB;
            Parallelism=Math.Min(room?10:3,Math.Max(1,Environment.ProcessorCount*5/6));
            MapLocal=room;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            internal uint Length,Load;
            internal ulong Total,Available,CommitTotal,CommitFree,VirtualTotal,VirtualFree,Extra;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    }

    internal sealed class LoadBudget
    {
        internal SnapshotCache Snapshots {get;set;}
        internal readonly PreviewLimits Limits;
        internal readonly CancellationToken Token;
        internal readonly System.Globalization.CultureInfo UILanguage = Thread.CurrentThread.CurrentUICulture;
        readonly Stopwatch clock = Stopwatch.StartNew();
        long metadata, encoded;
        int characters, lines, points, strokes;
        internal long ElapsedMs {get{return clock.ElapsedMilliseconds;}}
        TimeSpan Limit {get{return Limits.Deadline;}}
        internal LoadBudget(CancellationToken token, PreviewLimits limits)
        {
            Token = token;
            Limits = limits;
        }
        internal TimeSpan Remaining
        {
            get
            {
                var rest=Limit-clock.Elapsed;
                if(rest<=TimeSpan.Zero)throw new TimeoutException();
                return rest;
            }
        }
        internal bool TimedOut { get { return clock.Elapsed >= Limit; } }
        internal long InputRemaining {get{return Limits.TotalInput-encoded;}}
        internal void Check()
        {
            Token.ThrowIfCancellationRequested();
            if (TimedOut) throw new TimeoutException();
        }
        internal bool ChargeBytes(int n, bool blob)
        {
            Check();
            if (n < 0) return false;
            if (blob)
            {
                if (n > Limits.AssetBytes || n > Limits.TotalInput - encoded) return false;
                encoded += n;
            }
            else
            {
                if (n > Limits.MaxMetadataBytes - metadata) return false;
                metadata += n;
            }
            return true;
        }
        internal bool Text(int n, int rows)
        {
            if (n > Limits.MaxChars || n > Limits.TotalChars - characters || rows > Limits.TotalLines - lines) return false;
            characters += n;
            lines += rows;
            return true;
        }
        internal bool Strokes(int n)
        {
            if(n<1 || n>10000 || n>20000-strokes)return false;
            strokes+=n;
            return true;
        }
        internal bool PathPoints(int n)
        {
            if (n < 0 || n > Limits.MaxPoints || n > Limits.TotalPoints - points) return false;
            points += n;
            return true;
        }
    }

    internal sealed class SourceChangedException:PreviewFailure
    {
        internal SourceChangedException():base(UiText.FileChanged){}
    }
    internal sealed class SourceBusyException:PreviewFailure
    {
        internal SourceBusyException():base(UiText.FileBusy){}
    }
    internal class PreviewFailure : IOException
    {
        internal PreviewFailure(string reason) : base(reason) {}
        internal static string Describe(Exception e)
        {
            if (e is PreviewFailure) return e.Message;
            if (e is TimeoutException) return UiText.Timeout;
            if (e is FileNotFoundException || e is DirectoryNotFoundException) return UiText.Moved;
            if (e is UnauthorizedAccessException) return UiText.Access;
            if (e is DllNotFoundException || e is EntryPointNotFoundException) return UiText.SQLiteMissing;
            if (e is InvalidDataException || e is EndOfStreamException) return UiText.Incomplete;
            if (e is IOException) return UiText.ReadFailed;
            return UiText.BoardFailed;
        }
        internal static bool Local(Exception e)
        {
            return e is InvalidDataException || e is FormatException || e is NotSupportedException ||
                   e is ArgumentException || e is IOException || e is OverflowException ||
                   e is System.Runtime.InteropServices.COMException || e is InvalidOperationException;
        }
    }
}
