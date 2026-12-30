using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace RightBack.Core.LiveTv
{
    [DataContract]
    public sealed class ChannelMatchOverride
    {
        [DataMember(Name = "key")]
        public string Key { get; set; }

        [DataMember(Name = "channelId")]
        public string ChannelId { get; set; }

        [DataMember(Name = "title")]
        public string Title { get; set; }
    }

    /// <summary>Owner channel choices. These win over automatic matching and survive rescans.</summary>
    public static class ChannelMatchStore
    {
        private static readonly object Sync = new object();
        private static Dictionary<string, ChannelMatchOverride> Overrides = new Dictionary<string, ChannelMatchOverride>(StringComparer.OrdinalIgnoreCase);
        private static string LoadedJson = string.Empty;

        public static void LoadJson(string json)
        {
            json = json ?? string.Empty;
            lock (Sync)
            {
                if (string.Equals(LoadedJson, json, StringComparison.Ordinal))
                {
                    return;
                }
                Overrides = Parse(json);
                LoadedJson = json;
            }
        }

        public static string ToJson()
        {
            lock (Sync)
            {
                var list = new List<ChannelMatchOverride>(Overrides.Values);
                var serializer = new DataContractJsonSerializer(typeof(List<ChannelMatchOverride>));
                using (var ms = new MemoryStream())
                {
                    serializer.WriteObject(ms, list);
                    return System.Text.Encoding.UTF8.GetString(ms.ToArray());
                }
            }
        }

        public static ChannelMatchOverride Find(LiveTvContentItem item)
        {
            var key = SeriesOriginResolver.MatchKey(item);
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }
            lock (Sync)
            {
                ChannelMatchOverride found;
                return Overrides.TryGetValue(key, out found) ? found : null;
            }
        }

        public static void Set(string key, string channelId, string title)
        {
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(channelId))
            {
                return;
            }
            lock (Sync)
            {
                Overrides[key.Trim()] = new ChannelMatchOverride
                {
                    Key = key.Trim(),
                    ChannelId = channelId.Trim(),
                    Title = title
                };
                LoadedJson = null;
            }
        }

        public static void Clear(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return;
            }
            lock (Sync)
            {
                Overrides.Remove(key.Trim());
                LoadedJson = null;
            }
        }

        public static void ResetForTests()
        {
            lock (Sync)
            {
                Overrides = new Dictionary<string, ChannelMatchOverride>(StringComparer.OrdinalIgnoreCase);
                LoadedJson = string.Empty;
            }
        }

        private static Dictionary<string, ChannelMatchOverride> Parse(string json)
        {
            var map = new Dictionary<string, ChannelMatchOverride>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(json))
            {
                return map;
            }
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(List<ChannelMatchOverride>));
                using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                {
                    var list = serializer.ReadObject(ms) as List<ChannelMatchOverride>;
                    if (list == null)
                    {
                        return map;
                    }
                    foreach (var item in list)
                    {
                        if (item != null && !string.IsNullOrWhiteSpace(item.Key) && !string.IsNullOrWhiteSpace(item.ChannelId))
                        {
                            map[item.Key.Trim()] = item;
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
            return map;
        }
    }
}
