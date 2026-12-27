using System.Text;
using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Supplies a font file for FFmpeg <c>drawtext</c> so Weather and TV Guide slides render on hosts that have no
    /// system fonts or fontconfig (minimal Docker images fail with "Cannot find a valid font for the family Sans").
    /// The plugin embeds Liberation Sans Regular (SIL Open Font License 1.1, see Fonts/LiberationSans-LICENSE.txt),
    /// extracts it once to a writable directory, and formats the path for <c>drawtext=fontfile='...'</c>.
    /// Every method is thread-safe and never throws: when the font cannot be extracted, callers fall back to the
    /// previous drawtext arguments that rely on the host's fonts.
    /// </summary>
    public static class DrawtextFontProvider
    {
        /// <summary>Manifest resource name of the embedded TrueType font.</summary>
        public const string FontResourceName = "RightBack.Core.Fonts.LiberationSans-Regular.ttf";

        /// <summary>Sub-folder created under the plugin data directory or the temp directory.</summary>
        public const string FontFolderName = "rightback-fonts";

        private const string FontFilePrefix = "LiberationSans-Regular-";

        private static readonly object Sync = new object();
        private static string _preferredDirectory;
        private static string _cachedPath;
        private static string _cachedDirectory;
        private static byte[] _fontBytes;

        /// <summary>
        /// Optional plugin data/cache directory. When set and writable, the font is extracted to
        /// &lt;directory&gt;/rightback-fonts; otherwise the system temp directory is used.
        /// </summary>
        public static string PreferredDirectory
        {
            get { lock (Sync) { return _preferredDirectory; } }
            set { lock (Sync) { _preferredDirectory = value; } }
        }

        /// <summary>Returns the embedded font bytes (a copy), or null when the resource is missing.</summary>
        public static byte[] ReadEmbeddedFont()
        {
            try
            {
                byte[] bytes = LoadFontBytes();
                return bytes == null ? null : (byte[])bytes.Clone();
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Extracts the embedded font (idempotent) and returns its full path, or null if extraction failed.
        /// </summary>
        /// <param name="preferredDirectory">Plugin data/cache directory; null uses <see cref="PreferredDirectory"/>, then temp.</param>
        public static string TryGetFontFilePath(string preferredDirectory = null)
        {
            try
            {
                lock (Sync)
                {
                    string preferred = string.IsNullOrWhiteSpace(preferredDirectory) ? _preferredDirectory : preferredDirectory;
                    if (_cachedPath != null
                        && string.Equals(_cachedDirectory ?? string.Empty, preferred ?? string.Empty, StringComparison.Ordinal)
                        && IsComplete(_cachedPath, _fontBytes))
                    {
                        return _cachedPath;
                    }

                    byte[] bytes = LoadFontBytes();
                    if (bytes == null || bytes.Length < 12 || !LooksLikeTrueType(bytes))
                    {
                        return null;
                    }

                    string fileName = FontFilePrefix + ShortHash(bytes) + ".ttf";
                    string path = null;
                    if (!string.IsNullOrWhiteSpace(preferred))
                    {
                        path = TryExtractTo(Path.Combine(preferred, FontFolderName), fileName, bytes);
                    }
                    if (path == null)
                    {
                        path = TryExtractTo(Path.Combine(Path.GetTempPath(), FontFolderName), fileName, bytes);
                    }
                    if (path != null && string.IsNullOrWhiteSpace(preferredDirectory))
                    {
                        _cachedPath = path;
                        _cachedDirectory = preferred;
                    }
                    return path;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Resolves the font to use for drawtext: an explicit caller-supplied font file when given, otherwise the
        /// extracted bundled font. Returns null when no font file is available (callers then omit fontfile=).
        /// </summary>
        public static string ResolveFontFile(string explicitFontFile)
        {
            if (!string.IsNullOrWhiteSpace(explicitFontFile))
            {
                return explicitFontFile;
            }
            return TryGetFontFilePath();
        }

        /// <summary>
        /// Returns the drawtext option prefix for a font file, e.g. <c>fontfile='C\:/fonts/x.ttf':</c>,
        /// or an empty string when <paramref name="fontFile"/> is blank.
        /// </summary>
        public static string BuildFontFileOption(string fontFile)
        {
            if (string.IsNullOrWhiteSpace(fontFile) || fontFile.IndexOf('"') >= 0)
            {
                return string.Empty;
            }
            return "fontfile='" + EscapeFontFilePath(fontFile) + "':";
        }

        /// <summary>
        /// Escapes a font path for use inside <c>fontfile='...'</c> in an FFmpeg filtergraph.
        /// Backslashes become forward slashes (accepted by FFmpeg/FreeType on Windows), colons are escaped as
        /// <c>\:</c> (so a Windows drive such as <c>C:\</c> becomes <c>C\:/</c>), and a single quote is written as
        /// <c>'\\\''</c> (close quote, graph-escaped quote, reopen quote). Verified against FFmpeg 7 drawtext.
        /// </summary>
        public static string EscapeFontFilePath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }
            return path.Replace('\\', '/')
                .Replace("\"", string.Empty)
                .Replace(":", "\\:")
                .Replace("'", "'\\\\\\''");
        }

        private static byte[] LoadFontBytes()
        {
            if (_fontBytes != null)
            {
                return _fontBytes;
            }
            var asm = typeof(DrawtextFontProvider).GetTypeInfo().Assembly;
            using (var stream = asm.GetManifestResourceStream(FontResourceName))
            {
                if (stream == null)
                {
                    return null;
                }
                using (var ms = new MemoryStream())
                {
                    stream.CopyTo(ms);
                    _fontBytes = ms.ToArray();
                }
            }
            return _fontBytes;
        }

        private static bool LooksLikeTrueType(byte[] bytes)
        {
            // 0x00010000 (TrueType outlines) or 'true' / 'OTTO'.
            return (bytes[0] == 0x00 && bytes[1] == 0x01 && bytes[2] == 0x00 && bytes[3] == 0x00)
                || (bytes[0] == (byte)'t' && bytes[1] == (byte)'r' && bytes[2] == (byte)'u' && bytes[3] == (byte)'e')
                || (bytes[0] == (byte)'O' && bytes[1] == (byte)'T' && bytes[2] == (byte)'T' && bytes[3] == (byte)'O');
        }

        private static string ShortHash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(12);
                for (int i = 0; i < 6; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        private static bool IsComplete(string path, byte[] bytes)
        {
            try
            {
                if (bytes == null || string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    return false;
                }
                return new FileInfo(path).Length == bytes.Length;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string TryExtractTo(string directory, string fileName, byte[] bytes)
        {
            string temp = null;
            try
            {
                Directory.CreateDirectory(directory);
                string target = Path.Combine(directory, fileName);
                if (IsComplete(target, bytes))
                {
                    return target;
                }

                // Write to a unique temp file, then move into place so concurrent streams never read a partial file.
                temp = Path.Combine(directory, fileName + "." + Guid.NewGuid().ToString("N") + ".tmp");
                using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush();
                }

                try
                {
                    if (File.Exists(target))
                    {
                        File.Delete(target);
                    }
                    File.Move(temp, target);
                    temp = null;
                }
                catch (IOException)
                {
                    // Another process may have moved its copy into place first.
                }
                catch (UnauthorizedAccessException)
                {
                    // Read-only existing file: fall through to the completeness check.
                }

                return IsComplete(target, bytes) ? target : null;
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                if (temp != null)
                {
                    try { File.Delete(temp); } catch (Exception) { }
                }
            }
        }
    }
}
