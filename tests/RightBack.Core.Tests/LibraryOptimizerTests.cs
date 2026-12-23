using System;
using System.Collections.Generic;
using System.IO;
using RightBack.Core.Encoding;
using Xunit;

namespace RightBack.Core.Tests
{
    public class LibraryOptimizerTests
    {
        private static MediaProbeInfo MakeProbe(
            string path,
            string videoCodec,
            string audioCodec,
            int width,
            int height,
            long bitrateBps,
            double durationSeconds = 3600,
            int audioStreams = 1,
            int subtitleStreams = 1,
            int chapters = 10)
        {
            long fileSize = (long)(bitrateBps * durationSeconds / 8.0);
            var info = new MediaProbeInfo
            {
                Path = path,
                FileExists = true,
                FileSizeBytes = fileSize,
                HasStreamMetadata = true,
                Container = "matroska,webm",
                HasVideo = true,
                VideoCodec = videoCodec,
                PixelFormat = "yuv420p",
                Width = width,
                Height = height,
                HasAudio = audioStreams > 0,
                AudioCodec = audioCodec,
                AudioStreamCount = audioStreams,
                SubtitleStreamCount = subtitleStreams,
                ChapterCount = chapters,
                DurationSeconds = durationSeconds,
                BitrateBps = bitrateBps
            };
            for (int i = 0; i < audioStreams; i++)
            {
                if (!string.IsNullOrEmpty(audioCodec))
                {
                    info.AudioCodecs.Add(audioCodec);
                }
            }
            return info;
        }

        [Theory]
        [InlineData("mpeg2video")]
        [InlineData("vc1")]
        [InlineData("divx")]
        [InlineData("xvid")]
        [InlineData("mpeg4")]
        public void Audit_FlagsLegacyVideoCodecs_WithEstimatedSavings(string legacyCodec)
        {
            var probe = MakeProbe("/media/Movies/classic.mkv", legacyCodec, "ac3", 720, 480, 6_000_000);
            LibraryOptimizeFlag flag;
            var item = LibraryOptimizerAuditor.Audit(probe, LibraryOptimizerVideoCodec.Hevc, "id1", "Movies", "Classic", out flag);

            Assert.Equal(LibraryOptimizeFlag.LegacyVideo, flag);
            Assert.True(item.IsFlaggedForConversion);
            Assert.True(item.EstimatedSavingsBytes > 0);
            Assert.Equal(probe.FileSizeBytes - item.EstimatedOutputBytes, item.EstimatedSavingsBytes);
            Assert.Equal(legacyCodec, item.VideoCodec);
            Assert.Equal("ac3", item.AudioCodec);
            Assert.Equal(720, item.Width);
            Assert.Equal(480, item.Height);
        }

        [Theory]
        [InlineData(720, 480, 6_000_000, true)]
        [InlineData(720, 480, 3_000_000, false)]
        [InlineData(1280, 720, 10_000_000, true)]
        [InlineData(1280, 720, 6_000_000, false)]
        [InlineData(1920, 1080, 22_000_000, true)]
        [InlineData(1920, 1080, 10_000_000, false)]
        [InlineData(3840, 2160, 45_000_000, true)]
        [InlineData(3840, 2160, 25_000_000, false)]
        public void Audit_FlagsBloatedH264_ByResolutionBudget(int w, int h, long bitrateBps, bool shouldFlag)
        {
            var probe = MakeProbe("/media/Movies/sample.mkv", "h264", "aac", w, h, bitrateBps);
            LibraryOptimizeFlag flag;
            var item = LibraryOptimizerAuditor.Audit(probe, LibraryOptimizerVideoCodec.Hevc, "id2", "Movies", "Sample", out flag);

            if (shouldFlag)
            {
                Assert.Equal(LibraryOptimizeFlag.BloatedH264, flag);
                Assert.True(item.IsFlaggedForConversion);
                Assert.True(item.EstimatedSavingsBytes > 0);
            }
            else
            {
                Assert.Equal(LibraryOptimizeFlag.None, flag);
                Assert.False(item.IsFlaggedForConversion);
                Assert.Equal(0, item.EstimatedSavingsBytes);
            }
        }

        [Fact]
        public void Audit_DoesNotFlagHevc()
        {
            var probe = MakeProbe("/media/Movies/modern.mkv", "hevc", "aac", 1920, 1080, 20_000_000);
            LibraryOptimizeFlag flag;
            var item = LibraryOptimizerAuditor.Audit(probe, LibraryOptimizerVideoCodec.Hevc, "id3", "Movies", "Modern", out flag);

            Assert.Equal(LibraryOptimizeFlag.None, flag);
            Assert.False(item.IsFlaggedForConversion);
        }

