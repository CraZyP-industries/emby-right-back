using System.Collections.Generic;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using RightBack.Core.Detection;
using RightBack.Core.Models;

namespace RightBack.Jellyfin.Detection
{
    /// <summary>
    /// Episodes: direct act-break detection (BreakPointScorer).
    /// Movies: longer first act, then tighter spacing, snapped to nearby fades (MovieBreakPlanner).
    /// </summary>
    public static class BreakSelection
    {
        public static bool IsMovie(BaseItem item) => item is Movie;

        public static List<BreakMark> Choose(BaseItem item, BreakPointScorer scorer, FfmpegDetectionResult detections, double durationSeconds, PluginConfiguration config, out string mode)
        {
            if (IsMovie(item))
            {
                mode = "movie spacing";
                var planner = new MovieBreakPlanner(new MovieBreakOptions
                {
                    MovieFirstActSeconds = config.MovieFirstActSeconds > 0 ? config.MovieFirstActSeconds : MovieBreakOptions.DefaultFirstActSeconds,
                    MovieBreakIntervalSeconds = config.MovieBreakIntervalSeconds > 0 ? config.MovieBreakIntervalSeconds : MovieBreakOptions.DefaultIntervalSeconds,
                    MovieSnapWindowSeconds = config.MovieSnapWindowSeconds >= 0 ? config.MovieSnapWindowSeconds : 120,
                    IntroGuardSeconds = config.IntroGuardSeconds,
                    OutroGuardSeconds = config.OutroGuardSeconds,
                    MinSpacingSeconds = config.MinSpacingSeconds,
                    MovieLateActIntervalSeconds = config.MovieLateActIntervalSeconds,
                    MovieLateActWindowSeconds = config.MovieLateActWindowSeconds
                });
                // Use all scored candidates (no spacing filter) so each movie target can snap to a nearby fade.
                return planner.PlanMarks(durationSeconds, scorer.ScoreCandidates(detections), detections?.SceneChanges);
            }

            mode = "episode act breaks";
            return scorer.SelectBreaks(detections, durationSeconds);
        }
    }
}
