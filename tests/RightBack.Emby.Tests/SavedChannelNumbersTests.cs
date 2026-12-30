using System.Xml.Serialization;
using RightBack.Core.LiveTv;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Tests;

[Collection("EmbyLiveTvScheduleSource")]
public class SavedChannelNumbersTests
{
    [Fact]
    public void FreshSettings_MigrateAndSaveOnce_SecondLoadDoesNotSave()
    {
        using var fresh = new EmbyHost();
        Assert.False(fresh.Plugin.Configuration.LetteredChannelNumbersMigrated);
        Assert.Equal(0, fresh.ConfigurationSaves);
        LiveTvScheduleSource.Channels(fresh.Plugin.Configuration);
        Assert.True(fresh.Plugin.Configuration.LetteredChannelNumbersMigrated);
        Assert.Equal(1, fresh.ConfigurationSaves);
        Assert.True(ReadSaved(fresh.Plugin.ConfigurationFilePath).LetteredChannelNumbersMigrated);
        LiveTvScheduleSource.Channels(fresh.Plugin.Configuration);
        Assert.Equal(1, fresh.ConfigurationSaves);

        // The same migration also converts and persists previously saved lettered channels.
        var initial = VirtualChannelStore.ToJson(new[]
        {
            new VirtualChannelDefinition { Id = "paramount-plus-2a", Number = "2A", Name = "Paramount+", ContentType = "Episode" }
        });
        using var host = new EmbyHost(initial);
        Assert.False(host.Plugin.Configuration.LetteredChannelNumbersMigrated);
        Assert.Equal(0, host.ConfigurationSaves);

        var first = LiveTvScheduleSource.Channels(host.Plugin.Configuration);
        Assert.Equal("2.1", Assert.Single(first).Number);
        Assert.True(host.Plugin.Configuration.LetteredChannelNumbersMigrated);
        Assert.Equal(1, host.ConfigurationSaves);

        var path = host.Plugin.ConfigurationFilePath;
        Assert.Equal(Path.Combine(host.Root, "configurations", "RightBack.Emby.xml"), path);
        var saved = ReadSaved(path);
        Assert.True(saved.LetteredChannelNumbersMigrated);
        var channel = Assert.Single(VirtualChannelStore.Parse(saved.LiveTvChannelsJson));
        Assert.Equal("paramount-plus-2a", channel.Id);
        Assert.Equal("2.1", channel.Number);
        var savedBytes = File.ReadAllBytes(path);

        var second = LiveTvScheduleSource.Channels(host.Plugin.Configuration);
        Assert.Equal("2.1", Assert.Single(second).Number);
        Assert.Equal("2.1", Assert.Single(LiveTvScheduleSource.Channels(saved)).Number);
        Assert.Equal(1, host.ConfigurationSaves);
        Assert.Equal(savedBytes, File.ReadAllBytes(path));
    }

    private static PluginConfiguration ReadSaved(string path)
    {
        using var stream = File.OpenRead(path);
        return (PluginConfiguration)new XmlSerializer(typeof(PluginConfiguration)).Deserialize(stream)!;
    }
}
