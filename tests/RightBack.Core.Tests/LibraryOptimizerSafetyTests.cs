using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using RightBack.Core.Encoding;
using Xunit;

namespace RightBack.Core.Tests
{
    public class LibraryOptimizerSafetyTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 23, 3, 0, 0, DateTimeKind.Utc);

        // ---- Someone watching ----

        private static IEnumerable<bool> ThrowsMidway()
        {
            yield return false;
            throw new InvalidOperationException("Collection was modified");
        }

        [Fact]
        public void Watching_WhenSessionsCannotBeRead()
        {
            Assert.True(LibraryOptimizerPlayback.IsAnyoneWatching(0, () => throw new Exception("down"), out var error));
            Assert.Equal("down", error);
            Assert.True(LibraryOptimizerPlayback.IsAnyoneWatching(0, ThrowsMidway, out error));
            Assert.NotNull(error);
            Assert.True(LibraryOptimizerPlayback.IsAnyoneWatching(0, () => null!, out error));
            Assert.NotNull(error);
        }

        [Theory]
        [InlineData(0, false, false)]
        [InlineData(0, true, true)]
        [InlineData(1, false, true)]
        public void Watching_FollowsSessionsAndLiveStreams(int streams, bool playing, bool expected)
        {
            Assert.Equal(expected, LibraryOptimizerPlayback.IsAnyoneWatching(streams, () => new[] { false, playing }, out var error));
            Assert.Null(error);
        }

        // ---- Pausing a running process ----

        private static ProcessPauseOptions Pause(Func<bool> when, double maxSeconds = 60) => new ProcessPauseOptions
        {
            ShouldPause = when,
            PollInterval = TimeSpan.FromMilliseconds(50),
            MaxPause = TimeSpan.FromSeconds(maxSeconds)
        };

        private static bool HasShell => !RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        [Fact]
        public async Task RunningProcess_Freezes_WhilePaused_ThenFinishes()
        {
            if (!HasShell) return;
            var file = Path.GetTempFileName();
            try
            {
                bool watching = true;
                var frozen = new TaskCompletionSource<bool>();
                // MaxPause stays above the pause so a delayed test thread does not end the frozen process.
                var options = Pause(() => Volatile.Read(ref watching), maxSeconds: 120);
                options.OnChange = paused => { if (paused) frozen.TrySetResult(true); };
                // About 3 s of work. The timeout has room for a slow runner, and the pause
                // is longer than the timeout, so counting paused time still fails the test.
                var timeout = TimeSpan.FromSeconds(20);
                var pausedFor = TimeSpan.FromSeconds(21);
                var wall = System.Diagnostics.Stopwatch.StartNew();
                var run = LowPriorityProcess.RunAsync("/bin/sh", "-c \"i=0; while [ $i -lt 30 ]; do i=$((i+1)); echo $i >> '" + file + "'; sleep 0.1; done\"",
                    timeout, false, CancellationToken.None, options);
                Assert.Same(frozen.Task, await Task.WhenAny(frozen.Task, run));
                long frozenAt = new FileInfo(file).Length;
                await Task.Delay(pausedFor);
                Assert.Equal(frozenAt, new FileInfo(file).Length);
                Assert.False(run.IsCompleted);

                Volatile.Write(ref watching, false);
                var result = await run;
                Assert.False(result.TimedOut);
                Assert.Equal(0, result.ExitCode);
                Assert.Equal(1, result.PauseCount);
                Assert.Equal(30, File.ReadAllLines(file).Length);
                Assert.True(wall.Elapsed > timeout, "wall time " + wall.ElapsedMilliseconds + " ms did not exceed the " + timeout.TotalSeconds + " s timeout");
            }
            finally
            {
                File.Delete(file);
            }
        }

        [Fact]
        public async Task PausedProcess_Ends_AtThePauseLimit_AndIsNotATimeout()
        {
            if (!HasShell) return;
            var result = await LowPriorityProcess.RunAsync("sleep", "30", TimeSpan.FromSeconds(20), false, CancellationToken.None, Pause(() => throw new Exception("unknown"), 0.3));
            Assert.True(result.StoppedByPause);
            Assert.True(result.PauseLimitReached);
            Assert.False(result.TimedOut);
        }

        [Fact]
        public async Task PausedProcess_CanBeCancelled()
        {
            if (!HasShell) return;
            using (var cts = new CancellationTokenSource(500))
            {
                var run = LowPriorityProcess.RunAsync("sleep", "30", TimeSpan.FromSeconds(20), false, cts.Token, Pause(() => true));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
            }
        }

        [Fact]
        public async Task RunningProcess_StillTimesOut_WhenNeverPaused()
        {
            if (!HasShell) return;
            var result = await LowPriorityProcess.RunAsync("sleep", "30", TimeSpan.FromSeconds(1), false, CancellationToken.None, Pause(() => false));
            Assert.True(result.TimedOut);
            Assert.False(result.StoppedByPause);
        }

        // ---- Keyframes ----

        [Theory]
        [InlineData("0.000000,K_\n0.167000,__\n0.083000,__\n2.000000,K__\n5.000000,K__\n", 20, 3.0)]
        [InlineData("0.000000,K__\n0.040000,___\n", 1.5, 1.5)]
        [InlineData("0.000000,K__\n0.040000,___\n", 60, 60.0)]
        [InlineData("0.000000,K__\n", 0, null)]
        [InlineData("0.040000,___\n0.080000,___\n", 60, null)]
        [InlineData("", 60, null)]
        public void KeyframeParser_ReadsPacketFlags(string csv, double duration, double? expected)
        {
            Assert.Equal(expected, FfprobeJsonParser.ParseMaxKeyframeIntervalSeconds(csv, duration));
        }

        // ---- Backups ----

        [Fact]
        public void Cleanup_KeepsABackup_ThatMayBeTheOnlyCopy()
        {
            var dir = Path.Combine(Path.GetTempPath(), "wbrb-opt-" + Guid.NewGuid().ToString("N"));
            var sub = Directory.CreateDirectory(Path.Combine(dir, "Show", "Season 1")).FullName;
            try
            {
                var orphan = Path.Combine(sub, "A.wbrb-opt-bak.20261201030000.avi");
                var replaced = Path.Combine(sub, "B.wbrb-opt-bak.20261201030000.avi");
                File.WriteAllText(orphan, "x");
                File.WriteAllText(replaced, "x");
                File.WriteAllText(Path.Combine(sub, "B.mkv"), "x");

                var result = LibraryOptimizerFileSwapper.CleanupExpiredBackups(new[] { dir }, 7, Now);

                Assert.Equal(replaced, Assert.Single(result.DeletedPaths));
                Assert.Equal(orphan, Assert.Single(result.KeptWithoutReplacement));
                Assert.True(File.Exists(orphan));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Theory]
        [InlineData("Movie.avi")]
        [InlineData("Movie.mkv")]
        [InlineData("Movie.part1.ts")]
        public void Backup_HasNoVideoExtension_AndKeepsTheOriginalOne(string name)
        {
            var paths = LibraryOptimizerFileSwapper.Plan(Path.Combine("media", name), Now);
            var stem = Path.GetFileNameWithoutExtension(name);
            Assert.Equal(stem + ".wbrb-opt-bak.20261223030000" + Path.GetExtension(name) + ".bak", Path.GetFileName(paths.BackupPath));
            Assert.True(LibraryOptimizerFileSwapper.IsBackupFile(paths.BackupPath));
            Assert.Equal(Now, LibraryOptimizerFileSwapper.ParseBackupTimestampUtc(paths.BackupPath));
        }

        [Fact]
        public void Cleanup_HidesOlderBackups_ButNotAnOnlyCopy_AndStillExpiresThem()
        {
            var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "wbrb-opt-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var old = Path.Combine(dir, "A.wbrb-opt-bak.20261220030000.avi");
                var onlyCopy = Path.Combine(dir, "B.wbrb-opt-bak.20261220030000.avi");
                File.WriteAllText(old, "original");
                File.WriteAllText(onlyCopy, "original");
                File.WriteAllText(Path.Combine(dir, "A.mkv"), "converted");

                var first = LibraryOptimizerFileSwapper.CleanupExpiredBackups(new[] { dir }, 7, Now);
                Assert.Equal(1, first.HiddenCount);
                Assert.Equal(0, first.DeletedCount);
                Assert.False(File.Exists(old));
                Assert.Equal("original", File.ReadAllText(old + ".bak"));
                Assert.True(File.Exists(onlyCopy));

                Assert.Equal(0, LibraryOptimizerFileSwapper.CleanupExpiredBackups(new[] { dir }, 7, Now).HiddenCount);

                var expired = LibraryOptimizerFileSwapper.CleanupExpiredBackups(new[] { dir }, 7, Now.AddDays(5));
                Assert.Equal(old + ".bak", Assert.Single(expired.DeletedPaths));
                Assert.Equal(onlyCopy, Assert.Single(expired.KeptWithoutReplacement));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        // ---- Report access ----

        [Fact]
        public void Report_ForNonAdmins_HasTotalsOnly()
        {
            var report = new LibraryAuditReport { LibrariesAudited = { "Private" } };
            report.AddItem(new LibraryAuditItem { Path = "/srv/media/ok.mkv", Title = "Ok", Flag = "None", FileSizeBytes = 5 }, LibraryOptimizeFlag.None);
            report.AddItem(new LibraryAuditItem { Path = "/srv/media/old.avi", Title = "Old", Flag = "LegacyVideo", FileSizeBytes = 7 }, LibraryOptimizeFlag.LegacyVideo);

            var user = LibraryAuditReport.SerializeJson(report.ForApi(false, 500, false));
            Assert.DoesNotContain("media", user);
            Assert.DoesNotContain("Old", user);
            Assert.DoesNotContain("Private", user);
            Assert.Contains("\"TotalFiles\":2", user);

            Assert.Equal(new[] { "Old", "Ok" }, report.ForApi(true, 500, false).Items.Select(i => i.Title));
            Assert.Equal("/srv/media/old.avi", Assert.Single(report.ForApi(true, 500, true).Items).Path);
            Assert.Equal("Old", Assert.Single(report.ForApi(true, 1, false).Items).Title);
            Assert.Equal(2, report.Items.Count);
        }

        // ---- Repeated failures ----

        private static readonly LibraryAuditItem[] Files = { new LibraryAuditItem { Path = "a" }, new LibraryAuditItem { Path = "b" }, new LibraryAuditItem { Path = "c" } };

        private static string Pick(LibraryOptimizerFailureHistory h, DateTime now, Func<string, string>? sig = null)
        {
            var picked = h.SelectCandidates(Files, sig ?? (_ => "v1"), now, out var skipped);
            Assert.Equal(Files.Length, picked.Count + skipped);
            return string.Join("", picked.Select(i => i.Path));
        }

        [Fact]
        public void FailedFiles_GoLast_ThenAreSkipped_UntilTheyChangeOrTimePasses()
        {
            var h = new LibraryOptimizerFailureHistory();
            Assert.Equal("abc", Pick(h, Now));
            h.RecordFailure("a", "v1", "bad", Now);
            Assert.Equal("bca", Pick(h, Now));
            h.RecordFailure("a", "v1", "bad", Now);
            Assert.Equal(3, h.RecordFailure("a", "v1", "bad", Now));
            h = LibraryOptimizerFailureHistory.DeserializeJson(LibraryOptimizerFailureHistory.SerializeJson(h));
            Assert.Equal("bc", Pick(h, Now.AddDays(1)));
            Assert.Equal("abc", Pick(h, Now.AddDays(1), p => p == "a" ? "v2" : "v1"));
            Assert.Equal("bca", Pick(h, Now.AddDays(31)));
            Assert.Equal(1, h.RecordFailure("a", "v2", "bad", Now));
        }

        [Fact]
        public void FailureSignature_ChangesWithFileAndCodecs()
        {
            string S(long size, long ticks, LibraryOptimizerVideoCodec v, LibraryOptimizerAudioCodec a) => LibraryOptimizerFailureHistory.Signature(size, ticks, v, a);
            var all = new[]
            {
                S(1, 1, LibraryOptimizerVideoCodec.Hevc, LibraryOptimizerAudioCodec.Aac),
                S(2, 1, LibraryOptimizerVideoCodec.Hevc, LibraryOptimizerAudioCodec.Aac),
                S(1, 2, LibraryOptimizerVideoCodec.Hevc, LibraryOptimizerAudioCodec.Aac),
                S(1, 1, LibraryOptimizerVideoCodec.H264, LibraryOptimizerAudioCodec.Aac),
                S(1, 1, LibraryOptimizerVideoCodec.Hevc, LibraryOptimizerAudioCodec.Ac3)
            };
            Assert.Equal(all.Length, all.Distinct().Count());
        }
    }
}
