using System.Collections.Generic;
using RightBack.Core.LiveTv;

namespace RightBack.Jellyfin.LiveTv
{
    /// <summary>Rewrites shipped lettered channel numbers once and saves the lineup.</summary>
    internal static class SavedChannelNumbers
    {
        public static void EnsureMigrated(PluginConfiguration config, List<VirtualChannelDefinition> channels)
        {
            if (config == null || config.LetteredChannelNumbersMigrated || channels == null)
            {
                return;
            }
            var plugin = Plugin.Instance;
            if (plugin == null)
            {
                return;
            }
            if (!string.IsNullOrWhiteSpace(config.LiveTvChannelsJson))
            {
                var result = LetteredChannelNumberMigration.Apply(channels);
                if (result.Changed)
                {
                    config.LiveTvChannelsJson = VirtualChannelStore.ToJson(channels);
                }
                config.LetteredChannelNumberMigrationNotes = string.Join(" ", result.Conflicts);
            }
            config.LetteredChannelNumbersMigrated = true;
            plugin.SaveConfiguration();
        }
    }
}