        [Fact]
        public void IsFillerLibrary_MatchesDefaultAndCustomName()
        {
            Assert.True(LibraryOptimizerAuditor.IsFillerLibrary("Filler", null));
            Assert.True(LibraryOptimizerAuditor.IsFillerLibrary("filler", "Filler"));
            Assert.True(LibraryOptimizerAuditor.IsFillerLibrary("Commercials", "Commercials"));
            Assert.False(LibraryOptimizerAuditor.IsFillerLibrary("Movies", "Filler"));
        }

        [Fact]
        public void BuildConvertArguments_DefaultsToHevc_KeepsCompatibleAudio_Subtitles_Chapters_2sKeyframes()
        {
            var probe = MakeProbe("/media/Movies/old.mkv", "mpeg2video", "ac3", 720, 480, 6_000_000);
            var options = new LibraryOptimizerOptions();
            var args = LibraryOptimizerEncoder.BuildConvertArguments(probe, options, "/media/Movies/old.wbrb-opt-tmp.mkv");

            Assert.Contains("-c:v libx265", args);
            Assert.Contains("-c:a copy", args);
            Assert.Contains("-map 0:v:0 -map 0:a? -map 0:s? -map_chapters 0", args);
            Assert.Contains("-c:s copy", args);
            Assert.Contains("expr:gte(t,n_forced*2)", args);
            Assert.DoesNotContain("scale=", args);
        }

        [Fact]
        public void BuildConvertArguments_SupportsH264AndTranscodesIncompatibleAudio()
        {
            var probe = MakeProbe("/media/Movies/dts.mkv", "vc1", "dts", 1920, 1080, 25_000_000);
            var options = new LibraryOptimizerOptions
            {
                VideoCodec = LibraryOptimizerVideoCodec.H264,
                AudioCodec = LibraryOptimizerAudioCodec.Ac3
            };
            var args = LibraryOptimizerEncoder.BuildConvertArguments(probe, options, "/media/Movies/dts.wbrb-opt-tmp.mkv");

            Assert.Contains("-c:v libx264", args);
            Assert.Contains("-c:a ac3", args);
            Assert.Contains("-c:s copy", args);
            Assert.Contains("-map_chapters 0", args);
        }

        [Fact]
        public void Verify_PassesWhenAllChecksSucceed()
        {
            var orig = MakeProbe("/media/Movies/old.mkv", "mpeg2video", "dts", 1920, 1080, 25_000_000, 3600, 2, 3, 12);
            var temp = MakeProbe("/media/Movies/old.wbrb-opt-tmp.mkv", "hevc", "aac", 1920, 1080, 6_000_000, 3599.5, 2, 3, 12);
            temp.MaxKeyframeIntervalSeconds = 2.0;

            var v = LibraryOptimizerEncoder.Verify(true, temp.FileSizeBytes, temp, orig, new LibraryOptimizerOptions());
            Assert.True(v.Ok, v.Reason);
        }

        [Fact]
        public void Verify_FailsOnUpscale_MissingSubtitles_MissingChapters_OrBadKeyframeSpacing()
        {
            var orig = MakeProbe("/media/Movies/old.mkv", "mpeg2video", "aac", 1280, 720, 10_000_000, 3600, 1, 2, 8);

            var upscaled = MakeProbe("/media/Movies/old.wbrb-opt-tmp.mkv", "hevc", "aac", 1920, 1080, 5_000_000, 3600, 1, 2, 8);
            Assert.False(LibraryOptimizerEncoder.Verify(true, 1000, upscaled, orig).Ok);

            var missingSubs = MakeProbe("/media/Movies/old.wbrb-opt-tmp.mkv", "hevc", "aac", 1280, 720, 5_000_000, 3600, 1, 1, 8);
            Assert.False(LibraryOptimizerEncoder.Verify(true, 1000, missingSubs, orig).Ok);

            var missingChapters = MakeProbe("/media/Movies/old.wbrb-opt-tmp.mkv", "hevc", "aac", 1280, 720, 5_000_000, 3600, 1, 2, 0);
            Assert.False(LibraryOptimizerEncoder.Verify(true, 1000, missingChapters, orig).Ok);

            var badKeyframes = MakeProbe("/media/Movies/old.wbrb-opt-tmp.mkv", "hevc", "aac", 1280, 720, 5_000_000, 3600, 1, 2, 8);
            badKeyframes.MaxKeyframeIntervalSeconds = 8.5;
            Assert.False(LibraryOptimizerEncoder.Verify(true, 1000, badKeyframes, orig).Ok);
            badKeyframes.MaxKeyframeIntervalSeconds = null;
            Assert.Contains("could not be checked", LibraryOptimizerEncoder.Verify(true, 1000, badKeyframes, orig).Reason);
            badKeyframes.MaxKeyframeIntervalSeconds = 2;
            Assert.True(LibraryOptimizerEncoder.Verify(true, 1000, badKeyframes, orig).Ok);
        }

