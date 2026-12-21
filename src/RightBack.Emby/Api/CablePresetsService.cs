using System;
using System.Collections.Generic;
using System.Globalization;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.Lineup;
using RightBack.Core.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/LiveTv/CablePresets", "GET", Summary = "Classic cable channel presets with market-aware suggested channel numbers (admin)")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackCablePresets : IReturn<CablePresetsResponse>
    {
        [ApiMember(Name = "Zip", Description = "US ZIP code of the home market. Blank = the configured default ZIP.", DataType = "string", ParameterType = "query")]
        public string Zip { get; set; }

        [ApiMember(Name = "Dma", Description = "Manual DMA code for border ZIPs.", DataType = "int", ParameterType = "query")]
        public int? Dma { get; set; }

        [ApiMember(Name = "Mode", Description = "digital (200-299), classic-cable (market-aware) or crt-uhf (non-adjacent UHF)", DataType = "string", ParameterType = "query")]
        public string Mode { get; set; }

        [ApiMember(Name = "Provider", Description = "Cable provider id for the home market (see AvailableProviders), for example cablevision-hudson-valley-classic, optimum-hudson, spectrum-nyc or fios-ny. Blank = the saved or default provider.", DataType = "string", ParameterType = "query")]
        public string Provider { get; set; }
    }

    [Route("/RightBack/LiveTv/CablePresets/Apply", "POST", Summary = "Merge selected cable presets into the virtual channel list without removing locals or custom channels (admin)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackCablePresetsApply : IReturn<CablePresetsApplyResponse>
    {
        public string Zip { get; set; }
        public int? Dma { get; set; }
        public string Mode { get; set; }

        /// <summary>Optional cable provider id of the home market (v1.2.1). When given it is also saved as the plugin's cable provider.</summary>
        public string ProviderId { get; set; }

        /// <summary>Preset ids to enable, for example ["mtv","nickelodeon"].</summary>
        public List<string> PresetIds { get; set; }

        /// <summary>Optional preset id -> channel number the user typed. Used unless it collides with a local channel.</summary>
        public Dictionary<string, string> CustomNumbers { get; set; }

        /// <summary>When true (default false), cable preset channels that are not in PresetIds are removed. Locals and custom channels are never removed.</summary>
        public bool? RemoveUnselected { get; set; }

        /// <summary>Default true: if a genre filter matches nothing in the library, play all library content on that channel instead of nothing.</summary>
        public bool? FallbackToAllWhenEmpty { get; set; }
    }

    [Route("/RightBack/LiveTv/Dayparts/ApplyDefaults", "POST", Summary = "Add the default classic-TV dayparts (Saturday Morning Cartoons, Prime Time, Nick at Nite, Weekend Movie Matinee, ...) to local and cable channels (admin)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackDaypartsApplyDefaults : IReturn<DaypartDefaultsResponse>
    {
        /// <summary>Default false: channels that already have dayparts are left alone. True replaces their dayparts with the defaults.</summary>
        public bool? Overwrite { get; set; }
    }

    public sealed class DaypartDefaultsResponse
    {
        /// <summary>Ids of the channels that received default dayparts.</summary>
        public List<string> ChangedIds { get; set; } = new List<string>();

        /// <summary>The saved LiveTvChannelsJson.</summary>
        public string LiveTvChannelsJson { get; set; }
    }

    public sealed class CablePresetDto
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string Tier { get; set; } = "cable";
        public string ContentType { get; set; }
        public string StationAlias { get; set; }
        public string DefaultDecade { get; set; }

        /// <summary>v1.3: default dayparts of this preset, one line per block (for example "Nick at Nite: Every day 21:00-05:00"). Empty when it has none.</summary>
        public List<string> Dayparts { get; set; } = new List<string>();
        public int BreakTargetSeconds { get; set; }
        public List<string> IncludeGenres { get; set; } = new List<string>();
        public List<string> IncludeTags { get; set; } = new List<string>();
        public int DefaultDigitalNumber { get; set; }
        public int DefaultClassicCableNumber { get; set; }

        /// <summary>The selected provider's real dial number for this preset (v1.2.1). Same as the national number when the market has no provider entry.</summary>
        public int ProviderClassicNumber { get; set; }

        /// <summary>Number to use in the requested mode, already moved away from the home-market locals.</summary>
        public string SuggestedNumber { get; set; }

        public bool Shifted { get; set; }
        public string Note { get; set; }

        /// <summary>True when this preset is already in the channel list and enabled.</summary>
        public bool Enabled { get; set; }

        /// <summary>The number it has now in the channel list. Null when it is not there.</summary>
        public string CurrentNumber { get; set; }
    }

    public sealed class CablePresetsResponse
    {
        public string ZipCode { get; set; }
        public int? DmaCode { get; set; }
        public string MarketName { get; set; }
        public string Mode { get; set; }

        /// <summary>Cable providers for the resolved home market, primary first, National Classic Cable last.</summary>
        public List<CableProviderDto> AvailableProviders { get; set; } = new List<CableProviderDto>();

        public string SelectedProviderId { get; set; }
        public string SelectedProviderName { get; set; }
        public string SelectedProviderNote { get; set; }

        /// <summary>Local broadcast numbers of the home market (from the ZIP/DMA lineup).</summary>
        public List<string> MarketLocalNumbers { get; set; } = new List<string>();

        /// <summary>Every number the suggestions avoid: market locals plus other configured channels.</summary>
        public List<string> ReservedNumbers { get; set; } = new List<string>();

        public List<string> Notes { get; set; } = new List<string>();
        public List<CablePresetDto> Presets { get; set; } = new List<CablePresetDto>();
    }

    public sealed class CableProviderDto
    {
        public string ProviderId { get; set; }
        public string ProviderName { get; set; }
        public string MarketName { get; set; }
        public string EraNote { get; set; }
        public bool IsDefault { get; set; }
        public bool IsNationalFallback { get; set; }
    }

    public sealed class CablePresetAssignmentDto
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Number { get; set; }
        public string PreferredNumber { get; set; }
        public bool Shifted { get; set; }
        public bool IsCustom { get; set; }
        public string Note { get; set; }
    }

    public sealed class CablePresetsApplyResponse
    {
        public string Mode { get; set; }
        public string MarketName { get; set; }
        public int? DmaCode { get; set; }
        public string ProviderId { get; set; }
        public string ProviderName { get; set; }
        public List<CablePresetAssignmentDto> Assignments { get; set; } = new List<CablePresetAssignmentDto>();
        public List<string> AddedIds { get; set; } = new List<string>();
        public List<string> UpdatedIds { get; set; } = new List<string>();
        public List<string> RemovedIds { get; set; } = new List<string>();
        public List<string> SkippedIds { get; set; } = new List<string>();
        public List<string> Notes { get; set; } = new List<string>();

        /// <summary>The saved LiveTvChannelsJson.</summary>
        public string LiveTvChannelsJson { get; set; }

        public int TotalChannels { get; set; }
    }

    public class CablePresetsService : IService
    {
        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        /// <summary>Provider for the home market: the requested one, else the saved one if it fits this market, else the market default.</summary>
        internal static CableProviderLineup SelectProvider(int? dmaCode, string requestedId, string savedId)
        {
            var dma = dmaCode?.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(requestedId))
            {
                return CableMarketCatalog.ResolveProvider(dma, requestedId);
            }
            if (CableMarketCatalog.IsProviderForMarket(dma, savedId))
            {
                return CableMarketCatalog.ResolveProvider(dma, savedId);
            }
            return CableMarketCatalog.ResolveProvider(dma, null);
        }

        public object Get(GetRightBackCablePresets request)
        {
            var config = Config;
            var mode = CableChannelCatalog.ParseMode(request.Mode);
            var lineup = MarketLineupHelper.Resolve(Plugin.Instance, request.Zip, request.Dma);
            var provider = SelectProvider(lineup.DmaCode, request.Provider, config.CableProviderId);
            var response = new CablePresetsResponse
            {
                ZipCode = lineup.ZipCode,
                DmaCode = lineup.DmaCode,
                MarketName = lineup.MarketName,
                Mode = CableChannelCatalog.ModeToString(mode)
            };
            response.Notes.AddRange(lineup.Notes);
            var dmaText = lineup.DmaCode?.ToString(CultureInfo.InvariantCulture);
            var providers = CableMarketCatalog.GetProvidersForMarket(dmaText);
            for (int i = 0; i < providers.Count; i++)
            {
                response.AvailableProviders.Add(new CableProviderDto
                {
                    ProviderId = providers[i].ProviderId,
                    ProviderName = providers[i].ProviderName,
                    MarketName = providers[i].IsNationalFallback ? (lineup.MarketName ?? providers[i].MarketName) : providers[i].MarketName,
                    EraNote = providers[i].EraNote,
                    IsDefault = i == 0,
                    IsNationalFallback = providers[i].IsNationalFallback
                });
            }
            response.SelectedProviderId = provider.ProviderId;
            response.SelectedProviderName = provider.ProviderName;
            response.SelectedProviderNote = provider.EraNote;
            if (mode == CableNumberingMode.ClassicCable && provider.IsNationalFallback && lineup.DmaCode.HasValue)
            {
                response.Notes.Add("No cable provider entry for " + (lineup.MarketName ?? "this market") + " yet; using the National Classic Cable dial.");
            }
            foreach (var s in lineup.Stations)
            {
                if (!string.IsNullOrWhiteSpace(s.ChannelNumber))
                {
                    response.MarketLocalNumbers.Add(s.ChannelNumber.Trim());
                }
            }
            response.MarketLocalNumbers = VirtualChannelNumbering.DistinctNumbers(response.MarketLocalNumbers);

            var existing = VirtualChannelStore.Parse(config.LiveTvChannelsJson);
            var byId = new Dictionary<string, VirtualChannelDefinition>(StringComparer.OrdinalIgnoreCase);
            var reserved = new List<string>(response.MarketLocalNumbers);
            foreach (var c in existing)
            {
                byId[c.Id] = c;
                // A cable preset that is already configured is replaced by Apply, so its own number is not "taken".
                if (!(CableChannelCatalog.IsPresetId(c.Id) && c.EffectiveTier == "cable") && !string.IsNullOrWhiteSpace(c.Number))
                {
                    reserved.Add(c.Number.Trim());
                }
            }
            response.ReservedNumbers.AddRange(VirtualChannelNumbering.DistinctNumbers(reserved));

            var all = new List<string>();
            foreach (var p in CableChannelCatalog.All)
            {
                all.Add(p.Id);
            }
            var assigned = new Dictionary<string, CableChannelAssignment>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in CableChannelCatalog.Resolve(all, mode, reserved, null, provider))
            {
                assigned[a.Preset.Id] = a;
            }

            foreach (var p in CableChannelCatalog.All)
            {
                CableChannelAssignment a;
                assigned.TryGetValue(p.Id, out a);
                VirtualChannelDefinition cur;
                bool has = byId.TryGetValue(p.Id, out cur) && cur.EffectiveTier == "cable";
                response.Presets.Add(new CablePresetDto
                {
                    Id = p.Id,
                    Name = p.Name,
                    Description = p.Description,
                    ContentType = p.ContentType,
                    StationAlias = p.StationAlias,
                    DefaultDecade = p.DefaultDecade,
                    Dayparts = DaypartPresets.Summarize(p.Dayparts),
                    BreakTargetSeconds = p.BreakTargetSeconds,
                    IncludeGenres = p.IncludeGenres,
                    IncludeTags = p.IncludeTags,
                    DefaultDigitalNumber = p.DefaultDigitalNumber,
                    DefaultClassicCableNumber = p.DefaultClassicCableNumber,
                    ProviderClassicNumber = CableMarketCatalog.NumberFor(provider, p),
                    SuggestedNumber = a?.Number,
                    Shifted = a != null && a.Shifted,
                    Note = a?.Note,
                    Enabled = has && cur.Enabled,
                    CurrentNumber = has ? cur.Number : null
                });
            }
            return response;
        }

        public object Post(PostRightBackDaypartsApplyDefaults request)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            var config = plugin.Configuration;
            var channels = VirtualChannelStore.Parse(config.LiveTvChannelsJson);
            var changed = DaypartPresets.ApplyDefaults(channels, request.Overwrite == true);
            if (changed.Count > 0)
            {
                config.LiveTvChannelsJson = VirtualChannelStore.ToJson(channels);
                plugin.UpdateConfiguration(config);
            }
            plugin.DebugLog.Info("livetv", "Default dayparts applied to " + changed.Count + " channel(s)" + (request.Overwrite == true ? " (overwrite)" : string.Empty));
            return new DaypartDefaultsResponse { ChangedIds = changed, LiveTvChannelsJson = config.LiveTvChannelsJson };
        }

        public object Post(PostRightBackCablePresetsApply request)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            var config = plugin.Configuration;
            var mode = CableChannelCatalog.ParseMode(request.Mode);
            var lineup = MarketLineupHelper.Resolve(plugin, request.Zip, request.Dma);
            var provider = SelectProvider(lineup.DmaCode, request.ProviderId, config.CableProviderId);

            var marketLocals = new List<string>();
            foreach (var s in lineup.Stations)
            {
                if (!string.IsNullOrWhiteSpace(s.ChannelNumber))
                {
                    marketLocals.Add(s.ChannelNumber.Trim());
                }
            }

            var existing = VirtualChannelStore.Parse(config.LiveTvChannelsJson);
            var result = CableChannelCatalog.Apply(
                existing,
                request.PresetIds,
                mode,
                marketLocals,
                request.CustomNumbers,
                request.RemoveUnselected == true,
                request.FallbackToAllWhenEmpty != false,
                provider);

            if (!string.IsNullOrWhiteSpace(request.ProviderId))
            {
                config.CableProviderId = provider.ProviderId;
            }
            config.LiveTvChannelsJson = VirtualChannelStore.ToJson(result.Channels);
            plugin.UpdateConfiguration(config);
            plugin.DebugLog.Info("livetv", "Cable presets applied (" + CableChannelCatalog.ModeToString(mode) + "): added " + result.AddedIds.Count
                + ", updated " + result.UpdatedIds.Count + ", removed " + result.RemovedIds.Count + ", skipped " + result.SkippedIds.Count
                + ", provider " + provider.ProviderId + ", market " + (lineup.DmaCode?.ToString(CultureInfo.InvariantCulture) ?? "-"));

            var response = new CablePresetsApplyResponse
            {
                Mode = CableChannelCatalog.ModeToString(mode),
                MarketName = lineup.MarketName,
                DmaCode = lineup.DmaCode,
                ProviderId = provider.ProviderId,
                ProviderName = provider.ProviderName,
                AddedIds = result.AddedIds,
                UpdatedIds = result.UpdatedIds,
                RemovedIds = result.RemovedIds,
                SkippedIds = result.SkippedIds,
                Notes = result.Notes,
                LiveTvChannelsJson = config.LiveTvChannelsJson,
                TotalChannels = result.Channels.Count
            };
            foreach (var a in result.Assignments)
            {
                response.Assignments.Add(new CablePresetAssignmentDto
                {
                    Id = a.Preset.Id,
                    Name = a.Preset.Name,
                    Number = a.Number,
                    PreferredNumber = a.PreferredNumber,
                    Shifted = a.Shifted,
                    IsCustom = a.IsCustom,
                    Note = a.Note
                });
            }
            return response;
        }
    }

    /// <summary>Shared ZIP -> DMA -> local lineup lookup, used by /RightBack/Lineup and the cable presets.</summary>
    internal static class MarketLineupHelper
    {
        /// <summary>Shared ZIP/DMA table cache, keyed by (path, last write time UTC).</summary>
        internal static readonly ZipToDmaTableCache ZipTableCache = new ZipToDmaTableCache();

        /// <summary>Uses the given zip / dma, or the configured default ZIP / DMA override when neither is given.</summary>
        internal static ChannelLineup Resolve(Plugin plugin, string zipQuery, int? dmaQuery)
        {
            var config = plugin?.Configuration ?? new PluginConfiguration();
            bool reloaded, fileMissing;
            Exception loadError;
            var table = ZipTableCache.Get(config.ZipDmaTablePath, out reloaded, out fileMissing, out loadError);
            if (reloaded && loadError != null)
            {
                plugin?.DebugLog.Error("lineup", loadError);
            }

            var zip = string.IsNullOrWhiteSpace(zipQuery) ? config.DefaultZipCode : zipQuery;
            int? dma = dmaQuery;
            if (!dma.HasValue && string.IsNullOrWhiteSpace(zipQuery) && !string.IsNullOrWhiteSpace(config.DefaultDmaOverride))
            {
                int parsed;
                if (int.TryParse(config.DefaultDmaOverride.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    dma = parsed;
                }
            }
            return new LineupResolver(table).Resolve(zip, dma, null);
        }
    }
}
