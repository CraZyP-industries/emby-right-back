using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace RightBack.Core.Filler
{
    [DataContract]
    public sealed class FillerStagingImportRecord
    {
        [DataMember]
        public string SourcePath { get; set; }

        [DataMember]
        public long SourceLength { get; set; }

        [DataMember]
        public long SourceWriteUtcTicks { get; set; }

        [DataMember]
        public string DestinationPath { get; set; }
    }

    [DataContract]
    public sealed class FillerStagingImportLedgerFile
    {
        [DataMember]
        public List<FillerStagingImportRecord> Records { get; set; } = new List<FillerStagingImportRecord>();
    }

    /// <summary>
    /// Tracks read-only source clips already copied into writable staging.
    /// The ledger lives beside the sibling inbox, never on the read-only mount.
    /// </summary>
    public static class FillerStagingImportLedger
    {
        public const string FileName = ".wbrb-readonly-imported.json";

        public static string LedgerPath(FillerStagingSettings settings)
        {
            var staging = FillerStagingPaths.ResolveWritableStagingRoot(settings);
            return string.IsNullOrEmpty(staging) ? string.Empty : Path.Combine(staging, FileName);
        }

        public static bool AlreadyImported(string sourcePath, FillerStagingSettings settings)
        {
            string source;
            if (!FillerStagingPaths.TryGetFullPath(sourcePath, out source))
            {
                return false;
            }
            long length;
            long ticks;
            ReadFingerprint(source, out length, out ticks);

            foreach (var record in Read(settings).Records)
            {
                if (record == null || string.IsNullOrEmpty(record.SourcePath))
                {
                    continue;
                }
                string recorded;
                if (!FillerStagingPaths.TryGetFullPath(record.SourcePath, out recorded))
                {
                    recorded = record.SourcePath;
                }
                if (string.Equals(recorded, source, StringComparison.OrdinalIgnoreCase)
                    && record.SourceLength == length
                    && record.SourceWriteUtcTicks == ticks)
                {
                    return true;
                }
            }

            return DestinationAlreadyHolds(source, settings);
        }

        public static void Record(string sourcePath, string destinationPath, FillerStagingSettings settings)
        {
            var ledgerPath = LedgerPath(settings);
            if (string.IsNullOrEmpty(ledgerPath))
            {
                return;
            }
            if (FillerStagingPaths.IsUnderAnyRoot(ledgerPath, settings.ParsedReadOnlyRoots()))
            {
                return;
            }
            string source;
            if (!FillerStagingPaths.TryGetFullPath(sourcePath, out source))
            {
                return;
            }
            long length;
            long ticks;
            ReadFingerprint(source, out length, out ticks);
            var file = Read(settings);
            file.Records.RemoveAll(r => r != null && string.Equals(r.SourcePath, source, StringComparison.OrdinalIgnoreCase));
            file.Records.Add(new FillerStagingImportRecord
            {
                SourcePath = source,
                SourceLength = length,
                SourceWriteUtcTicks = ticks,
                DestinationPath = destinationPath
            });
            try
            {
                var dir = Path.GetDirectoryName(ledgerPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                var serializer = new DataContractJsonSerializer(typeof(FillerStagingImportLedgerFile));
                using (var ms = new MemoryStream())
                {
                    serializer.WriteObject(ms, file);
                    File.WriteAllBytes(ledgerPath, ms.ToArray());
                }
            }
            catch (Exception)
            {
            }
        }

        public static bool DestinationAlreadyHolds(string sourcePath, FillerStagingSettings settings)
        {
            var name = Path.GetFileName(sourcePath);
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            var inbox = FillerStagingPaths.ResolveInboxPath(settings);
            if (HoldsName(inbox, name))
            {
                return true;
            }
            if (HoldsName(FillerStagingPaths.ResolveAcceptedRoot(settings, allowWriteProbe: false), name))
            {
                return true;
            }
            var review = FillerStagingPaths.ResolveReviewRoot(settings, allowWriteProbe: false);
            if (string.IsNullOrEmpty(review) || !Directory.Exists(review))
            {
                return false;
            }
            try
            {
                foreach (var bucket in Directory.GetDirectories(review))
                {
                    if (HoldsName(bucket, name))
                    {
                        return true;
                    }
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        private static bool HoldsName(string directory, string fileName)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return false;
            }
            if (File.Exists(Path.Combine(directory, fileName)))
            {
                return true;
            }
            var stem = Path.GetFileNameWithoutExtension(fileName);
            var ext = Path.GetExtension(fileName);
            try
            {
                foreach (var file in Directory.GetFiles(directory, stem + ".*" + ext))
                {
                    var found = Path.GetFileName(file) ?? string.Empty;
                    if (found.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase)
                        && found.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        private static FillerStagingImportLedgerFile Read(FillerStagingSettings settings)
        {
            var path = LedgerPath(settings);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return new FillerStagingImportLedgerFile();
            }
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(FillerStagingImportLedgerFile));
                using (var fs = File.OpenRead(path))
                {
                    return serializer.ReadObject(fs) as FillerStagingImportLedgerFile ?? new FillerStagingImportLedgerFile();
                }
            }
            catch (Exception)
            {
                return new FillerStagingImportLedgerFile();
            }
        }

        private static void ReadFingerprint(string path, out long length, out long ticks)
        {
            length = -1;
            ticks = 0;
            try
            {
                var info = new FileInfo(path);
                if (info.Exists)
                {
                    length = info.Length;
                    ticks = info.LastWriteTimeUtc.Ticks;
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