        [Fact]
        public void SwapWithBackup_AndExpiredBackupCleanup_WorkSafely()
        {
            var dir = Path.Combine(Path.GetTempPath(), "wbrb-libopt-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var origPath = Path.Combine(dir, "Movie.avi");
                File.WriteAllText(origPath, "original-bytes");

                var now = new DateTime(2026, 12, 10, 3, 0, 0, DateTimeKind.Utc);
                var paths = LibraryOptimizerFileSwapper.Plan(origPath, now);
                File.WriteAllText(paths.TempPath, "converted-hevc-bytes");

                Assert.True(LibraryOptimizerFileSwapper.IsWorkingOrBackupFile(paths.TempPath));
                Assert.True(LibraryOptimizerFileSwapper.IsWorkingOrBackupFile(paths.BackupPath));

                var swap = LibraryOptimizerFileSwapper.SwapWithBackup(paths);
                Assert.True(swap.Success, swap.Message);
                Assert.True(File.Exists(paths.FinalPath));
                Assert.True(File.Exists(paths.BackupPath));
                Assert.False(File.Exists(paths.TempPath));
                Assert.False(File.Exists(origPath));

                // 3 days later (retention 7 days): backup must still be kept.
                var keepCheck = LibraryOptimizerFileSwapper.CleanupExpiredBackups(new[] { dir }, 7, now.AddDays(3));
                Assert.Equal(0, keepCheck.DeletedCount);
                Assert.True(File.Exists(paths.BackupPath));

                // 8 days later (retention 7 days): expired backup is deleted.
                var cleanCheck = LibraryOptimizerFileSwapper.CleanupExpiredBackups(new[] { dir }, 7, now.AddDays(8));
                Assert.Equal(1, cleanCheck.DeletedCount);
                Assert.True(cleanCheck.ReclaimedBytes > 0);
                Assert.False(File.Exists(paths.BackupPath));
                Assert.True(File.Exists(paths.FinalPath));
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        [Fact]
        public void Report_SerializesAndDeserializesCleanlyForApi()
        {
            var report = new LibraryAuditReport
            {
                GeneratedAtUtc = new DateTime(2026, 12, 23, 3, 0, 0, DateTimeKind.Utc),
                LibrariesAudited = new List<string> { "Movies" },
                TargetVideoCodec = "hevc"
            };
            var probe = MakeProbe("/media/Movies/classic.mkv", "mpeg2video", "ac3", 720, 480, 6_000_000);
            LibraryOptimizeFlag flag;
            var item = LibraryOptimizerAuditor.Audit(probe, LibraryOptimizerVideoCodec.Hevc, "id1", "Movies", "Classic", out flag);
            report.AddItem(item, flag);

            var json = LibraryAuditReport.SerializeJson(report);
            var roundTrip = LibraryAuditReport.DeserializeJson(json);

            Assert.NotNull(roundTrip);
            Assert.Equal(1, roundTrip.TotalFiles);
            Assert.Equal(1, roundTrip.FlaggedFiles);
            Assert.Equal(1, roundTrip.LegacyVideoCount);
            Assert.True(roundTrip.EstimatedSavingsBytes > 0);
            Assert.Single(roundTrip.Items);
            Assert.Equal("mpeg2video", roundTrip.Items[0].VideoCodec);
        }

        [Fact]
        public void FfprobeKeyframeParser_ComputesMaxGap()
        {
            var csv = "0.000000\n2.002000\n4.004000\n6.006000\n";
            var maxGap = FfprobeJsonParser.ParseMaxKeyframeIntervalSeconds(csv);
            Assert.NotNull(maxGap);
            Assert.InRange(maxGap.Value, 2.0, 2.01);
        }
    }
}
