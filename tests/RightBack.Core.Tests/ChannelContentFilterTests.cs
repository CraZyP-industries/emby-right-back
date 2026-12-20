using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class ChannelContentFilterTests
{
    private static LiveTvContentItem Item(string title, string[]? genres = null, string[]? tags = null, string[]? studios = null,
        string[]? seriesGenres = null, string[]? seriesTags = null, string[]? seriesStudios = null)
    {
        return new LiveTvContentItem
        {
            ItemId = title,
            Title = title,
            Genres = (genres ?? new string[0]).ToList(),
            Tags = (tags ?? new string[0]).ToList(),
            Studios = (studios ?? new string[0]).ToList(),
            SeriesGenres = (seriesGenres ?? new string[0]).ToList(),
            SeriesTags = (seriesTags ?? new string[0]).ToList(),
            SeriesStudios = (seriesStudios ?? new string[0]).ToList()
        };
    }

    private static VirtualChannelDefinition Channel(string[]? genres = null, string[]? tags = null, string[]? studios = null, bool fallback = false)
    {
        return new VirtualChannelDefinition
        {
            Id = "test",
            Number = "201",
            Name = "Test",
            IncludeGenres = genres?.ToList(),
            IncludeTags = tags?.ToList(),
            IncludeStudios = studios?.ToList(),
            FallbackToAllWhenEmpty = fallback
        };
    }

    [Fact]
    public void NoFilters_KeepsEverything_AndReportsNoNote()
    {
        var items = new[] { Item("a"), Item("b", genres: new[] { "Comedy" }) };
        var r = ChannelContentFilter.Apply(items, Channel());
        Assert.False(r.FilterActive);
        Assert.Equal(2, r.Items.Count);
        Assert.Null(r.Note);
        Assert.False(ChannelContentFilter.HasFilters(Channel(genres: new string[0], tags: new[] { "  " })));
    }

    [Fact]
    public void Genres_AreCaseInsensitive_AndMatchAny()
    {
        var items = new[]
        {
            Item("sitcom", genres: new[] { "Comedy", "Family" }),
            Item("cartoon", genres: new[] { "ANIMATION" }),
            Item("news", genres: new[] { "News" }),
            Item("nogenre")
        };
        var r = ChannelContentFilter.Apply(items, Channel(genres: new[] { "comedy", " animation " }));
        Assert.Equal(new[] { "sitcom", "cartoon" }, r.Items.Select(i => i.Title).ToArray());
        Assert.True(r.FilterActive);
        Assert.Equal(2, r.MatchedCount);
        Assert.False(r.FellBack);
    }

    [Fact]
    public void Episodes_MatchOnSeriesGenreTagAndStudio()
    {
        var ep = Item("ep", seriesGenres: new[] { "Science Fiction" }, seriesTags: new[] { "90s" }, seriesStudios: new[] { "Paramount" });
        Assert.True(ChannelContentFilter.Matches(ep, Channel(genres: new[] { "science fiction" })));
        Assert.True(ChannelContentFilter.Matches(ep, Channel(tags: new[] { "90S" })));
        Assert.True(ChannelContentFilter.Matches(ep, Channel(studios: new[] { "paramount" })));
        Assert.False(ChannelContentFilter.Matches(ep, Channel(genres: new[] { "Comedy" })));
    }

    [Fact]
    public void TagsAndStudios_Filter_LikeGenres()
    {
        var items = new[]
        {
            Item("a", tags: new[] { "Classic" }, studios: new[] { "HBO" }),
            Item("b", tags: new[] { "classic" }),
            Item("c", studios: new[] { "hbo" })
        };
        Assert.Equal(new[] { "a", "b" }, ChannelContentFilter.Apply(items, Channel(tags: new[] { "CLASSIC" })).Items.Select(i => i.Title).ToArray());
        Assert.Equal(new[] { "a", "c" }, ChannelContentFilter.Apply(items, Channel(studios: new[] { "HBO" })).Items.Select(i => i.Title).ToArray());
    }

    [Fact]
    public void MultipleLists_AreCombinedWithAnd_AnyValueWithinEachList()
    {
        var items = new[]
        {
            Item("both", genres: new[] { "Comedy" }, tags: new[] { "90s" }),
            Item("genreOnly", genres: new[] { "Comedy" }),
            Item("tagOnly", tags: new[] { "90s" }),
            Item("other", genres: new[] { "Drama" }, tags: new[] { "90s", "kids" })
        };
        var r = ChannelContentFilter.Apply(items, Channel(genres: new[] { "Comedy", "Drama" }, tags: new[] { "90s" }));
        Assert.Equal(new[] { "both", "other" }, r.Items.Select(i => i.Title).ToArray());
    }

    [Fact]
    public void NoMatches_Strict_ReturnsEmpty_WithNote()
    {
        var items = new[] { Item("a", genres: new[] { "News" }), Item("b", genres: new[] { "Drama" }) };
        var r = ChannelContentFilter.Apply(items, Channel(genres: new[] { "Music" }));
        Assert.Empty(r.Items);
        Assert.False(r.FellBack);
        Assert.Equal(0, r.MatchedCount);
        Assert.Contains("strict", r.Note);
    }

    [Fact]
    public void NoMatches_WithFallback_ReturnsAllContent_AndSaysSo()
    {
        var items = new[] { Item("a", genres: new[] { "News" }), Item("b", genres: new[] { "Drama" }) };
        var r = ChannelContentFilter.Apply(items, Channel(genres: new[] { "Music" }, fallback: true));
        Assert.Equal(2, r.Items.Count);
        Assert.True(r.FellBack);
        Assert.Equal(0, r.MatchedCount);
        Assert.Contains("FallbackToAllWhenEmpty", r.Note);
    }

    [Fact]
    public void Fallback_IsNotUsed_WhenSomethingMatches()
    {
        var items = new[] { Item("a", genres: new[] { "Music" }), Item("b", genres: new[] { "Drama" }) };
        var r = ChannelContentFilter.Apply(items, Channel(genres: new[] { "Music" }, fallback: true));
        Assert.Single(r.Items);
        Assert.False(r.FellBack);
    }

    [Fact]
    public void EmptyLibrary_WithFallback_StaysEmpty()
    {
        var r = ChannelContentFilter.Apply(new LiveTvContentItem[0], Channel(genres: new[] { "Music" }, fallback: true));
        Assert.Empty(r.Items);
        Assert.False(r.FellBack);
    }

    [Fact]
    public void Signature_ChangesWithFilters_NotWithCaseOrOrder()
    {
        var a = ChannelContentFilter.Signature(Channel(genres: new[] { "Comedy", "Drama" }));
        var b = ChannelContentFilter.Signature(Channel(genres: new[] { "drama", "COMEDY" }));
        var c = ChannelContentFilter.Signature(Channel(genres: new[] { "Comedy" }));
        var d = ChannelContentFilter.Signature(Channel(genres: new[] { "Comedy", "Drama" }, fallback: true));
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        Assert.NotEqual(a, d);
    }

    [Fact]
    public void ChannelJson_OldFormatStillLoads_AndNewFieldsRoundTrip()
    {
        const string oldJson = "[{\"id\":\"classic-tv\",\"number\":\"101\",\"name\":\"WBRB Classic TV\",\"contentType\":\"Episode\",\"breakTargetSeconds\":90,\"enabled\":true}]";
        var old = VirtualChannelStore.Parse(oldJson);
        Assert.Single(old);
        Assert.Null(old[0].IncludeGenres);
        Assert.Null(old[0].IncludeTags);
        Assert.Null(old[0].IncludeStudios);
        Assert.False(old[0].FallbackToAllWhenEmpty);
        Assert.False(ChannelContentFilter.HasFilters(old[0]));

        // Unset lists are not written, so JSON saved by v1.2 without filters is identical in shape to v1.1.
        var written = VirtualChannelStore.ToJson(old);
        Assert.DoesNotContain("includeGenres", written);
        Assert.DoesNotContain("includeTags", written);
        Assert.DoesNotContain("includeStudios", written);
        Assert.DoesNotContain("fallbackToAllWhenEmpty", written);

        var ch = Channel(genres: new[] { "Music" }, tags: new[] { "80s" }, studios: new[] { "MTV Networks" }, fallback: true);
        var back = VirtualChannelStore.Parse(VirtualChannelStore.ToJson(new[] { ch }))[0];
        Assert.Equal(new[] { "Music" }, back.IncludeGenres!.ToArray());
        Assert.Equal(new[] { "80s" }, back.IncludeTags!.ToArray());
        Assert.Equal(new[] { "MTV Networks" }, back.IncludeStudios!.ToArray());
        Assert.True(back.FallbackToAllWhenEmpty);
    }

    [Theory]
    [InlineData("local", "5", "local")]
    [InlineData("cable", "33", "cable")]
    [InlineData("CUSTOM", "5", "custom")]
    [InlineData(null, "2", "local")]
    [InlineData(null, "99", "local")]
    [InlineData(null, "101", "custom")]
    [InlineData("wbrb", "205", "custom")]
    [InlineData("", "abc", "custom")]
    public void EffectiveTier_UsesTierOrFallsBackToNumber(string? tier, string number, string expected)
    {
        Assert.Equal(expected, new VirtualChannelDefinition { Id = "x", Number = number, Tier = tier }.EffectiveTier);
    }
}
