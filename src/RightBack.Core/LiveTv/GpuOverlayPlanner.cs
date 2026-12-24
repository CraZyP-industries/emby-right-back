using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Chooses overlay_vaapi, overlay_cuda, overlay_qsv or overlay_vulkan from probed ffmpeg filters,
    /// and falls back to the CPU overlay filter when a GPU filter or device is missing.
    /// </summary>
    public static class GpuOverlayPlanner
    {
        private static readonly Regex FilterLinePattern = new Regex(
            @"^\s*[TSC\.]{3}\s+(overlay(?:_vaapi|_cuda|_qsv|_vulkan)?|hwupload_cuda)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static List<string> ParseFfmpegFilters(string filtersOutput)
        {
            var found = new List<string>();
            if (string.IsNullOrWhiteSpace(filtersOutput))
            {
                return found;
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var reader = new StringReader(filtersOutput))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var match = FilterLinePattern.Match(line);
                    if (match.Success)
                    {
                        var name = match.Groups[1].Value.ToLowerInvariant();
                        if (seen.Add(name))
                        {
                            found.Add(name);
                        }
                    }
                }
            }
            found.Sort(StringComparer.OrdinalIgnoreCase);
            return found;
        }

        public static GpuOverlayCapabilities FromFilterList(IList<string> filters, bool hasVulkanDevice)
        {
            var caps = new GpuOverlayCapabilities
            {
                HasVulkanDevice = hasVulkanDevice,
                ProbedAtUtc = DateTime.UtcNow
            };
            if (filters == null)
            {
                return caps;
            }
            foreach (var f in filters)
            {
                if (string.Equals(f, "overlay_vaapi", StringComparison.OrdinalIgnoreCase)) caps.HasOverlayVaapi = true;
                else if (string.Equals(f, "overlay_cuda", StringComparison.OrdinalIgnoreCase)) caps.HasOverlayCuda = true;
                else if (string.Equals(f, "overlay_qsv", StringComparison.OrdinalIgnoreCase)) caps.HasOverlayQsv = true;
                else if (string.Equals(f, "overlay_vulkan", StringComparison.OrdinalIgnoreCase)) caps.HasOverlayVulkan = true;
                else if (string.Equals(f, "hwupload_cuda", StringComparison.OrdinalIgnoreCase)) caps.HasHwuploadCuda = true;
            }
            return caps;
        }

        /// <summary>
        /// Resolves the overlay backend. GPU compositing stays off unless <paramref name="settings"/> asks for it.
        /// A missing filter or device always falls back to Software.
        /// </summary>
        public static GpuOverlayResolution Resolve(
            LiveTvOverlaySettings settings,
            HardwareAccelResolution hwAccel,
            HardwareAccelCapabilities hwCaps,
            GpuOverlayCapabilities overlayCaps)
        {
            settings = settings ?? LiveTvOverlaySettings.Default;
            overlayCaps = overlayCaps ?? new GpuOverlayCapabilities();
            hwCaps = hwCaps ?? new HardwareAccelCapabilities();
            var encoder = hwAccel != null ? hwAccel.EffectiveMode : HardwareAccelMode.Software;
            if (encoder == HardwareAccelMode.Auto)
            {
                encoder = HardwareAccelMode.Software;
            }

            if (!settings.Enabled || !settings.EnableGpuOverlayCompositing)
            {
                return new GpuOverlayResolution
                {
                    RequestedBackend = GpuOverlayBackend.Software,
                    EffectiveBackend = GpuOverlayBackend.Software,
                    UsedSoftwareFallback = false,
                    Reason = settings.Enabled
                        ? "Broadcast overlays on; GPU overlay compositing is off, so the CPU overlay filter is used."
                        : "Broadcast overlays are off."
                };
            }

            var requestedName = LiveTvOverlaySettings.NormalizeBackend(settings.GpuBackend);
            GpuOverlayBackend requested;
            if (requestedName == LiveTvOverlaySettings.BackendAuto)
            {
                requested = PreferForEncoder(encoder);
            }
            else
            {
                requested = LiveTvOverlaySettings.ParseBackend(requestedName);
            }

            if (requested == GpuOverlayBackend.Software)
            {
                return new GpuOverlayResolution
                {
                    RequestedBackend = GpuOverlayBackend.Software,
                    EffectiveBackend = GpuOverlayBackend.Software,
                    Reason = "CPU overlay configured."
                };
            }

            string missing;
            if (IsReady(requested, encoder, hwCaps, overlayCaps, out missing))
            {
                return new GpuOverlayResolution
                {
                    RequestedBackend = requested,
                    EffectiveBackend = requested,
                    UsedSoftwareFallback = false,
                    Reason = LiveTvOverlaySettings.FormatBackend(requested) + " overlay active."
                };
            }

            if (requestedName == LiveTvOverlaySettings.BackendAuto)
            {
                foreach (var candidate in AutoOrder(encoder))
                {
                    if (candidate == requested)
                    {
                        continue;
                    }
                    if (IsReady(candidate, encoder, hwCaps, overlayCaps, out missing))
                    {
                        return new GpuOverlayResolution
                        {
                            RequestedBackend = requested,
                            EffectiveBackend = candidate,
                            UsedSoftwareFallback = false,
                            Reason = "Auto-selected " + LiveTvOverlaySettings.FormatBackend(candidate) + " overlay."
                        };
                    }
                }
            }

            return new GpuOverlayResolution
            {
                RequestedBackend = requested,
                EffectiveBackend = GpuOverlayBackend.Software,
                UsedSoftwareFallback = true,
                Reason = "Requested " + LiveTvOverlaySettings.FormatBackend(requested) + " overlay unavailable (" + missing + "); fell back to CPU overlay."
            };
        }

        public static string OverlayFilterName(GpuOverlayBackend backend)
        {
            switch (backend)
            {
                case GpuOverlayBackend.Vaapi: return "overlay_vaapi";
                case GpuOverlayBackend.Cuda: return "overlay_cuda";
                case GpuOverlayBackend.Qsv: return "overlay_qsv";
                case GpuOverlayBackend.Vulkan: return "overlay_vulkan";
                default: return "overlay";
            }
        }

        /// <summary>ffmpeg device flags placed before -i when a GPU overlay backend needs them.</summary>
        public static string BuildDeviceArguments(GpuOverlayBackend backend, HardwareAccelResolution hwAccel)
        {
            var vaapiDevice = HardwareAccelPlanner.NormalizeVaapiDevicePath(hwAccel != null ? hwAccel.VaapiDevicePath : null);
            switch (backend)
            {
                case GpuOverlayBackend.Cuda:
                    return " -init_hw_device cuda=cu:0 -filter_hw_device cu";
                case GpuOverlayBackend.Vulkan:
                    return " -init_hw_device vulkan=vk -filter_hw_device vk";
                case GpuOverlayBackend.Vaapi:
                    // Live TV already adds -vaapi_device when the encoder is VAAPI.
                    if (hwAccel != null && hwAccel.EffectiveMode == HardwareAccelMode.Vaapi)
                    {
                        return string.Empty;
                    }
                    return " -init_hw_device vaapi=va:" + RightBack.Core.Encoding.FillerFormatAuditor.Quote(vaapiDevice) + " -filter_hw_device va";
                case GpuOverlayBackend.Qsv:
                    if (hwAccel != null && hwAccel.EffectiveMode == HardwareAccelMode.Qsv)
                    {
                        return string.Empty;
                    }
                    return " -init_hw_device vaapi=va:" + RightBack.Core.Encoding.FillerFormatAuditor.Quote(vaapiDevice)
                        + " -init_hw_device qsv=hw@va -filter_hw_device hw";
                default:
                    return string.Empty;
            }
        }

        private static GpuOverlayBackend PreferForEncoder(HardwareAccelMode encoder)
        {
            switch (encoder)
            {
                case HardwareAccelMode.Vaapi: return GpuOverlayBackend.Vaapi;
                case HardwareAccelMode.Nvenc: return GpuOverlayBackend.Cuda;
                case HardwareAccelMode.Qsv: return GpuOverlayBackend.Qsv;
                default: return GpuOverlayBackend.Vulkan;
            }
        }

        private static GpuOverlayBackend[] AutoOrder(HardwareAccelMode encoder)
        {
            switch (encoder)
            {
                case HardwareAccelMode.Nvenc:
                    return new[] { GpuOverlayBackend.Cuda, GpuOverlayBackend.Vulkan };
                case HardwareAccelMode.Qsv:
                    return new[] { GpuOverlayBackend.Qsv, GpuOverlayBackend.Vaapi, GpuOverlayBackend.Vulkan };
                case HardwareAccelMode.Vaapi:
                    return new[] { GpuOverlayBackend.Vaapi, GpuOverlayBackend.Vulkan };
                default:
                    return new[] { GpuOverlayBackend.Vulkan, GpuOverlayBackend.Cuda, GpuOverlayBackend.Qsv, GpuOverlayBackend.Vaapi };
            }
        }

        private static bool IsReady(
            GpuOverlayBackend backend,
            HardwareAccelMode encoder,
            HardwareAccelCapabilities hwCaps,
            GpuOverlayCapabilities overlayCaps,
            out string missing)
        {
            missing = string.Empty;
            switch (backend)
            {
                case GpuOverlayBackend.Vaapi:
                    if (!overlayCaps.HasOverlayVaapi) { missing = "overlay_vaapi not in ffmpeg"; return false; }
                    if (!hwCaps.HasVaapiDevice) { missing = "no VAAPI render device"; return false; }
                    if (encoder != HardwareAccelMode.Vaapi && encoder != HardwareAccelMode.Software)
                    {
                        missing = "VAAPI overlay needs the VAAPI or software encoder";
                        return false;
                    }
                    return true;
                case GpuOverlayBackend.Cuda:
                    if (!overlayCaps.HasOverlayCuda) { missing = "overlay_cuda not in ffmpeg"; return false; }
                    if (!overlayCaps.HasHwuploadCuda) { missing = "hwupload_cuda not in ffmpeg"; return false; }
                    if (!hwCaps.HasNvidiaDevice) { missing = "no NVIDIA GPU device"; return false; }
                    if (encoder != HardwareAccelMode.Nvenc && encoder != HardwareAccelMode.Software)
                    {
                        missing = "CUDA overlay needs the NVENC or software encoder";
                        return false;
                    }
                    return true;
                case GpuOverlayBackend.Qsv:
                    if (!overlayCaps.HasOverlayQsv) { missing = "overlay_qsv not in ffmpeg"; return false; }
                    if (!hwCaps.HasVaapiDevice) { missing = "no QSV / VAAPI render device"; return false; }
                    if (encoder != HardwareAccelMode.Qsv && encoder != HardwareAccelMode.Software)
                    {
                        missing = "QSV overlay needs the QSV or software encoder";
                        return false;
                    }
                    return true;
                case GpuOverlayBackend.Vulkan:
                    if (!overlayCaps.HasOverlayVulkan) { missing = "overlay_vulkan not in ffmpeg"; return false; }
                    if (!overlayCaps.HasVulkanDevice) { missing = "no Vulkan device"; return false; }
                    return true;
                default:
                    return true;
            }
        }
    }

    /// <summary>Cached probe of ffmpeg overlay filters. Injectable for unit tests.</summary>
    public sealed class GpuOverlayProbe
    {
        public static readonly GpuOverlayProbe Shared = new GpuOverlayProbe();

        private readonly Func<string, string> _runFfmpegFilters;
        private readonly Func<bool> _checkVulkan;
        private readonly Func<DateTime> _clock;
        private readonly TimeSpan _cacheTtl;
        private readonly object _sync = new object();
        private readonly Dictionary<string, GpuOverlayCapabilities> _cache = new Dictionary<string, GpuOverlayCapabilities>(StringComparer.Ordinal);

        public GpuOverlayProbe(
            Func<string, string> runFfmpegFilters = null,
            Func<bool> checkVulkan = null,
            Func<DateTime> clock = null,
            TimeSpan? cacheTtl = null)
        {
            _runFfmpegFilters = runFfmpegFilters ?? DefaultRunFfmpegFilters;
            _checkVulkan = checkVulkan ?? DefaultCheckVulkan;
            _clock = clock ?? (() => DateTime.UtcNow);
            _cacheTtl = cacheTtl ?? TimeSpan.FromMinutes(5);
        }

        public GpuOverlayCapabilities Probe(string ffmpegPath, bool forceRefresh = false)
        {
            var key = (ffmpegPath ?? string.Empty).Trim();
            var now = _clock();
            if (!forceRefresh)
            {
                lock (_sync)
                {
                    GpuOverlayCapabilities cached;
                    if (_cache.TryGetValue(key, out cached) && now - cached.ProbedAtUtc < _cacheTtl)
                    {
                        return cached;
                    }
                }
            }

            string output = string.Empty;
            try
            {
                if (!string.IsNullOrWhiteSpace(ffmpegPath))
                {
                    output = _runFfmpegFilters(ffmpegPath) ?? string.Empty;
                }
            }
            catch (Exception)
            {
                output = string.Empty;
            }

            bool vulkan = false;
            try { vulkan = _checkVulkan(); } catch (Exception) { vulkan = false; }

            var caps = GpuOverlayPlanner.FromFilterList(GpuOverlayPlanner.ParseFfmpegFilters(output), vulkan);
            caps.ProbedAtUtc = now;
            lock (_sync)
            {
                _cache[key] = caps;
            }
            return caps;
        }

        public void ClearCache()
        {
            lock (_sync)
            {
                _cache.Clear();
            }
        }

        private static string DefaultRunFfmpegFilters(string ffmpegPath)
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = "-hide_banner -filters",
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

        private static bool DefaultCheckVulkan()
        {
            try
            {
                if (Directory.Exists("/usr/share/vulkan/icd.d") || File.Exists("/usr/lib/x86_64-linux-gnu/libvulkan.so.1") || File.Exists("/usr/lib/libvulkan.so.1"))
                {
                    return true;
                }
            }
            catch (Exception)
            {
            }
            return false;
        }
    }
}
