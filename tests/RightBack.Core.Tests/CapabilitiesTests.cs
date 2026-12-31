using System.Reflection;
using System.Text.Json;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class CapabilitiesTests
{
    [Fact]
    public void Build_SetsFixedFieldsAndEndpoints()
    {
        var c = CapabilitiesBuilder.Build("1.0.0.0", false, 42);
        Assert.Equal("We'll Be Right Back", c.PluginName);
        Assert.Equal("b7d484d4-4e2a-45b2-af81-be8376a07cee", c.PluginId);
        Assert.Equal("1.0.0.0", c.PluginVersion);
        Assert.Equal(1, c.ApiVersion);
        Assert.Equal("WBRB Break", c.ChapterPrefix);
        Assert.Equal(42, c.FillerClipCount);

        Assert.True(c.Features.BreakChapters);
        Assert.True(c.Features.FillerIndex);
        Assert.True(c.Features.FillerBreak);
        Assert.True(c.Features.Lineup);
        Assert.True(c.Features.FieldStation42Export);
        Assert.True(c.Features.FillerFormatAudit);
        Assert.True(c.Features.FillerFormatConvert);
        Assert.True(c.Features.LiveTvStreamProfiles);
        Assert.Equal(new[] { "default", "crt", "hd-crt", "low-power" }, c.StreamProfiles);
        Assert.Equal("offAirLook", c.OffAirLookQuery);
        Assert.Equal(RightBack.Core.LiveTv.OffAirLookCatalog.LookKeys, c.OffAirLookKeys);

        Assert.Equal("/RightBack/Capabilities", c.Endpoints.Capabilities);
        Assert.Equal("/Filler/Clips", c.Endpoints.FillerClips);
        Assert.Equal("/Filler/Break", c.Endpoints.FillerBreak);
        Assert.Equal("/RightBack/Lineup", c.Endpoints.Lineup);
        Assert.Equal("/RightBack/Export/FieldStation42", c.Endpoints.FieldStation42Export);
        Assert.Equal("/RightBack/Filler/Audit", c.Endpoints.FillerAudit);
        Assert.Equal("/RightBack/Filler/Convert", c.Endpoints.FillerConvert);
        Assert.True(c.Features.FillerStaging);
        Assert.Equal("/RightBack/Filler/Staging/Preview", c.Endpoints.FillerStagingPreview);
        Assert.Equal("/RightBack/Filler/Staging/Scan", c.Endpoints.FillerStagingScan);
        Assert.Equal("/RightBack/Filler/Staging/Apply", c.Endpoints.FillerStagingApply);
        Assert.False(c.Features.XtreamApi);
        Assert.Equal("/RightBack/xtream/player_api.php", c.Endpoints.XtreamPlayerApi);
        Assert.Equal("/RightBack/xtream/get.php", c.Endpoints.XtreamPlaylist);
        Assert.Equal("/RightBack/xtream/xmltv.php", c.Endpoints.XtreamGuide);
        Assert.False(c.Features.BreakMarkSharing);
        Assert.Equal("/RightBack/BreakShare/Preview", c.Endpoints.BreakSharePreview);
        Assert.Equal("/RightBack/BreakShare/Export", c.Endpoints.BreakShareExport);
        Assert.Equal("/RightBack/BreakShare/Import", c.Endpoints.BreakShareImport);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Build_PropagatesDebugEndpointsFlag(bool enabled)
    {
        Assert.Equal(enabled, CapabilitiesBuilder.Build("1.0.0.0", enabled, 0).Features.DebugEndpointsEnabled);
        Assert.Equal(enabled, CapabilitiesBuilder.Build("1.0.0.0", false, 0, null, enabled).Features.XtreamApi);
    }

    [Fact]
    public void Build_UsesConfiguredChapterPrefix_AndDefaultsWhenBlank()
    {
        Assert.Equal("Ad Break", CapabilitiesBuilder.Build("1.0.0.0", false, 0, "Ad Break").ChapterPrefix);
        Assert.Equal("WBRB Break", CapabilitiesBuilder.Build("1.0.0.0", false, 0, "  ").ChapterPrefix);
        Assert.Equal("0.0.0.0", CapabilitiesBuilder.Build(null, false, 0).PluginVersion);
        Assert.Equal(0, CapabilitiesBuilder.Build("1.0.0.0", false, -5).FillerClipCount);
    }

    [Fact]
    public void Serialized_HasNoPathsAddressesOrSecrets()
    {
        var json = JsonSerializer.Serialize(CapabilitiesBuilder.Build("1.0.0.0", false, 7));
        Assert.DoesNotContain("192.168.", json);
        Assert.DoesNotContain("10.0.", json);
        Assert.DoesNotContain("/media", json);
        Assert.DoesNotContain("/mnt", json);
        Assert.DoesNotContain("\\\\", json);
        Assert.DoesNotContain("api_key", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);

        // Every endpoint value is an API route starting with a single slash.
        foreach (var p in typeof(CapabilitiesEndpoints).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var v = (string)p.GetValue(new CapabilitiesEndpoints())!;
            Assert.StartsWith("/", v);
            Assert.DoesNotContain("//", v);
        }
    }
}
