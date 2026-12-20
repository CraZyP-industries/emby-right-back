using System;
using System.Collections.Generic;
using System.IO;

namespace RightBack.Core.Diagnostics
{
    /// <summary>Keeps disk use of the overnight scan reports folder bounded.</summary>
    public static class ScanReportPruner
    {
        public const int DefaultKeep = 30;

        /// <summary>
        /// Keeps at most the newest <paramref name="keepFiles"/> preview report files (preview-*.json and
        /// preview-*.txt) and deletes the oldest ones beyond that. A run writes one .json and one .txt,
        /// so the default of 30 files keeps about the last 15 runs. Returns the number of files deleted.
        /// Never throws.
        /// </summary>
        public static int Prune(string folder, int keepFiles = DefaultKeep)
        {
            int deleted = 0;
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                {
                    return 0;
                }
                keepFiles = Math.Max(0, keepFiles);
                var files = new List<string>();
                foreach (var file in Directory.GetFiles(folder, "preview-*"))
                {
                    var ext = Path.GetExtension(file);
                    if (string.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase) || string.Equals(ext, ".txt", StringComparison.OrdinalIgnoreCase))
                    {
                        files.Add(file);
                    }
                }
                // Names carry preview-YYYYMMDD-HHMMSS, so ordinal order is chronological.
                files.Sort((a, b) => string.CompareOrdinal(Path.GetFileName(a), Path.GetFileName(b)));
                int remove = files.Count - keepFiles;
                for (int i = 0; i < remove; i++)
                {
                    try
                    {
                        File.Delete(files[i]);
                        deleted++;
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            catch (Exception)
            {
            }
            return deleted;
        }
    }
}
