using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Filler
{
    public enum FillerJobOutcome
    {
        /// <summary>Looked at, nothing to report.</summary>
        Nothing = 0,

        /// <summary>The clip got the job's tag. If the tag is gone later, someone took it off and it stays off.</summary>
        Tagged = 1,

        Measured = 2,

        Failed = 3
    }

    [DataContract]
    public sealed class FillerJobRecord
    {
        [DataMember]
        public string Path { get; set; }

        /// <summary>Size and write time of the file that was looked at.</summary>
        [DataMember]
        public string Signature { get; set; }

        [DataMember]
        public FillerJobOutcome Outcome { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public string Reason { get; set; }

        /// <summary>Version of the rules the outcome depends on. Other rules mean a new look.</summary>
        [DataMember]
        public string Rules { get; set; }

        [DataMember]
        public int Attempts { get; set; }

        [DataMember]
        public DateTime Utc { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public double? Lufs { get; set; }

        [DataMember(EmitDefaultValue = false)]
        public double? PeakDb { get; set; }

        /// <summary>Length of the measured part, from the start of the clip.</summary>
        [DataMember(EmitDefaultValue = false)]
        public double? MeasuredSeconds { get; set; }
    }

    /// <summary>What one overnight filler job knows about each clip, so an unchanged file is looked at once. Safe to read while the job writes.</summary>
    public sealed class FillerJobLedger
    {
        public const int MaxAttempts = 3;

        private readonly object _sync = new object();
        private readonly Dictionary<string, FillerJobRecord> _records = new Dictionary<string, FillerJobRecord>(StringComparer.Ordinal);

        /// <summary>Null when the file is missing, empty or cannot be read.</summary>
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

        public FillerJobRecord Find(string path)
        {
            lock (_sync)
            {
                FillerJobRecord r;
                return path != null && _records.TryGetValue(path, out r) ? r : null;
            }
        }

        public void Set(FillerJobRecord record)
        {
            lock (_sync)
            {
                FillerJobRecord old;
                bool again = _records.TryGetValue(record.Path, out old) && old.Outcome == FillerJobOutcome.Failed
                    && old.Signature == record.Signature && old.Rules == record.Rules;
                record.Attempts = record.Outcome != FillerJobOutcome.Failed ? 0 : again ? old.Attempts + 1 : 1;
                record.Utc = DateTime.UtcNow;
                _records[record.Path] = record;
            }
        }

        /// <summary>True for a new or changed file, other rules, or a failure that may be tried again.</summary>
        public bool NeedsLook(string path, string signature, string rules)
        {
            var r = Find(path);
            return r == null || r.Signature != signature || r.Rules != rules
                || (r.Outcome == FillerJobOutcome.Failed && r.Attempts < MaxAttempts);
        }

        /// <summary>
        /// Stored loudness for what a stream wants to know, or null when the clip must be measured now: not stored, the file changed,
        /// or the airing is so much shorter than the clip that its loudness may differ.
        /// </summary>
        public LoudnessMeasurement LoudnessFor(LoudnessWindow window)
        {
            if (window == null || window.Kind != SegmentKind.Filler || window.StartSeconds > 0.05)
            {
                return null;
            }
            var r = Find(window.MediaPath);
            if (r == null || r.Outcome != FillerJobOutcome.Measured || !r.Lufs.HasValue || !r.PeakDb.HasValue
                || window.DurationSeconds < r.MeasuredSeconds.GetValueOrDefault() / 2
                || r.Signature != SignatureOf(window.MediaPath))
            {
                return null;
            }
            return new LoudnessMeasurement { Lufs = r.Lufs.Value, PeakDb = r.PeakDb.Value };
        }

        /// <summary>The next time of day <paramref name="stopHour"/> after the start.</summary>
        public static DateTime StopTime(DateTime startLocal, int stopHour)
        {
            var stop = startLocal.Date.AddHours(stopHour);
            return stop > startLocal ? stop : stop.AddDays(1);
        }

        public static FillerJobLedger Load(string path)
        {
            var ledger = new FillerJobLedger();
            if (!File.Exists(path))
            {
                return ledger;
            }
            using (var stream = File.OpenRead(path))
            {
                foreach (var r in (FillerJobRecord[])new DataContractJsonSerializer(typeof(FillerJobRecord[])).ReadObject(stream))
                {
                    if (r?.Path != null)
                    {
                        ledger._records[r.Path] = r;
                    }
                }
            }
            return ledger;
        }

        public void Save(string path)
        {
            FillerJobRecord[] all;
            lock (_sync)
            {
                all = _records.Values.ToArray();
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                new DataContractJsonSerializer(typeof(FillerJobRecord[])).WriteObject(stream, all);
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
