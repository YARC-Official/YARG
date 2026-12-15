using System.Collections.Generic;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Song;
using YARG.Core.Extensions;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// What one song charts, read once through the outside surface: which instruments it has
    /// (counting drum lane conversions and vocal-chart resolution), which difficulties each
    /// instrument charts, and whether it has solo/harmony vocal parts.
    /// </summary>
    internal sealed class SongFacts
    {
        public readonly SongEntry Song;
        public readonly IReadOnlyList<Instrument> ChartedInstruments;
        public readonly IReadOnlyDictionary<Instrument, IReadOnlyList<Difficulty>> DifficultiesByInstrument;
        public readonly bool HasSoloVocals;
        public readonly bool HasHarmonyVocals;

        public SongFacts(SongEntry song)
        {
            Song = song;
            HasSoloVocals = song != null && song.HasInstrument(Instrument.Vocals);
            HasHarmonyVocals = song != null && song.HasInstrument(Instrument.Harmony);

            var charted = new List<Instrument>();
            var difficulties = new Dictionary<Instrument, IReadOnlyList<Difficulty>>();
            if (song == null)
            {
                ChartedInstruments = charted;
                DifficultiesByInstrument = difficulties;
                return;
            }

            foreach (var instrument in EnumExtensions<Instrument>.Values)
            {
                if (!HasInstrument(song, instrument))
                {
                    continue;
                }

                charted.Add(instrument);
                difficulties[instrument] = ChartedDifficulties(song, instrument);
            }

            ChartedInstruments = charted;
            DifficultiesByInstrument = difficulties;
        }

        public bool HasInstrument(Instrument instrument) =>
            Song != null && HasInstrument(
                entry: Song,
                instrument: instrument);

        public IReadOnlyList<Difficulty> DifficultiesFor(Instrument instrument) =>
            DifficultiesByInstrument.TryGetValue(
                key: instrument,
                value: out var difficulties)
                ? difficulties
                : new Difficulty[0];

        private static bool HasInstrument(SongEntry entry, Instrument instrument)
        {
            if (instrument == Instrument.PartyVocals)
            {
                return VocalChartSelector.TryResolve(
                    song: entry,
                    requested: VocalChartSelection.Harmonies,
                    effective: out _);
            }

            if (entry.HasInstrument(instrument))
            {
                return true;
            }

            var source = DrumConversionSource(instrument);
            return source.HasValue && entry.HasInstrument(source.Value);
        }

        private static IReadOnlyList<Difficulty> ChartedDifficulties(SongEntry entry, Instrument instrument)
        {
            var difficulties = new List<Difficulty>();
            foreach (var difficulty in EnumExtensions<Difficulty>.Values)
            {
                if (HasPlayableDifficulty(
                    entry: entry,
                    instrument: instrument,
                    difficulty: difficulty))
                {
                    difficulties.Add(difficulty);
                }
            }

            return difficulties;
        }

        private static bool HasPlayableDifficulty(SongEntry entry, Instrument instrument, Difficulty difficulty)
        {
            if (instrument is Instrument.Vocals or Instrument.Harmony or Instrument.PartyVocals)
            {
                return difficulty != Difficulty.ExpertPlus;
            }

            if (instrument == Instrument.ProKeys && difficulty == Difficulty.Beginner)
            {
                return false;
            }

            if (entry[instrument][difficulty])
            {
                return true;
            }

            var source = DrumConversionSource(instrument);
            return source.HasValue && entry[source.Value][difficulty];
        }

        private static Instrument? DrumConversionSource(Instrument instrument)
        {
            return instrument switch
            {
                Instrument.FourLaneDrums or Instrument.ProDrums => Instrument.FiveLaneDrums,
                Instrument.FiveLaneDrums => Instrument.ProDrums,
                _ => null,
            };
        }
    }
}
