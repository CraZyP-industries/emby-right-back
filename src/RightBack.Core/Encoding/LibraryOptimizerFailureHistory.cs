using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace RightBack.Core.Encoding
{
    [DataContract]
    public sealed class LibraryOptimizerFailure
    {
        [DataMember]
        public string Path { get; set; }

        /// <summary>File size, write time and target codecs at the time of the failure. A different value means try again.</summary>
        [DataMember]
        public string Signature { get; set; }

        [DataMember]
        public int Attempts { get; set; }

        [DataMember]
        public DateTime LastFailedUtc { get; set; }

        [DataMember]
        public string Reason { get; set; }
    }

    /// <summary>
    /// Remembers files that could not be converted, so they do not use up the nightly limit every night.
    /// Files that failed go behind files that did not. After MaxAttempts a file is skipped until it or the target codecs
    /// change, or RetryAfter has passed.
    /// </summary>
    [DataContract]
    public sealed class LibraryOptimizerFailureHistory
    {
        public const int MaxAttempts = 3;

        public static readonly TimeSpan RetryAfter = TimeSpan.FromDays(30);

        private static readonly TimeSpan ForgetAfter = TimeSpan.FromDays(180);

        [DataMember]
        public List<LibraryOptimizerFailure> Failures { get; set; } = new List<LibraryOptimizerFailure>();

        public static string Signature(long sizeBytes, long lastWriteUtcTicks, LibraryOptimizerVideoCodec video, LibraryOptimizerAudioCodec audio)
        {
            return FormattableString.Invariant($"{sizeBytes}|{lastWriteUtcTicks}|{LibraryOptimizerAuditor.FormatVideoCodec(video)}|{LibraryOptimizerAuditor.FormatAudioCodec(audio)}");
        }

        /// <summary>Orders the files for tonight and leaves out the ones that keep failing.</summary>
        public List<LibraryAuditItem> SelectCandidates(IEnumerable<LibraryAuditItem> flagged, Func<string, string> currentSignature, DateTime nowUtc, out int skipped)
        {
            skipped = 0;
            var byPath = new Dictionary<string, LibraryOptimizerFailure>(StringComparer.Ordinal);
            foreach (var f in Failures)
            {
                if (f?.Path != null) byPath[f.Path] = f;
            }
            var ranked = new List<KeyValuePair<int, LibraryAuditItem>>();
            foreach (var item in flagged)
            {
                LibraryOptimizerFailure f;
                int attempts = 0;
                if (item.Path != null && byPath.TryGetValue(item.Path, out f) && f.Signature == currentSignature(item.Path))
                {
                    attempts = f.Attempts;
                    if (attempts >= MaxAttempts && nowUtc - f.LastFailedUtc < RetryAfter)
                    {
                        skipped++;
                        continue;
                    }
                }
                ranked.Add(new KeyValuePair<int, LibraryAuditItem>(attempts, item));
            }
            return ranked.OrderBy(x => x.Key).Select(x => x.Value).ToList();
        }

        /// <summary>Adds one failed attempt and returns the number of attempts for this version of the file.</summary>
        public int RecordFailure(string path, string signature, string reason, DateTime nowUtc)
        {
            var f = Failures.Find(x => x.Path == path);
            if (f == null)
            {
                f = new LibraryOptimizerFailure { Path = path };
                Failures.Add(f);
            }
            if (f.Signature != signature)
            {
                f.Signature = signature;
                f.Attempts = 0;
            }
            f.Attempts++;
            f.LastFailedUtc = nowUtc;
            f.Reason = reason;
            Failures.RemoveAll(x => nowUtc - x.LastFailedUtc > ForgetAfter);
            return f.Attempts;
        }


        public static string SerializeJson(LibraryOptimizerFailureHistory history)
        {
            using (var ms = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(LibraryOptimizerFailureHistory)).WriteObject(ms, history);
                return System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static LibraryOptimizerFailureHistory DeserializeJson(string json)
        {
            using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
            {
                var h = (LibraryOptimizerFailureHistory)new DataContractJsonSerializer(typeof(LibraryOptimizerFailureHistory)).ReadObject(ms);
                h.Failures = (h.Failures ?? new List<LibraryOptimizerFailure>()).Where(f => f?.Path != null).ToList();
                return h;
            }
        }
    }
}
