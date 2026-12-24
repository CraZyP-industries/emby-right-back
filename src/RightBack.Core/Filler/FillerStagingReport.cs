using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace RightBack.Core.Filler
{
    [DataContract]
    public sealed class FillerStagingItemReport
    {
        [DataMember]
        public string Path { get; set; }

        [DataMember]
        public string Action { get; set; }

        [DataMember]
        public string Bucket { get; set; }

        [DataMember]
        public string DestinationPath { get; set; }

        [DataMember]
        public double DurationSeconds { get; set; }

        [DataMember]
        public bool Accepted { get; set; }

        [DataMember]
        public bool Refused { get; set; }

        [DataMember]
        public List<string> Reasons { get; set; } = new List<string>();

        [DataMember]
        public string Message { get; set; }
    }

    [DataContract]
    public sealed class FillerStagingReport
    {
        [DataMember]
        public DateTime StartedUtc { get; set; }

        [DataMember]
        public DateTime FinishedUtc { get; set; }

        [DataMember]
        public bool DryRun { get; set; }

        [DataMember]
        public bool AllowCopyFromReadOnly { get; set; }

        [DataMember]
        public int MaxClipSeconds { get; set; }

        [DataMember]
        public string InboxPath { get; set; }

        [DataMember]
        public string ReviewRoot { get; set; }

        [DataMember]
        public string AcceptedRoot { get; set; }

        [DataMember]
        public int Considered { get; set; }

        [DataMember]
        public int Accepted { get; set; }

        [DataMember]
        public int Flagged { get; set; }

        [DataMember]
        public int Moved { get; set; }

        [DataMember]
        public int Copied { get; set; }

        [DataMember]
        public int Refused { get; set; }

        [DataMember]
        public int SkippedGrowing { get; set; }

        [DataMember]
        public string Summary { get; set; }

        [DataMember]
        public List<FillerStagingItemReport> Items { get; set; } = new List<FillerStagingItemReport>();

        public string ToJson()
        {
            var serializer = new DataContractJsonSerializer(typeof(FillerStagingReport));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, this);
                return System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static FillerStagingReport FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }
            var serializer = new DataContractJsonSerializer(typeof(FillerStagingReport));
            using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
            {
                return serializer.ReadObject(ms) as FillerStagingReport;
            }
        }

        public static string WritePreview(string reportDirectory, FillerStagingReport report)
        {
            if (report == null || string.IsNullOrWhiteSpace(reportDirectory))
            {
                return null;
            }
            Directory.CreateDirectory(reportDirectory);
            var name = "preview-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json";
            var path = Path.Combine(reportDirectory, name);
            File.WriteAllText(path, report.ToJson());
            return path;
        }

        public static FillerStagingReport ReadLatest(string reportDirectory)
        {
            if (string.IsNullOrWhiteSpace(reportDirectory) || !Directory.Exists(reportDirectory))
            {
                return null;
            }
            string latest = null;
            DateTime latestTime = DateTime.MinValue;
            foreach (var file in Directory.GetFiles(reportDirectory, "preview-*.json"))
            {
                var t = File.GetLastWriteTimeUtc(file);
                if (latest == null || t > latestTime)
                {
                    latest = file;
                    latestTime = t;
                }
            }
            if (latest == null)
            {
                return null;
            }
            return FromJson(File.ReadAllText(latest));
        }
    }
}
