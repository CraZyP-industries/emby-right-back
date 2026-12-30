using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Onboarding
{
    /// <summary>Dry-run inputs for themed holiday sub-channel setup.</summary>
    [DataContract]
    public sealed class HolidayPresetSetupRequest
    {
        [DataMember(Name = "selectedPresetIds")]
        public List<string> SelectedPresetIds { get; set; }

        [DataMember(Name = "duplicateCutPolicy")]
        public string DuplicateCutPolicy { get; set; }

        [DataMember(Name = "seasonalAdPool")]
        public string SeasonalAdPool { get; set; }

        /// <summary>Optional first channel number for themed presets. Default 401.</summary>
        [DataMember(Name = "startingChannelNumber")]
        public int? StartingChannelNumber { get; set; }

        public List<LiveTvContentItem> LibraryItems { get; set; }

        public List<VirtualChannelDefinition> ExistingChannels { get; set; }

        public List<ChannelNumberRange> ReservedRanges { get; set; }
    }

    /// <summary>One proposed channel assignment in a dry-run preview.</summary>
    [DataContract]
    public sealed class HolidayPresetAssignmentPreview
    {
        [DataMember(Name = "id")]
        public string Id { get; set; }

        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "number")]
        public string Number { get; set; }

        [DataMember(Name = "contentType")]
        public string ContentType { get; set; }

        [DataMember(Name = "duplicateCutPolicy")]
        public string DuplicateCutPolicy { get; set; }

        [DataMember(Name = "matchingItemCount")]
        public int MatchingItemCount { get; set; }

        [DataMember(Name = "matchingRuntimeMinutes")]
        public double MatchingRuntimeMinutes { get; set; }

        [DataMember(Name = "meetsMediaThreshold")]
        public bool MeetsMediaThreshold { get; set; }

        [DataMember(Name = "autoHidden")]
        public bool AutoHidden { get; set; }

        [DataMember(Name = "logoKey")]
        public string LogoKey { get; set; }

        [DataMember(Name = "proposedTag")]
        public string ProposedTag { get; set; }

        [DataMember(Name = "seasonalAdPool")]
        public string SeasonalAdPool { get; set; }

        [DataMember(Name = "selectedCuts")]
        public List<string> SelectedCuts { get; set; } = new List<string>();

        [DataMember(Name = "skippedCuts")]
        public List<string> SkippedCuts { get; set; } = new List<string>();

        [DataMember(Name = "keywords")]
        public List<string> Keywords { get; set; } = new List<string>();

        [DataMember(Name = "titleKeywords")]
        public List<string> TitleKeywords { get; set; } = new List<string>();
    }

    /// <summary>Dry-run preview of themed holiday sub-channel setup. Apply is a separate step.</summary>
    [DataContract]
    public sealed class HolidayPresetSetupPreview
    {
        [DataMember(Name = "dryRun")]
        public bool DryRun { get; set; } = true;

        [DataMember(Name = "duplicateCutPolicy")]
        public string DuplicateCutPolicy { get; set; }

        [DataMember(Name = "seasonalAdPool")]
        public string SeasonalAdPool { get; set; }

        [DataMember(Name = "commercialSkip")]
        public string CommercialSkip { get; set; } = "None";

        [DataMember(Name = "startingChannelNumber")]
        public int StartingChannelNumber { get; set; } = ChannelNumberAllocator.DefaultStart;

        [DataMember(Name = "presets")]
        public List<HolidaySubChannelStatus> Presets { get; set; } = new List<HolidaySubChannelStatus>();

        [DataMember(Name = "assignments")]
        public List<HolidayPresetAssignmentPreview> Assignments { get; set; } = new List<HolidayPresetAssignmentPreview>();

        [DataMember(Name = "proposedChannels")]
        public List<VirtualChannelDefinition> ProposedChannels { get; set; } = new List<VirtualChannelDefinition>();

        [DataMember(Name = "notes")]
        public List<string> Notes { get; set; } = new List<string>();

        /// <summary>Set when the host could not load the library. Empty assignments then mean a load failure, not zero matches.</summary>
        [DataMember(Name = "error")]
        public string Error { get; set; }
    }

    /// <summary>Host-free dry-run builder and apply helper for themed holiday sub-channel presets.</summary>
    public static class HolidayPresetSetupPlanner
    {
        public static HolidayPresetSetupPreview LibraryLoadFailed(string message)
        {
            var preview = Preview(new HolidayPresetSetupRequest());
            preview.Error = string.IsNullOrWhiteSpace(message)
                ? "Holiday preset preview could not load the library."
                : message.Trim();
            preview.Notes.Insert(0, preview.Error);
            return preview;
        }

        public static HolidayPresetSetupPreview Preview(HolidayPresetSetupRequest request)
        {
            request = request ?? new HolidayPresetSetupRequest();
            var policy = string.IsNullOrWhiteSpace(request.DuplicateCutPolicy)
                ? null
                : DuplicateCutPolicy.Normalize(request.DuplicateCutPolicy);
            int starting = ChannelNumberAllocator.NormalizeStart(request.StartingChannelNumber);
            var preview = new HolidayPresetSetupPreview
            {
                DryRun = true,
                DuplicateCutPolicy = policy ?? DuplicateCutPolicy.KeepAll,
                SeasonalAdPool = string.IsNullOrWhiteSpace(request.SeasonalAdPool) ? null : request.SeasonalAdPool.Trim(),
                CommercialSkip = "None",
                StartingChannelNumber = starting,
                Presets = HolidaySubChannelCatalog.Measure(request.LibraryItems, policy)
            };

            preview.Notes.Add("Themed holiday sub-channel presets stay off until selected. defaultSelected is false for every preset.");
            preview.Notes.Add("A preset below 8 matching items or 240 minutes stays unchecked and plays a stand-by screen until it meets the minimum.");
            preview.Notes.Add("Commercial breaks stay non-skippable. On Jellyfin, keep Commercial skip = None.");
            preview.Notes.Add("Dry-run preview only. Apply writes channel JSON; this preview does not.");

            var selected = request.SelectedPresetIds ?? new List<string>();
            var created = HolidaySubChannelCatalog.CreateSelectedChannels(
                selected,
                request.ExistingChannels,
                policy,
                preview.SeasonalAdPool,
                request.ReservedRanges,
                starting);
            preview.ProposedChannels = created;

            foreach (var channel in created)
            {
                var preset = HolidaySubChannelCatalog.Find(channel.Id);
                var status = HolidaySubChannelCatalog.MeasureOne(preset, request.LibraryItems, policy);
                var rawMatches = new List<LiveTvContentItem>();
                if (request.LibraryItems != null && preset != null)
                {
                    foreach (var item in request.LibraryItems)
                    {
                        if (HolidaySubChannelCatalog.ItemMatches(preset, item))
                        {
                            rawMatches.Add(item);
                        }
                    }
                }
                var cuts = DuplicateCutSelector.Preview(rawMatches, channel.DuplicateCutPolicy);
                var assignment = new HolidayPresetAssignmentPreview
                {
                    Id = channel.Id,
                    Name = channel.Name,
                    Number = channel.Number,
                    ContentType = channel.ContentType,
                    DuplicateCutPolicy = channel.DuplicateCutPolicy,
                    MatchingItemCount = status.MatchingItemCount,
                    MatchingRuntimeMinutes = status.MatchingRuntimeMinutes,
                    MeetsMediaThreshold = status.MeetsMediaThreshold,
                    AutoHidden = status.AutoHidden,
                    LogoKey = preset != null ? preset.LogoKey : channel.Id,
                    ProposedTag = preset != null ? preset.ProposedTag : null,
                    SeasonalAdPool = preview.SeasonalAdPool,
                    Keywords = HolidaySubChannelCatalog.PreviewKeywords(preset),
                    TitleKeywords = preset != null && preset.TitleKeywords != null
                        ? new List<string>(preset.TitleKeywords)
                        : new List<string>()
                };
                foreach (var item in cuts.Selected)
                {
                    assignment.SelectedCuts.Add(CutLabel(item));
                }
                foreach (var item in cuts.Skipped)
                {
                    assignment.SkippedCuts.Add(CutLabel(item));
                }
                preview.Assignments.Add(assignment);
            }

            return preview;
        }

        public static List<VirtualChannelDefinition> Apply(
            IEnumerable<VirtualChannelDefinition> existing,
            HolidayPresetSetupPreview preview,
            out int addedCount)
        {
            addedCount = 0;
            var recommended = preview != null ? preview.ProposedChannels : null;
            return SetupWizardPlanner.MergeChannels(existing, recommended, false, out addedCount);
        }

        private static string CutLabel(LiveTvContentItem item)
        {
            if (item == null)
            {
                return string.Empty;
            }
            var title = string.IsNullOrWhiteSpace(item.Title) ? (item.ItemId ?? "item") : item.Title.Trim();
            if (!string.IsNullOrWhiteSpace(item.ItemId))
            {
                return title + " [" + item.ItemId.Trim() + "]";
            }
            return title;
        }
    }
}
