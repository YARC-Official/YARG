using System.Collections.Generic;
using YARG.Core;
using YARG.Core.Song;

namespace YARG.Scores
{
    internal sealed class LibraryInstrumentScores
    {
        private readonly Dictionary<HashWrapper, Dictionary<Instrument, PlayerScoreRecord>> _scores = new();
        private readonly List<Instrument> _instruments;
        private readonly int _scoreRevision;
        private readonly int _libraryRevision;
        private readonly HighScoreHistoryMode _historyMode;

        public LibraryInstrumentScores(
            IEnumerable<PlayerScoreWithChecksum> records,
            int scoreRevision,
            int libraryRevision,
            HighScoreHistoryMode historyMode)
        {
            _scoreRevision = scoreRevision;
            _libraryRevision = libraryRevision;
            _historyMode = historyMode;
            HashSet<Instrument> instruments = new();
            foreach (var record in records)
            {
                var hash = HashWrapper.Create(record.SongChecksum);
                if (!_scores.TryGetValue(hash, out var songScores))
                {
                    songScores = new Dictionary<Instrument, PlayerScoreRecord>();
                    _scores.Add(hash, songScores);
                }

                var instrument = GetScoreInstrument(record.Instrument);
                songScores.Add(instrument, record);
                instruments.Add(instrument == Instrument.FiveLaneDrums ? Instrument.FourLaneDrums : instrument);
            }

            _instruments = new List<Instrument>(instruments);
            _instruments.Sort();
        }

        public bool Matches(int scoreRevision, int libraryRevision, HighScoreHistoryMode historyMode) =>
            _scoreRevision == scoreRevision && _libraryRevision == libraryRevision && _historyMode == historyMode;

        public List<InstrumentScoreSlot> Collect(HashWrapper songChecksum, SongEntry song)
        {
            _scores.TryGetValue(songChecksum, out var songScores);
            List<InstrumentScoreSlot> slots = new(_instruments.Count);
            foreach (var instrument in _instruments)
            {
                var displayInstrument = instrument;
                if (instrument == Instrument.FourLaneDrums && song != null && song.HasInstrument(Instrument.FiveLaneDrums))
                {
                    displayInstrument = Instrument.FiveLaneDrums;
                }

                if (song != null && !song.HasInstrument(displayInstrument))
                {
                    continue;
                }

                PlayerScoreRecord record = null;
                songScores?.TryGetValue(displayInstrument, out record);
                slots.Add(new InstrumentScoreSlot(instrument: displayInstrument, record: record));
            }

            return slots;
        }

        private static Instrument GetScoreInstrument(Instrument instrument) =>
            instrument == Instrument.ProDrums ? Instrument.FourLaneDrums : instrument;
    }
}
