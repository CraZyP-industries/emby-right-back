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

        [DataMember(Name = "chapters")]
        public List<FfprobeChapter> Chapters { get; set; }
    }

    [DataContract]
    internal sealed class FfprobeChapter
    {
        [DataMember(Name = "id")]
        public long? Id { get; set; }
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

        [DataMember(Name = "bit_rate")]
        public string BitRate { get; set; }

        [DataMember(Name = "avg_frame_rate")]
        public string AvgFrameRate { get; set; }

        [DataMember(Name = "r_frame_rate")]
        public string RFrameRate { get; set; }

        [DataMember(Name = "disposition")]
        public FfprobeDisposition Disposition { get; set; }

        [DataMember(Name = "color_primaries")]
        public string ColorPrimaries { get; set; }

        [DataMember(Name = "color_transfer")]
        public string ColorTransfer { get; set; }

        [DataMember(Name = "color_space")]
        public string ColorSpace { get; set; }

        [DataMember(Name = "side_data_list")]
        public List<FfprobeSideData> SideData { get; set; }
    }

    [DataContract]
    internal sealed class FfprobeSideData
    {
        [DataMember(Name = "side_data_type")]
        public string Type { get; set; }

        [DataMember(Name = "rotation")]
        public double? Rotation { get; set; }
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

        [DataMember(Name = "bit_rate")]
        public string BitRate { get; set; }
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
            long formatBitrate;
            if (long.TryParse(doc.Format?.BitRate, NumberStyles.Integer, CultureInfo.InvariantCulture, out formatBitrate) && formatBitrate > 0)
            {
                info.BitrateBps = formatBitrate;
            }
            if (doc.Chapters != null)
            {
                info.ChapterCount = doc.Chapters.Count;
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
                        info.ColorPrimaries = s.ColorPrimaries;
                        info.ColorTransfer = s.ColorTransfer;
                        info.ColorSpace = s.ColorSpace;
                        info.IsHdr = s.ColorTransfer == "smpte2084" || s.ColorTransfer == "arib-std-b67"
                            || (s.SideData != null && s.SideData.Exists(d => d?.Type != null && d.Type.IndexOf("DOVI", StringComparison.OrdinalIgnoreCase) >= 0));
                        info.IsRotated = s.SideData != null && s.SideData.Exists(d => d?.Rotation != null && d.Rotation.Value != 0);
                        long vbr;
                        if (long.TryParse(s.BitRate, NumberStyles.Integer, CultureInfo.InvariantCulture, out vbr) && vbr > 0)
                        {
                            info.VideoBitrateBps = vbr;
                        }
                        info.FrameRate = ParseFrameRate(s.AvgFrameRate);
                        if (info.FrameRate <= 0)
                        {
                            info.FrameRate = ParseFrameRate(s.RFrameRate);
                        }
                        if (info.DurationSeconds <= 0)
                        {
                            info.DurationSeconds = ParseDouble(s.Duration);
                        }
                    }
                    else if (string.Equals(s.CodecType, "audio", StringComparison.OrdinalIgnoreCase))
                    {
                        info.AudioStreamCount++;
                        if (!string.IsNullOrWhiteSpace(s.CodecName))
                        {
                            info.AudioCodecs.Add(s.CodecName);
                        }
                        if (!info.HasAudio)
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
                    else if (string.Equals(s.CodecType, "subtitle", StringComparison.OrdinalIgnoreCase))
                    {
                        info.SubtitleStreamCount++;
                    }
                }
            }
            if (info.BitrateBps <= 0 && info.FileSizeBytes > 0 && info.DurationSeconds > 0)
            {
                info.BitrateBps = (long)(info.FileSizeBytes * 8.0 / info.DurationSeconds);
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

        public static double ParseFrameRate(string rate)
        {
            if (string.IsNullOrWhiteSpace(rate))
            {
                return 0;
            }
            var parts = rate.Trim().Split('/');
            if (parts.Length == 2)
            {
                double n = ParseDouble(parts[0]);
                double d = ParseDouble(parts[1]);
                return n > 0 && d > 0 ? n / d : 0;
            }
            return ParseDouble(rate);
        }

        /// <summary>
        /// Computes the maximum gap (in seconds) between consecutive video keyframes from ffprobe CSV output
        /// (<c>-select_streams v:0 -show_entries packet=pts_time,flags -of csv=p=0</c>). Lines without flags count as keyframes.
        /// With a single keyframe the gap runs to the end of the file (<paramref name="durationSeconds"/>).
        /// Returns null when there is no keyframe, or only one and the duration is unknown.
        /// </summary>
        public static double? ParseMaxKeyframeIntervalSeconds(string csvOutput, double durationSeconds = 0)
        {
            if (string.IsNullOrWhiteSpace(csvOutput))
            {
                return null;
            }
            double? prev = null;
            double maxGap = 0;
            int count = 0;
            var lines = csvOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var raw in lines)
            {
                var line = raw.Trim().TrimEnd(',');
                int comma = line.IndexOf(',');
                if (comma >= 0)
                {
                    if (line.IndexOf('K', comma) < 0)
                    {
                        continue;
                    }
                    line = line.Substring(0, comma);
                }
                if (string.IsNullOrEmpty(line))
                {
                    continue;
                }
                double t;
                if (!double.TryParse(line, NumberStyles.Float, CultureInfo.InvariantCulture, out t) || double.IsNaN(t) || double.IsInfinity(t))
                {
                    continue;
                }
                count++;
                if (prev.HasValue)
                {
                    double gap = t - prev.Value;
                    if (gap > maxGap)
                    {
                        maxGap = gap;
                    }
                }
                prev = t;
            }
            if (count == 1 && durationSeconds > prev.Value)
            {
                return durationSeconds - prev.Value;
            }
            return count >= 2 ? (double?)maxGap : null;
        }
    }
}
