using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RightBack.Jellyfin.Scanning
{
    [DataContract]
    public sealed class PreviewBreak
    {
        [DataMember(Order = 0)]
        public double Seconds { get; set; }

        [DataMember(Order = 1)]
        public string Timestamp { get; set; }

        [DataMember(Order = 2)]
        public double Confidence { get; set; }

        [DataMember(Order = 3)]
        public string Source { get; set; }
    }

    [DataContract]
    public sealed class PreviewItem
    {
        [DataMember(Order = 0)]
        public string ItemId { get; set; }

        [DataMember(Order = 1)]
        public string Name { get; set; }

        [DataMember(Order = 2)]
        public string Path { get; set; }

        [DataMember(Order = 3)]
        public double DurationSeconds { get; set; }

        [DataMember(Order = 4)]
        public string ExistingChapters { get; set; }

        [DataMember(Order = 5)]
        public string Action { get; set; }

        [DataMember(Order = 6)]
        public List<PreviewBreak> ProposedBreaks { get; set; } = new List<PreviewBreak>();

        [DataMember(Order = 7)]
        public string Error { get; set; }
    }

    [DataContract]
    public sealed class PreviewReport
    {
        [DataMember(Order = 0)]
        public DateTime StartedUtc { get; set; }

        [DataMember(Order = 1)]
        public DateTime FinishedUtc { get; set; }

        [DataMember(Order = 2)]
        public bool DryRunPreviewOnly { get; set; }

        [DataMember(Order = 3)]
        public List<PreviewItem> Items { get; set; } = new List<PreviewItem>();

        public static string FormatTimestamp(double seconds)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00.000}", (int)t.TotalHours, t.Minutes, t.Seconds + t.Milliseconds / 1000.0);
        }

        /// <summary>Writes preview-YYYYMMDD-HHMMSS.json and .txt into the folder. Returns the JSON path.</summary>
        public string Write(string folder)
        {
            Directory.CreateDirectory(folder);
            var stamp = StartedUtc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var jsonPath = Path.Combine(folder, "preview-" + stamp + ".json");
            var txtPath = Path.Combine(folder, "preview-" + stamp + ".txt");

            WriteAtomic(jsonPath, stream =>
            {
                var settings = new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true };
                new DataContractJsonSerializer(typeof(PreviewReport), settings).WriteObject(stream, this);
            });
            File.WriteAllText(txtPath, ToText(), new UTF8Encoding(false));
            return jsonPath;
        }

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("We'll Be Right Back - preview report");
            sb.AppendLine("Started (UTC):  " + StartedUtc.ToString("u", CultureInfo.InvariantCulture));
            sb.AppendLine("Finished (UTC): " + FinishedUtc.ToString("u", CultureInfo.InvariantCulture));
            sb.AppendLine(DryRunPreviewOnly ? "Mode: PREVIEW ONLY (nothing written to Jellyfin's database)" : "Mode: WRITE (break marks saved to Jellyfin's database)");
            sb.AppendLine("Items: " + Items.Count);
            sb.AppendLine();
            foreach (var item in Items)
            {
                sb.AppendLine(item.Name + "  [id " + item.ItemId + "]");
                sb.AppendLine("  Existing chapters: " + item.ExistingChapters);
                sb.AppendLine("  Action: " + item.Action);
                if (!string.IsNullOrEmpty(item.Error))
                {
                    sb.AppendLine("  Error: " + item.Error);
                }
                foreach (var b in item.ProposedBreaks)
                {
                    sb.AppendLine("  Break at " + b.Timestamp + "  confidence " + b.Confidence.ToString("0.00", CultureInfo.InvariantCulture) + "  (" + b.Source + ")");
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        private static void WriteAtomic(string path, Action<Stream> write)
        {
            var temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                write(stream);
            }
            if (File.Exists(path))
            {
                File.Delete(path);
            }
            File.Move(temp, path);
        }
    }
}
