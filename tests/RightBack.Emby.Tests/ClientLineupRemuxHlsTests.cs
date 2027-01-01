using System.Reflection;
using System.Text;
using System.Text.Json;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Serialization;
using MediaBrowser.Model.Services;
using RightBack.Emby.Api;

namespace RightBack.Emby.Tests;

public class ClientLineupRemuxHlsTests
{
    private const string Playlist = """
        #EXTM3U
        #EXTINF:-1 tvg-id="plex.one" tvg-chno="1",Plex One
        https://streams.example.test/plex.ts
        #EXTINF:-1 tvg-id="pluto.hls" tvg-chno="2",Pluto HLS
        https://streams.example.test/pluto.m3u8
        """;

    [Fact]
    public void ClientLineup_AdvertisesRemuxHls_CachesWithoutApiKey_AndDropsFieldsWhenToggledOff()
    {
        using var host = new EmbyHost();
        host.Plugin.Configuration.EnableLiveTvChannels = false;
        host.Plugin.Configuration.M3uProxySourcesJson =
            "[{\"id\":\"plex\",\"name\":\"Plex\",\"sourceUrl\":\"https://streams.example.test/plex.m3u\",\"offset\":11000,\"enabled\":true}]";
        host.Plugin.Configuration.EnableMpegTsHlsRemux = true;
        host.Plugin.Configuration.AdvertiseRemuxDirectHls = true;
        SeedProxyCache("plex", "https://streams.example.test/plex.m3u", Playlist);
        CombinedLiveTvService.InvalidateClientCache();

        var service = CreateService(host, "http://media.example.test/emby/RightBack/Client/Lineup?api_key=fake-tuner-key");
        var first = ReadJson(service.Get(new GetRightBackClientLineup()));
        AssertRemuxAdvertised(first);
        Assert.DoesNotContain("api_key", first);
        Assert.DoesNotContain("fake-tuner-key", first);

        var cached = ReadJson(service.Get(new GetRightBackClientLineup()));
        AssertRemuxAdvertised(cached);
        Assert.DoesNotContain("api_key", cached);

        var m3uOn = ReadText(service.Get(new GetRightBackCombinedM3u()));
        Assert.Contains("/RightBack/LiveTv/Proxy/hls/plex/11001/live.m3u8", m3uOn);
        Assert.Contains("https://streams.example.test/pluto.m3u8", m3uOn);
        Assert.DoesNotContain("https://streams.example.test/plex.ts", m3uOn);

        host.Plugin.Configuration.EnableMpegTsHlsRemux = false;
        host.Plugin.UpdateConfiguration(host.Plugin.Configuration);
        var remuxOff = ReadJson(service.Get(new GetRightBackClientLineup()));
        AssertRemuxHidden(remuxOff);
        Assert.Contains("https://streams.example.test/plex.ts", remuxOff);

        host.Plugin.Configuration.EnableMpegTsHlsRemux = true;
        host.Plugin.Configuration.AdvertiseRemuxDirectHls = false;
        host.Plugin.UpdateConfiguration(host.Plugin.Configuration);
        var advertiseOff = ReadJson(service.Get(new GetRightBackClientLineup()));
        Assert.Contains("/RightBack/LiveTv/Proxy/hls/plex/11001/live.m3u8", advertiseOff);
        AssertRemuxHidden(advertiseOff);

        var cachedOff = ReadJson(service.Get(new GetRightBackClientLineup()));
        AssertRemuxHidden(cachedOff);

        var m3uAdvertiseOff = ReadText(service.Get(new GetRightBackCombinedM3u()));
        Assert.Contains("/RightBack/LiveTv/Proxy/hls/plex/11001/live.m3u8", m3uAdvertiseOff);
        Assert.DoesNotContain("\"HlsPath\"", m3uAdvertiseOff);
    }

    private static CombinedLiveTvService CreateService(EmbyHost host, string absoluteUri)
    {
        var library = FakeLibrary.Create();
        var repo = DispatchProxy.Create<IItemRepository, FakeRepo>();
        ((FakeRepo)(object)repo).Library = library;
        ((FakeRepo)(object)repo).Chapters = host.Chapters;
        var json = DispatchProxy.Create<IJsonSerializer, FakeJsonSerializer>();
        var request = DispatchProxy.Create<IRequest, FakeRequest>();
        ((FakeRequest)(object)request).AbsoluteUri = absoluteUri;
        ((FakeRequest)(object)request).QueryString["api_key"] = "fake-tuner-key";
        return new CombinedLiveTvService(library.Manager, repo, json) { Request = request };
    }

    private static void AssertRemuxAdvertised(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var plex = Channel(doc, "Plex One");
        Assert.Equal("/RightBack/LiveTv/Proxy/hls/plex/11001/live.m3u8", plex.GetProperty("HlsPath").GetString());
        Assert.Equal("http://media.example.test/emby/RightBack/LiveTv/Proxy/hls/plex/11001/live.m3u8", plex.GetProperty("HlsUrl").GetString());
        Assert.Equal("http://media.example.test/emby/RightBack/LiveTv/Proxy/hls/plex/11001/live.m3u8", plex.GetProperty("StreamUrl").GetString());
        Assert.False(plex.GetProperty("HlsUrl").GetString()!.Contains("api_key", StringComparison.Ordinal));

        var pluto = Channel(doc, "Pluto HLS");
        Assert.Equal("https://streams.example.test/pluto.m3u8", pluto.GetProperty("StreamUrl").GetString());
        Assert.True(IsUnset(pluto, "HlsPath"));
        Assert.True(IsUnset(pluto, "HlsUrl"));
    }

