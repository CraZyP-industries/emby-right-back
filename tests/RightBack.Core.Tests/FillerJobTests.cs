using System.Diagnostics;
using System.Text.RegularExpressions;
using RightBack.Core.Filler;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

/// <summary>Overnight filler checks: Periscope Film card, show promo tagging, stored loudness.</summary>
public sealed class FillerJobTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("wbrb-jobs").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static string Repo(params string[] parts) => Path.Combine(new[] { V160LiveStateTests.FindRepoRoot() }.Concat(parts).ToArray());

    private string NewFile(string name, string text = "x")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    // ---- Ledger ----

    [Fact]
    public void Ledger_LooksAtAFileOnce_AndAgainWhenTheFileOrTheRulesChange()
    {
        var clip = NewFile("a.mp4");
        var store = Path.Combine(_dir, "data", "ledger.json");
        var ledger = FillerJobLedger.Load(store);
        var signature = FillerJobLedger.SignatureOf(clip);
        Assert.True(ledger.NeedsLook(clip, signature, "1"));
        ledger.Set(new FillerJobRecord { Path = clip, Signature = signature, Rules = "1", Outcome = FillerJobOutcome.Nothing });
        ledger.Save(store);
        ledger.Save(store);

        var again = FillerJobLedger.Load(store);
        Assert.False(again.NeedsLook(clip, FillerJobLedger.SignatureOf(clip), "1"));
        Assert.True(again.NeedsLook(clip, FillerJobLedger.SignatureOf(clip), "2"));
        File.WriteAllText(clip, "changed");
        Assert.True(again.NeedsLook(clip, FillerJobLedger.SignatureOf(clip), "1"));
    }

    [Fact]
    public void Ledger_GivesUpOnAFileAfterThreeFailures()
    {
        var ledger = new FillerJobLedger();
        for (int i = 0; i < FillerJobLedger.MaxAttempts; i++)
        {
            Assert.True(ledger.NeedsLook("/a", "s", "1"));
            ledger.Set(new FillerJobRecord { Path = "/a", Signature = "s", Rules = "1", Outcome = FillerJobOutcome.Failed });
        }
        Assert.False(ledger.NeedsLook("/a", "s", "1"));
        Assert.True(ledger.NeedsLook("/a", "s2", "1"));
    }

    [Theory]
    [InlineData(1, 7, 23, 7)]
    [InlineData(8, 7, 24, 7)]
    [InlineData(23, 7, 24, 7)]
    [InlineData(7, 7, 24, 7)]
    public void StopTime_IsTheNextStopHour(int startHour, int stopHour, int day, int hour)
    {
        Assert.Equal(new DateTime(2026, 12, day, hour, 0, 0), FillerJobLedger.StopTime(new DateTime(2026, 12, 23, startHour, 0, 0), stopHour));
    }

    // ---- Stored loudness ----

    [Fact]
    public void StoredLoudness_IsUsedOnlyWhenItFitsTheAiring()
    {
        var clip = NewFile("loud.mp4");
        var ledger = new FillerJobLedger();
        LoudnessMeasurement? Ask(double start, double seconds, SegmentKind kind = SegmentKind.Filler) => ledger.LoudnessFor(new LoudnessWindow(clip, start, seconds, kind));
        Assert.Null(Ask(0, 30));
        ledger.Set(new FillerJobRecord { Path = clip, Signature = FillerJobLedger.SignatureOf(clip), Outcome = FillerJobOutcome.Measured, Lufs = -12.5, PeakDb = -1, MeasuredSeconds = 30 });
        Assert.Equal(-12.5, Ask(0, 30)!.Lufs);
        Assert.Equal(-1, Ask(0, 16)!.PeakDb);
        Assert.Null(Ask(0, 10));
        Assert.Null(Ask(5, 25));
        Assert.Null(Ask(0, 30, SegmentKind.Content));
        File.WriteAllText(clip, "another file");
        Assert.Null(Ask(0, 30));
    }

    [Fact]
    public void StoredLoudness_KeepsTheJumpCap_NotOneLevel()
    {
        var clip = NewFile("ad.mp4");
        var ledger = new FillerJobLedger();
        FillerLevel Plan(double lufs)
        {
            ledger.Set(new FillerJobRecord { Path = clip, Signature = FillerJobLedger.SignatureOf(clip), Outcome = FillerJobOutcome.Measured, Lufs = lufs, PeakDb = -3 });
            return FillerLevelPlanner.Plan(new FillerLoudnessSettings { FillerVolumeDb = 0 }, ledger.LoudnessFor(new LoudnessWindow(clip, 0, 30, SegmentKind.Filler)),
                new LoudnessMeasurement { Lufs = -24, PeakDb = -5 }, null);
        }
        Assert.Equal(0, Plan(-20).GainDb);
        Assert.Equal(-18, Plan(-8).OutputLufs);
    }

    // ---- Card detector ----

    private static bool HasFfmpeg()
    {
        try
        {
            Ffmpeg("-version");
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static void Ffmpeg(string args)
    {
        using var p = Process.Start(new ProcessStartInfo { FileName = "ffmpeg", Arguments = args, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true })!;
        var err = p.StandardError.ReadToEndAsync();
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, err.Result);
    }

    private bool Look(string clip, bool fromEnd)
    {
        var raw = Path.Combine(_dir, "out.gray");
        Ffmpeg(PeriscopeCardDetector.BuildArguments(clip, fromEnd, raw));
        return PeriscopeCardDetector.ContainsCard(File.ReadAllBytes(raw));
    }

    [Theory]
    [InlineData("testsrc=s=640x480")]
    [InlineData("smptebars=s=640x480")]
    [InlineData("color=c=white:s=640x480")]
    [InlineData("color=c=black:s=640x480")]
    [InlineData("mandelbrot=s=640x480")]
    [InlineData("color=c=0xd0d0c8:s=640x480,drawbox=x=60:y=180:w=520:h=60:c=teal:t=fill,drawbox=x=140:y=280:w=360:h=20:c=black:t=fill,drawbox=x=180:y=320:w=280:h=20:c=black:t=fill")]
    public void OtherPictures_AreNotTheCard(string source)
    {
        if (!HasFfmpeg()) return;
        var clip = Path.Combine(_dir, "other.mp4");
        Ffmpeg("-y -f lavfi -i \"" + source + "\" -t 4 -r 24 -pix_fmt yuv420p -c:v libx264 -preset ultrafast \"" + clip + "\"");
        Assert.False(Look(clip, false));
        Assert.False(Look(clip, true));
    }

    [Fact]
    public void UnrelatedClip_IsNotTheCardAtStartOrEnd()
    {
        if (!HasFfmpeg()) return;
        const string encode = " -r 24 -pix_fmt yuv420p -c:v libx264 -preset ultrafast ";
        var clip = Path.Combine(_dir, "clip.mp4");
        Ffmpeg("-y -f lavfi -i testsrc2=s=640x480:r=24:d=8" + encode + "\"" + clip + "\"");
        Assert.False(Look(clip, false));
        Assert.False(Look(clip, true));
    }

    [Fact]
    public void Card_MustStayForMoreThanOneFrame()
    {
        const int w = PeriscopeCardDetector.FrameWidth, h = PeriscopeCardDetector.FrameHeight;
        var gray = Enumerable.Repeat((byte)120, w * h).ToArray();
        var noise = new byte[w * h];
        new Random(11).NextBytes(noise);
        Assert.True(PeriscopeCardDetector.Score(gray, 0, w, h) < PeriscopeCardDetector.MatchScore);
        Assert.True(PeriscopeCardDetector.Score(noise, 0, w, h) < PeriscopeCardDetector.MatchScore);
        Assert.False(PeriscopeCardDetector.ContainsCard(gray.Concat(noise).Concat(gray).Concat(noise).ToArray()));
        Assert.False(PeriscopeCardDetector.ContainsCard(gray.Concat(gray).ToArray()));
        Assert.False(PeriscopeCardDetector.ContainsCard(Array.Empty<byte>()));
        Assert.False(PeriscopeCardDetector.ContainsCard(gray));
    }

    [Fact]
    public void CardPictures_AreNotEmbeddedOrStoredInTheRepo()
    {
        Assert.False(Directory.Exists(Repo("src", "RightBack.Core", "Filler", "Cards")));
        foreach (var project in new[] { "RightBack.Core", "RightBack.Emby" })
        {
            var text = File.ReadAllText(Repo("src", project, project + ".csproj"));
            Assert.DoesNotContain("Filler\\Cards", text);
            Assert.DoesNotContain("Filler/Cards", text);
            Assert.DoesNotContain(".pgm", text);
        }
        foreach (var name in typeof(PeriscopeCardDetector).Assembly.GetManifestResourceNames())
        {
            Assert.DoesNotContain(".pgm", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Cards", name, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---- Promo detector ----

    private static readonly KnownTitles Library = new(new[]
    {
        "Friends", "Lost", "Home", "News", "Full House", "Family Matters", "The Shining", "Jaws", "Barbie", "Transformers", "Trailer Park Boys", "Saturday Night Live",
        "Battlestar Galactica (1978)", "Battlestar Galactica (2003)", "Doctor Who (2005)", "Kate & Allie", "Star Wars", "Halloween"
    });

    private static string? Detect(string name, string? overview = null, bool promoFolder = false, double seconds = 30, params string[] tags) =>
        ShowPromoDetector.Detect(new ShowPromoCandidate { Path = "/other library/" + name + ".mkv", Name = name, Overview = overview, InPromoFolder = promoFolder, DurationSeconds = seconds, Tags = tags }, Library, out _);

    [Theory]
    [InlineData("Friends Promo 1996", "Friends")]
    [InlineData("friends_promo_nbc_1994", "Friends")]
    [InlineData("Lost - Season Premiere Promo (ABC, 2005)", "Lost")]
    [InlineData("Jaws.1975.Trailer.1080p", "Jaws")]
    [InlineData("The Shining - Original Theatrical Trailer (1980) HD", "The Shining")]
    [InlineData("Kate and Allie promo", "Kate & Allie")]
    [InlineData("Doctor Who Trailer", "Doctor Who (2005)")]
    [InlineData("Battlestar Galactica (1978) Promo", "Battlestar Galactica (1978)")]
    [InlineData("Trailer Park Boys Promo", "Trailer Park Boys")]
    [InlineData("Saturday Night Live Promo (Halloween)", "Saturday Night Live")]
    [InlineData("Blade Runner Movie Trailer", "Blade Runner")]
    [InlineData("Twilight Zone promo (S5E06 Living Doll)", "The Twilight Zone")]
    public void Promo_ForOneProgram_IsFoundByName(string name, string title)
    {
        Assert.Equal(ShowPromoCatalog.Normalize(title), ShowPromoCatalog.Normalize(Detect(name)));
    }

    [Theory]
    [InlineData("Friends")]
    [InlineData("Battlestar Galactica Promo")]
    [InlineData("Full House Promo - Family Matters Promo")]
    [InlineData("TGIF Lineup Promo Full House Family Matters")]
    [InlineData("1995 Friends promos")]
    [InlineData("NBC Monday Night at the Movies Promo")]
    [InlineData("WNBC News 4 Promo")]
    [InlineData("Home Depot Promo")]
    [InlineData("Barbie Dream House Commercial 1988")]
    [InlineData("Transformers Burger King Promo")]
    [InlineData("McDonald's Batman Returns Movie Promo")]
    [InlineData("Halloween Promo (FOX, 1995)")]
    [InlineData("Pepsi Promo 1992")]
    [InlineData("WCBS Station ID 1984")]
    [InlineData("U-Haul Trailer Commercial")]
    public void CompilationsAdsAndUnclearNames_AreNotTagged(string name)
    {
        Assert.Null(Detect(name));
    }

    [Fact]
    public void Promo_IsFoundByOverviewFolderAndTag_ButNotInALongReel()
    {
        Assert.Null(Detect("clip 17"));
        Assert.Equal("Friends", Detect("clip 17", "A 30 second promo for the NBC sitcom Friends, aired 1996."));
        Assert.Null(Detect("clip 21", "Promo for Star Wars toys"));
        Assert.Equal("Full House", Detect("Full House 2", promoFolder: true));
        Assert.Equal("Full House", Detect("Full House 2", tags: "Promo"));
        Assert.Null(Detect("Friends Promo", seconds: 600));
    }

    [Theory]
    [InlineData("promo-for:Friends", true)]
    [InlineData("Promo-For = Friends", true)]
    [InlineData("promo-for", true)]
    [InlineData("promo-forever", false)]
    [InlineData("promo", false)]
    public void AnyPromoTag_CountsAsSetByTheUser(string tag, bool expected)
    {
        Assert.Equal(expected, ShowPromoCatalog.IsPromoTag(tag));
    }

    // ---- Settings ----

    [Theory]
    [InlineData("chkEnableFillerCardCheck", "EnableFillerCardCheck")]
    [InlineData("chkEnableFillerPromoTagging", "EnableFillerPromoTagging")]
    [InlineData("chkEnableFillerLoudnessScan", "EnableFillerLoudnessScan")]
    [InlineData("txtFillerJobsMaxClipsPerNight", "FillerJobsMaxClipsPerNight")]
    [InlineData("txtFillerJobsPauseSeconds", "FillerJobsPauseSeconds")]
    [InlineData("txtFillerJobsHour", "FillerJobsHour")]
    [InlineData("txtFillerJobsStopHour", "FillerJobsStopHour")]
    public void Settings_AreOnThePageAndInTheConfiguration_AndOffByDefault(string elementId, string property)
    {
        Assert.Contains("id=\"" + elementId + "\"", File.ReadAllText(Repo("src", "RightBack.Emby", "Configuration", "configPage.html")));
        var js = File.ReadAllText(Repo("src", "RightBack.Emby", "Configuration", "configPage.js"));
        Assert.Equal(2, Regex.Matches(js, "#" + elementId + "'").Count);
        Assert.Contains("config." + property + " =", js);
        var config = File.ReadAllText(Repo("src", "RightBack.Emby", "PluginConfiguration.cs"));
        Assert.Matches(elementId.StartsWith("chk") ? "public bool " + property + @" \{ get; set; \} = false;" : "public int " + property + @"\b", config);
    }
}
