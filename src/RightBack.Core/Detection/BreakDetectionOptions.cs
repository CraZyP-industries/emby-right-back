namespace RightBack.Core.Detection
{
    /// <summary>Tuning for ffmpeg-based break detection. All values are configurable.</summary>
    public sealed class BreakDetectionOptions
    {
        /// <summary>blackdetect minimum black duration (d). Shorter than ffmpeg's 2.0 s default so quick fades are caught.</summary>
        public double BlackMinDurationSeconds { get; set; } = 0.35;

        /// <summary>blackdetect pixel threshold (pix_th).</summary>
        public double BlackPixelThreshold { get; set; } = 0.10;

        /// <summary>blackdetect picture ratio threshold (pic_th).</summary>
        public double BlackPictureRatioThreshold { get; set; } = 0.98;

        /// <summary>silencedetect noise floor in dB.</summary>
        public double SilenceNoiseDb { get; set; } = -50.0;

        /// <summary>silencedetect minimum silence duration in seconds.</summary>
        public double SilenceMinDurationSeconds { get; set; } = 0.40;

        /// <summary>scdet threshold (ffmpeg range is roughly 8-14 for useful scene cuts).</summary>
        public double SceneChangeThreshold { get; set; } = 10.0;

        /// <summary>Minimum time between two breaks.</summary>
        public double MinSpacingSeconds { get; set; } = 180.0;

        /// <summary>No breaks in the first N seconds.</summary>
        public double IntroGuardSeconds { get; set; } = 120.0;

        /// <summary>No breaks in the last N seconds.</summary>
        public double OutroGuardSeconds { get; set; } = 90.0;

        /// <summary>How close black, silence and scene hits must be to count as the same break.</summary>
        public double OverlapWindowSeconds { get; set; } = 1.5;

        /// <summary>Candidates scoring below this (0..1) are dropped.</summary>
        public double MinConfidenceScore { get; set; } = 0.45;

        /// <summary>ffmpeg thread count (kept low for overnight scans).</summary>
        public int Threads { get; set; } = 1;
    }
}
