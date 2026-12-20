using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RightBack.Core.LiveTv
{
    [DataContract]
    internal sealed class StreamHealthPersistenceModel
    {
        [DataMember(Name = "version", Order = 0)]
        public int Version { get; set; } = 1;

        [DataMember(Name = "records", Order = 1)]
        public List<StreamHealthRecord> Records { get; set; } = new List<StreamHealthRecord>();
    }

    /// <summary>
    /// JSON persistence for StreamHealthTracker so stream health survives Emby restarts.
    /// Uses atomic temp-file swap so partial writes never corrupt state.
    /// </summary>
    public static class StreamHealthStore
    {
        public static string DefaultFilePath(string pluginDataFolder)
        {
            if (string.IsNullOrWhiteSpace(pluginDataFolder))
            {
                return string.Empty;
            }
            return Path.Combine(pluginDataFolder, "stream-health.json");
        }

        public static StreamHealthTracker Load(string filePath)
        {
            var tracker = new StreamHealthTracker();
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return tracker;
            }
            try
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                if (bytes.Length == 0)
                {
                    return tracker;
                }
                var serializer = new DataContractJsonSerializer(typeof(StreamHealthPersistenceModel));
                using (var ms = new MemoryStream(bytes))
                {
                    var model = (StreamHealthPersistenceModel)serializer.ReadObject(ms);
                    if (model?.Records != null)
                    {
                        tracker.LoadRecords(model.Records);
                    }
                }
            }
            catch (Exception)
            {
                // Corrupt or unreadable health file: start fresh cleanly.
            }
            return tracker;
        }

        public static void Save(string filePath, StreamHealthTracker tracker)
        {
            if (string.IsNullOrWhiteSpace(filePath) || tracker == null)
            {
                return;
            }
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var model = new StreamHealthPersistenceModel
            {
                Version = 1,
                Records = tracker.SnapshotRecords()
            };

            string tempPath = filePath + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(StreamHealthPersistenceModel));
                using (var ms = new MemoryStream())
                {
                    serializer.WriteObject(ms, model);
                    File.WriteAllBytes(tempPath, ms.ToArray());
                }
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }
                File.Move(tempPath, filePath);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch (Exception)
                {
                }
            }
        }
    }
}