    private static void AssertRemuxHidden(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var plex = Channel(doc, "Plex One");
        Assert.True(IsUnset(plex, "HlsPath"));
        Assert.True(IsUnset(plex, "HlsUrl"));
        var pluto = Channel(doc, "Pluto HLS");
        Assert.True(IsUnset(pluto, "HlsPath"));
        Assert.True(IsUnset(pluto, "HlsUrl"));
    }

    private static JsonElement Channel(JsonDocument doc, string name)
    {
        foreach (var ch in doc.RootElement.GetProperty("Channels").EnumerateArray())
        {
            if (ch.GetProperty("Name").GetString() == name)
            {
                return ch.Clone();
            }
        }
        throw new InvalidOperationException("Channel not found: " + name + " in " + doc.RootElement.GetRawText());
    }

    private static bool IsUnset(JsonElement channel, string name)
    {
        return !channel.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null || value.GetString() == "";
    }

    private static string ReadJson(object result) => ReadText(result);

    private static string ReadText(object result)
    {
        var streaming = Assert.IsType<StreamingHttpResult>(result);
        var field = typeof(StreamingHttpResult).GetField("_body", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var stream = Assert.IsAssignableFrom<Stream>(field!.GetValue(streaming));
        if (stream.CanSeek)
        {
            stream.Position = 0;
        }
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true);
        return reader.ReadToEnd();
    }

    private static void SeedProxyCache(string sourceId, string url, string content)
    {
        var cacheField = typeof(M3uProxyService).GetField("Cache", BindingFlags.NonPublic | BindingFlags.Static);
        var syncField = typeof(M3uProxyService).GetField("CacheSync", BindingFlags.NonPublic | BindingFlags.Static);
        var entryType = typeof(M3uProxyService).GetNestedType("CacheEntry", BindingFlags.NonPublic);
        Assert.NotNull(cacheField);
        Assert.NotNull(syncField);
        Assert.NotNull(entryType);
        var entry = Activator.CreateInstance(entryType!, nonPublic: true)!;
        entryType!.GetField("Url")!.SetValue(entry, url);
        entryType.GetField("Content")!.SetValue(entry, content);
        entryType.GetField("FetchedUtc")!.SetValue(entry, DateTime.UtcNow);
        var cache = cacheField!.GetValue(null)!;
        lock (syncField!.GetValue(null)!)
        {
            cache.GetType().GetProperty("Item")!.SetValue(cache, entry, new object[] { sourceId });
        }
    }
}

internal class FakeRequest : DispatchProxy
{
    public string AbsoluteUri { get; set; } = "";
    public QueryParamCollection QueryString { get; } = new QueryParamCollection();
    public QueryParamCollection Headers { get; } = new QueryParamCollection();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        return targetMethod?.Name switch
        {
            "get_AbsoluteUri" => AbsoluteUri,
            "get_RawUrl" => AbsoluteUri,
            "get_QueryString" => QueryString,
            "get_Headers" => Headers,
            "get_Verb" => "GET",
            "get_HttpMethod" => "GET",
            _ => FakeLibrary.Default(targetMethod?.ReturnType)
        };
    }
}

internal class FakeJsonSerializer : DispatchProxy
{
    private static readonly System.Text.Json.JsonSerializerOptions Options = new System.Text.Json.JsonSerializerOptions
    {
        PropertyNamingPolicy = null,
        PropertyNameCaseInsensitive = true
    };

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var name = targetMethod?.Name ?? "";
        if (name == "SerializeToStream" && args != null && args.Length >= 2 && args[1] is Stream stream)
        {
            JsonSerializer.Serialize(stream, args[0], args[0]?.GetType() ?? typeof(object), Options);
            return null;
        }
        if (name == "SerializeToString")
        {
            return JsonSerializer.Serialize(args?[0], args?[0]?.GetType() ?? typeof(object), Options);
        }
        if (name == "DeserializeFromStream" && args != null && args.Length >= 1 && args[0] is Stream input)
        {
            var type = targetMethod!.IsGenericMethod ? targetMethod.GetGenericArguments()[0] : (Type)args[1]!;
            if (input.CanSeek)
            {
                input.Position = 0;
            }
            return JsonSerializer.Deserialize(input, type, Options);
        }
        if (name == "DeserializeFromString" && args != null && args.Length >= 1 && args[0] is string json)
        {
            var type = targetMethod!.IsGenericMethod ? targetMethod.GetGenericArguments()[0] : (Type)args[1]!;
            return JsonSerializer.Deserialize(json, type, Options);
        }
        return FakeLibrary.Default(targetMethod?.ReturnType);
    }
}
