using RightBack.Core.Encoding;
using RightBack.Core.Filler;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class FillerStagingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rightback-staging-" + Guid.NewGuid().ToString("N"));

    public FillerStagingTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                foreach (var path in Directory.GetFileSystemEntries(_dir, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(path, FileAttributes.Normal); } catch { }
                }
                try { File.SetAttributes(_dir, FileAttributes.Normal); } catch { }
                Directory.Delete(_dir, true);
            }
        }
        catch
        {
        }
    }

    private static MediaProbeInfo Good(string path, double seconds = 30) => new MediaProbeInfo
    {
        Path = path,
        FileExists = true,
        FileSizeBytes = 1000,
        HasStreamMetadata = true,
        HasVideo = true,
        VideoCodec = "h264",
        PixelFormat = "yuv420p",
        Width = 640,
        Height = 480,
        HasAudio = true,
        AudioCodec = "aac",
        DurationSeconds = seconds
    };

    private FillerStagingSettings Settings(bool dryRun = true, bool allowCopy = false)
    {
        var library = Path.Combine(_dir, "Filler");
        var inbox = Path.Combine(_dir, "_inbox");
        Directory.CreateDirectory(library);
        Directory.CreateDirectory(inbox);
        return new FillerStagingSettings
        {
            DryRun = dryRun,
            AllowCopyFromReadOnly = allowCopy,
            InboxPath = inbox,
            FillerLibraryRoot = library,
            ReadOnlyRoots = string.Empty,
            SettleSeconds = 0,
            ReportDirectory = Path.Combine(_dir, "reports"),
            ConvertProfile = "UniversalMp4",
            SilenceNoiseDb = -50
        };
    }

    [Fact]
    public void Defaults_AreLocked()
    {
        var s = new FillerStagingSettings();
        Assert.Equal(120, s.MaxClipSeconds);
        Assert.Equal(300, s.ReelSplitSeconds);
        Assert.Equal(-50.0, s.SilenceNoiseDb);
        Assert.True(s.DryRun);
        Assert.False(s.AllowCopyFromReadOnly);
        Assert.Equal("/fieldstation42", s.ReadOnlyRoots);
        var root = FindRoot();
        var emby = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "PluginConfiguration.cs"));
        var jellyfin = File.ReadAllText(Path.Combine(root, "src", "RightBack.Jellyfin", "PluginConfiguration.cs"));
        Assert.Contains("MaxClipSeconds", emby);
        Assert.Contains("FillerStagingDryRun { get; set; } = true", emby);
        Assert.Contains("FillerStagingAllowCopyFromReadOnly { get; set; } = false", emby);
        Assert.Contains("SilenceNoiseDb { get; set; } = -50.0", emby);
        Assert.Contains("FillerStagingAllowCopyFromReadOnly { get; set; } = false", jellyfin);
    }

    [Fact]
    public void Index_ExcludesReviewInboxAndAccepted()
    {
        Assert.True(FillerStagingPaths.IsExcludedFromIndex("/media/Filler/_review/too-long/spot.mp4"));
        Assert.True(FillerStagingPaths.IsExcludedFromIndex("/media/Filler/_inbox/spot.mp4"));
        Assert.True(FillerStagingPaths.IsExcludedFromIndex("/media/_inbox/spot.mp4"));
        Assert.True(FillerStagingPaths.IsExcludedFromIndex("/media/Filler/_inbox-accepted/spot.mp4"));
        Assert.False(FillerStagingPaths.IsExcludedFromIndex("/media/Filler/commercials/nbc/spot.mp4"));
        Assert.False(FillerStagingPaths.ShouldIndexClip("/media/Filler/_review/reels/long.mp4", 40, 120));
        Assert.Null(FillerPathParser.Parse("/media/Filler/_review/commercials/nbc/spot.mp4").Channel);
    }

    [Fact]
    public void MaxClipSeconds_ExcludesLongerThanLimit_KeepsExactLimit()
    {
        Assert.False(FillerStagingPaths.ExceedsMaxClipSeconds(120, 120));
        Assert.True(FillerStagingPaths.ExceedsMaxClipSeconds(121, 120));
        Assert.False(FillerStagingPaths.ShouldIndexClip("/media/Filler/commercials/spot.mp4", 121, 120));
        Assert.True(FillerStagingPaths.ShouldIndexClip("/media/Filler/commercials/spot.mp4", 120, 120));
        Assert.False(FillerStagingPaths.ShouldIndexClip("/media/Filler/commercials/spot.mp4", 0, 120));
        Assert.False(FillerStagingPaths.ShouldIndexClip("/media/Filler/commercials/spot.mp4", -1, 120));
    }

    [Fact]
    public void UnknownDuration_IsNotTreatedAsWithinMaxClipSeconds()
    {
        var settings = new FillerStagingSettings();
        var unknown = Good("/unknown.mp4", 0);
        var classified = FillerStagingClassifier.Classify("/unknown.mp4", unknown, -12, settings);
        Assert.False(classified.Accepted);
        Assert.Equal("noncompliant", classified.Bucket);
        Assert.Contains(classified.Reasons, r => r.IndexOf("unknown", StringComparison.OrdinalIgnoreCase) >= 0
            || r.IndexOf("not positive", StringComparison.OrdinalIgnoreCase) >= 0
            || r.IndexOf("MaxClipSeconds", StringComparison.OrdinalIgnoreCase) >= 0);
        Assert.False(FillerStagingPaths.ShouldIndexClip("/media/Filler/commercials/unknown.mp4", 0, 120));
    }

    [Fact]
    public void Classify_TooLongSilentReelAndMpeg2()
    {
        var settings = new FillerStagingSettings();
        var tooLong = FillerStagingClassifier.Classify("/a.mp4", Good("/a.mp4", 121), -12, settings);
        Assert.Equal("too-long", tooLong.Bucket);
        Assert.False(tooLong.Accepted);

        var exact = FillerStagingClassifier.Classify("/b.mp4", Good("/b.mp4", 120), -12, settings);
        Assert.True(exact.Accepted);

        var reel = FillerStagingClassifier.Classify("/c.mp4", Good("/c.mp4", 301), -12, settings);
        Assert.Equal("reels", reel.Bucket);

        var silent = Good("/d.mp4");
        silent.HasAudio = false;
        silent.AudioCodec = null;
        Assert.Equal("silent", FillerStagingClassifier.Classify("/d.mp4", silent, null, settings).Bucket);

        var quiet = FillerStagingClassifier.Classify("/e.mp4", Good("/e.mp4"), -50, settings);
        Assert.Equal("silent", quiet.Bucket);

        var mpeg2 = Good("/f.mpg");
        mpeg2.VideoCodec = "mpeg2video";
        mpeg2.Container = "mpeg";
        Assert.Equal("noncompliant", FillerStagingClassifier.Classify("/f.mpg", mpeg2, -12, settings).Bucket);
    }

    [Fact]
    public void SiblingInbox_StaysOutsideFieldStation42()
    {
        var inbox = FillerStagingPaths.DefaultInboxPath("/fieldstation42/catalog");
        Assert.False(FillerStagingPaths.IsUnderRoot(inbox, "/fieldstation42"));
        Assert.EndsWith("_inbox", inbox.Replace('\\', '/'));

        var local = FillerStagingPaths.DefaultInboxPath("/media/Filler");
        Assert.Equal(Path.GetFullPath("/media/_inbox"), Path.GetFullPath(local));
    }

    [Fact]
    public void DryRun_WritesReportAndMovesNothing()
    {
        var settings = Settings(dryRun: true);
        var clip = Path.Combine(settings.InboxPath, "spot.mp4");
        File.WriteAllText(clip, "clip-bytes");
        var report = FillerStagingScanner.Run(new[]
        {
            new FillerStagingClipInput { Path = clip, Probe = Good(clip, 30), MeanVolumeDb = -12 }
        }, settings, apply: true);

        Assert.True(report.DryRun);
        Assert.True(File.Exists(clip));
        Assert.Empty(Directory.GetFiles(settings.FillerLibraryRoot, "*", SearchOption.AllDirectories));
        Assert.True(Directory.GetFiles(settings.ReportDirectory, "preview-*.json").Length >= 1);
        Assert.Equal("would-accept", report.Items[0].Action);
    }

    [Fact]
    public void Apply_MovesAcceptedToInboxAccepted_AndFlaggedToReview()
    {
        var settings = Settings(dryRun: false);
        var good = Path.Combine(settings.InboxPath, "good.mp4");
        var longClip = Path.Combine(settings.InboxPath, "long.mp4");
        File.WriteAllText(good, "good-bytes");
        File.WriteAllText(longClip, "long-bytes");
        var report = FillerStagingScanner.Run(new[]
        {
            new FillerStagingClipInput { Path = good, Probe = Good(good, 30), MeanVolumeDb = -12 },
            new FillerStagingClipInput { Path = longClip, Probe = Good(longClip, 121), MeanVolumeDb = -12 }
        }, settings, apply: true);

        Assert.False(report.DryRun);
        Assert.False(File.Exists(good));
        Assert.False(File.Exists(longClip));
        Assert.True(File.Exists(Path.Combine(settings.FillerLibraryRoot, "_inbox-accepted", "good.mp4")));
        Assert.True(File.Exists(Path.Combine(settings.FillerLibraryRoot, "_review", "too-long", "long.mp4")));
        Assert.True(FillerStagingPaths.IsExcludedFromIndex(Path.Combine(settings.FillerLibraryRoot, "_inbox-accepted", "good.mp4")));
        Assert.Equal(0, report.Refused);
    }

    [Fact]
    public void ReadOnly_Default_IsReportOnly_AndLeavesFiles()
    {
        var settings = Settings(dryRun: false, allowCopy: false);
        var mount = Path.Combine(_dir, "fieldstation42");
        Directory.CreateDirectory(mount);
        var source = Path.Combine(mount, "spot.mp4");
        File.WriteAllText(source, "readonly-bytes");
        settings.ReadOnlyRoots = mount;
        settings.FillerLibraryRoot = mount;
        settings.InboxPath = Path.Combine(_dir, "_inbox");

        var report = FillerStagingScanner.ImportFromReadOnly(new[] { source }, settings, apply: true);
        Assert.True(File.Exists(source));
        Assert.Equal("readonly-bytes", File.ReadAllText(source));
        Assert.False(File.Exists(Path.Combine(settings.InboxPath, "spot.mp4")));
        Assert.True(report.Refused >= 1);
        Assert.Equal("report-only", report.Items[0].Action);

        var scan = FillerStagingScanner.Run(new[]
        {
            new FillerStagingClipInput { Path = source, Probe = Good(source, 30), MeanVolumeDb = -12 }
        }, settings, apply: true);
        Assert.True(File.Exists(source));
        Assert.True(scan.Refused >= 1);
        Assert.False(Directory.Exists(Path.Combine(mount, "_review")));
    }

    [Fact]
    public void ReadOnly_OptInCopy_CopiesToSiblingInbox_AndNeverTouchesSource()
    {
        var settings = Settings(dryRun: false, allowCopy: true);
        var mount = Path.Combine(_dir, "fieldstation42");
        Directory.CreateDirectory(mount);
        var source = Path.Combine(mount, "spot.mp4");
        File.WriteAllText(source, "readonly-bytes");
        settings.ReadOnlyRoots = mount;
        settings.FillerLibraryRoot = mount;
        settings.InboxPath = Path.Combine(_dir, "_inbox");
        Directory.CreateDirectory(settings.InboxPath);

        var before = File.GetLastWriteTimeUtc(source);
        var report = FillerStagingScanner.ImportFromReadOnly(new[] { source }, settings, apply: true);
        Assert.True(File.Exists(source));
        Assert.Equal("readonly-bytes", File.ReadAllText(source));
        Assert.Equal(before, File.GetLastWriteTimeUtc(source));
        var copied = Path.Combine(settings.InboxPath, "spot.mp4");
        Assert.True(File.Exists(copied));
        Assert.Equal("readonly-bytes", File.ReadAllText(copied));
        Assert.True(report.Copied >= 1);
        Assert.False(Directory.Exists(Path.Combine(mount, "_inbox")));
        Assert.Empty(Directory.GetFiles(mount, "*", SearchOption.AllDirectories).Where(f => !string.Equals(f, source, StringComparison.Ordinal)));
    }

    [Fact]
    public void ReadOnly_OptInCopy_SecondApply_DoesNotDuplicate()
    {
        var settings = Settings(dryRun: false, allowCopy: true);
        var mount = Path.Combine(_dir, "fieldstation42");
        Directory.CreateDirectory(mount);
        var source = Path.Combine(mount, "spot.mp4");
        File.WriteAllText(source, "readonly-bytes");
        settings.ReadOnlyRoots = mount;
        settings.FillerLibraryRoot = mount;
        settings.InboxPath = Path.Combine(_dir, "_inbox");
        Directory.CreateDirectory(settings.InboxPath);

        var firstImport = FillerStagingScanner.ImportFromReadOnly(new[] { source }, settings, apply: true);
        Assert.True(firstImport.Copied >= 1);
        var copied = Path.Combine(settings.InboxPath, "spot.mp4");
        Assert.True(File.Exists(copied));
        var firstScan = FillerStagingScanner.Run(new[]
        {
            new FillerStagingClipInput { Path = copied, Probe = Good(copied, 30), MeanVolumeDb = -12 }
        }, settings, apply: true);
        Assert.False(File.Exists(copied));
        Assert.True(firstScan.Moved >= 1);

        var secondImport = FillerStagingScanner.ImportFromReadOnly(new[] { source }, settings, apply: true);
        Assert.Equal(0, secondImport.Copied);
        Assert.Equal("skip", secondImport.Items[0].Action);
        Assert.True(File.Exists(source));
        Assert.Equal("readonly-bytes", File.ReadAllText(source));
        Assert.False(File.Exists(Path.Combine(settings.InboxPath, "spot.mp4")));
        Assert.False(File.Exists(Path.Combine(settings.InboxPath, "spot.1.mp4")));
        var accepted = FillerStagingPaths.ResolveAcceptedRoot(settings);
        var review = FillerStagingPaths.ResolveReviewRoot(settings);
        var staged = new List<string>();
        if (Directory.Exists(settings.InboxPath))
        {
            staged.AddRange(Directory.GetFiles(settings.InboxPath, "spot*.mp4"));
        }
        if (Directory.Exists(accepted))
        {
            staged.AddRange(Directory.GetFiles(accepted, "spot*.mp4", SearchOption.AllDirectories));
        }
        if (Directory.Exists(review))
        {
            staged.AddRange(Directory.GetFiles(review, "spot*.mp4", SearchOption.AllDirectories));
        }
        Assert.Single(staged);
        Assert.Empty(Directory.GetFiles(mount, "*", SearchOption.AllDirectories).Where(f => !string.Equals(f, source, StringComparison.Ordinal)));
        Assert.False(File.Exists(Path.Combine(mount, FillerStagingImportLedger.FileName)));
    }

    [Fact]
    public void ReadOnlyDropFiles_SkipCatalogSubfolders()
    {
        var mount = Path.Combine(_dir, "fieldstation42");
        var catalog = Path.Combine(mount, "catalog", "commercials");
        Directory.CreateDirectory(catalog);
        Directory.CreateDirectory(Path.Combine(mount, "_inbox"));
        var top = Path.Combine(mount, "drop.mp4");
        var nested = Path.Combine(catalog, "already-filed.mp4");
        var inboxDrop = Path.Combine(mount, "_inbox", "new.mp4");
        File.WriteAllText(top, "top");
        File.WriteAllText(nested, "filed");
        File.WriteAllText(inboxDrop, "inbox");
        var settings = new FillerStagingSettings { ReadOnlyRoots = mount };
        var files = FillerStagingScanner.ListReadOnlyDropFiles(mount, settings);
        Assert.Contains(files, f => string.Equals(Path.GetFullPath(f), Path.GetFullPath(top), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(files, f => string.Equals(Path.GetFullPath(f), Path.GetFullPath(inboxDrop), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(files, f => string.Equals(Path.GetFullPath(f), Path.GetFullPath(nested), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CopyVerifyFailure_LeavesSource()
    {
        var settings = Settings(dryRun: false);
        var source = Path.Combine(settings.InboxPath, "spot.mp4");
        File.WriteAllText(source, "abc");
        var destDir = Path.Combine(_dir, "dest");
        Directory.CreateDirectory(destDir);
        var dest = Path.Combine(destDir, "spot.mp4");
        // Destination folder is made unwritable so the copy cannot complete.
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        try
        {
            File.SetUnixFileMode(destDir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }
        catch (PlatformNotSupportedException)
        {
            return;
        }
        try
        {
            var probe = Path.Combine(destDir, "still-writable");
            try
            {
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return;
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (IOException)
            {
            }
            var result = FillerStagingMover.Transfer(source, dest, settings, copyOnly: true);
            Assert.False(result.Success);
            Assert.True(File.Exists(source));
            Assert.Equal("abc", File.ReadAllText(source));
        }
        finally
        {
            File.SetUnixFileMode(destDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void Collision_GetsNumericSuffix()
    {
        var settings = Settings(dryRun: false);
        var accepted = Path.Combine(settings.FillerLibraryRoot, "_inbox-accepted");
        Directory.CreateDirectory(accepted);
        File.WriteAllText(Path.Combine(accepted, "spot.mp4"), "old");
        var source = Path.Combine(settings.InboxPath, "spot.mp4");
        File.WriteAllText(source, "new");
        var result = FillerStagingMover.Transfer(source, Path.Combine(accepted, "spot.mp4"), settings, copyOnly: false);
        Assert.True(result.Success);
        Assert.True(File.Exists(Path.Combine(accepted, "spot.mp4")));
        Assert.Equal("old", File.ReadAllText(Path.Combine(accepted, "spot.mp4")));
        Assert.True(File.Exists(Path.Combine(accepted, "spot.1.mp4")));
    }

    [Fact]
    public void UnsafePaths_AreRejected()
    {
        Assert.True(FillerStagingPaths.HasUnsafePathChars("../etc/passwd"));
        Assert.True(FillerStagingPaths.HasUnsafePathChars("foo\0bar"));
        string resolved;
        Assert.False(FillerStagingPaths.TryResolveSafeFile(_dir, Path.Combine(_dir, "..", "outside.mp4"), out resolved));
    }

    [Fact]
    public void SymlinkedParent_EscapingDropZone_IsRejected()
    {
        var inbox = Path.Combine(_dir, "_inbox");
        var outside = Path.Combine(_dir, "outside");
        Directory.CreateDirectory(inbox);
        Directory.CreateDirectory(outside);
        var escaped = Path.Combine(outside, "escape.mp4");
        File.WriteAllText(escaped, "escape");
        var link = Path.Combine(inbox, "linked");
        try
        {
            Directory.CreateSymbolicLink(link, outside);
        }
        catch (Exception)
        {
            return;
        }
        string resolved;
        Assert.False(FillerStagingPaths.TryResolveSafeFile(inbox, Path.Combine(link, "escape.mp4"), out resolved));
        var listed = FillerStagingScanner.ListVideoFiles(inbox);
        Assert.DoesNotContain(listed, f => (f ?? string.Empty).Replace('\\', '/').EndsWith("/escape.mp4", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileName(f), "escape.mp4", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DryRun_PerformsZeroProbeWrites()
    {
        var settings = Settings(dryRun: true);
        var clip = Path.Combine(settings.InboxPath, "spot.mp4");
        File.WriteAllText(clip, "clip-bytes");
        var mount = Path.Combine(_dir, "fieldstation42");
        Directory.CreateDirectory(mount);
        var source = Path.Combine(mount, "drop.mp4");
        File.WriteAllText(source, "readonly-bytes");
        settings.ReadOnlyRoots = mount;

        FillerStagingScanner.ImportFromReadOnly(new[] { source }, settings, apply: false);
        FillerStagingScanner.Run(new[]
        {
            new FillerStagingClipInput { Path = clip, Probe = Good(clip, 30), MeanVolumeDb = -12 }
        }, settings, apply: true);
        FillerStagingPaths.IsReadOnlyLocation(settings.InboxPath, settings, allowWriteProbe: false);
        FillerStagingPaths.ResolveReviewRoot(settings, allowWriteProbe: false);
        FillerStagingPaths.ResolveAcceptedRoot(settings, allowWriteProbe: false);

        var probes = Directory.GetFiles(_dir, ".wbrb-write-probe-*", SearchOption.AllDirectories);
        Assert.Empty(probes);
        Assert.True(File.Exists(clip));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public void BreakQuery_NeverSeesReviewPaths_WhenIndexSkipsThem()
    {
        var index = new InMemoryFillerIndex();
        var kept = new List<FillerClip>();
        foreach (var clip in new[]
        {
            new FillerClip { ItemId = "1", Name = "ok", FilePath = "/media/Filler/commercials/ok.mp4", Type = FillerClipType.Commercial, DurationSeconds = 30 },
            new FillerClip { ItemId = "2", Name = "review", FilePath = "/media/Filler/_review/too-long/long.mp4", Type = FillerClipType.Commercial, DurationSeconds = 30 },
            new FillerClip { ItemId = "3", Name = "inbox", FilePath = "/media/_inbox/new.mp4", Type = FillerClipType.Commercial, DurationSeconds = 30 },
            new FillerClip { ItemId = "4", Name = "long", FilePath = "/media/Filler/commercials/long.mp4", Type = FillerClipType.Commercial, DurationSeconds = 180 }
        })
        {
            if (FillerStagingPaths.ShouldIndexClip(clip.FilePath, clip.DurationSeconds, 120))
            {
                kept.Add(clip);
            }
        }
        index.ReplaceAll(kept);
        var plan = index.BuildBreak(new BreakRequest { Seconds = 60 });
        Assert.DoesNotContain(plan.Clips, c => (c.FilePath ?? string.Empty).Replace('\\', '/').Contains("/_review/"));
        Assert.DoesNotContain(plan.Clips, c => (c.FilePath ?? string.Empty).Replace('\\', '/').Contains("/_inbox"));
        Assert.DoesNotContain(index.All, c => c.DurationSeconds > 120);
        Assert.Contains(index.All, c => c.ItemId == "1");
    }

    [Fact]
    public void SilenceParser_ReadsMeanVolume()
    {
        Assert.Equal(-91.0, FillerStagingSilence.ParseMeanVolumeDb("[Parsed_volumedetect_0 @ 0x0] mean_volume: -91.0 dB"));
        Assert.True(FillerStagingSilence.IsSilent(true, -50, -50));
        Assert.False(FillerStagingSilence.IsSilent(true, -49.9, -50));
        Assert.True(FillerStagingSilence.IsSilent(false, null, -50));
    }

    [Fact]
    public void PluginConfigUi_ExposesStagingSettings()
    {
        var root = FindRoot();
        foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
        {
            var html = File.ReadAllText(Path.Combine(root, "src", host, "Configuration", "configPage.html"));
            var js = File.ReadAllText(Path.Combine(root, "src", host, "Configuration", "configPage.js"));
            var config = File.ReadAllText(Path.Combine(root, "src", host, "PluginConfiguration.cs"));
            Assert.Contains("txtMaxClipSeconds", html);
            Assert.Contains("chkFillerStagingAllowCopyFromReadOnly", html);
            Assert.Contains("FillerStagingAllowCopyFromReadOnly", js);
            Assert.Contains("MaxClipSeconds", config);
            Assert.Contains("FillerStagingDryRun", config);
        }
        var jellyfin = File.ReadAllText(Path.Combine(root, "src", "RightBack.Jellyfin", "Api", "RightBackController.cs"));
        Assert.Contains("/RightBack/Filler/Staging/Preview", jellyfin);
        Assert.Contains("/RightBack/Filler/Staging/Scan", jellyfin);
        Assert.Contains("/RightBack/Filler/Staging/Apply", jellyfin);
        var convert = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Encoding", "EmbyFillerConverter.cs"));
        Assert.Contains("IsExcludedFromIndex", convert);
        Assert.False(File.Exists(Path.Combine(root, "src", "RightBack.Jellyfin", "Encoding", "JellyfinFillerConverter.cs")));
    }

    [Fact]
    public void Docs_CoverBothReadOnlyPolicies()
    {
        var root = FindRoot();
        var doc = File.ReadAllText(Path.Combine(root, "docs", "FILLER-STAGING.md"));
        Assert.Contains("MaxClipSeconds", doc);
        Assert.Contains("FillerStagingAllowCopyFromReadOnly", doc);
        Assert.Contains("report-only", doc);
        Assert.Contains("copy-only", doc);
        Assert.Contains("_inbox-accepted", doc);
        Assert.Contains("SilenceNoiseDb", doc);
        Assert.Contains("Always preview-only", doc);
        Assert.Contains("ScanLock", doc);
        Assert.Contains("convert lock applies to Emby only", doc);
        var getting = File.ReadAllText(Path.Combine(root, "docs", "GETTING-STARTED.md"));
        Assert.Contains("FILLER-STAGING.md", getting);
        var embyScan = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "FillerStagingService.cs"));
        var jellyfinScan = File.ReadAllText(Path.Combine(root, "src", "RightBack.Jellyfin", "Api", "FillerStagingService.cs"));
        Assert.Contains("Always preview-only", embyScan);
        Assert.Contains("Always preview-only", jellyfinScan);
        Assert.Contains("apply: false", embyScan);
        Assert.Contains("apply: false", jellyfinScan);
        Assert.DoesNotContain("ConvertLock", jellyfinScan);
        Assert.Contains("ConvertLock", embyScan);
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
