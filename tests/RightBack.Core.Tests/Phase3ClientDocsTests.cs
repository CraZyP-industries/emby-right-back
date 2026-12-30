using System.Text.Json;
using System.Text.RegularExpressions;

namespace RightBack.Core.Tests;

public class Phase3ClientDocsTests
{
    private static readonly Regex MarkdownLink = new(@"\[[^\]]*\]\(([^)]+)\)", RegexOptions.Compiled);

    private static string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { TestRepo.Root }.Concat(parts).ToArray()));

    private static IEnumerable<string> MarkdownFiles()
    {
        yield return Path.Combine(TestRepo.Root, "README.md");
        yield return Path.Combine(TestRepo.Root, "CHANGELOG.md");
        foreach (var file in Directory.GetFiles(Path.Combine(TestRepo.Root, "docs"), "*.md", SearchOption.AllDirectories))
        {
            yield return file;
        }
    }

    [Fact]
    public void ClientGuide_DocumentsBestEffortArgosy_DefaultHls_AndLowPower()
    {
        var doc = Read("docs", "ARGOSY-AND-NOSTALGEX.md");
        Assert.Contains("best-effort", doc);
        Assert.Contains("AYN Thor Max", doc);
        Assert.Contains("Jellyfin Android TV", doc);
        Assert.Contains("stock Jellyfin app", doc);
        Assert.Contains("default HLS", doc);
        Assert.Contains("?profile=low-power", doc);
        Assert.Contains("/RightBack/LiveTv/hls/{channelId}/live.m3u8", doc);
        Assert.Contains("API-based", doc);
        Assert.Contains("does not ship Nostalgex code", doc);
        Assert.Contains("/Filler/Break?Seconds=90&Channel=nbc&Decade=1980", doc);
        Assert.Contains("Commercial skip = None", doc);
        Assert.Contains("examples/filler-break.example.json", doc);
        Assert.Contains("examples/capabilities-jellyfin.example.json", doc);
    }

    [Fact]
    public void UserFacingDocs_KeepCommercialSkipNone()
    {
        foreach (var relative in new[]
        {
            "README.md",
            "CHANGELOG.md",
            Path.Combine("docs", "README.md"),
            Path.Combine("docs", "GETTING-STARTED.md"),
            Path.Combine("docs", "JELLYFIN-V2.md"),
            Path.Combine("docs", "THIRD-PARTY-CLIENTS.md"),
            Path.Combine("docs", "ARGOSY-AND-NOSTALGEX.md"),
            Path.Combine("docs", "LIVE-TV-AND-CHANNELS.md")
        })
        {
            var text = File.ReadAllText(Path.Combine(TestRepo.Root, relative));
            Assert.Contains("Commercial skip", text);
            Assert.Contains("None", text);
            Assert.DoesNotContain("Commercial skip = Skip", text);
            Assert.DoesNotContain("Commercial skip=Skip", text);
        }

        var jellyfin = Read("docs", "JELLYFIN-V2.md");
        Assert.Contains("1 ms", jellyfin);
        Assert.Contains("Commercial skip = None", jellyfin);
        Assert.Contains("show footage", jellyfin);
        Assert.DoesNotContain("180 s", jellyfin);
        var gettingStarted = Read("docs", "GETTING-STARTED.md");
        Assert.Contains("Commercial skip = None", gettingStarted);
        var liveTv = Read("docs", "LIVE-TV-AND-CHANNELS.md");
        Assert.Contains("AYN Thor Max", liveTv);
        Assert.Contains("low-power", liveTv);
    }

    [Fact]
    public void RelativeMarkdownLinks_ResolveToExistingFiles()
    {
        var missing = new List<string>();
        foreach (var file in MarkdownFiles())
        {
            var dir = Path.GetDirectoryName(file)!;
            var text = File.ReadAllText(file);
            foreach (Match match in MarkdownLink.Matches(text))
            {
                var target = match.Groups[1].Value.Trim();
                if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    || target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                    || target.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                var path = target.Split('#')[0].Split('?')[0];
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                var resolved = Path.GetFullPath(Path.Combine(dir, path));
                if (!File.Exists(resolved) && !Directory.Exists(resolved))
                {
                    missing.Add(Path.GetRelativePath(TestRepo.Root, file) + " -> " + target);
                }
            }
        }

        Assert.True(missing.Count == 0, "Broken documentation links:" + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    [Fact]
    public void ExampleJson_Parses_AndMatchesTheFillerAndCapabilitiesContract()
    {
        using var breakDoc = JsonDocument.Parse(Read("docs", "examples", "filler-break.example.json"));
        var br = breakDoc.RootElement;
        Assert.Equal(90, br.GetProperty("RequestedSeconds").GetInt32());
        Assert.False(br.GetProperty("IsStub").GetBoolean());
        var itemIds = br.GetProperty("ItemIds").EnumerateArray().Select(x => x.GetString()).ToArray();
        var clips = br.GetProperty("Clips").EnumerateArray().ToArray();
        Assert.Equal(itemIds.Length, clips.Length);
        Assert.True(itemIds.Length >= 1);
        for (var i = 0; i < clips.Length; i++)
        {
            Assert.Equal(itemIds[i], clips[i].GetProperty("ItemId").GetString());
            Assert.True(clips[i].GetProperty("DurationSeconds").GetDouble() > 0);
            Assert.False(string.IsNullOrWhiteSpace(clips[i].GetProperty("Name").GetString()));
        }

        using var clipsDoc = JsonDocument.Parse(Read("docs", "examples", "filler-clips.example.json"));
        var listing = clipsDoc.RootElement;
        Assert.Equal(listing.GetProperty("Clips").GetArrayLength(), listing.GetProperty("Count").GetInt32());
        Assert.Equal("Filler", listing.GetProperty("LibraryName").GetString());

        using var capsDoc = JsonDocument.Parse(Read("docs", "examples", "capabilities-jellyfin.example.json"));
        var caps = capsDoc.RootElement;
        Assert.Equal("7c2e9b14-6a58-4d3f-9e71-2b8c0f4a6d15", caps.GetProperty("PluginId").GetString());
        Assert.False(caps.GetProperty("Features").GetProperty("FillerFormatConvert").GetBoolean());
        Assert.False(caps.GetProperty("Features").GetProperty("FillerFormatAudit").GetBoolean());
        Assert.Equal(JsonValueKind.Null, caps.GetProperty("Endpoints").GetProperty("FillerConvert").ValueKind);
        var profiles = caps.GetProperty("StreamProfiles").EnumerateArray().Select(x => x.GetString()).ToArray();
        Assert.Contains("default", profiles);
        Assert.Contains("low-power", profiles);
        Assert.Equal("offAirLook", caps.GetProperty("OffAirLookQuery").GetString());
        Assert.Contains("listings-blue", caps.GetProperty("OffAirLookKeys").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal("/Filler/Break", caps.GetProperty("Endpoints").GetProperty("FillerBreak").GetString());
    }

    [Fact]
    public void Repo_DoesNotVendorNostalgexSources()
    {
        var hits = new List<string>();
        foreach (var root in new[] { "src", "tests", "tools", "scripts" })
        {
            var dir = Path.Combine(TestRepo.Root, root);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var path in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(TestRepo.Root, path);
                if (relative.IndexOf("Nostalgex", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    hits.Add(relative);
                }
            }
        }

        Assert.True(hits.Count == 0, "Unexpected Nostalgex paths: " + string.Join(", ", hits));
    }
}
