using System.Linq;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Localization;

namespace YARG.Menu.DifficultySelect
{
    public static class InstrumentLabels
    {
        private const int HIGH_TIER_INTENSITY = 5;
        private const int TOP_TIER_INTENSITY = 6;
        private const string HIGH_TIER_COLOR = "#FF8400";
        private const string TOP_TIER_COLOR = "#FB443F";
        private const int TIER_LINE_FONT_SIZE = 18;
        private const string TIER_LINE_COLOR = "#FFFFFF80";

        // Instruments that use the (X-Fret) suffix and not the (X-Lane) suffix when in 6-fret mode
        private static readonly Instrument[] _fretInstruments = {
            Instrument.FiveFretGuitar,
            Instrument.FiveFretBass,
            Instrument.FiveFretCoopGuitar,
            Instrument.FiveFretRhythm,
            Instrument.SixFretGuitar,
            Instrument.SixFretBass,
            Instrument.SixFretRhythm,
            Instrument.SixFretCoopGuitar,
        };

        /// <summary>
        /// Returns the instrument's localized name, appending a mode tag when <paramref name="gameMode"/> differs
        /// from the instrument's native mode.
        /// </summary>
        public static string GetInstrumentDisplayName(Instrument instrument, GameMode gameMode)
        {
            var name = instrument.ToLocalizedName();
            // When in 6-fret mode, indicate when a 5-fret instrument is being used
            // (i.e., a 5-fret chart loaded in 6-fret mode)
            if (gameMode == GameMode.SixFretGuitar && !instrument.IsSixFret())
            {
                //TODO: localise this
                if (_fretInstruments.Contains(instrument))
                {
                    return $"{name} (5-Fret)";
                }
                return $"{name} (5-Lane)";
            }
            return name;
        }

        /// <summary>
        /// Instrument name with its charted tier on a smaller, dimmed
        /// second line (mirroring the header text style).
        /// </summary>
        public static string GetInstrumentLabelWithTier(SongEntry song, Instrument instrument, GameMode gameMode)
        {
            var tierValues = GetTierValues(song, instrument);
            string tierLabel = GetTierLabel(tierValues);
            string name = GetInstrumentDisplayName(instrument, gameMode);
            return WithTierLine(name, tierLabel);
        }

        /// <summary>
        /// Get the charter-rated tier values for an instrument. Harmony and party
        /// vocals read from HarmonyVocals, which is empty on solo-only songs (no
        /// harmony chart) — fall back to the lead vocals tier so the ring still
        /// shows meaningful data instead of the dimmed state.
        /// </summary>
        public static PartValues GetTierValues(SongEntry song, Instrument instrument)
        {
            var tierValues = song[instrument];

            bool readsHarmonyVocals = instrument is Instrument.Harmony or Instrument.PartyVocals;
            if (readsHarmonyVocals && !tierValues.IsActive())
            {
                tierValues = song[Instrument.Vocals];
            }

            return tierValues;
        }

        public static string GetVocalChartLabel(SongEntry song, VocalChartSelection chart, bool available)
        {
            string tier = available && VocalChartSelector.TryResolve(song, chart, out var effective)
                ? GetTierLabel(GetTierValues(song, effective.ToSourceInstrument()))
                : LocalizeHeader("ChartUnavailable");
            string name = chart.ToLocalizedName();
            return WithTierLine(name, tier);
        }

        private static string WithTierLine(string name, string tier)
        {
            return name + $"\n<size={TIER_LINE_FONT_SIZE}><color={TIER_LINE_COLOR}>{tier}</color></size>";
        }

        // "5 - Nightmare"-style tier text for the instrument menu, using the
        // filters menu's localized tier names. "No Part" can't come up here —
        // the menu only lists playable instruments.
        private static string GetTierLabel(PartValues values)
        {
            if (!values.IsActive() || values.Intensity < 0)
            {
                return "? - " + Localize.Key("Menu.Filters.Intensities.Unknown");
            }

            // The label clamps at the top tier; the number stays exact.
            string text = $"{values.Intensity} - {IntensityLabels.GetLabelByIndex(values.Intensity)}";

            // Top-tier colors (matching the web export's tier palette): orange
            // at 5, the ring segments' red at 6+.
            return values.Intensity switch
            {
                >= TOP_TIER_INTENSITY => $"<color={TOP_TIER_COLOR}>{text}</color>",
                HIGH_TIER_INTENSITY   => $"<color={HIGH_TIER_COLOR}>{text}</color>",
                _                     => text,
            };
        }

        private static string LocalizeHeader(string key)
        {
            return Localize.Key("Menu.DifficultySelect", key);
        }
    }
}
