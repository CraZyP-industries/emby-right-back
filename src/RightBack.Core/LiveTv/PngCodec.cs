using System;
using System.IO;
using System.IO.Compression;

namespace RightBack.Core.LiveTv
{
    /// <summary>Minimal PNG reader/writer for 8-bit RGBA images. No third-party imaging libraries.</summary>
    public static class PngCodec
    {
        public static readonly byte[] Magic = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        private static readonly uint[] CrcTable = BuildCrcTable();

        public static byte[] EncodeRgba(int width, int height, byte[] rgba)
        {
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException("width");
            }
            if (rgba == null || rgba.Length < width * height * 4)
            {
                throw new ArgumentException("RGBA buffer is too small.", "rgba");
            }

            var raw = new byte[(width * 4 + 1) * height];
            int src = 0;
            int dst = 0;
            for (int y = 0; y < height; y++)
            {
                raw[dst++] = 0; // filter None
                int rowBytes = width * 4;
                Buffer.BlockCopy(rgba, src, raw, dst, rowBytes);
                src += rowBytes;
                dst += rowBytes;
            }

            byte[] zlib = ZlibCompress(raw);
            using (var ms = new MemoryStream())
            {
                ms.Write(Magic, 0, Magic.Length);
                WriteChunk(ms, "IHDR", Ihdr(width, height));
                WriteChunk(ms, "IDAT", zlib);
                WriteChunk(ms, "IEND", new byte[0]);
                return ms.ToArray();
            }
        }

        public static bool TryReadIhdr(byte[] png, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (png == null || png.Length < 24)
            {
                return false;
            }
            for (int i = 0; i < Magic.Length; i++)
            {
                if (png[i] != Magic[i])
                {
                    return false;
                }
            }
            if (png[12] != (byte)'I' || png[13] != (byte)'H' || png[14] != (byte)'D' || png[15] != (byte)'R')
            {
                return false;
            }
            width = ReadInt32(png, 16);
            height = ReadInt32(png, 20);
            return width > 0 && height > 0;
        }

        /// <summary>Decodes an 8-bit RGBA PNG written by <see cref="EncodeRgba"/>. Returns null on failure.</summary>
        public static byte[] TryDecodeRgba(byte[] png, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (!TryReadIhdr(png, out width, out height))
            {
                return null;
            }
            try
            {
                using (var idat = new MemoryStream())
                {
                    int offset = 8;
                    while (offset + 12 <= png.Length)
                    {
                        int len = ReadInt32(png, offset);
                        if (len < 0 || offset + 12 + len > png.Length)
                        {
                            return null;
                        }
                        string type = System.Text.Encoding.ASCII.GetString(png, offset + 4, 4);
                        if (type == "IDAT")
                        {
                            idat.Write(png, offset + 8, len);
                        }
                        else if (type == "IEND")
                        {
                            break;
                        }
                        offset += 12 + len;
                    }
                    byte[] zlib = idat.ToArray();
                    if (zlib.Length < 6)
                    {
                        return null;
                    }
                    byte[] raw = ZlibDecompress(zlib, (width * 4 + 1) * height);
                    if (raw == null)
                    {
                        return null;
                    }
                    var rgba = new byte[width * height * 4];
                    int src = 0;
                    int dst = 0;
                    int stride = width * 4;
                    for (int y = 0; y < height; y++)
                    {
                        src++; // skip filter byte (encoder always writes None)
                        Buffer.BlockCopy(raw, src, rgba, dst, stride);
                        src += stride;
                        dst += stride;
                    }
                    return rgba;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static double PixelVariance(byte[] rgba)
        {
            if (rgba == null || rgba.Length < 4)
            {
                return 0;
            }
            int n = rgba.Length / 4;
            double sum = 0;
            double sumSq = 0;
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                double v = (rgba[o] + rgba[o + 1] + rgba[o + 2]) / 3.0;
                sum += v;
                sumSq += v * v;
            }
            double mean = sum / n;
            return (sumSq / n) - (mean * mean);
        }

        private static byte[] Ihdr(int width, int height)
        {
            var b = new byte[13];
            WriteInt32(b, 0, width);
            WriteInt32(b, 4, height);
            b[8] = 8;  // bit depth
            b[9] = 6;  // RGBA
            return b;
        }

        private static void WriteChunk(Stream s, string type, byte[] data)
        {
            var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
            var len = new byte[4];
            WriteInt32(len, 0, data.Length);
            s.Write(len, 0, 4);
            s.Write(typeBytes, 0, 4);
            if (data.Length > 0)
            {
                s.Write(data, 0, data.Length);
            }
            uint crc = 0xFFFFFFFFu;
            crc = UpdateCrc(crc, typeBytes, 0, 4);
            crc = UpdateCrc(crc, data, 0, data.Length);
            crc ^= 0xFFFFFFFFu;
            var crcBytes = new byte[4];
            WriteInt32(crcBytes, 0, unchecked((int)crc));
            s.Write(crcBytes, 0, 4);
        }

        private static byte[] ZlibCompress(byte[] raw)
        {
            using (var ms = new MemoryStream())
            {
                ms.WriteByte(0x78);
                ms.WriteByte(0x01);
                using (var ds = new DeflateStream(ms, CompressionMode.Compress, true))
                {
                    ds.Write(raw, 0, raw.Length);
                }
                uint adler = Adler32(raw);
                ms.WriteByte((byte)((adler >> 24) & 0xFF));
                ms.WriteByte((byte)((adler >> 16) & 0xFF));
                ms.WriteByte((byte)((adler >> 8) & 0xFF));
                ms.WriteByte((byte)(adler & 0xFF));
                return ms.ToArray();
            }
        }

        private static byte[] ZlibDecompress(byte[] zlib, int expected)
        {
            using (var input = new MemoryStream(zlib, 2, zlib.Length - 6))
            using (var ds = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream(expected))
            {
                ds.CopyTo(output);
                var raw = output.ToArray();
                return raw.Length >= expected ? raw : null;
            }
        }

        private static uint Adler32(byte[] data)
        {
            uint a = 1;
            uint b = 0;
            for (int i = 0; i < data.Length; i++)
            {
                a = (a + data[i]) % 65521;
                b = (b + a) % 65521;
            }
            return (b << 16) | a;
        }

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
                }
                table[n] = c;
            }
            return table;
        }

        private static uint UpdateCrc(uint crc, byte[] data, int offset, int length)
        {
            for (int i = 0; i < length; i++)
            {
                crc = CrcTable[(crc ^ data[offset + i]) & 0xFF] ^ (crc >> 8);
            }
            return crc;
        }

        private static int ReadInt32(byte[] b, int o)
        {
            return (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];
        }

        private static void WriteInt32(byte[] b, int o, int v)
        {
            b[o] = (byte)((v >> 24) & 0xFF);
            b[o + 1] = (byte)((v >> 16) & 0xFF);
            b[o + 2] = (byte)((v >> 8) & 0xFF);
            b[o + 3] = (byte)(v & 0xFF);
        }
    }
}
