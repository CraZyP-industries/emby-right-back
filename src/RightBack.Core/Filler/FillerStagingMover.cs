using System;
using System.IO;

namespace RightBack.Core.Filler
{
    public sealed class FillerStagingMoveResult
    {
        public bool Success { get; set; }

        public bool Refused { get; set; }

        public bool Copied { get; set; }

        public bool Moved { get; set; }

        public string SourcePath { get; set; }

        public string DestinationPath { get; set; }

        public string Message { get; set; }
    }

    /// <summary>
    /// Moves or copies staging files. Never deletes a source on a read-only mount.
    /// Cross-device copies leave the source in place when verify fails.
    /// </summary>
    public static class FillerStagingMover
    {
        public static FillerStagingMoveResult Transfer(string sourcePath, string destinationPath, FillerStagingSettings settings, bool copyOnly)
        {
            settings = settings ?? new FillerStagingSettings();
            var result = new FillerStagingMoveResult { SourcePath = sourcePath, DestinationPath = destinationPath };
            string source;
            if (!FillerStagingPaths.TryGetFullPath(sourcePath, out source) || !File.Exists(source))
            {
                result.Message = "Source file is missing or the path is not safe.";
                return result;
            }
            result.SourcePath = source;

            bool sourceReadOnly = FillerStagingPaths.IsReadOnlyLocation(source, settings);
            if (sourceReadOnly && !settings.AllowCopyFromReadOnly)
            {
                result.Refused = true;
                result.Message = "Read-only mount is report-only. File left in place.";
                return result;
            }
            if (sourceReadOnly)
            {
                copyOnly = true;
            }

            string dest;
            if (!FillerStagingPaths.TryGetFullPath(destinationPath, out dest))
            {
                result.Message = "Destination path is not safe.";
                return result;
            }
            if (FillerStagingPaths.IsUnderAnyRoot(dest, settings.ParsedReadOnlyRoots())
                || FillerStagingPaths.IsReadOnlyLocation(Path.GetDirectoryName(dest) ?? dest, settings))
            {
                result.Refused = true;
                result.Message = "Destination is on a read-only mount. Nothing written.";
                return result;
            }

            dest = FillerStagingPaths.PlanUniquePath(dest);
            result.DestinationPath = dest;
            var destDir = Path.GetDirectoryName(dest);
            try
            {
                if (!string.IsNullOrEmpty(destDir))
                {
                    Directory.CreateDirectory(destDir);
                }
            }
            catch (Exception ex)
            {
                result.Message = "Could not create destination folder: " + ex.Message;
                return result;
            }

            if (copyOnly)
            {
                return CopyVerified(source, dest, result, removeSourceAfterCopy: false);
            }

            try
            {
                File.Move(source, dest);
                if (File.Exists(dest) && !File.Exists(source))
                {
                    result.Success = true;
                    result.Moved = true;
                    result.Message = "Moved to " + dest;
                    return result;
                }
            }
            catch (IOException)
            {
                // Cross-device move: copy, verify, then remove the writable source.
            }
            catch (Exception ex)
            {
                result.Message = "Could not move: " + ex.Message;
                return result;
            }

            return CopyVerified(source, dest, result, removeSourceAfterCopy: true);
        }

        private static FillerStagingMoveResult CopyVerified(string source, string dest, FillerStagingMoveResult result, bool removeSourceAfterCopy)
        {
            var temp = dest + ".wbrb-staging-tmp";
            try
            {
                if (File.Exists(temp))
                {
                    temp = dest + "." + Guid.NewGuid().ToString("N") + ".wbrb-staging-tmp";
                }
                File.Copy(source, temp, overwrite: false);
                var srcLen = new FileInfo(source).Length;
                var tmpLen = new FileInfo(temp).Length;
                if (srcLen <= 0 || tmpLen != srcLen)
                {
                    TryDeleteTemp(temp);
                    result.Message = "Copy verify failed; source left in place.";
                    return result;
                }
                if (File.Exists(dest))
                {
                    dest = FillerStagingPaths.PlanUniquePath(dest);
                    result.DestinationPath = dest;
                }
                File.Move(temp, dest);
                if (!File.Exists(dest) || new FileInfo(dest).Length != srcLen)
                {
                    result.Message = "Destination missing or size mismatch after copy; source left in place.";
                    return result;
                }
                result.Copied = true;
                if (removeSourceAfterCopy)
                {
                    var aside = FillerStagingPaths.PlanUniquePath(source + ".wbrb-staged");
                    try
                    {
                        // Completing a writable cross-device move: set the source aside. Never delete it.
                        File.Move(source, aside);
                        result.Moved = !File.Exists(source);
                    }
                    catch (Exception ex)
                    {
                        result.Success = true;
                        result.Message = "Copied to " + dest + ", but the writable source could not be set aside: " + ex.Message;
                        return result;
                    }
                }
                result.Success = true;
                result.Message = removeSourceAfterCopy ? "Moved to " + dest : "Copied to " + dest;
                return result;
            }
            catch (Exception ex)
            {
                TryDeleteTemp(temp);
                result.Message = "Copy failed; source left in place: " + ex.Message;
                return result;
            }
        }

        private static void TryDeleteTemp(string temp)
        {
            try
            {
                if (!string.IsNullOrEmpty(temp) && File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
