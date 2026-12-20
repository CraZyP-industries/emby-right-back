using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RightBack.Core.Encoding
{
    [DataContract]
    internal sealed class FfprobeDoc
    {
        [DataMember(Name = "streams")]
        public List<FfprobeStream> Streams { get; set; }

        [DataMember(Name = "format")]
        public FfprobeFormat Format { get; set; }
    }

    [DataContract]
    internal sealed class FfprobeStream
    {
        [DataMember(Name = "codec_type")]
        public string CodecType { get; set; }

        [DataMember(Name = "codec_name")]
        public string CodecName { get; set; }

        [DataMember(Name = "pix_fmt")]
        public string PixelFormat { get; set; }

        [DataMember(Name = "field_order")]
        public string FieldOrder { get; set; }

        [DataMember(Name = "width")]
        public int? Width { get; set; }

        [DataMember(Name = "height")]
        public int? Height { get; set; }

        [DataMember(Name = "sample_aspect_ratio")]
        public string SampleAspectRatio { get; set; }

        [DataMember(Name = "channels")]
        public int? Channels { get; set; }

        [DataMember(Name = "sample_rate")]
        public string SampleRate { get; set; }

        [DataMember(Name = "duration")]
        public string Duration { get; set; }

        [DataMember(Name = "disposition")]
        public FfprobeDisposition Disposition { get; set; }
    }

    [DataContract]
    internal sealed class FfprobeDisposition
    {
        [DataMember(Name = "attached_pic")]
        public int? AttachedPic { get; set; }
    }

    [DataContract]
    internal sealed class FfprobeFormat
    {
        [DataMember(Name = "format_name")]
        public string FormatName { get; set; }

        [DataMember(Name = "duration")]
        public string Duration { get; set; }

        [DataMember(Name = "size")]
        public string Size { get; set; }
    }

    /// <summary>Parses ffprobe JSON (-print_format json -show_format -show_streams) into MediaProbeInfo.</summary>
    public static class FfprobeJsonParser
    {
        public static MediaProbeInfo Parse(string path, string json)
        {
            var info = new MediaProbeInfo { Path = path, Source = "ffprobe" };
            if (string.IsNullOrWhiteSpace(json))
            {
                info.ProbeFailed = true;
                info.ProbeError = "empty ffprobe output";
                return info;
            }
            FfprobeDoc doc;
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(FfprobeDoc));
                using (var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                {
                    doc = (FfprobeDoc)serializer.ReadObject(stream);
                }
            }
            catch (Exception ex)
            {
                info.ProbeFailed = true;
                info.ProbeError = "invalid ffprobe JSON: " + ex.Message;
                return info;
            }
            if (doc == null)
            {
                info.ProbeFailed = true;
                info.ProbeError = "empty ffprobe JSON";
                return info;
            }
            info.HasStreamMetadata = true;
            info.Container = doc.Format?.FormatName;
            info.DurationSeconds = ParseDouble(doc.Format?.Duration);
            long size;
            if (long.TryParse(doc.Format?.Size, NumberStyles.Integer, CultureInfo.InvariantCulture, out size))
            {
                info.FileSizeBytes = size;
            }
            if (doc.Streams != null)
            {
                foreach (var s in doc.Streams)
                {
                    if (s == null)
                    {
                        continue;
                    }
                    if (!info.HasVideo && string.Equals(s.CodecType, "video", StringComparison.OrdinalIgnoreCase)
                        && !(s.Disposition != null && s.Disposition.AttachedPic == 1))
                    {
                        info.HasVideo = true;
                        info.VideoCodec = s.CodecName;
                        info.PixelFormat = s.PixelFormat;
                        info.Width = s.Width ?? 0;
                        info.Height = s.Height ?? 0;
                        info.IsInterlaced = IsInterlacedOrder(s.FieldOrder);
                        ParseSar(s.SampleAspectRatio, info);
                        if (info.DurationSeconds <= 0)
                        {
                            info.DurationSeconds = ParseDouble(s.Duration);
                        }
                    }
                    else if (!info.HasAudio && string.Equals(s.CodecType, "audio", StringComparison.OrdinalIgnoreCase))
                    {
                        info.HasAudio = true;
                        info.AudioCodec = s.CodecName;
                        info.AudioChannels = s.Channels;
                        int rate;
                        if (int.TryParse(s.SampleRate, NumberStyles.Integer, CultureInfo.InvariantCulture, out rate))
                        {
                            info.AudioSampleRate = rate;
                        }
                    }
                }
            }
            return info;
        }

        public static bool IsInterlacedOrder(string fieldOrder)
        {
            var f = (fieldOrder ?? string.Empty).Trim().ToLowerInvariant();
            return f == "tt" || f == "bb" || f == "tb" || f == "bt";
        }

        private static void ParseSar(string sar, MediaProbeInfo info)
        {
            if (string.IsNullOrWhiteSpace(sar))
            {
                return;
            }
            var parts = sar.Split(':');
            int n, d;
            if (parts.Length == 2
                && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out n)
                && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out d)
                && n > 0 && d > 0)
            {
                info.SarNum = n;
                info.SarDen = d;
            }
        }

        private static double ParseDouble(string s)
        {
            double v;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : 0;
        }
    }
}
