using System.Diagnostics;
using System.Text;
using RightBack.Core.LiveTv;
using RightBack.Core.Weather;

namespace RightBack.Core.Tests;

/// <summary>Bundled drawtext font for hosts without system fonts (minimal Docker images).</summary>
[Collection("DrawtextFontProvider")]
public class BundledDrawtextFontTests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-font-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void EmbeddedFont_Exists_AndIsValidTrueType()
    {
        var bytes = DrawtextFontProvider.ReadEmbeddedFont();
        Assert.NotNull(bytes);
        Assert.True(bytes!.Length > 50_000, "font too small: " + bytes.Length);
        // TrueType sfnt version 0x00010000.
        Assert.Equal(new byte[] { 0x00, 0x01, 0x00, 0x00 }, bytes.Take(4).ToArray());
        var tables = System.Text.Encoding.ASCII.GetString(bytes);
        Assert.Contains("glyf", tables.Substring(0, Math.Min(tables.Length, 4096)));
        Assert.Contains("head", tables.Substring(0, Math.Min(tables.Length, 4096)));
        Assert.EndsWith("LiberationSans-Regular.ttf", DrawtextFontProvider.FontResourceName);
    }

    [Fact]
    public void EmbeddedFont_MatchesSourceFile_AndLicenseIsBundled()
    {
        var root = RepoRoot();
        var source = File.ReadAllBytes(Path.Combine(root, "src", "RightBack.Core", "Fonts", "LiberationSans-Regular.ttf"));
        Assert.Equal(source, DrawtextFontProvider.ReadEmbeddedFont());
        var license = File.ReadAllText(Path.Combine(root, "src", "RightBack.Core", "Fonts", "LiberationSans-LICENSE.txt"));
        Assert.Contains("SIL OPEN FONT LICENSE Version 1.1", license);
        Assert.Contains("Liberation", license);
    }

    [Fact]
    public void EmbyProject_EmbedsTheSameFontResource()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot(), "src", "RightBack.Emby", "RightBack.Emby.csproj"));
        Assert.Contains("LogicalName=\"" + DrawtextFontProvider.FontResourceName + "\"", csproj);
    }

    [Fact]
    public void Extraction_IsIdempotent_AndWritesCompleteFile()
    {
        var dir = TempDir();
        try
        {
            var first = DrawtextFontProvider.TryGetFontFilePath(dir);
            Assert.NotNull(first);
            Assert.True(File.Exists(first));
            Assert.StartsWith(Path.Combine(dir, DrawtextFontProvider.FontFolderName), first);
            Assert.Equal(DrawtextFontProvider.ReadEmbeddedFont(), File.ReadAllBytes(first!));
            var stamp = File.GetLastWriteTimeUtc(first!);

            var second = DrawtextFontProvider.TryGetFontFilePath(dir);
            Assert.Equal(first, second);
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(second!));
            Assert.Single(Directory.GetFiles(Path.Combine(dir, DrawtextFontProvider.FontFolderName)));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Extraction_RewritesTruncatedFile()
    {
        var dir = TempDir();
        try
        {
            var path = DrawtextFontProvider.TryGetFontFilePath(dir)!;
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            var again = DrawtextFontProvider.TryGetFontFilePath(dir);
            Assert.Equal(path, again);
            Assert.Equal(DrawtextFontProvider.ReadEmbeddedFont()!.Length, new FileInfo(again!).Length);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Extraction_IsSafeUnderConcurrency()
    {
        var dir = TempDir();
        try
        {
            var results = new string?[32];
            Parallel.For(0, results.Length, i =>
            {
                results[i] = DrawtextFontProvider.TryGetFontFilePath(dir);
                if (results[i] != null)
                {
                    Assert.Equal(DrawtextFontProvider.ReadEmbeddedFont()!.Length, new FileInfo(results[i]!).Length);
                }
            });
            Assert.All(results, r => Assert.NotNull(r));
            Assert.Single(results.Distinct());
            Assert.DoesNotContain(Directory.GetFiles(Path.Combine(dir, DrawtextFontProvider.FontFolderName)), f => f.EndsWith(".tmp"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Extraction_FallsBackToTemp_WhenPreferredDirectoryIsUnusable()
    {
        var dir = TempDir();
        try
        {
            // A file where the directory should be makes directory creation fail.
            var blocker = Path.Combine(dir, "not-a-dir");
            File.WriteAllText(blocker, "x");
            var path = DrawtextFontProvider.TryGetFontFilePath(blocker);
            Assert.NotNull(path);
            Assert.True(File.Exists(path));
            Assert.StartsWith(Path.Combine(Path.GetTempPath(), DrawtextFontProvider.FontFolderName), path);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void DefaultExtraction_UsesPreferredDirectory()
    {
        var dir = TempDir();
        var previous = DrawtextFontProvider.PreferredDirectory;
        try
        {
            DrawtextFontProvider.PreferredDirectory = dir;
            var path = DrawtextFontProvider.TryGetFontFilePath();
            Assert.NotNull(path);
            Assert.StartsWith(Path.Combine(dir, DrawtextFontProvider.FontFolderName), path);
        }
        finally
        {
            DrawtextFontProvider.PreferredDirectory = previous;
            DrawtextFontProvider.TryGetFontFilePath();
            Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData("/config/plugins/rightback-fonts/LiberationSans-Regular-abc.ttf", "/config/plugins/rightback-fonts/LiberationSans-Regular-abc.ttf")]
    [InlineData("/tmp/rightback fonts/f.ttf", "/tmp/rightback fonts/f.ttf")]
    [InlineData("/data/co:lon/f.ttf", "/data/co\\:lon/f.ttf")]
    [InlineData(@"C:\Users\me\AppData\Roaming\Emby-Server\plugins\rightback-fonts\f.ttf", "C\\:/Users/me/AppData/Roaming/Emby-Server/plugins/rightback-fonts/f.ttf")]
    [InlineData(@"D:\it's here\f.ttf", "D\\:/it'\\\\\\''s here/f.ttf")]
    public void EscapeFontFilePath_HandlesLinuxAndWindowsPaths(string input, string expected)
    {
        Assert.Equal(expected, DrawtextFontProvider.EscapeFontFilePath(input));
    }

    [Fact]
    public void BuildFontFileOption_IsEmpty_WhenNoFont()
    {
        Assert.Equal(string.Empty, DrawtextFontProvider.BuildFontFileOption(null));
        Assert.Equal(string.Empty, DrawtextFontProvider.BuildFontFileOption("  "));
        Assert.Equal("fontfile='/x/y.ttf':", DrawtextFontProvider.BuildFontFileOption("/x/y.ttf"));
    }

    [Fact]
    public void WeatherAndTvGuide_IncludeBundledFontFile_ByDefault()
    {
        var font = DrawtextFontProvider.TryGetFontFilePath();
        Assert.NotNull(font);
        var opt = DrawtextFontProvider.BuildFontFileOption(font);
        Assert.StartsWith("fontfile='", opt);

        var now = new DateTime(2026, 12, 26, 20, 0, 0);
        foreach (var profile in new[] { LiveTvStreamProfile.Default, LiveTvStreamProfile.CrtNtsc, LiveTvStreamProfile.LowPower, LiveTvStreamProfile.HdCrt })
        {
            var weather = WeatherSlideRenderer.BuildWeatherStreamArguments(null, now, 10, 0, profile);
            var guide = TvGuideChannelBuilder.BuildFfmpegArguments(Array.Empty<TvGuideListingRow>(), now, 10, 0, profile);
            AssertDrawtextUsesFont(weather, opt);
            AssertDrawtextUsesFont(guide, opt);
        }
    }

    [Fact]
    public void WeatherAndTvGuide_HonorExplicitFontFile()
    {
        var now = new DateTime(2026, 12, 26, 20, 0, 0);
        var weather = WeatherSlideRenderer.BuildWeatherStreamArguments(null, now, 10, 0, LiveTvStreamProfile.Default, null, @"C:\fonts\custom.ttf");
        var guide = TvGuideChannelBuilder.BuildFfmpegArguments(null, now, 10, 0, LiveTvStreamProfile.Default, null, @"C:\fonts\custom.ttf");
        AssertDrawtextUsesFont(weather, "fontfile='C\\:/fonts/custom.ttf':");
        AssertDrawtextUsesFont(guide, "fontfile='C\\:/fonts/custom.ttf':");
    }

    [Fact]
    public void HostScheduleSources_DoNotBypassTheBundledFont()
    {
        var root = RepoRoot();
        foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
        {
            var plugin = File.ReadAllText(Path.Combine(root, "src", host, "Plugin.cs"));
            Assert.Contains("DrawtextFontProvider.PreferredDirectory = DataFolderPath;", plugin);
        }
    }

    [Fact]
    public void ExtractedFont_RendersWithFfmpegDrawtext_WhenAvailable()
    {
        var ffmpeg = FindOnPath("ffmpeg");
        if (ffmpeg == null)
        {
            return;
        }
        var font = DrawtextFontProvider.TryGetFontFilePath();
        Assert.NotNull(font);
        var args = WeatherSlideRenderer.BuildWeatherStreamArguments(null, new DateTime(2026, 12, 26, 20, 0, 0), 1);
        // Strip the leading program-independent args: the builder returns arguments only.
        var psi = new ProcessStartInfo(ffmpeg, "-hide_banner -loglevel error " + args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var proc = Process.Start(psi)!;
        var stdout = new MemoryStream();
        var errText = string.Empty;
        var errThread = new Thread(() => errText = proc.StandardError.ReadToEnd());
        errThread.Start();
        proc.StandardOutput.BaseStream.CopyTo(stdout);
        Assert.True(proc.WaitForExit(60_000), "ffmpeg timed out");
        errThread.Join();
        if (errText.Contains("No such filter: 'drawtext'", StringComparison.Ordinal))
        {
            // Some FFmpeg builds (for example the self-hosted macOS runner) lack libfreetype/drawtext.
            return;
        }
        Assert.True(proc.ExitCode == 0, errText);
        Assert.True(stdout.Length > 0, "weather stream was empty: " + errText);
        Assert.DoesNotContain("Cannot find a valid font", errText);
    }

    private static void AssertDrawtextUsesFont(string args, string opt)
    {
        var count = 0;
        var idx = 0;
        while ((idx = args.IndexOf("drawtext=", idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            Assert.StartsWith("drawtext=" + opt, args.Substring(idx));
            idx += "drawtext=".Length;
        }
        Assert.True(count > 0, "no drawtext filters in: " + args);
    }

    private static string? FindOnPath(string name)
    {
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator);
        foreach (var p in paths)
        {
            var candidate = Path.Combine(p, name);
            if (File.Exists(candidate)) return candidate;
            if (OperatingSystem.IsWindows() && File.Exists(candidate + ".exe")) return candidate + ".exe";
        }
        return null;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
