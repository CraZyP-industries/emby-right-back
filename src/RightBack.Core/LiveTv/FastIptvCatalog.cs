using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// One curated, verified free legal US FAST/IPTV source shipped with We'll Be Right Back.
    /// Users opt in to the sources they want; nothing is enabled automatically on fresh installs.
    /// </summary>
    [DataContract]
    public sealed class FastIptvCatalogEntry
    {
        [DataMember(Name = "id", Order = 0)]
        public string Id { get; set; }

        [DataMember(Name = "name", Order = 1)]
        public string Name { get; set; }

        [DataMember(Name = "description", Order = 2)]
        public string Description { get; set; }

        [DataMember(Name = "sourceUrl", Order = 3)]
        public string SourceUrl { get; set; }

        [DataMember(Name = "epgUrl", Order = 4)]
        public string EpgUrl { get; set; }

        [DataMember(Name = "reservePreset", Order = 5)]
        public string ReservePreset { get; set; }

        [DataMember(Name = "offset", Order = 6)]
        public int Offset { get; set; }

        [DataMember(Name = "shiftAll", Order = 7)]
        public bool ShiftAll { get; set; }

        [DataMember(Name = "caveat", Order = 8, EmitDefaultValue = false)]
        public string Caveat { get; set; }

        public string ChannelBand => Offset + "-" + (Offset + M3uProxySource.DefaultRangeSize - 1);

        public M3uProxySource ToProxySource()
        {
            return new M3uProxySource
            {
                Id = Id,
                Name = Name,
                SourceUrl = SourceUrl,
                EpgUrl = EpgUrl,
                ReservePreset = string.IsNullOrWhiteSpace(ReservePreset) ? "broadcast" : ReservePreset,
                Offset = Offset,
                ShiftAll = ShiftAll,
                Enabled = true
            };
        }
    }

    public sealed class EffectiveProxySource
    {
        public M3uProxySource Source { get; set; }
        public bool FromCatalog { get; set; }
        public bool HasCustomOverride { get; set; }
    }

    /// <summary>
    /// Curated catalog of 12 verified free legal US FAST/IPTV sources with offset bands
    /// and broadcast reservation (1-99 protected for local channels). Adjacent enabled
    /// sources clamp each band so assigned numbers never enter the next source's offset.
    /// </summary>
    public static class FastIptvCatalog
    {
        private static readonly FastIptvCatalogEntry[] BuiltInEntries = new[]
        {
            new FastIptvCatalogEntry
            {
                Id = "pluto",
                Name = "Pluto TV",
                Description = "Free ad-supported movies, news, sports, and classic TV channels.",
                SourceUrl = "https://i.mjh.nz/PlutoTV/us.m3u8",
                EpgUrl = "https://i.mjh.nz/PlutoTV/us.xml.gz",
                ReservePreset = "broadcast",
                Offset = 5000,
                ShiftAll = false
            },
            new FastIptvCatalogEntry
            {
                Id = "plex",
                Name = "Plex US",
                Description = "Plex Live TV US FAST lineup with movies, news, game shows, and classics.",
                SourceUrl = "https://i.mjh.nz/Plex/us.m3u8",
                EpgUrl = "https://i.mjh.nz/Plex/us.xml.gz",
                ReservePreset = "broadcast",
                Offset = 6000,
                ShiftAll = false
            },
            new FastIptvCatalogEntry
            {
                Id = "xumo",
                Name = "Xumo",
                Description = "400+ US FAST channels including local news, sports, movies, and classic TV.",
                SourceUrl = "https://raw.githubusercontent.com/BuddyChewChew/xumo-playlist-generator/main/playlists/xumo_playlist.m3u",
                EpgUrl = "https://raw.githubusercontent.com/BuddyChewChew/xumo-playlist-generator/main/playlists/xumo_epg.xml.gz",
                ReservePreset = "broadcast",
                Offset = 11000,
                ShiftAll = false
            },
            new FastIptvCatalogEntry
            {
                Id = "tubi",
                Name = "Tubi",
                Description = "US FAST lineup with local news, live sports channels, and classic TV.",
                SourceUrl = "https://raw.githubusercontent.com/BuddyChewChew/Tubi/main/tubi_playlist.m3u",
                EpgUrl = "https://raw.githubusercontent.com/BuddyChewChew/Tubi/main/tubi_epg.xml",
                ReservePreset = "broadcast",
                Offset = 13000,
                ShiftAll = false,
                Caveat = "Stream tokens refresh daily upstream and expire after ~3 days if the community repo stops updating."
            },
            new FastIptvCatalogEntry
            {
                Id = "tcl",
                Name = "TCL TV+",
                Description = "300+ US FAST channels including classic TV, movies, Reuters, and sports.",
                SourceUrl = "https://raw.githubusercontent.com/BuddyChewChew/tcl-playlist-generator/main/tcl.m3u8",
                EpgUrl = "https://raw.githubusercontent.com/BuddyChewChew/tcl-playlist-generator/main/tcl_epg.xml",
                ReservePreset = "broadcast",
                Offset = 15000,
                ShiftAll = false
            },
            new FastIptvCatalogEntry
            {
                Id = "localnow",
                Name = "Local Now",
                Description = "500+ channels heavy on US local news plus classic TV and lifestyle.",
                SourceUrl = "https://raw.githubusercontent.com/BuddyChewChew/fast-channels/main/localnow/localnow.m3u",
                EpgUrl = "https://raw.githubusercontent.com/BuddyChewChew/fast-channels/main/localnow/epg.xml",
                ReservePreset = "broadcast",
                Offset = 17000,
                ShiftAll = false,
                Caveat = "Upstream XMLTV guide only looks a few hours ahead at a time."
            },
            new FastIptvCatalogEntry
            {
                Id = "pbs",
                Name = "PBS",
                Description = "Free US PBS public television 1080p HLS streams (PBS National, PBS Kids, member stations).",
                SourceUrl = "https://raw.githubusercontent.com/iptv-org/iptv/master/streams/us_pbs.m3u",
                EpgUrl = "https://epg.kanya.io/us/guide.xml.gz",
                ReservePreset = "broadcast",
                Offset = 19000,
                ShiftAll = false,
                Caveat = "Shared community EPG covers a subset of stations; remaining channels still play without guide text."
            },
            new FastIptvCatalogEntry
            {
                Id = "lg",
                Name = "LG Channels",
                Description = "LG webOS US FAST channels with movies, news, and entertainment.",
                SourceUrl = "https://raw.githubusercontent.com/BuddyChewChew/fast-channels/main/lg/lg-channels.m3u",
                EpgUrl = "https://raw.githubusercontent.com/BuddyChewChew/fast-channels/main/lg/epg.xml",
                ReservePreset = "broadcast",
                Offset = 21000,
                ShiftAll = true,
                Caveat = "Short ~6-hour upstream guide window; shiftAll is enabled to avoid channel number collisions."
            },
            new FastIptvCatalogEntry
            {
                Id = "vizio",
                Name = "Vizio WatchFree",
                Description = "Vizio WatchFree+ US FAST channels including local news, movies, and classics.",
                SourceUrl = "https://raw.githubusercontent.com/iptv-org/iptv/master/streams/us_vizio.m3u",
                EpgUrl = "https://epg.kanya.io/us/guide.xml.gz",
                ReservePreset = "broadcast",
                Offset = 23000,
                ShiftAll = false,
                Caveat = "Shared community EPG covers a subset of channels."
            },
            new FastIptvCatalogEntry
            {
                Id = "stirr",
                Name = "STIRR",
                Description = "Free US local news, movies, and specialty FAST channels.",
                SourceUrl = "https://raw.githubusercontent.com/iptv-org/iptv/master/streams/us_stirr.m3u",
                EpgUrl = "https://epg.kanya.io/us/guide.xml.gz",
                ReservePreset = "broadcast",
                Offset = 25000,
                ShiftAll = false,
                Caveat = "Shared community EPG covers a subset of channels."
            },
            new FastIptvCatalogEntry
            {
                Id = "firetv",
                Name = "Fire TV",
                Description = "Free Amazon Fire TV US FAST streams.",
                SourceUrl = "https://raw.githubusercontent.com/iptv-org/iptv/master/streams/us_firetv.m3u",
                EpgUrl = "https://epg.kanya.io/us/guide.xml.gz",
                ReservePreset = "broadcast",
                Offset = 27000,
                ShiftAll = false,
                Caveat = "Shared community EPG covers a subset of channels."
            },
            new FastIptvCatalogEntry
            {
                Id = "airy",
                Name = "AIRY",
                Description = "Free US classic TV, comedy, and movie channels from Airy TV.",
                SourceUrl = "https://raw.githubusercontent.com/BuddyChewChew/airy-playlist-generator/main/airy_channels.m3u",
                EpgUrl = "https://raw.githubusercontent.com/BuddyChewChew/airy-playlist-generator/main/airy_channels.xml",
                ReservePreset = "broadcast",
                Offset = 29000,
                ShiftAll = false
            }
        };

        public static IReadOnlyList<FastIptvCatalogEntry> All => BuiltInEntries;

        public static FastIptvCatalogEntry FindById(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }
            string trimmed = id.Trim();
            foreach (var entry in BuiltInEntries)
            {
                if (string.Equals(entry.Id, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }
            return null;
        }

        /// <summary>
        /// Parses EnabledCatalogSourceIds from either a comma/semicolon-separated string (e.g. "xumo,tubi")
        /// or a JSON string array (e.g. ["xumo","tubi"]). Blank returns an empty set (opt-in by default).
        /// </summary>
        public static HashSet<string> ParseEnabledIds(string raw)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return result;
            }
            string trimmed = raw.Trim();
            if (trimmed.StartsWith("[", StringComparison.Ordinal))
            {
                try
                {
                    var serializer = new DataContractJsonSerializer(typeof(List<string>));
                    using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(trimmed)))
                    {
                        var list = (List<string>)serializer.ReadObject(ms);
                        if (list != null)
                        {
                            foreach (var item in list)
                            {
                                string slug = VirtualChannelStore.Slug(item);
                                if (!string.IsNullOrEmpty(slug) && FindById(slug) != null)
                                {
                                    result.Add(slug);
                                }
                            }
                            return result;
                        }
                    }
                }
                catch (Exception)
                {
                    // Fall through to comma-separated parsing.
                }
            }

            var parts = trimmed.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                string slug = VirtualChannelStore.Slug(part);
                if (!string.IsNullOrEmpty(slug) && FindById(slug) != null)
                {
                    result.Add(slug);
                }
            }
            return result;
        }

        /// <summary>
        /// Resolves the effective proxy sources list.
        /// Custom M3uProxySourcesJson entries ALWAYS take precedence over catalog defaults for the same id
        /// (preserving existing Emby setups with 100% backward compatibility).
        /// When a custom entry omits epgUrl and shares an id with a catalog entry, the catalog's default epgUrl
        /// is attached as a fallback so combined XMLTV guide merging works seamlessly.
        /// </summary>
        public static List<EffectiveProxySource> ResolveEffectiveSources(string customSourcesJson, string enabledCatalogSourceIds)
        {
            var result = new List<EffectiveProxySource>();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var custom in M3uProxySourceStore.Parse(customSourcesJson))
            {
                var catalogMatch = FindById(custom.Id);
                if (catalogMatch != null && string.IsNullOrWhiteSpace(custom.EpgUrl))
                {
                    custom.EpgUrl = catalogMatch.EpgUrl;
                }
                seenIds.Add(custom.Id);
                result.Add(new EffectiveProxySource
                {
                    Source = custom,
                    FromCatalog = false,
                    HasCustomOverride = catalogMatch != null
                });
            }

            var enabledCatalog = ParseEnabledIds(enabledCatalogSourceIds);
            foreach (var entry in BuiltInEntries)
            {
                if (!enabledCatalog.Contains(entry.Id) || seenIds.Contains(entry.Id))
                {
                    continue;
                }
                seenIds.Add(entry.Id);
                result.Add(new EffectiveProxySource
                {
                    Source = entry.ToProxySource(),
                    FromCatalog = true,
                    HasCustomOverride = false
                });
            }

            var sources = new List<M3uProxySource>();
            foreach (var item in result)
            {
                if (item != null && item.Source != null)
                {
                    sources.Add(item.Source);
                }
            }
            M3uProxySource.ApplyAdjacentRangeClamps(sources);

            return result;
        }
    }
}
