using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.PureRef
{
    internal sealed class PurHeader
    {
        internal string Version;
        internal long DatabaseEnd, HeaderEnd;
        internal byte[] Thumbnail;
    }
    internal static class PurReader
    {
        static byte[] Read(Stream s, int count)
        {
            byte[] b = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int n = s.Read(b, offset, count - offset);
                if (n == 0) throw new EndOfStreamException();
                offset += n;
            }
            return b;
        }
        static uint U32(byte[] b, int p)
        {
            return (uint)b[p] << 24 | (uint)b[p+1] << 16 | (uint)b[p+2] << 8 | b[p+3];
        }
        static uint U32(Stream s) { return U32(Read(s,4),0); }
        static string QString(Stream s)
        {
            uint n = U32(s);
            if (n == uint.MaxValue) return "";
            if (n > 4096 || n % 2 != 0) throw new InvalidDataException();
            return Encoding.BigEndianUnicode.GetString(Read(s, (int)n));
        }
        internal static PurHeader Header(Stream s)
        {
            s.Position = 0;
            var h = new PurHeader { Version = QString(s) };
            if (h.Version != "2.1" && h.Version != "2.0")
                throw new PreviewFailure(UiText.Version);
            U32(s);
            h.DatabaseEnd = ((long)U32(s) << 32) | U32(s);
            QString(s); QString(s); // App version and opaque checksum; no guessed checksum algorithm.
            uint length = U32(s);
            if (length == uint.MaxValue) length = 0;
            if (length > 16 * PreviewLimits.MiB || length > s.Length - s.Position)
                throw new InvalidDataException();
            h.Thumbnail = Read(s, (int)length);
            h.HeaderEnd = s.Position;
            return h;
        }
        internal static SceneSnapshot Restore(Stream input, PurHeader h, CancellationToken token)
        {
            return RestoreChecked(input,h,new LoadBudget(token,new PreviewLimits()));
        }
        internal static SceneSnapshot RestoreChecked(Stream input, PurHeader h, LoadBudget budget)
        {
            Validate(input,h,budget);
            return WriteSnapshot(input,h,budget);
        }
        internal static bool Validate(Stream input, PurHeader h, LoadBudget budget)
        {
            budget.Check();
            long end = h.DatabaseEnd;
            if (end < 4096 || end > input.Length || end % 512 != 0) throw new InvalidDataException();
            long prefix = input.Length - end;
            if (prefix < Math.Max(100,h.HeaderEnd) || prefix > 32 * PreviewLimits.MiB || prefix > end)
                throw new InvalidDataException();
            if (input.Length > budget.Limits.MaxFile) throw new PreviewFailure(UiText.FileLimit);
            input.Position = end;
            byte[] first = Read(input,100);
            if (Encoding.ASCII.GetString(first,0,16) != "SQLite format 3\0") throw new InvalidDataException();
            int size = first[16]*256+first[17];
            if (size == 1) size = 65536;
            if (size < 512 || (size & (size - 1)) != 0 || end % size != 0) throw new InvalidDataException();
            uint count = U32(first,28);
            if (count != 0 && U32(first,24) == U32(first,92) && count * (long)size != end)
                throw new InvalidDataException();
            budget.Check();
            return first[18]==1 && first[19]==1;
        }
        internal static SceneSnapshot WriteSnapshot(Stream input,PurHeader h,LoadBudget budget)
        {
            long end=h.DatabaseEnd,prefix=input.Length-end;
            var snapshot = new SceneSnapshot();
            try
            {
                using (var output = new FileStream(snapshot.Database,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536))
                {
                    var buffer = new byte[(int)Math.Min(PreviewLimits.MiB,end)];
                    input.Position = end;
                    Copy(input,output,prefix,buffer,budget);
                    input.Position = prefix;
                    Copy(input,output,end-prefix,buffer,budget);
                }
                budget.Check();
                return snapshot;
            }
            catch { snapshot.Dispose(); throw; }
        }
        static void Copy(Stream input, Stream output, long length, byte[] buffer, LoadBudget budget)
        {
            while (length > 0)
            {
                budget.Check();
                int n = input.Read(buffer,0,(int)Math.Min(length,buffer.Length));
                if (n == 0) throw new EndOfStreamException();
                budget.Check();
                output.Write(buffer,0,n);
                length -= n;
            }
        }
        internal static BitmapSource Decode(byte[] bytes, int edge)
        {
            return WpfBitmapReader.Decode(bytes,edge,16L * PreviewLimits.MiB,new LoadBudget(CancellationToken.None,new PreviewLimits()));
        }
    }
}
