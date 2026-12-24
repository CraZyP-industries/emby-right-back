using System;
using System.Collections.Generic;
using RightBack.Core.Weather;

namespace RightBack.Core.LiveTv
{
    /// <summary>Picks the M3U <c>group-title</c> (the channel category IPTV apps show) for a virtual channel.</summary>
    public static class ChannelGroupResolver
    {
        public const string Locals = "Locals";
        public const string Kids = "Kids";
        public const string Comedy = "Comedy";
        public const string Movies = "Movies";
        public const string Drama = "Drama";
        public const string SciFi = "Sci-Fi";
        public const string ClassicTv = "Classic TV";
        public const string Weather = "Weather";
        public const string Guide = "Guide";
        public const string Music = "Music";
        public const string Sports = "Sports";
        public const string Documentary = "Documentary";
        public const string Fallback = "We'll Be Right Back";

        private static readonly Dictionary<string, string> BuiltInChannels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { TvGuideChannelBuilder.ChannelId, Guide },
            { WeatherSlideRenderer.WeatherChannelId, Weather },
            { "classic-tv", ClassicTv },
            { "movie-night", Movies },
            { "mtv", Music },
            { "vh1", Music },
            { "nickelodeon", Kids },
            { "cartoon-network", Kids },
            { "disney-channel", Kids },
            { "comedy-central", Comedy },
            { "usa-network", Drama },
            { "tnt", Drama },
            { "tbs", Comedy },
            { "syfy", SciFi },
            { "discovery", Documentary },
            { "classic-movies", Movies },
            { "classic-sports", Sports },
            { "tv-land", ClassicTv }
        };

        private static readonly Dictionary<string, string> GenreGroups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Animation", Kids },
            { "Children", Kids },
            { "Kids", Kids },
            { "Family", Kids },
            { "Anime", "Anime" },
            { "Comedy", Comedy },
            { "Sitcom", Comedy },
            { "Drama", Drama },
            { "Crime", Drama },
            { "Mystery", Drama },
            { "Thriller", Drama },
            { "Romance", Drama },
            { "Soap", Drama },
            { "Science Fiction", SciFi },
            { "Sci-Fi", SciFi },
            { "Sci-Fi & Fantasy", SciFi },
            { "Fantasy", SciFi },
            { "Horror", "Horror" },
            { "Action", "Action" },
            { "Adventure", "Action" },
            { "Western", "Western" },
            { "Documentary", Documentary },
            { "Nature", Documentary },
            { "Science", Documentary },
            { "History", Documentary },
            { "Reality", "Reality" },
            { "News", "News" },
            { "Sport", Sports },
            { "Sports", Sports },
            { "Music", Music },
            { "Musical", Music },
            { "Concert", Music }
        };

        /// <summary>
        /// The first rule that applies wins: the channel's own <see cref="VirtualChannelDefinition.GroupTitle"/>, tier "local",
        /// a built-in channel id (guide, weather, defaults, cable presets), movies only, the first known genre filter,
        /// a dial number below 100 with no tier, a decade or year range before 2000, and otherwise <see cref="Fallback"/>.
        /// </summary>
        public static string Resolve(VirtualChannelDefinition channel)
        {
            if (channel == null)
            {
                return Fallback;
            }
            if (!string.IsNullOrWhiteSpace(channel.GroupTitle))
            {
                return channel.GroupTitle.Trim();
            }
            if (string.Equals(channel.Tier?.Trim(), "local", StringComparison.OrdinalIgnoreCase))
            {
                return Locals;
            }
            string group;
            if (BuiltInChannels.TryGetValue(channel.Id ?? string.Empty, out group))
            {
                return group;
            }
            if (!channel.IncludesEpisodes)
            {
                return Movies;
            }
            foreach (var genre in channel.IncludeGenres ?? new List<string>())
            {
                if (genre != null && GenreGroups.TryGetValue(genre.Trim(), out group))
                {
                    return group;
                }
            }
            if (channel.EffectiveTier == "local")
            {
                return Locals;
            }
            if (channel.DecadeValue < 2000 || channel.MaxYear < 2000)
            {
                return ClassicTv;
            }
            return Fallback;
        }
    }
}
