using RightBack.Core.LiveTv;
using RightBack.Core.Onboarding;

namespace RightBack.Core.Tests;

public class ChannelLanguageFilterTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray()));

    private static ChannelLanguageDetection DetectName(string name, string group = "TV & Entertainment")
    {
        return ChannelLanguageDetector.Detect(null, null, name, group, null);
    }

    [Fact]
    public void ParseEntries_ReadsPlaylistLanguageAttributes()
    {
        var m3u = "#EXTM3U\n"
            + "#EXTINF:-1 tvg-id=\"a\" tvg-language=\"Spanish\" channel-id=\"roku.a\",News\nhttp://a\n"
            + "#EXTINF:-1 tvg-id=\"b\" tvg-lang=\"fra\",Cinema\nhttp://b\n"
            + "#EXTINF:-1 tvg-id=\"c\" lang=\"de\",Sport\nhttp://c\n"
            + "#EXTINF:-1 tvg-id=\"d\" language=\"pt-BR\",Kids\nhttp://d\n"
            + "#EXTINF:-1 tvg-id=\"e\" group-language=\"Italiano\",Food\nhttp://e\n";
        var entries = M3uProxyRewriter.ParseEntries(m3u);
        Assert.Equal(5, entries.Count);
        Assert.Equal("Spanish", entries[0].Language);
        Assert.Equal("roku.a", entries[0].ChannelId);
        Assert.Equal("es", ChannelLanguageDetector.Detect(entries[0], null).Code);
        Assert.Equal("playlist", ChannelLanguageDetector.Detect(entries[0], null).Source);
        Assert.Equal("fr", ChannelLanguageDetector.Detect(entries[1], null).Code);
        Assert.Equal("de", ChannelLanguageDetector.Detect(entries[2], null).Code);
        Assert.Equal("pt", ChannelLanguageDetector.Detect(entries[3], null).Code);
        Assert.Equal("it", ChannelLanguageDetector.Detect(entries[4], null).Code);
    }

    [Fact]
    public void Xmltv_ReadsChannelLanguageAndProgrammeLangMajority()
    {
        const string xml = """
            <tv>
              <channel id="uni"><display-name>Univision</display-name><language>Spanish</language></channel>
              <channel id="mix"><display-name>Mix</display-name></channel>
              <programme channel="mix" start="20260101000000 +0000" stop="20260101010000 +0000">
                <title lang="es">Uno</title>
                <desc lang="es">Dos</desc>
                <category lang="en">News</category>
              </programme>
              <programme channel="tie" start="20260101000000 +0000" stop="20260101010000 +0000">
                <title lang="en">A</title>
                <title lang="fr">B</title>
              </programme>
            </tv>
            """;
        var map = ChannelLanguageDetector.ParseXmltvLanguages(xml);
        Assert.Equal("es", map["uni"]);
        Assert.Equal("es", map["mix"]);
        Assert.False(map.ContainsKey("tie"));
    }

    [Theory]
    [InlineData("Univision Noticias", "es")]
    [InlineData("Telemundo Deportes", "es")]
    [InlineData("Cine Estrella", "es")]
    [InlineData("Canal En Español", "es")]
    [InlineData("Telenovelas y Novelas", "es")]
    [InlineData("France 24 Français", "fr")]
    [InlineData("Das Erste Deutsch", "de")]
    [InlineData("RAI Italiano", "it")]
    [InlineData("Record Português", "pt")]
    [InlineData("Star Plus Hindi", "hi")]
    [InlineData("PTC Punjabi", "pa")]
    [InlineData("ABS-CBN Tagalog", "tl")]
    [InlineData("Channel One Russian", "ru")]
    [InlineData("GMA Filipino", "tl")]
    [InlineData("VTV Vietnamese", "vi")]
    [InlineData("TVP Polish", "pl")]
    [InlineData("MBC Arabic", "ar")]
    [InlineData("Movie Channel (ES)", "es")]
    [InlineData("Sports [ESP]", "es")]
    public void NameHeuristic_DetectsClearLanguageMarkers(string name, string code)
    {
        var detected = DetectName(name);
        Assert.Equal(code, detected.Code);
        Assert.Equal(ChannelLanguageSource.NameHeuristic, detected.Source);
    }

    [Theory]
    [InlineData("CCTV 中文", "zh")]
    [InlineData("NHK 日本語", "ja")]
    [InlineData("KBS 한국어", "ko")]
    [InlineData("Al Jazeera العربية", "ar")]
    public void ScriptText_DetectsChannelNameScripts(string name, string code)
    {
        var detected = DetectName(name);
        Assert.Equal(code, detected.Code);
        Assert.Equal(ChannelLanguageSource.ScriptText, detected.Source);
        Assert.Equal(75, detected.Confidence);
    }

    [Theory]
    [InlineData("Spanish Harlem")]
    [InlineData("Latin Jazz")]
    [InlineData("CNN")]
    [InlineData("BBC America")]
    [InlineData("The French Chef")]
    [InlineData("France 24 English")]
    [InlineData("English Premier League")]
    [InlineData("Comedy Central")]
    public void NameHeuristic_DoesNotMisclassifyEnglishChannels(string name)
    {
        var detected = DetectName(name);
        Assert.Equal(ChannelLanguageDetector.UnknownCode, detected.Code);
        Assert.Equal(ChannelLanguageSource.Unknown, detected.Source);
    }

    [Fact]
    public void DetectionOrder_PrefersPlaylistThenEpgThenName()
    {
        var playlist = ChannelLanguageDetector.Detect("eng", "uni", "Univision", null, new Dictionary<string, string> { ["uni"] = "spa" });
        Assert.Equal("en", playlist.Code);
        Assert.Equal(ChannelLanguageSource.Playlist, playlist.Source);

        var epg = ChannelLanguageDetector.Detect(null, "cnn", "CNN", null, new Dictionary<string, string> { ["cnn"] = "Spanish" });
        Assert.Equal("es", epg.Code);
        Assert.Equal(ChannelLanguageSource.Epg, epg.Source);

        var unknown = DetectName("Local Weather", "News");
        Assert.Equal(ChannelLanguageDetector.UnknownCode, unknown.Code);
        Assert.Equal(ChannelLanguageSource.Unknown, unknown.Source);
    }

    [Fact]
    public void Defaults_AllowUnknownAndEveryLanguage()
    {
        var settings = ChannelLanguageFilterSettings.Defaults();
        Assert.False(settings.EnglishOnly);
        Assert.True(settings.IncludeUnknown);
        Assert.False(settings.IsActive);
        Assert.True(ChannelLanguageFilter.LanguageAllowed(DetectName("CNN"), settings));
        Assert.True(ChannelLanguageFilter.LanguageAllowed(ChannelLanguageDetector.Detect("es", null, "X", null, null), settings));
    }

    [Fact]
    public void EnglishOnly_KeepsEnglishAndUnknownByDefault()
    {
        var settings = new ChannelLanguageFilterSettings { EnglishOnly = true, IncludeUnknown = true };
        Assert.True(ChannelLanguageFilter.LanguageAllowed(new ChannelLanguageDetection { Code = "en" }, settings));
        Assert.True(ChannelLanguageFilter.LanguageAllowed(new ChannelLanguageDetection { Code = "unknown" }, settings));
        Assert.False(ChannelLanguageFilter.LanguageAllowed(new ChannelLanguageDetection { Code = "es" }, settings));
    }

    [Fact]
    public void StrictUnknown_HidesUnknownWhenIncludeUnknownIsFalse()
    {
        var settings = new ChannelLanguageFilterSettings { EnglishOnly = true, IncludeUnknown = false };
        Assert.False(ChannelLanguageFilter.LanguageAllowed(new ChannelLanguageDetection { Code = "unknown" }, settings));
        Assert.True(ChannelLanguageFilter.LanguageAllowed(new ChannelLanguageDetection { Code = "en" }, settings));
    }

    [Fact]
    public void CustomAllowlist_NormalizesNamesAndCodes()
    {
        var settings = ChannelLanguageFilterSettings.From(false, "Spanish, fra, de", true);
        Assert.True(ChannelLanguageFilter.LanguageAllowed(new ChannelLanguageDetection { Code = "es" }, settings));
        Assert.True(ChannelLanguageFilter.LanguageAllowed(new ChannelLanguageDetection { Code = "fr" }, settings));
        Assert.True(ChannelLanguageFilter.LanguageAllowed(new ChannelLanguageDetection { Code = "de" }, settings));
        Assert.True(ChannelLanguageFilter.LanguageAllowed(new ChannelLanguageDetection { Code = "unknown" }, settings));
        Assert.False(ChannelLanguageFilter.LanguageAllowed(new ChannelLanguageDetection { Code = "en" }, settings));
    }

    [Fact]
    public void EnglishOnlyPlusAllowlist_AddsEnglish()
    {
        var settings = ChannelLanguageFilterSettings.From(true, "es", false);
        Assert.True(ChannelLanguageFilter.LanguageAllowed(new ChannelLanguageDetection { Code = "en" }, settings));
        Assert.True(ChannelLanguageFilter.LanguageAllowed(new ChannelLanguageDetection { Code = "es" }, settings));
        Assert.False(ChannelLanguageFilter.LanguageAllowed(new ChannelLanguageDetection { Code = "fr" }, settings));
    }

    [Fact]
    public void PerChannelOverride_AlwaysWins()
    {
        var settings = new ChannelLanguageFilterSettings { EnglishOnly = true, IncludeUnknown = false };
        var overrides = ChannelLanguageOverrideMap.Parse("[{\"sourceId\":\"pluto\",\"key\":\"uni\",\"enabled\":true},{\"sourceId\":\"pluto\",\"key\":\"cnn\",\"enabled\":false}]");
        var spanish = new M3uParsedEntry { TvgId = "uni", Name = "Univision" };
        var english = new M3uParsedEntry { TvgId = "cnn", Name = "CNN", Language = "en" };
        Assert.True(ChannelLanguageFilter.Inspect("pluto", spanish, null, settings, overrides).Included);
        Assert.False(ChannelLanguageFilter.Inspect("pluto", english, null, settings, overrides).Included);
    }

    [Fact]
    public void ApplyToPlaylist_DropsFilteredChannels_AndSummarizesCounts()
    {
        var m3u = "#EXTM3U\n"
            + "#EXTINF:-1 tvg-id=\"cnn\" tvg-language=\"en\",CNN\nhttp://cnn\n"
            + "#EXTINF:-1 tvg-id=\"uni\",Univision\nhttp://uni\n"
            + "#EXTINF:-1 tvg-id=\"jazz\",Latin Jazz\nhttp://jazz\n";
        var settings = new ChannelLanguageFilterSettings { EnglishOnly = true, IncludeUnknown = true };
        var result = ChannelLanguageFilter.ApplyToPlaylist(m3u, "pluto", null, settings, new ChannelLanguageOverrideMap());
        Assert.Contains("CNN", result.FilteredM3u);
        Assert.DoesNotContain("Univision", result.FilteredM3u);
        Assert.Contains("Latin Jazz", result.FilteredM3u);
        Assert.Equal(1, result.ExcludedCount);
        Assert.Contains("uni", result.ExcludedTvgIds);
        Assert.Equal(1, result.Summary.ByLanguage["en"]);
        Assert.Equal(1, result.Summary.ByLanguage["es"]);
        Assert.Equal(1, result.Summary.ByLanguage["unknown"]);
        Assert.Equal(1, result.Summary.BySource[ChannelLanguageSource.Playlist]);
        Assert.Equal(1, result.Summary.BySource[ChannelLanguageSource.NameHeuristic]);
        Assert.Equal(1, result.Summary.BySource[ChannelLanguageSource.Unknown]);
    }

    [Fact]
    public void OverrideMap_RoundTripsJson_AndWinsOverEnglishOnly()
    {
        var json = ChannelLanguageOverrideMap.Serialize(new[]
        {
            new ChannelLanguageOverride { SourceId = "pluto", Key = "uni", Enabled = true }
        });
        var map = ChannelLanguageOverrideMap.Parse(json);
        bool enabled;
        Assert.True(map.TryGet("pluto", "uni", out enabled));
        Assert.True(enabled);

        var m3u = "#EXTM3U\n#EXTINF:-1 tvg-id=\"uni\",Univision\nhttp://uni\n";
        var settings = new ChannelLanguageFilterSettings { EnglishOnly = true, IncludeUnknown = false };
        var kept = ChannelLanguageFilter.ApplyToPlaylist(m3u, "pluto", null, settings, map);
        Assert.Contains("Univision", kept.FilteredM3u);
    }

    [Fact]
    public void CombinedLineup_AppliesLanguageFilter_WithoutChangingDefaultLineup()
    {
        var src = new M3uProxySource { Id = "xumo", Name = "Xumo", SourceUrl = "https://example.com/x.m3u", Offset = 11000, Enabled = true };
        var m3u = "#EXTM3U\n"
            + "#EXTINF:-1 tvg-id=\"cnn\" tvg-chno=\"20\" tvg-language=\"en\",CNN\nhttp://cnn\n"
            + "#EXTINF:-1 tvg-id=\"uni\" tvg-chno=\"21\",Univision\nhttp://uni\n";
        var rewritten = M3uProxyRewriter.Rewrite(m3u, src, null).RewrittenM3u;
        var input = new CombinedSourceInput { Source = src, RewrittenM3u = rewritten };

        var defaults = CombinedLineupBuilder.Build(null, new[] { input }, null, new CombinedLineupOptions());
        Assert.Equal(2, defaults.TotalProxyChannels);

        var filtered = CombinedLineupBuilder.Build(null, new[] { input }, null, new CombinedLineupOptions
        {
            LanguageFilter = new ChannelLanguageFilterSettings { EnglishOnly = true, IncludeUnknown = true }
        });
        Assert.Equal(1, filtered.TotalProxyChannels);
        Assert.Equal("CNN", filtered.Channels[0].Name);
        Assert.Equal("en", filtered.Channels[0].Language);
        Assert.Equal(1, filtered.LanguageExcluded);
    }

    [Fact]
    public void Settings_RoundTripThroughDataContractJson()
    {
        var original = ChannelLanguageFilterSettings.From(true, "en, es", false);
        var serializer = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(ChannelLanguageFilterSettings));
        using var ms = new MemoryStream();
        serializer.WriteObject(ms, original);
        ms.Position = 0;
        var restored = (ChannelLanguageFilterSettings)serializer.ReadObject(ms)!;
        Assert.True(restored.EnglishOnly);
        Assert.Contains("es", restored.AllowedLanguages);
        Assert.False(restored.IncludeUnknown);
    }

    [Fact]
    public void PluginConfiguration_LanguageFilterDefaults_AreBackwardCompatible()
    {
        foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
        {
            var cfg = Read("src", host, "PluginConfiguration.cs");
            Assert.Contains("public bool ProxyLanguageEnglishOnly { get; set; }", cfg);
            Assert.Contains("public string ProxyLanguageAllowedLanguages { get; set; } = string.Empty;", cfg);
            Assert.Contains("return _proxyLanguageIncludeUnknownSet ? _proxyLanguageIncludeUnknown : true;", cfg);
            Assert.Contains("public string ProxyChannelOverridesJson { get; set; } = string.Empty;", cfg);
            Assert.Contains("public string ProxyChannelLanguageTagsJson { get; set; } = string.Empty;", cfg);
            Assert.Contains("return _proxyLanguageAutoTagUntaggedSet ? _proxyLanguageAutoTagUntagged : true;", cfg);
        }
    }

    [Fact]
    public void ConfigPages_ExposeLanguageFilterControls_OnBothHosts()
    {
        foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
        {
            var html = Read("src", host, "Configuration", "configPage.html");
            var js = Read("src", host, "Configuration", "configPage.js");
            Assert.Contains("id=\"chkProxyLanguageEnglishOnly\"", html);
            Assert.Contains("id=\"txtProxyLanguageAllowedLanguages\"", html);
            Assert.Contains("id=\"chkProxyLanguageIncludeUnknown\"", html);
            Assert.Contains("Keep unknown-language channels enabled", html);
            Assert.Contains("user override, playlist tag, EPG, script/text, name hint, then Unknown", html);
            Assert.Contains("id=\"btnProxyLanguageDetectTag\"", html);
            Assert.Contains("id=\"wizAutoTagLanguages\"", html);
            Assert.Contains("Detect &amp; tag untagged channels", html);
            Assert.Contains("config.ProxyLanguageEnglishOnly", js);
            Assert.Contains("config.ProxyLanguageAllowedLanguages", js);
            Assert.Contains("config.ProxyLanguageIncludeUnknown", js);
            Assert.Contains("config.ProxyChannelOverridesJson", js);
            Assert.Contains("RightBack/LiveTv/Proxy/Channels", js);
            Assert.Contains("RightBack/LiveTv/Proxy/Channels/DetectLanguage", js);
            Assert.Contains("RightBack/LiveTv/Proxy/Channels/Language", js);
            Assert.Contains("AutoTagLanguages", js);
            Assert.Contains("Commercial skip = None", html);
            Assert.Contains("id=\"wizEnglishOnly\"", html);
            Assert.Contains("id=\"wizAllowedLanguages\"", html);
            Assert.Contains("id=\"wizIncludeUnknown\"", html);
            Assert.Contains("Step 5 of 6: Proxy Channel Language", html);
            Assert.Contains("EnglishOnly", js);
            Assert.Contains("AllowedLanguages", js);
            Assert.Contains("IncludeUnknown", js);
        }
    }

    [Fact]
    public void Wizard_SkippedLanguageStep_PreservesDefaults()
    {
        var rec = SetupWizardPlanner.BuildRecommendation(new SetupWizardInput());
        Assert.False(rec.EnglishOnly);
        Assert.Equal(string.Empty, rec.AllowedLanguages);
        Assert.True(rec.IncludeUnknown);
        Assert.True(rec.AutoTagLanguages);
        Assert.Contains("Unknown", rec.LanguageFilterSummary);
        Assert.Contains(rec.SummarySteps, step => step.IndexOf("language filter", StringComparison.OrdinalIgnoreCase) >= 0);
    }

    [Fact]
    public void Wizard_LanguageStep_SavesAndRoundTrips()
    {
        var rec = SetupWizardPlanner.BuildRecommendation(new SetupWizardInput
        {
            EnglishOnly = true,
            AllowedLanguages = "Spanish, fra",
            IncludeUnknown = false
        });
        Assert.True(rec.EnglishOnly);
        Assert.Contains("es", rec.AllowedLanguages);
        Assert.Contains("fr", rec.AllowedLanguages);
        Assert.False(rec.IncludeUnknown);
        Assert.Contains("English-only", rec.LanguageFilterSummary);

        var skipped = SetupWizardPlanner.BuildRecommendation(new SetupWizardInput
        {
            ExistingLanguageFilter = ChannelLanguageFilterSettings.From(true, "es", false)
        });
        Assert.True(skipped.EnglishOnly);
        Assert.Contains("es", skipped.AllowedLanguages);
        Assert.False(skipped.IncludeUnknown);
    }

    [Fact]
    public void WizardServices_PersistLanguageSettings_OnBothHosts()
    {
        foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
        {
            var wizard = Read("src", host, "Api", "SetupWizardService.cs");
            Assert.Contains("public bool? EnglishOnly { get; set; }", wizard);
            Assert.Contains("public string AllowedLanguages { get; set; }", wizard);
            Assert.Contains("public bool? IncludeUnknown { get; set; }", wizard);
            Assert.Contains("public bool? AutoTagLanguages { get; set; }", wizard);
            Assert.Contains("config.ProxyLanguageEnglishOnly = rec.EnglishOnly;", wizard);
            Assert.Contains("config.ProxyLanguageAllowedLanguages = rec.AllowedLanguages ?? string.Empty;", wizard);
            Assert.Contains("config.ProxyLanguageIncludeUnknown = rec.IncludeUnknown;", wizard);
            Assert.Contains("config.ProxyLanguageAutoTagUntagged = rec.AutoTagLanguages;", wizard);
            Assert.Contains("M3uProxyService.DetectAndTagAll(null);", wizard);
        }
    }

    [Fact]
    public void ScriptAndStopwords_DetectEpgText_WithoutMisclassifyingEnglish()
    {
        var spanish = ChannelLanguageDetector.Detect(null, "uni", "Canal", null, null,
            "Hoy en las noticias el presidente habla con los periodistas para una entrevista especial sobre la economia.",
            null);
        Assert.Equal("es", spanish.Code);
        Assert.Equal(ChannelLanguageSource.ScriptText, spanish.Source);

        var french = ChannelLanguageDetector.Detect(null, "fr", "Journal", null, null,
            "Le president parle avec les journalistes dans une interview pour les informations de ce soir.",
            null);
        Assert.Equal("fr", french.Code);
        Assert.Equal(ChannelLanguageSource.ScriptText, french.Source);

        var russian = ChannelLanguageDetector.Detect(null, "ru", "Новости дня", null, null, null, null);
        Assert.Equal("ru", russian.Code);
        Assert.Equal(ChannelLanguageSource.ScriptText, russian.Source);

        var english = ChannelLanguageDetector.Detect(null, "cnn", "CNN", null, null,
            "The evening news is live with the latest from the city and the weather tonight after the show.",
            null);
        Assert.Equal(ChannelLanguageDetector.UnknownCode, english.Code);
        Assert.Equal(ChannelLanguageSource.Unknown, english.Source);

        var englishChef = ChannelLanguageDetector.Detect(null, "chef", "The French Chef", null, null,
            "The chef prepares a classic dish and talks with the guests about the recipe tonight.",
            null);
        Assert.Equal(ChannelLanguageDetector.UnknownCode, englishChef.Code);
    }

    [Fact]
    public void DetectionOrder_PrefersUserOverrideThenPlaylistThenEpgThenScriptThenName()
    {
        var epg = new Dictionary<string, string> { ["uni"] = "spa" };
        var text = new Dictionary<string, string> { ["uni"] = "Hoy en las noticias el presidente habla con los periodistas para una entrevista especial." };

        var user = ChannelLanguageDetector.Detect("eng", "uni", "Univision", null, epg, text["uni"], "fr");
        Assert.Equal("fr", user.Code);
        Assert.Equal(ChannelLanguageSource.UserOverride, user.Source);
        Assert.Equal(100, user.Confidence);

        var playlist = ChannelLanguageDetector.Detect("eng", "uni", "Univision", null, epg, text["uni"], null);
        Assert.Equal("en", playlist.Code);
        Assert.Equal(ChannelLanguageSource.Playlist, playlist.Source);

        var epgHit = ChannelLanguageDetector.Detect(null, "uni", "Local Weather", null, epg, text["uni"], null);
        Assert.Equal("es", epgHit.Code);
        Assert.Equal(ChannelLanguageSource.Epg, epgHit.Source);

        var script = ChannelLanguageDetector.Detect(null, "uni", "Local Weather", null, null, text["uni"], null);
        Assert.Equal("es", script.Code);
        Assert.Equal(ChannelLanguageSource.ScriptText, script.Source);

        var name = ChannelLanguageDetector.Detect(null, "uni", "Univision", null, null, null, null);
        Assert.Equal("es", name.Code);
        Assert.Equal(ChannelLanguageSource.NameHeuristic, name.Source);

        var unknown = ChannelLanguageDetector.Detect(null, "wx", "Local Weather", "News", null, null, null);
        Assert.Equal(ChannelLanguageSource.Unknown, unknown.Source);
    }

    [Fact]
    public void StampM3u_AndXmltv_EmitKnownLanguageTags_InDtdOrder()
    {
        var m3u = "#EXTM3U\n#EXTINF:-1 tvg-id=\"uni\",Univision\nhttp://uni\n#EXTINF:-1 tvg-id=\"cnn\" tvg-language=\"en\",CNN\nhttp://cnn\n";
        var filtered = ChannelLanguageFilter.ApplyToPlaylist(m3u, "pluto", null, ChannelLanguageFilterSettings.Defaults(), new ChannelLanguageOverrideMap());
        Assert.Contains("tvg-id=\"uni\"", filtered.FilteredM3u);
        Assert.Contains("tvg-language=\"es\"", filtered.FilteredM3u);
        Assert.Contains("tvg-language=\"en\"", filtered.FilteredM3u);

        var lineup = CombinedLineupBuilder.BuildM3u(new[]
        {
            new CombinedChannel { Name = "Univision", TvgId = "uni", StreamUrl = "http://uni", Language = "es", IsWbrbVirtual = false }
        });
        Assert.Contains("tvg-language=\"es\"", lineup);

        const string xml = """
            <tv>
              <channel id="uni"><display-name>Univision</display-name></channel>
              <programme channel="uni" start="20260101000000 +0000" stop="20260101010000 +0000">
                <title>Noticias</title>
                <desc>Hoy</desc>
                <category>News</category>
                <icon src="http://example.com/i.png" />
              </programme>
            </tv>
            """;
        var stamped = ChannelLanguageTags.StampXmltv(xml, new Dictionary<string, string> { ["uni"] = "es" });
        Assert.Contains("display-name lang=\"es\"", stamped);
        Assert.Contains("<language>es</language>", stamped);
        Assert.DoesNotContain("<channel id=\"uni\"><display-name>Univision</display-name><language>", stamped);
        int category = stamped.IndexOf("<category>", StringComparison.Ordinal);
        int language = stamped.IndexOf("<language>es</language>", StringComparison.Ordinal);
        int icon = stamped.IndexOf("<icon", StringComparison.Ordinal);
        Assert.True(category >= 0 && language > category && icon > language);
    }

    [Fact]
    public void DetectAndTag_PersistsWithoutOverwritingUserOverrideOrPlaylist()
    {
        var store = new ChannelLanguageTagStore();
        store.SetUserOverride("pluto", "pluto|locked", "de", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var entries = new[]
        {
            new M3uParsedEntry { TvgId = "locked", Name = "Univision" },
            new M3uParsedEntry { TvgId = "cnn", Name = "CNN", Language = "en" },
            new M3uParsedEntry { TvgId = "uni", Name = "Canal", },
            new M3uParsedEntry { TvgId = "wx", Name = "Local Weather" }
        };
        var text = new Dictionary<string, string>
        {
            ["uni"] = "Hoy en las noticias el presidente habla con los periodistas para una entrevista especial sobre la economia."
        };
        var result = ChannelLanguageTags.DetectAndTag("pluto", entries, null, text, store, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(1, result.SkippedUserOverride);
        Assert.Equal(1, result.SkippedPlaylist);
        Assert.True(result.Tagged >= 1);
        Assert.Equal(1, result.Unknown);

        ChannelLanguageTag locked;
        Assert.True(store.TryGet("pluto", "pluto|locked", out locked));
        Assert.Equal("de", locked.Language);
        Assert.Equal(ChannelLanguageSource.UserOverride, locked.Source);

        ChannelLanguageTag playlist;
        Assert.True(store.TryGet("pluto", "pluto|cnn", out playlist));
        Assert.Equal("en", playlist.Language);
        Assert.Equal(ChannelLanguageSource.Playlist, playlist.Source);

        ChannelLanguageTag detected;
        Assert.True(store.TryGet("pluto", "pluto|uni", out detected));
        Assert.Equal("es", detected.Language);
        Assert.Equal(ChannelLanguageSource.ScriptText, detected.Source);

        store.UpsertDetected("pluto", "pluto|locked", ChannelLanguageDetector.Known("es", ChannelLanguageSource.NameHeuristic), DateTime.UtcNow);
        Assert.True(store.TryGet("pluto", "pluto|locked", out locked));
        Assert.Equal("de", locked.Language);

        var json = ChannelLanguageTagStore.Serialize(store);
        var restored = ChannelLanguageTagStore.Parse(json);
        Assert.Equal("de", restored.UserOverrideLanguage("pluto", "pluto|locked"));

        var fallback = new ChannelLanguageTagStore();
        fallback.UpsertDetected(
            "pluto",
            "pluto|wx",
            ChannelLanguageDetector.Known("es", ChannelLanguageSource.Epg),
            new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        var inspected = ChannelLanguageFilter.Inspect(
            "pluto",
            new M3uParsedEntry { TvgId = "wx", Name = "Local Weather" },
            null,
            null,
            fallback,
            ChannelLanguageFilterSettings.Defaults(),
            new ChannelLanguageOverrideMap());
        Assert.Equal("es", inspected.Language);
        Assert.Equal(ChannelLanguageSource.Epg, inspected.LanguageSource);
    }

    [Fact]
    public void ParseXmltv_SinglePass_MatchesLanguageAndTextOutputs()
    {
        const string xml = """
            <tv>
              <channel id="uni"><display-name lang="es">Univision</display-name><language>Spanish</language></channel>
              <channel id="mix"><display-name>Mix</display-name></channel>
              <programme channel="mix" start="20260101000000 +0000" stop="20260101010000 +0000">
                <title lang="es">Uno</title>
                <desc lang="es">Dos noticias de hoy</desc>
                <category lang="en">News</category>
              </programme>
              <programme channel="uni" start="20260101000000 +0000" stop="20260101010000 +0000">
                <title>Noticias</title>
                <desc>Hoy en la noche</desc>
              </programme>
            </tv>
            """;
        var parsed = ChannelLanguageDetector.ParseXmltv(xml);
        Assert.Equal(ChannelLanguageDetector.ParseXmltvLanguages(xml), parsed.Languages);
        Assert.Equal(ChannelLanguageDetector.ParseXmltvText(xml), parsed.Text);
        Assert.Equal("es", parsed.Languages["uni"]);
        Assert.Equal("es", parsed.Languages["mix"]);
        Assert.Contains("Noticias", parsed.Text["uni"]);
        Assert.Contains("Uno", parsed.Text["mix"]);
        Assert.Contains("Dos noticias de hoy", parsed.Text["mix"]);
    }

    [Fact]
    public void ParseXmltv_MalformedXml_ReturnsEmptyWithoutThrowing()
    {
        var parsed = ChannelLanguageDetector.ParseXmltv("<tv><channel id=\"x\"><display-name>Broken</channel>");
        Assert.Empty(parsed.Languages);
        Assert.Empty(parsed.Text);
        Assert.Empty(ChannelLanguageDetector.ParseXmltvLanguages("not xml"));
        Assert.Empty(ChannelLanguageDetector.ParseXmltvText("<tv><programme"));
    }

    [Fact]
    public void ParseXmltv_LargeGuide_CompletesWithoutDomAllocationTimeout()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("<tv>");
        for (int i = 0; i < 40; i++)
        {
            sb.Append("<channel id=\"c").Append(i).Append("\"><display-name lang=\"en\">Channel ").Append(i).Append("</display-name></channel>");
        }
        for (int i = 0; i < 800; i++)
        {
            sb.Append("<programme channel=\"c").Append(i % 40).Append("\" start=\"20260101000000 +0000\" stop=\"20260101010000 +0000\">");
            sb.Append("<title>Show ").Append(i).Append("</title><desc>Evening news and weather for the city.</desc></programme>");
        }
        sb.Append("</tv>");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var parsed = ChannelLanguageDetector.ParseXmltv(sb.ToString());
        sw.Stop();
        Assert.Equal(40, parsed.Languages.Count);
        Assert.Equal("en", parsed.Languages["c0"]);
        Assert.True(parsed.Text.Count > 0);
        Assert.True(sw.ElapsedMilliseconds < 5000, "streaming parse took " + sw.ElapsedMilliseconds + " ms");
    }

    [Theory]
    [InlineData("cw")]
    [InlineData("CW")]
    [InlineData("The CW")]
    [InlineData("cw-US")]
    public void NormalizeLanguage_RejectsInvalidCwNetworkTokens(string raw)
    {
        Assert.Null(ChannelLanguageDetector.NormalizeLanguage(raw));
        Assert.Equal(ChannelLanguageDetector.UnknownCode, ChannelLanguageDetector.Detect(raw, null, "Local Weather", "News", null).Code);
    }

    [Fact]
    public void Detect_DoesNotTagPlutoCwChannelFromInvalidPlaylistOrName()
    {
        var playlist = ChannelLanguageDetector.Detect(
            new M3uParsedEntry { TvgId = "cw", Name = "The CW", Language = "cw" },
            null);
        Assert.Equal(ChannelLanguageDetector.UnknownCode, playlist.Code);

        var named = ChannelLanguageDetector.Detect(null, null, "The CW", "TV & Entertainment", null);
        Assert.Equal(ChannelLanguageDetector.UnknownCode, named.Code);

        var tagged = ChannelLanguageDetector.Detect(null, null, "Drama (CW)", "Entertainment", null);
        Assert.Equal(ChannelLanguageDetector.UnknownCode, tagged.Code);

        Assert.Equal("en", ChannelLanguageDetector.NormalizeLanguage("en"));
        Assert.Equal("cy", ChannelLanguageDetector.NormalizeLanguage("cy"));
        Assert.Null(ChannelLanguageDetector.NormalizeLanguage("zz"));
    }

    [Fact]
    public void StampXmltv_KeepsDtdOrder_WithOrigLanguageAndDoctype()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE tv SYSTEM "xmltv.dtd">
            <tv>
              <channel id="uni"><display-name>Univision</display-name></channel>
              <programme channel="uni" start="20260101000000 +0000" stop="20260101010000 +0000">
                <title>Noticias</title>
                <desc>Hoy</desc>
                <category>News</category>
                <orig-language>es</orig-language>
                <icon src="http://example.com/i.png" />
              </programme>
            </tv>
            """;
        var stamped = ChannelLanguageTags.StampXmltv(xml, new Dictionary<string, string> { ["uni"] = "es" });
        Assert.Contains("<!DOCTYPE tv SYSTEM \"xmltv.dtd\">", stamped);
        Assert.Contains("display-name lang=\"es\"", stamped);
        Assert.DoesNotContain("<channel id=\"uni\"><display-name lang=\"es\">Univision</display-name><language>", stamped);
        int category = stamped.IndexOf("<category>", StringComparison.Ordinal);
        int language = stamped.IndexOf("<language>es</language>", StringComparison.Ordinal);
        int orig = stamped.IndexOf("<orig-language>", StringComparison.Ordinal);
        int icon = stamped.IndexOf("<icon", StringComparison.Ordinal);
        Assert.True(category >= 0 && language > category && orig > language && icon > orig);
        Assert.DoesNotContain("<language>cw</language>", ChannelLanguageTags.StampXmltv(xml, new Dictionary<string, string> { ["uni"] = "cw" }));
    }
}
