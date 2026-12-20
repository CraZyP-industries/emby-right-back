using System;
using System.IO;
using System.Text;

namespace RightBack.Core.Encoding
{
    public enum FastStartStatus
    {
        FastStartOk = 0,
        NeedsFastStart = 1,
        NotMp4 = 2,
        Unreadable = 3
    }

    public sealed class FastStartCheckResult
    {
        public FastStartStatus Status { get; set; }

        public string Reason { get; set; }

        /// <summary>true = moov before mdat, false = mdat before moov, null = unknown / not MP4.</summary>
        public bool? HasFastStart
        {
            get
            {
                if (Status == FastStartStatus.FastStartOk) return true;
                if (Status == FastStartStatus.NeedsFastStart) return false;
                return null;
            }
        }
    }

    /// <summary>
    /// Pure managed check of top-level ISO BMFF boxes: is the moov box stored before mdat (+faststart)?
    /// Reads only box headers (seeks over payloads), so it is fast even for large files.
    /// </summary>
    public static class Mp4FastStartChecker
    {
        private const int MaxBoxes = 256;

        public static FastStartCheckResult CheckFile(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    return Result(FastStartStatus.Unreadable, "File is missing.");
                }
                using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    return Check(s);
                }
            }
            catch (Exception ex)
            {
                return Result(FastStartStatus.Unreadable, "Could not read file: " + ex.Message);
            }
        }

        /// <summary>Opens the file directly (no File.Exists stat) with a 512-byte buffer and checks it.</summary>
        public static FastStartCheckResult CheckFileSmallBuffer(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return Result(FastStartStatus.Unreadable, "File is missing.");
                }
                using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 512, FileOptions.None))
                {
                    return Check(s);
                }
            }
            catch (Exception ex)
            {
                return Result(FastStartStatus.Unreadable, "Could not read file: " + ex.Message);
            }
        }

        public static FastStartCheckResult Check(Stream stream)
        {
            if (stream == null || !stream.CanRead || !stream.CanSeek)
            {
                return Result(FastStartStatus.Unreadable, "Stream is not readable and seekable.");
            }
            try
            {
                long length = stream.Length;
                if (length < 8)
                {
                    return Result(FastStartStatus.Unreadable, "File is empty or too small.");
                }
                stream.Position = 0;
                long pos = 0;
                bool first = true;
                int boxes = 0;
                var header = new byte[16];
                while (pos + 8 <= length)
                {
                    if (++boxes > MaxBoxes)
                    {
                        return Result(FastStartStatus.Unreadable, "Too many top-level boxes.");
                    }
                    stream.Position = pos;
                    if (!ReadExact(stream, header, 8))
                    {
                        return Result(FastStartStatus.Unreadable, "Truncated box header.");
                    }
                    long size = ReadUInt32(header, 0);
                    string type = System.Text.Encoding.ASCII.GetString(header, 4, 4);
                    if (size == 1)
                    {
                        if (pos + 16 > length || !ReadExact(stream, header, 8))
                        {
                            return Result(FastStartStatus.Unreadable, "Truncated extended box size.");
                        }
                        ulong big = ReadUInt64(header, 0);
                        if (big > long.MaxValue)
                        {
                            return Result(FastStartStatus.Unreadable, "Box size too large.");
                        }
                        size = (long)big;
                        if (size < 16)
                        {
                            return Result(FastStartStatus.Unreadable, "Invalid extended box size.");
                        }
                    }
                    else if (size == 0)
                    {
                        size = length - pos; // extends to end of file
                    }
                    else if (size < 8)
                    {
                        return Result(FastStartStatus.Unreadable, "Invalid box size " + size + ".");
                    }

                    if (!IsPlausibleType(type))
                    {
                        return first
                            ? Result(FastStartStatus.NotMp4, "File does not start with an MP4 box.")
                            : Result(FastStartStatus.Unreadable, "Malformed box type.");
                    }
                    if (first)
                    {
                        first = false;
                        if (!IsKnownStartType(type))
                        {
                            return Result(FastStartStatus.NotMp4, "First box is '" + type + "', not an MP4/QuickTime box.");
                        }
                    }

                    if (type == "moov")
                    {
                        return Result(FastStartStatus.FastStartOk, "moov appears before mdat.");
                    }
                    if (type == "mdat")
                    {
                        return Result(FastStartStatus.NeedsFastStart, "mdat appears before moov.");
                    }

                    if (size <= 0 || pos + size > length)
                    {
                        return Result(FastStartStatus.Unreadable, "Box '" + type + "' is truncated.");
                    }
                    long next = pos + size;
                    if (next <= pos)
                    {
                        return Result(FastStartStatus.Unreadable, "Box does not advance.");
                    }
                    pos = next;
                }
                if (first)
                {
                    return Result(FastStartStatus.NotMp4, "No MP4 boxes found.");
                }
                return Result(FastStartStatus.Unreadable, "No moov or mdat box found.");
            }
            catch (Exception ex)
            {
                return Result(FastStartStatus.Unreadable, "Read error: " + ex.Message);
            }
        }

        private static FastStartCheckResult Result(FastStartStatus status, string reason)
        {
            return new FastStartCheckResult { Status = status, Reason = reason };
        }

        private static bool IsKnownStartType(string t)
        {
            switch (t)
            {
                case "ftyp":
                case "moov":
                case "mdat":
                case "free":
                case "wide":
                case "skip":
                case "styp":
                case "pnot":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsPlausibleType(string t)
        {
            foreach (var ch in t)
            {
                if (ch < 0x20 || ch > 0x7e)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool ReadExact(Stream s, byte[] buffer, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = s.Read(buffer, read, count - read);
                if (n <= 0)
                {
                    return false;
                }
                read += n;
            }
            return true;
        }

        private static long ReadUInt32(byte[] b, int o)
        {
            return ((long)b[o] << 24) | ((long)b[o + 1] << 16) | ((long)b[o + 2] << 8) | b[o + 3];
        }

        private static ulong ReadUInt64(byte[] b, int o)
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++)
            {
                v = (v << 8) | b[o + i];
            }
            return v;
        }
    }
}
