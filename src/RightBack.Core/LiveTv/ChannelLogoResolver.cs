using System;
using RightBack.Core.Lineup;
using RightBack.Core.Weather;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Picks the logo URL a client should load. An explicit channel <c>logoUrl</c> always wins;
    /// otherwise the plugin's built-in PNG path is used.
    /// </summary>
    public static class ChannelLogoResolver
    {
        public static bool HasCustomLogo(VirtualChannelDefinition channel)
        {
            return channel != null && !string.IsNullOrWhiteSpace(channel.LogoUrl);
        }

        /// <summary>Custom logoUrl when set, otherwise the built-in relative PNG path.</summary>
        public static string EffectiveLogoUrl(VirtualChannelDefinition channel)
        {
            if (channel == null)
            {
                return null;
            }
            if (HasCustomLogo(channel))
            {
                return channel.LogoUrl.Trim();
            }
            return ChannelLogoCatalog.RelativePath(ResolveKey(channel));
        }

        public static string ResolveKey(VirtualChannelDefinition channel)
        {
            if (channel == null)
            {
                return "channel";
            }

            var id = ChannelLogoCatalog.NormalizeKey(channel.Id);
            ChannelLogoStyle style;
            if (id != null && ChannelLogoCatalog.TryGetStyle(id, out style))
            {
                if (style.IsLocal)
                {
                    return ChannelLogoCatalog.LocalKey(style.CallSign, string.IsNullOrWhiteSpace(channel.Number) ? style.ChannelNumber : channel.Number);
                }
                return ChannelLogoCatalog.NormalizeKey(style.Key) ?? id;
            }

            var alias = ChannelLogoCatalog.NormalizeKey(channel.StationAlias);
            if (alias != null && ChannelLogoCatalog.TryGetStyle(alias, out style) && !style.IsLocal)
            {
                return ChannelLogoCatalog.NormalizeKey(style.Key) ?? alias;
            }

            string callSign;
            string network;
            ParseLocalIdentity(channel, out callSign, out network);
            if (!string.IsNullOrEmpty(callSign))
            {
                LocalStation station;
                if (ChannelLogoCatalog.TryFindStation(callSign, out station))
                {
                    var number = string.IsNullOrWhiteSpace(channel.Number) ? station.ChannelNumber : channel.Number;
                    var net = string.IsNullOrWhiteSpace(network) ? station.Network : network;
                    // Register-on-the-fly style is generated from the local key even if the number changed.
                    return ChannelLogoCatalog.LocalKey(station.CallSign, number);
                }
                if (channel.EffectiveTier == "local" || LooksLikeCallSign(callSign))
                {
                    return ChannelLogoCatalog.LocalKey(callSign, channel.Number);
                }
            }

            if (string.Equals(channel.Id, WeatherSlideRenderer.WeatherChannelId, StringComparison.OrdinalIgnoreCase))
            {
                return WeatherSlideRenderer.WeatherChannelId;
            }
            if (string.Equals(channel.Id, TvGuideChannelBuilder.ChannelId, StringComparison.OrdinalIgnoreCase))
            {
                return TvGuideChannelBuilder.ChannelId;
            }

            var nameKey = ChannelLogoCatalog.NormalizeKey(channel.Name);
            if (nameKey != null && ChannelLogoCatalog.TryGetStyle(nameKey, out style))
            {
                return ChannelLogoCatalog.NormalizeKey(style.Key) ?? nameKey;
            }

            return id ?? nameKey ?? "channel";
        }

        public static ChannelLogoStyle StyleForChannel(VirtualChannelDefinition channel)
        {
            var key = ResolveKey(channel);
            ChannelLogoStyle style;
            if (ChannelLogoCatalog.TryGetStyle(key, out style))
            {
                var clone = ChannelLogoCatalog.ResolveStyle(key);
                if (clone.IsLocal && channel != null && !string.IsNullOrWhiteSpace(channel.Number)
                    && !string.Equals(clone.ChannelNumber, channel.Number.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return ChannelLogoCatalog.LocalStyle(clone.CallSign, channel.Number, clone.Network);
                }
                return clone;
            }

            string callSign;
            string network;
            ParseLocalIdentity(channel, out callSign, out network);
            if (!string.IsNullOrEmpty(callSign) && (channel.EffectiveTier == "local" || LooksLikeCallSign(callSign)))
            {
                LocalStation station;
                if (string.IsNullOrEmpty(network) && ChannelLogoCatalog.TryFindStation(callSign, out station))
                {
                    network = station.Network;
                }
                return ChannelLogoCatalog.LocalStyle(callSign, channel != null ? channel.Number : null, network);
            }
            return ChannelLogoCatalog.ResolveStyle(key);
        }

        private static void ParseLocalIdentity(VirtualChannelDefinition channel, out string callSign, out string network)
        {
            callSign = null;
            network = null;
            if (channel == null)
            {
                return;
            }

            var name = channel.Name ?? string.Empty;
            int open = name.LastIndexOf('(');
            int close = name.LastIndexOf(')');
            if (open > 0 && close > open)
            {
                callSign = name.Substring(0, open).Trim();
                network = name.Substring(open + 1, close - open - 1).Trim();
            }

            if (string.IsNullOrEmpty(callSign) && !string.IsNullOrWhiteSpace(channel.Id))
            {
                callSign = channel.Id.Trim();
            }

            if (string.IsNullOrEmpty(network) && !string.IsNullOrWhiteSpace(channel.StationAlias))
            {
                var alias = channel.StationAlias.Trim();
                if (IsNetworkToken(alias))
                {
                    network = alias;
                }
            }
        }

        private static bool LooksLikeCallSign(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }
            var s = value.Trim();
            if (s.Length < 3 || s.Length > 5)
            {
                return false;
            }
            char c0 = char.ToUpperInvariant(s[0]);
            if (c0 != 'W' && c0 != 'K')
            {
                return false;
            }
            for (int i = 1; i < s.Length; i++)
            {
                if (!char.IsLetter(s[i]))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsNetworkToken(string alias)
        {
            var n = alias.Trim().ToUpperInvariant();
            return n == "CBS" || n == "NBC" || n == "ABC" || n == "FOX" || n == "CW" || n == "PBS"
                || n == "MNT" || n == "MY" || n == "IND" || n == "ION" || n == "METV";
        }
    }
}
