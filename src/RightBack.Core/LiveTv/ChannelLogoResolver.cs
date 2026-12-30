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

            var era = StationEraCatalog.FindForChannel(channel);
            if (era != null)
            {
                var logoNumber = !string.IsNullOrWhiteSpace(era.ShippedNumber) ? era.ShippedNumber : (era.Number ?? channel.Number);
                var eraKey = ChannelLogoCatalog.LocalKey(era.CallSign ?? era.Name ?? era.Id, logoNumber);
                ChannelLogoCatalog.RememberLocalStyle(ChannelLogoCatalog.LocalStyle(era.CallSign ?? era.Name, logoNumber, era.LogoNetwork ?? era.Brand));
                return eraKey;
            }
            if (string.Equals(channel.StationAlias, "fox5plus", StringComparison.OrdinalIgnoreCase)
                || ((channel.Name ?? string.Empty).IndexOf("Fox 5+", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                ChannelLogoCatalog.RememberLocalStyle(ChannelLogoCatalog.LocalStyle("FOX 5+", channel.Number ?? "9", "FOX5PLUS"));
                return "fox-5-plus";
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
                    var net = PreferNetwork(network, station.Network);
                    var key = ChannelLogoCatalog.LocalKey(station.CallSign, number);
                    ChannelLogoCatalog.RememberLocalStyle(ChannelLogoCatalog.LocalStyle(station.CallSign, number, net));
                    return key;
                }
                if (channel.EffectiveTier == "local" || LooksLikeCallSign(callSign))
                {
                    var key = ChannelLogoCatalog.LocalKey(callSign, channel.Number);
                    ChannelLogoCatalog.RememberLocalStyle(ChannelLogoCatalog.LocalStyle(callSign, channel.Number, network));
                    return key;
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
                string parsedCall;
                string parsedNetwork;
                ParseLocalIdentity(channel, out parsedCall, out parsedNetwork);
                var network = PreferNetwork(parsedNetwork, clone.Network);
                if (clone.IsLocal && channel != null && !string.IsNullOrWhiteSpace(channel.Number)
                    && !string.Equals(clone.ChannelNumber, channel.Number.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    var local = ChannelLogoCatalog.LocalStyle(clone.CallSign, channel.Number, network);
                    ChannelLogoCatalog.RememberLocalStyle(local);
                    return local;
                }
                if (clone.IsLocal && !string.IsNullOrWhiteSpace(network)
                    && !string.Equals(ChannelLogoCatalog.NormalizeNetwork(clone.Network), ChannelLogoCatalog.NormalizeNetwork(network), StringComparison.OrdinalIgnoreCase)
                    && string.IsNullOrWhiteSpace(clone.Network))
                {
                    var local = ChannelLogoCatalog.LocalStyle(clone.CallSign, clone.ChannelNumber, network);
                    ChannelLogoCatalog.RememberLocalStyle(local);
                    return local;
                }
                return clone;
            }

            string callSign;
            string networkFromChannel;
            ParseLocalIdentity(channel, out callSign, out networkFromChannel);
            if (!string.IsNullOrEmpty(callSign) && (channel.EffectiveTier == "local" || LooksLikeCallSign(callSign)))
            {
                LocalStation station;
                if (ChannelLogoCatalog.TryFindStation(callSign, out station))
                {
                    callSign = station.CallSign;
                    networkFromChannel = PreferNetwork(networkFromChannel, station.Network);
                }
                var local = ChannelLogoCatalog.LocalStyle(callSign, channel != null ? channel.Number : null, networkFromChannel);
                ChannelLogoCatalog.RememberLocalStyle(local);
                return local;
            }
            return ChannelLogoCatalog.ResolveStyle(key);
        }

        internal static void ParseLocalIdentity(VirtualChannelDefinition channel, out string callSign, out string network)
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
                var token = name.Substring(open + 1, close - open - 1).Trim();
                if (ChannelLogoCatalog.IsKnownNetwork(token) || LooksLikeNetworkMetadata(token))
                {
                    network = ChannelLogoCatalog.NormalizeNetwork(token);
                }
            }

            if (string.IsNullOrEmpty(callSign) && !string.IsNullOrWhiteSpace(channel.Id))
            {
                callSign = channel.Id.Trim();
            }

            callSign = ChannelLogoCatalog.CleanCallSign(callSign) ?? callSign;

            if (string.IsNullOrEmpty(network) && !string.IsNullOrWhiteSpace(channel.StationAlias))
            {
                var alias = channel.StationAlias.Trim();
                if (IsNetworkToken(alias))
                {
                    network = ChannelLogoCatalog.NormalizeNetwork(alias);
                }
            }

            if (string.IsNullOrEmpty(network) && !string.IsNullOrWhiteSpace(channel.Name))
            {
                network = NetworkFromFreeText(channel.Name);
            }
        }

        private static string PreferNetwork(string parsed, string stationNetwork)
        {
            if (!string.IsNullOrWhiteSpace(parsed))
            {
                return parsed;
            }
            return stationNetwork;
        }

        private static bool LooksLikeCallSign(string value)
        {
            var s = ChannelLogoCatalog.CleanCallSign(value) ?? value;
            if (string.IsNullOrWhiteSpace(s))
            {
                return false;
            }
            s = s.Trim();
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
            return ChannelLogoCatalog.IsKnownNetwork(alias);
        }

        private static bool LooksLikeNetworkMetadata(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return false;
            }
            var n = ChannelLogoCatalog.NormalizeNetwork(token);
            if (ChannelLogoCatalog.IsKnownNetwork(n))
            {
                return true;
            }
            if (n == null || n.Length < 2 || n.Length > 16)
            {
                return false;
            }
            for (int i = 0; i < n.Length; i++)
            {
                char ch = n[i];
                if (!char.IsLetter(ch) && ch != ' ' && ch != '&')
                {
                    return false;
                }
            }
            return true;
        }

        private static string NetworkFromFreeText(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }
            var upper = name.ToUpperInvariant();
            string[] tokens = { "NBC", "CBS", "ABC", "FOX", "PBS", "CW", "MYNETWORKTV", "MYNET", "ION", "METV" };
            foreach (var token in tokens)
            {
                if (ContainsToken(upper, token))
                {
                    return ChannelLogoCatalog.NormalizeNetwork(token);
                }
            }
            return null;
        }

        private static bool ContainsToken(string text, string token)
        {
            int idx = 0;
            while (idx <= text.Length - token.Length)
            {
                int found = text.IndexOf(token, idx, StringComparison.Ordinal);
                if (found < 0)
                {
                    return false;
                }
                bool startOk = found == 0 || !char.IsLetterOrDigit(text[found - 1]);
                int end = found + token.Length;
                bool endOk = end >= text.Length || !char.IsLetterOrDigit(text[end]);
                if (startOk && endOk)
                {
                    return true;
                }
                idx = found + 1;
            }
            return false;
        }
    }
}
