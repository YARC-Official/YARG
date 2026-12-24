using System;
using System.Collections.Generic;
using YARG.Core.Chart;
using YARG.Settings;

namespace YARG.Venue
{
    /// <summary>
    /// Provides the venue events that on-screen venues should play. When the reduce flashing lights setting is on,
    /// flashing cues are replaced with calmer ones and events that are too close together are dropped.
    /// The chart's own event lists are never modified.
    /// </summary>
    public static class VenueFlashReducer
    {
        private const double LIGHT_INTERVAL = 1.0;
        private const double POST_PROCESSING_INTERVAL = 2.0;
        private const double CAMERA_CUT_INTERVAL = 1.0;

        public static bool IsEnabled => SettingsManager.Settings.ReduceFlashingLights.Value;

        public static List<LightingEvent> GetLightingEvents(VenueTrack venue)
        {
            return IsEnabled
                ? ChartEvent.FilterByInterval(ReplaceFlashingLighting(venue.Lighting), LIGHT_INTERVAL)
                : venue.Lighting;
        }

        public static List<PerformerEvent> GetPerformerEvents(VenueTrack venue)
        {
            return IsEnabled
                ? ChartEvent.FilterByInterval(venue.Performer, LIGHT_INTERVAL)
                : venue.Performer;
        }

        public static List<PostProcessingEvent> GetPostProcessingEvents(VenueTrack venue)
        {
            return IsEnabled
                ? ChartEvent.FilterByInterval(
                    ReplaceFlashingPostProcessing(venue.PostProcessing),
                    POST_PROCESSING_INTERVAL)
                : venue.PostProcessing;
        }

        public static List<CameraCutEvent> GetCameraCuts(VenueTrack venue)
        {
            return IsEnabled
                ? ChartEvent.FilterByInterval(venue.CameraCuts, CAMERA_CUT_INTERVAL, IsSameCameraCut)
                : venue.CameraCuts;
        }

        public static HashSet<double> GetRepeatTimes<T>(List<T> authoredEvents, Func<T, T, bool> isRepeat)
            where T : ChartEvent
        {
            var times = new HashSet<double>();
            for (int i = 1; i < authoredEvents.Count; i++)
            {
                if (isRepeat(authoredEvents[i], authoredEvents[i - 1]))
                {
                    times.Add(authoredEvents[i].Time);
                }
            }

            return times;
        }

        private static bool IsSameCameraCut(CameraCutEvent current, CameraCutEvent previous)
        {
            return current.Subject == previous.Subject && current.Constraint == previous.Constraint;
        }

        private static List<LightingEvent> ReplaceFlashingLighting(List<LightingEvent> events)
        {
            var replaced = new List<LightingEvent>(events.Count);
            foreach (var ev in events)
            {
                var replacement = GetReducedLightingType(ev.Type);
                replaced.Add(replacement.HasValue
                    ? new LightingEvent(replacement.Value, ev.Time, ev.Tick)
                    : ev);
            }

            return replaced;
        }

        private static List<PostProcessingEvent> ReplaceFlashingPostProcessing(List<PostProcessingEvent> events)
        {
            var replaced = new List<PostProcessingEvent>(events.Count);
            foreach (var ev in events)
            {
                var replacement = GetReducedPostProcessingType(ev.Type);
                replaced.Add(replacement.HasValue
                    ? new PostProcessingEvent(replacement.Value, ev.Time, ev.Tick)
                    : ev);
            }

            return replaced;
        }

        private static LightingType? GetReducedLightingType(LightingType type) => type switch
        {
            LightingType.StrobeFastest => LightingType.Harmony,
            LightingType.StrobeFast => LightingType.Harmony,
            LightingType.StrobeMedium => LightingType.Harmony,
            LightingType.StrobeSlow => LightingType.Harmony,
            LightingType.FlareFast => LightingType.FlareSlow,
            LightingType.BlackoutFast => LightingType.Harmony,
            LightingType.BlackoutSlow => LightingType.Harmony,
            LightingType.BlackoutSpotlight => LightingType.Harmony,
            LightingType.BigRockEnding => LightingType.Chorus,
            LightingType.Frenzy => LightingType.Chorus,
            _ => null,
        };

        private static PostProcessingType? GetReducedPostProcessingType(PostProcessingType type) => type switch
        {
            PostProcessingType.PhotoNegative => PostProcessingType.BlackAndWhite,
            PostProcessingType.PhotoNegative_RedAndBlack => PostProcessingType.BlackAndWhite,
            PostProcessingType.Mirror => PostProcessingType.Default,
            PostProcessingType.Polarized_RedAndBlue => PostProcessingType.BlackAndWhite,
            PostProcessingType.Choppy_BlackAndWhite => PostProcessingType.BlackAndWhite,
            PostProcessingType.Polarized_BlackAndWhite => PostProcessingType.BlackAndWhite,
            PostProcessingType.Trails_Flickery => PostProcessingType.Trails,
            PostProcessingType.Trails_Spacey => PostProcessingType.Trails,
            PostProcessingType.Trails_Desaturated => PostProcessingType.Trails,
            PostProcessingType.Grainy_ChromaticAbberation => PostProcessingType.Grainy_Film,
            PostProcessingType.Scanlines_Security => PostProcessingType.Scanlines,
            PostProcessingType.Bright => PostProcessingType.Bloom,
            PostProcessingType.SepiaTone => PostProcessingType.Bloom,
            PostProcessingType.Scanlines_Blue => PostProcessingType.Scanlines,
            PostProcessingType.Desaturated_Red => PostProcessingType.Bloom,
            PostProcessingType.Desaturated_Blue => PostProcessingType.Bloom,
            PostProcessingType.Contrast_Red => PostProcessingType.Contrast,
            PostProcessingType.Contrast_Green => PostProcessingType.Contrast,
            PostProcessingType.Contrast_Blue => PostProcessingType.Contrast,
            _ => null,
        };
    }
}
