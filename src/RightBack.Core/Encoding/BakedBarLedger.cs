using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace RightBack.Core.Encoding
{
    public static class BakedBarTags
    {
        /// <summary>The video has confirmed baked-in bars. Only videos with this tag are cropped.</summary>
        public const string Confirmed = "BakedBars";

        /// <summary>The plugin cropped the bars out of the file, so players must not crop again. Replaces Confirmed.</summary>
        public const string Cropped = "BakedBarsCropped";

        public static bool Has(IEnumerable<string> tags, string tag)
        {
            return tags != null && tags.Any(t => string.Equals(t?.Trim(), tag, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The tags with one added and one removed (either may be null). All other tags stay.</summary>
        public static string[] Change(IEnumerable<string> tags, string add, string remove)
        {
            var list = (tags ?? new string[0]).Where(t => !string.IsNullOrWhiteSpace(t) && !Has(new[] { t }, remove)).ToList();
            if (add != null && !Has(list, add))
            {
                list.Add(add);
            }
            return list.ToArray();
        }
    }

    public enum BakedBarOutcome
    {
        NoBars = 0,
        Tagged = 1,

        /// <summary>The untouched original of a crop that was undone. New crops delete the original, so this is only for a crop that was later restored.</summary>
        OriginalOfCrop = 2,

        /// <summary>A file this plugin wrote.</summary>
        CropResult = 3,
        ScanFailed = 4,
        CropFailed = 5,

        /// <summary>Tagged, but it must not or need not be cropped.</summary>
        CropDeclined = 6
    }

    public enum BakedBarAction
    {
        None = 0,
        Scan = 1,
        Crop = 2,
        MarkCropped = 3,
        ClearCropped = 4
    }

    [DataContract]
    public sealed class BakedBarRecord
    {
        [DataMember]
        public string Path { get; set; }

        /// <summary>Size and write time. A changed file has no record and starts over.</summary>
        [DataMember]
        public string Signature { get; set; }

        [DataMember]
        public BakedBarOutcome Outcome { get; set; }

        [DataMember]
        public string Reason { get; set; }

        /// <summary>The settings the outcome depends on. Other settings mean a new look.</summary>
        [DataMember]
        public string Settings { get; set; }

        [DataMember]
        public int Attempts { get; set; }

        [DataMember]
        public DateTime Utc { get; set; }

        /// <summary>Tags for the item, kept because a file with a new extension becomes a new Emby item.</summary>
        [DataMember(EmitDefaultValue = false)]
        public string[] Tags { get; set; }
    }

    /// <summary>
    /// What the plugin already knows about each version of each file, so a video is looked at once, a removed tag stays
    /// removed, and an undone crop is not repeated.
    /// </summary>
    [DataContract]
    public sealed class BakedBarLedger
    {
        public const int MaxAttempts = 3;

        [DataMember]
        public List<BakedBarRecord> Records { get; set; } = new List<BakedBarRecord>();

        private Dictionary<string, BakedBarRecord> _byKey;

        private Dictionary<string, BakedBarRecord> ByKey
        {
            get
            {
                if (_byKey == null)
                {
                    _byKey = new Dictionary<string, BakedBarRecord>(StringComparer.Ordinal);
                    foreach (var r in Records) _byKey[Key(r.Path, r.Signature)] = r;
                }
                return _byKey;
            }
        }

        private static string Key(string path, string signature) => signature + "|" + path;

        /// <summary>Null when the file cannot be read.</summary>
        public static string SignatureOf(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                return fi.Exists && fi.Length > 0 ? FormattableString.Invariant($"{fi.Length}|{fi.LastWriteTimeUtc.Ticks}") : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public BakedBarRecord Find(string path, string signature)
        {
            BakedBarRecord r;
            return ByKey.TryGetValue(Key(path, signature), out r) ? r : null;
        }

        public BakedBarRecord Set(string path, string signature, BakedBarOutcome outcome, string reason, string settings, DateTime nowUtc, string[] tags = null)
        {
            var r = Find(path, signature);
            if (r == null)
            {
                r = new BakedBarRecord { Path = path, Signature = signature };
                Records.Add(r);
                ByKey[Key(path, signature)] = r;
            }
            bool failed = outcome == BakedBarOutcome.ScanFailed || outcome == BakedBarOutcome.CropFailed;
            r.Attempts = !failed ? 0 : r.Outcome == outcome && r.Settings == settings ? r.Attempts + 1 : 1;
            r.Outcome = outcome;
            r.Reason = reason;
            r.Settings = settings;
            r.Utc = nowUtc;
            r.Tags = tags;
            return r;
        }

        /// <summary>What to do with one video tonight. A crop always needs the tag.</summary>
        public static BakedBarAction Decide(IEnumerable<string> tags, BakedBarRecord record, string scanSettings, string cropSettings)
        {
            bool confirmed = BakedBarTags.Has(tags, BakedBarTags.Confirmed), cropped = BakedBarTags.Has(tags, BakedBarTags.Cropped);
            var outcome = record?.Outcome;
            if (outcome == BakedBarOutcome.CropResult)
            {
                return confirmed || !cropped ? BakedBarAction.MarkCropped : BakedBarAction.None;
            }
            if (confirmed)
            {
                bool givenUp = outcome == BakedBarOutcome.CropDeclined || (outcome == BakedBarOutcome.CropFailed && record.Attempts >= MaxAttempts);
                return givenUp && record.Settings == cropSettings ? BakedBarAction.None : BakedBarAction.Crop;
            }
            switch (outcome)
            {
                case null:
                    return BakedBarAction.Scan;
                case BakedBarOutcome.OriginalOfCrop:
                    return cropped ? BakedBarAction.ClearCropped : BakedBarAction.None;
                case BakedBarOutcome.NoBars:
                    return record.Settings == scanSettings ? BakedBarAction.None : BakedBarAction.Scan;
                case BakedBarOutcome.ScanFailed:
                    return record.Attempts >= MaxAttempts && record.Settings == scanSettings ? BakedBarAction.None : BakedBarAction.Scan;
                default:
                    // Confirmed earlier and the tag is gone: someone took it off.
                    return BakedBarAction.None;
            }
        }

        /// <summary>The first time of day <paramref name="stopHour"/> after the start. No new file is started after it.</summary>
        public static DateTime StopTime(DateTime startLocal, int stopHour)
        {
            var stop = startLocal.Date.AddHours(stopHour);
            return stop > startLocal ? stop : stop.AddDays(1);
        }

        public static BakedBarLedger Load(string path)
        {
            if (!File.Exists(path))
            {
                return new BakedBarLedger();
            }
            using (var stream = File.OpenRead(path))
            {
                var l = (BakedBarLedger)new DataContractJsonSerializer(typeof(BakedBarLedger)).ReadObject(stream);
                l.Records = (l.Records ?? new List<BakedBarRecord>()).Where(r => r?.Path != null && r.Signature != null).ToList();
                return l;
            }
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                new DataContractJsonSerializer(typeof(BakedBarLedger)).WriteObject(stream, this);
            }
            if (File.Exists(path))
            {
                File.Replace(temp, path, null);
            }
            else
            {
                File.Move(temp, path);
            }
        }
    }
}
