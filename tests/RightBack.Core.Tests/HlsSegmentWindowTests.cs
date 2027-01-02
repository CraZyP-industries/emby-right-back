using System;
using System.IO;
using RightBack.Core.LiveTv;
using Xunit;

namespace RightBack.Core.Tests
{
    public class HlsSegmentWindowTests
    {
        [Fact]
        public void LiveMuxer_KeepsRecentlyUnlistedSegments()
        {
            var a = LiveTvFfmpegArgs.BuildHlsMuxerArguments("/tmp/x/live.m3u8", "/tmp/x/seg_%05d.ts");
            Assert.Equal(16, LiveTvFfmpegArgs.HlsDeleteThreshold);
            Assert.Contains("-hls_delete_threshold 16", a);
            Assert.Contains("delete_segments", a);
            // The option must come after the flags and before the output paths.
            Assert.True(a.IndexOf("-hls_delete_threshold 16", StringComparison.Ordinal) > a.IndexOf("-hls_flags", StringComparison.Ordinal));
            Assert.True(a.IndexOf("-hls_delete_threshold 16", StringComparison.Ordinal) < a.IndexOf("-hls_segment_filename", StringComparison.Ordinal));
        }

        [Fact]
        public void TimeshiftMuxer_DoesNotSetDeleteThreshold()
        {
            var rewind = LiveTvFfmpegArgs.BuildHlsMuxerArguments("/tmp/x/live.m3u8", "/tmp/x/seg_%05d.ts", 2, 900, 0, false, true);
            Assert.DoesNotContain("-hls_delete_threshold", rewind);
        }

        [Fact]
        public void RestartMuxer_WithDiscontinuity_StillKeepsThreshold()
        {
            var a = LiveTvFfmpegArgs.BuildHlsMuxerArguments("/tmp/x/live.m3u8", "/tmp/x/seg_%05d.ts", 2, 8, 42, true);
            Assert.Contains("+discont_start", a);
            Assert.Contains("-hls_delete_threshold 16", a);
        }

        [Fact]
        public void DescribeSegmentWindow_ReportsFirstLastAndCount()
        {
            var dir = Path.Combine(Path.GetTempPath(), "wbrb-window-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                Assert.Equal("none", LiveTvHls.DescribeSegmentWindow(dir));
                foreach (var n in new[] { 12, 10, 11, 33 })
                {
                    File.WriteAllBytes(Path.Combine(dir, LiveTvTimeshift.SegmentFileName(n)), new byte[] { 0x47 });
                }
                File.WriteAllText(Path.Combine(dir, "live.m3u8"), "#EXTM3U");
                Assert.Equal("seg_00010.ts..seg_00033.ts (4 files)", LiveTvHls.DescribeSegmentWindow(dir));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
            Assert.Equal("none", LiveTvHls.DescribeSegmentWindow(dir));
            Assert.Equal("none", LiveTvHls.DescribeSegmentWindow(null));
        }

        [Fact]
        public void SegmentMissMessage_NamesChannelRequestAndWindow()
        {
            var m = LiveTvHls.SegmentMissMessage("wcbs-2", "seg_00010.ts", "seg_00011.ts..seg_00034.ts (24 files)", "missing");
            Assert.Equal("HLS segment 404 on wcbs-2: requested seg_00010.ts, on disk seg_00011.ts..seg_00034.ts (24 files) (missing)", m);
        }

        [Fact]
        public void Hosts_LogIdleSweepRoleHandoffAndSegmentMisses()
        {
            var root = RepoRoot();
            foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
            {
                var mgr = File.ReadAllText(Path.Combine(root, "src", host, "LiveTv", "LiveTvHlsSessionManager.cs"));
                Assert.Contains("(idle sweep, ", mgr);
                Assert.Contains("StopSessions(HlsViewerHandoff.ReplacePreviousActive(_viewers, viewer, key), log ?? Plugin.Instance?.DebugLog, \"replaced\");", mgr);
                var svc = File.ReadAllText(Path.Combine(root, "src", host, "Api", "LiveTvHlsService.cs"));
                Assert.Contains("LiveTvHls.SegmentMissMessage(", svc);
            }
        }

        private static string RepoRoot()
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "RightBack.sln")))
            {
                d = d.Parent;
            }
            Assert.NotNull(d);
            return d!.FullName;
        }
    }
}
