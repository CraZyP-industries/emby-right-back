using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace RightBack.Core.LiveTv
{
    /// <summary>Hardware acceleration mode for virtual Live TV transcoding.</summary>
    public enum HardwareAccelMode
    {
        /// <summary>Probe available encoders and devices: try NVENC -> QSV -> VAAPI -> Software (libx264).</summary>
        Auto = 0,

        /// <summary>Always use CPU software encoding (libx264).</summary>
        Software = 1,

        /// <summary>Use Linux VAAPI (h264_vaapi) via /dev/dri/renderD128 (or configured device).</summary>
        Vaapi = 2,

        /// <summary>Use NVIDIA NVENC (h264_nvenc).</summary>
        Nvenc = 3,

        /// <summary>Use Intel Quick Sync Video (h264_qsv).</summary>
        Qsv = 4
    }

    /// <summary>Snapshot of detected hardware encoders and GPU devices on the Emby host.</summary>
    public sealed class HardwareAccelCapabilities
    {
        public bool HasNvencEncoder { get; set; }

        public bool HasQsvEncoder { get; set; }

        public bool HasVaapiEncoder { get; set; }

        public bool HasNvidiaDevice { get; set; }

        public bool HasVaapiDevice { get; set; }

        public string VaapiDevicePath { get; set; } = HardwareAccelPlanner.DefaultVaapiDevicePath;

        public List<string> DetectedEncoders { get; set; } = new List<string>();

        public DateTime ProbedAtUtc { get; set; }
    }

    /// <summary>Resolved hardware acceleration plan for a Live TV stream.</summary>
    public sealed class HardwareAccelResolution
    {
        public static readonly HardwareAccelResolution SoftwareDefault = new HardwareAccelResolution
        {
            ConfiguredMode = HardwareAccelMode.Software,
            EffectiveMode = HardwareAccelMode.Software,
            FellBackToSoftware = false,
            VaapiDevicePath = HardwareAccelPlanner.DefaultVaapiDevicePath,
            Reason = "Software (libx264) selected."
        };

        public HardwareAccelMode ConfiguredMode { get; set; }

        /// <summary>Always concrete: Software, Vaapi, Nvenc or Qsv (never Auto).</summary>
        public HardwareAccelMode EffectiveMode { get; set; } = HardwareAccelMode.Software;

        /// <summary>True when a specific hardware mode was requested but unavailable, so Software is used instead.</summary>
        public bool FellBackToSoftware { get; set; }

        public string VaapiDevicePath { get; set; } = HardwareAccelPlanner.DefaultVaapiDevicePath;

        public string Reason { get; set; } = string.Empty;

        /// <summary>
        /// v1.7.0: also decode on the GPU (-hwaccel cuda / qsv / vaapi) when the effective mode is NVENC, QSV or VAAPI.
        /// Ignored (software decode) when the effective mode is Software.
        /// </summary>
        public bool EnableHardwareDecode { get; set; }

        /// <summary>Returns a copy with hardware decode switched on or off. Never changes the shared instance.</summary>
        public HardwareAccelResolution WithHardwareDecode(bool enabled)
        {
            return new HardwareAccelResolution
            {
                ConfiguredMode = ConfiguredMode,
                EffectiveMode = EffectiveMode,
                FellBackToSoftware = FellBackToSoftware,
                VaapiDevicePath = VaapiDevicePath,
                Reason = Reason,
                EnableHardwareDecode = enabled && EffectiveMode != HardwareAccelMode.Software && EffectiveMode != HardwareAccelMode.Auto
            };
        }
    }

    /// <summary>
    /// Pure hardware-acceleration planner: parses ffmpeg encoder lists and resolves the effective encoder mode
    /// with guaranteed safe fallback to Software (libx264) when no GPU/device is available.
    /// </summary>
    public static class HardwareAccelPlanner
    {
        public const string DefaultVaapiDevicePath = "/dev/dri/renderD128";

        private static readonly Regex EncoderLinePattern = new Regex(
            @"^\s*[A-Z\.]{6}\s+(h264_(?:nvenc|qsv|vaapi))\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static HardwareAccelMode ParseMode(string value)
        {
            var v = (value ?? string.Empty).Trim().ToLowerInvariant();
            switch (v)
            {
                case "software":
                case "sw":
                case "cpu":
                case "libx264":
                case "none":
                    return HardwareAccelMode.Software;
                case "vaapi":
                    return HardwareAccelMode.Vaapi;
                case "nvenc":
                case "nvidia":
                case "cuda":
                    return HardwareAccelMode.Nvenc;
                case "qsv":
                case "quicksync":
                case "intel":
                    return HardwareAccelMode.Qsv;
                case "auto":
                case "":
                default:
                    return HardwareAccelMode.Auto;
            }
        }

        public static string FormatMode(HardwareAccelMode mode)
        {
            switch (mode)
            {
                case HardwareAccelMode.Software: return "Software";
                case HardwareAccelMode.Vaapi: return "Vaapi";
                case HardwareAccelMode.Nvenc: return "Nvenc";
                case HardwareAccelMode.Qsv: return "Qsv";
                default: return "Auto";
            }
        }

        public static string NormalizeVaapiDevicePath(string path)
        {
            var trimmed = (path ?? string.Empty).Trim();
            return string.IsNullOrEmpty(trimmed) ? DefaultVaapiDevicePath : trimmed;
        }

        /// <summary>Parses output from <c>ffmpeg -hide_banner -encoders</c> and returns detected H.264 HW encoders.</summary>
        public static List<string> ParseFfmpegEncoders(string encodersOutput)
        {
            var found = new List<string>();
            if (string.IsNullOrWhiteSpace(encodersOutput))
            {
                return found;
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var reader = new StringReader(encodersOutput))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var match = EncoderLinePattern.Match(line);
                    if (match.Success)
                    {
                        var enc = match.Groups[1].Value.ToLowerInvariant();
                        if (seen.Add(enc))
                        {
                            found.Add(enc);
                        }
                    }
                }
            }
            found.Sort(StringComparer.OrdinalIgnoreCase);
            return found;
        }

        /// <summary>
        /// Resolves the effective hardware acceleration mode from user configuration and probed capabilities.
        /// Never returns <see cref="HardwareAccelMode.Auto"/>; always falls back cleanly to Software if hardware is unavailable.
        /// </summary>
        public static HardwareAccelResolution Resolve(HardwareAccelMode configuredMode, HardwareAccelCapabilities capabilities)
        {
            var caps = capabilities ?? new HardwareAccelCapabilities();
            var devicePath = NormalizeVaapiDevicePath(caps.VaapiDevicePath);

            bool nvencReady = caps.HasNvencEncoder && caps.HasNvidiaDevice;
            bool qsvReady = caps.HasQsvEncoder && caps.HasVaapiDevice;
            bool vaapiReady = caps.HasVaapiEncoder && caps.HasVaapiDevice;

            switch (configuredMode)
            {
                case HardwareAccelMode.Software:
                    return new HardwareAccelResolution
                    {
                        ConfiguredMode = HardwareAccelMode.Software,
                        EffectiveMode = HardwareAccelMode.Software,
                        FellBackToSoftware = false,
                        VaapiDevicePath = devicePath,
                        Reason = "Software (libx264) configured."
                    };

                case HardwareAccelMode.Nvenc:
                    if (nvencReady)
                    {
                        return new HardwareAccelResolution
                        {
                            ConfiguredMode = HardwareAccelMode.Nvenc,
                            EffectiveMode = HardwareAccelMode.Nvenc,
                            FellBackToSoftware = false,
                            VaapiDevicePath = devicePath,
                            Reason = "NVENC active (h264_nvenc + NVIDIA GPU detected)."
                        };
                    }
                    return Fallback(HardwareAccelMode.Nvenc, devicePath,
                        !caps.HasNvencEncoder ? "h264_nvenc encoder not in ffmpeg" : "no NVIDIA GPU device found");

                case HardwareAccelMode.Qsv:
                    if (qsvReady)
                    {
                        return new HardwareAccelResolution
                        {
                            ConfiguredMode = HardwareAccelMode.Qsv,
                            EffectiveMode = HardwareAccelMode.Qsv,
                            FellBackToSoftware = false,
                            VaapiDevicePath = devicePath,
                            Reason = "QSV active (h264_qsv + " + devicePath + " detected)."
                        };
                    }
                    return Fallback(HardwareAccelMode.Qsv, devicePath,
                        !caps.HasQsvEncoder ? "h264_qsv encoder not in ffmpeg" : devicePath + " not found");

                case HardwareAccelMode.Vaapi:
                    if (vaapiReady)
                    {
                        return new HardwareAccelResolution
                        {
                            ConfiguredMode = HardwareAccelMode.Vaapi,
                            EffectiveMode = HardwareAccelMode.Vaapi,
                            FellBackToSoftware = false,
                            VaapiDevicePath = devicePath,
                            Reason = "VAAPI active (h264_vaapi + " + devicePath + " detected)."
                        };
                    }
                    return Fallback(HardwareAccelMode.Vaapi, devicePath,
                        !caps.HasVaapiEncoder ? "h264_vaapi encoder not in ffmpeg" : devicePath + " not found");

                case HardwareAccelMode.Auto:
                default:
                    if (nvencReady)
                    {
                        return new HardwareAccelResolution
                        {
                            ConfiguredMode = HardwareAccelMode.Auto,
                            EffectiveMode = HardwareAccelMode.Nvenc,
                            FellBackToSoftware = false,
                            VaapiDevicePath = devicePath,
                            Reason = "Auto-selected NVENC (h264_nvenc + NVIDIA GPU detected)."
                        };
                    }
                    if (qsvReady)
                    {
                        return new HardwareAccelResolution
                        {
                            ConfiguredMode = HardwareAccelMode.Auto,
                            EffectiveMode = HardwareAccelMode.Qsv,
                            FellBackToSoftware = false,
                            VaapiDevicePath = devicePath,
                            Reason = "Auto-selected QSV (h264_qsv + " + devicePath + " detected)."
                        };
                    }
                    if (vaapiReady)
                    {
                        return new HardwareAccelResolution
                        {
                            ConfiguredMode = HardwareAccelMode.Auto,
                            EffectiveMode = HardwareAccelMode.Vaapi,
                            FellBackToSoftware = false,
                            VaapiDevicePath = devicePath,
                            Reason = "Auto-selected VAAPI (h264_vaapi + " + devicePath + " detected)."
                        };
                    }
                    return new HardwareAccelResolution
                    {
                        ConfiguredMode = HardwareAccelMode.Auto,
                        EffectiveMode = HardwareAccelMode.Software,
                        FellBackToSoftware = false,
                        VaapiDevicePath = devicePath,
                        Reason = "Auto-selected Software (libx264): no usable GPU device (" + devicePath + " or NVIDIA) found."
                    };
            }
        }

        private static HardwareAccelResolution Fallback(HardwareAccelMode requested, string devicePath, string missing)
        {
            return new HardwareAccelResolution
            {
                ConfiguredMode = requested,
                EffectiveMode = HardwareAccelMode.Software,
                FellBackToSoftware = true,
                VaapiDevicePath = devicePath,
                Reason = "Requested " + FormatMode(requested) + " unavailable (" + missing + "); fell back to Software (libx264)."
            };
        }
    }

    /// <summary>
    /// Cached hardware acceleration prober with injectable OS checks for unit testing.
    /// </summary>
    public sealed class HardwareAccelProbe
    {
        public static readonly HardwareAccelProbe Shared = new HardwareAccelProbe(staleWindow: TimeSpan.FromHours(24));

        private readonly Func<string, bool> _fileExists;
        private readonly Func<string, string> _runFfmpegEncoders;
        private readonly Func<bool> _checkNvidiaSmi;
        private readonly Func<DateTime> _clock;
        private readonly TimeSpan _cacheTtl;
        private readonly TimeSpan _staleWindow;
        private readonly Action<Action> _runInBackground;
        private readonly HashSet<string> _refreshing = new HashSet<string>(StringComparer.Ordinal);

        private readonly object _sync = new object();
        private readonly Dictionary<string, HardwareAccelCapabilities> _cache = new Dictionary<string, HardwareAccelCapabilities>(StringComparer.Ordinal);

        public HardwareAccelProbe(
            Func<string, bool> fileExists = null,
            Func<string, string> runFfmpegEncoders = null,
            Func<bool> checkNvidiaSmi = null,
            Func<DateTime> clock = null,
            TimeSpan? cacheTtl = null,
            TimeSpan? staleWindow = null,
            Action<Action> runInBackground = null)
        {
            _staleWindow = staleWindow ?? TimeSpan.Zero;
            _runInBackground = runInBackground ?? (work => System.Threading.Tasks.Task.Run(work));
            _fileExists = fileExists ?? DefaultFileExists;
            _runFfmpegEncoders = runFfmpegEncoders ?? DefaultRunFfmpegEncoders;
            _checkNvidiaSmi = checkNvidiaSmi ?? DefaultCheckNvidiaSmi;
            _clock = clock ?? (() => DateTime.UtcNow);
            _cacheTtl = cacheTtl ?? TimeSpan.FromMinutes(5);
        }

        /// <summary>
        /// Cached capabilities. An expired result is still returned at once for the stale window (24 hours on <see cref="Shared"/>)
        /// while one background probe replaces it, so a channel start never waits for ffmpeg -encoders or nvidia-smi.
        /// </summary>
        public HardwareAccelCapabilities Probe(string ffmpegPath, string vaapiDevicePath = null, bool forceRefresh = false)
        {
            var normalizedDevice = HardwareAccelPlanner.NormalizeVaapiDevicePath(vaapiDevicePath);
            var key = (ffmpegPath ?? string.Empty).Trim() + "|" + normalizedDevice;
            var now = _clock();

            if (!forceRefresh)
            {
                lock (_sync)
                {
                    HardwareAccelCapabilities cached;
                    if (_cache.TryGetValue(key, out cached))
                    {
                        var age = now - cached.ProbedAtUtc;
                        if (age < _cacheTtl)
                        {
                            return cached;
                        }
                        if (age < _cacheTtl + _staleWindow)
                        {
                            if (_refreshing.Add(key))
                            {
                                _runInBackground(() =>
                                {
                                    try
                                    {
                                        Probe(ffmpegPath, vaapiDevicePath, true);
                                    }
                                    finally
                                    {
                                        lock (_sync)
                                        {
                                            _refreshing.Remove(key);
                                        }
                                    }
                                });
                            }
                            return cached;
                        }
                    }
                }
            }

            string encodersOut = string.Empty;
            try
            {
                if (!string.IsNullOrWhiteSpace(ffmpegPath))
                {
                    encodersOut = _runFfmpegEncoders(ffmpegPath) ?? string.Empty;
                }
            }
            catch (Exception)
            {
                encodersOut = string.Empty;
            }

            var encoders = HardwareAccelPlanner.ParseFfmpegEncoders(encodersOut);
            bool hasNvencEnc = encoders.Exists(e => string.Equals(e, "h264_nvenc", StringComparison.OrdinalIgnoreCase));
            bool hasQsvEnc = encoders.Exists(e => string.Equals(e, "h264_qsv", StringComparison.OrdinalIgnoreCase));
            bool hasVaapiEnc = encoders.Exists(e => string.Equals(e, "h264_vaapi", StringComparison.OrdinalIgnoreCase));

            bool hasVaapiDev = false;
            try
            {
                hasVaapiDev = _fileExists(normalizedDevice);
            }
            catch (Exception)
            {
                hasVaapiDev = false;
            }

            bool hasNvidiaDev = false;
            try
            {
                hasNvidiaDev = _fileExists("/dev/nvidia0") || _fileExists("/dev/nvidiactl") || _checkNvidiaSmi();
            }
            catch (Exception)
            {
                hasNvidiaDev = false;
            }

            var result = new HardwareAccelCapabilities
            {
                HasNvencEncoder = hasNvencEnc,
                HasQsvEncoder = hasQsvEnc,
                HasVaapiEncoder = hasVaapiEnc,
                HasNvidiaDevice = hasNvidiaDev,
                HasVaapiDevice = hasVaapiDev,
                VaapiDevicePath = normalizedDevice,
                DetectedEncoders = encoders,
                ProbedAtUtc = now
            };

            lock (_sync)
            {
                _cache[key] = result;
            }
            return result;
        }

        public HardwareAccelResolution Resolve(string ffmpegPath, string configuredMode, string vaapiDevicePath = null, bool forceRefresh = false)
        {
            var mode = HardwareAccelPlanner.ParseMode(configuredMode);
            if (mode == HardwareAccelMode.Software)
            {
                return new HardwareAccelResolution
                {
                    ConfiguredMode = HardwareAccelMode.Software,
                    EffectiveMode = HardwareAccelMode.Software,
                    FellBackToSoftware = false,
                    VaapiDevicePath = HardwareAccelPlanner.NormalizeVaapiDevicePath(vaapiDevicePath),
                    Reason = "Software (libx264) configured."
                };
            }
            var caps = Probe(ffmpegPath, vaapiDevicePath, forceRefresh);
            return HardwareAccelPlanner.Resolve(mode, caps);
        }

        public void ClearCache()
        {
            lock (_sync)
            {
                _cache.Clear();
            }
        }

        private static bool DefaultFileExists(string path)
        {
            return !string.IsNullOrWhiteSpace(path) && File.Exists(path);
        }

        private static string DefaultRunFfmpegEncoders(string ffmpegPath)
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = "-hide_banner -encoders",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var p = Process.Start(psi))
            {
                if (p == null)
                {
                    return string.Empty;
                }
                var stdout = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(5000))
                {
                    try { p.Kill(); } catch (Exception) { }
                }
                return stdout ?? string.Empty;
            }
        }

        private static bool DefaultCheckNvidiaSmi()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "nvidia-smi",
                    Arguments = "-L",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        return false;
                    }
                    var stdout = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(3000))
                    {
                        try { p.Kill(); } catch (Exception) { }
                        return false;
                    }
                    return p.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout) &&
                           stdout.IndexOf("GPU", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
