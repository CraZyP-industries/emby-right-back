using System;
using System.Collections.Generic;
using System.Globalization;

namespace RightBack.Core.LiveTv
{
    /// <summary>One cable provider's dial for one home market (v1.2.1).</summary>
    public sealed class CableProviderLineup
    {
        public string ProviderId { get; set; }
        public string ProviderName { get; set; }

        /// <summary>DMA code as text (for example "501"). Empty for the national fallback.</summary>
        public string DmaCode { get; set; } = string.Empty;

        public string MarketName { get; set; }

        /// <summary>Where the numbers come from and which era / lineup they describe.</summary>
        public string EraNote { get; set; }

        /// <summary>True for the generic National Classic Cable dial.</summary>
        public bool IsNationalFallback { get; set; }

        /// <summary>
        /// Preset ids this lineup source did not list (for example premium HBO on a basic-cable table). They use the
        /// National Classic Cable number. Empty when the source covers all 14 presets.
        /// </summary>
        public List<string> FallbackPresetIds { get; set; } = new List<string>();

        /// <summary>Preset id -> the provider's channel number for that network (standard-definition / base dial).</summary>
        public Dictionary<string, int> ChannelNumbers { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Real hometown cable dials per home market (DMA), so Classic Cable numbering matches what people actually tuned.
    /// Numbers come from published provider lineups (see EraNote on each entry and the README for the sources).
    /// A DMA or provider without an entry here falls back to the National Classic Cable dial.
    /// </summary>
    public static class CableMarketCatalog
    {
        public const string NationalProviderId = "national-classic";

        // Order of numbers: mtv, vh1, nickelodeon, cartoon-network, disney-channel, comedy-central, usa-network, tnt, tbs,
        // syfy, discovery, classic-movies (HBO), classic-sports (ESPN), tv-land.
        private static readonly string[] Ids =
        {
            "mtv", "vh1", "nickelodeon", "cartoon-network", "disney-channel", "comedy-central", "usa-network",
            "tnt", "tbs", "syfy", "discovery", "classic-movies", "classic-sports", "tv-land"
        };

        private static readonly List<CableProviderLineup> Lineups = Build();

        /// <summary>
        /// Providers for a DMA, primary provider first, then the National Classic Cable fallback last.
        /// An unknown or blank DMA returns just the national fallback.
        /// </summary>
        public static List<CableProviderLineup> GetProvidersForMarket(string dmaCode)
        {
            var list = new List<CableProviderLineup>();
            var key = NormalizeDma(dmaCode);
            if (key != null)
            {
                foreach (var l in Lineups)
                {
                    if (l.DmaCode == key)
                    {
                        list.Add(Copy(l));
                    }
                }
            }
            list.Add(National());
            return list;
        }

        /// <summary>
        /// The provider for a market. A known providerId of that market wins, otherwise the market's primary provider,
        /// otherwise the National Classic Cable fallback. Never returns null.
        /// </summary>
        public static CableProviderLineup ResolveProvider(string dmaCode, string providerId = null)
        {
            var providers = GetProvidersForMarket(dmaCode);
            var want = (providerId ?? string.Empty).Trim();
            if (want.Length > 0)
            {
                foreach (var p in providers)
                {
                    if (string.Equals(p.ProviderId, want, StringComparison.OrdinalIgnoreCase))
                    {
                        return p;
                    }
                }
            }
            return providers[0];
        }

        /// <summary>True when the provider id belongs to that market (or is the national fallback).</summary>
        public static bool IsProviderForMarket(string dmaCode, string providerId)
        {
            if (string.IsNullOrWhiteSpace(providerId))
            {
                return false;
            }
            foreach (var p in GetProvidersForMarket(dmaCode))
            {
                if (string.Equals(p.ProviderId, providerId.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>The generic dial built from the catalog's DefaultClassicCableNumber values.</summary>
        public static CableProviderLineup National()
        {
            var n = new CableProviderLineup
            {
                ProviderId = NationalProviderId,
                ProviderName = "National Classic Cable",
                DmaCode = string.Empty,
                MarketName = "Any market",
                IsNationalFallback = true,
                EraNote = "Generic classic cable dial (25 Nick, 33 MTV, ...) used when your market has no provider entry yet."
            };
            foreach (var p in CableChannelCatalog.All)
            {
                n.ChannelNumbers[p.Id] = p.DefaultClassicCableNumber;
            }
            return n;
        }

        /// <summary>The number a provider uses for a preset, or the national number when the provider does not list it.</summary>
        public static int NumberFor(CableProviderLineup provider, CableChannelPreset preset)
        {
            int n;
            if (provider != null && provider.ChannelNumbers != null && provider.ChannelNumbers.TryGetValue(preset.Id, out n) && n > 0)
            {
                return n;
            }
            return preset.DefaultClassicCableNumber;
        }

        private static string NormalizeDma(string dmaCode)
        {
            int v;
            if (!string.IsNullOrWhiteSpace(dmaCode) && int.TryParse(dmaCode.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out v))
            {
                return v.ToString(CultureInfo.InvariantCulture);
            }
            return null;
        }

        private static CableProviderLineup Copy(CableProviderLineup l)
        {
            return new CableProviderLineup
            {
                ProviderId = l.ProviderId,
                ProviderName = l.ProviderName,
                DmaCode = l.DmaCode,
                MarketName = l.MarketName,
                EraNote = l.EraNote,
                IsNationalFallback = l.IsNationalFallback,
                FallbackPresetIds = new List<string>(l.FallbackPresetIds),
                ChannelNumbers = new Dictionary<string, int>(l.ChannelNumbers, StringComparer.OrdinalIgnoreCase)
            };
        }

        private static CableProviderLineup L(string id, string name, string dma, string market, string era, params int[] numbers)
        {
            var l = new CableProviderLineup { ProviderId = id, ProviderName = name, DmaCode = dma, MarketName = market, EraNote = era };
            for (int i = 0; i < Ids.Length; i++)
            {
                if (numbers[i] > 0)
                {
                    l.ChannelNumbers[Ids[i]] = numbers[i];
                    continue;
                }
                // 0 = the source did not list this network: use the national classic number and record it.
                l.FallbackPresetIds.Add(Ids[i]);
                l.ChannelNumbers[Ids[i]] = NationalNumber(Ids[i]);
            }
            return l;
        }

        private static int NationalNumber(string presetId)
        {
            foreach (var p in CableChannelCatalog.All)
            {
                if (string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase))
                {
                    return p.DefaultClassicCableNumber;
                }
            }
            return 0;
        }

        private static List<CableProviderLineup> Build()
        {
            const string fios = "Verizon Fios official channel guide, effective August 2017 (base standard-definition dial; same numbers across the Fios footprint). Classic Movies = HBO, Classic Sports = ESPN.";
            return new List<CableProviderLineup>
            {
                // ---- New York, DMA 501. Classic Cablevision Hudson Valley is the primary (default) provider, then Optimum 2026. ----
                L("cablevision-hudson-valley-classic", "Cablevision Hudson Valley (Classic 90s/2000s)", "501", "New York, NY",
                    "Cablevision / Optimum Dutchess County (Wappingers Falls system) channel lineup as printed from optimum.com on 3/26/2009 (filed as Exhibit 1 to Cablevision's Town of Lloyd franchise renewal, NY DPS). Pre-Optimum-2026 dial: Nickelodeon 33 (2026: 121), Sci-Fi 48 (Syfy 68), HBO 82 (301), Disney Channel 56 (31). The other ten slots are unchanged in 2026. Classic Movies = HBO, Classic Sports = ESPN.",
                    53, 52, 33, 32, 56, 50, 38, 37, 39, 48, 27, 82, 36, 34),
                L("optimum-hudson", "Optimum (Cablevision) Hudson Valley", "501", "New York, NY",
                    "Optimum 'Hudson' residential channel guide, effective Jan 1 2026 (cross-checked with the Optimum Bronx lineup, Dec 2026). Classic Movies = HBO, Classic Sports = ESPN.",
                    53, 52, 121, 32, 31, 50, 38, 37, 39, 68, 27, 301, 36, 34),
                L("spectrum-nyc", "Spectrum (Time Warner Cable) NYC", "501", "New York, NY",
                    "Spectrum / TWC Southern Manhattan residential lineup, checked Dec 15 2026 (main channel numbers, not the 100/200-series duplicates). Classic Movies = HBO, Classic Sports = ESPN.",
                    20, 19, 6, 61, 49, 45, 16, 3, 8, 17, 66, 511, 28, 85),
                L("fios-ny", "Verizon Fios New York", "501", "New York, NY", fios,
                    210, 217, 252, 257, 250, 190, 50, 51, 52, 180, 120, 400, 70, 241),

                // ---- Chicago, DMA 602. Classic Comcast 2004 dial is the primary (default) provider, then Xfinity 2026. ----
                L("comcast-chicago-classic", "Comcast Chicago (Classic 2004)", "602", "Chicago, IL",
                    "Comcast Chicago-area channel lineup effective 01/13/2004 (Basic + Expanded Basic table, listing WBBM 2 / WFLD 32 / WMAQ 5 / WLS 7; College of DuPage access on 18), as transcribed at chronomaddox.com/heuer/articles/model_tables/comcast.html. Community-hosted copy, not a Comcast or municipal document. HBO is a premium channel and is not in that table, so Classic Movies keeps the National Classic Cable number (55). Classic Sports = ESPN.",
                    60, 61, 31, 32, 33, 47, 34, 35, 29, 63, 43, 0, 51, 30),
                L("xfinity-chicago", "Comcast Xfinity Chicago (2026)", "602", "Chicago, IL",
                    "Xfinity Chicago (Area 1) lineup, standard-definition column, checked Dec 18 2026. Classic Movies = HBO, Classic Sports = ESPN.",
                    76, 74, 54, 56, 55, 72, 39, 32, 33, 160, 46, 550, 3, 163),

                // ---- Boston, DMA 506 ----
                L("xfinity-boston", "Comcast Xfinity Boston", "506", "Boston, MA",
                    "Comcast Xfinity cable lineup published by the City of Somerville, MA (classic Expanded Basic / Digital Premium dial). Classic Movies = HBO, Classic Sports = ESPN.",
                    28, 29, 25, 60, 24, 61, 35, 33, 31, 62, 39, 301, 49, 64),

                // ---- Philadelphia, DMA 504 ----
                L("comcast-philadelphia-classic", "Comcast Philadelphia (Classic mid-2005)", "504", "Philadelphia, PA",
                    "Comcast Philadelphia lineup from mid-2005 (analog 2-94 dial, Cartoon Network 83, HBO 301), transcribed in the RadioDiscussions Retro Cable thread 'Comcast Philadelphia Lineup mid-2005' (posted Nov 13 2021). Community transcription, not a Comcast or municipal document. Classic Movies = HBO, Classic Sports = ESPN.",
                    13, 26, 33, 83, 34, 40, 5, 36, 2, 58, 19, 301, 7, 67),

                // ---- Los Angeles, DMA 803 ----
                L("twc-la-conejo-classic", "Time Warner Cable Conejo Valley (ex-Adelphia, Classic mid-2000s)", "803", "Los Angeles, CA",
                    "Time Warner Cable channel line-up (ex-Adelphia 'Adelphia Channel' on 12) for the Conejo Valley / Thousand Oaks system, Ventura County, inside the LA DMA, published by Cal Lutheran ITS (callutheran.edu/its/technology/timewarner_channelineup.html, undated, mid-2000s). It is one LA-area system, not the whole market. HBO is premium and not in that table, so Classic Movies keeps the National Classic Cable number (55). Classic Sports = ESPN.",
                    37, 38, 63, 66, 65, 62, 58, 51, 52, 59, 67, 0, 39, 75),

                // ---- Washington, DC, DMA 511 ----
                L("fios-dc", "Verizon Fios Washington DC", "511", "Washington, DC", fios,
                    210, 217, 252, 257, 250, 190, 50, 51, 52, 180, 120, 400, 70, 241)
            };
        }
    }
}
