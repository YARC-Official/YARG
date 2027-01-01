using System.Collections.Generic;
using YARG.Core;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Player;

namespace YARG.Scores
{
    public readonly struct InstrumentScoreSlot
    {
        public readonly Instrument Instrument;
        public readonly PlayerScoreRecord Record;

        public InstrumentScoreSlot(Instrument instrument, PlayerScoreRecord record)
        {
            Instrument = instrument;
            Record = record;
        }
    }

    internal static class ActiveInstrumentScores
    {
        public static List<InstrumentScoreSlot> Collect(HashWrapper songChecksum)
        {
            List<InstrumentScoreSlot> records = new();
            var groups = GetInstrumentGroups();
            if (groups.Count == 0)
            {
                return ScoreContainer.GetPreferredHighScoresForLibraryInstruments(songChecksum);
            }

            foreach (var instruments in groups)
            {
                var record = FindPreferredRecord(songChecksum: songChecksum, instruments: instruments);
                records.Add(new InstrumentScoreSlot(instrument: instruments[0], record: record));
            }

            return records;
        }

        private static List<Instrument[]> GetInstrumentGroups()
        {
            List<Instrument[]> groups = new();
            foreach (var player in PlayerContainer.Players)
            {
                var profile = player.Profile;
                if (profile.IsBot)
                {
                    continue;
                }

                var instruments = MidiDrumkitHelper.GetInstruments(profile.GameMode)
                    ?? new[] { profile.CurrentInstrument };
                if (!ContainsInstrumentGroup(groups: groups, instruments: instruments))
                {
                    groups.Add(instruments);
                }
            }

            return groups;
        }

        private static PlayerScoreRecord FindPreferredRecord(HashWrapper songChecksum, Instrument[] instruments)
        {
            PlayerScoreRecord preferredRecord = null;
            foreach (var player in PlayerContainer.Players)
            {
                if (player.Profile.IsBot)
                {
                    continue;
                }

                var record = ScoreContainer.GetPreferredHighScoreForInstruments(
                    songChecksum: songChecksum,
                    playerId: player.Profile.Id,
                    instruments: instruments,
                    allowCacheUpdate: false);
                if (record != null && ScoreContainer.IsPreferredRecord(candidate: record, current: preferredRecord))
                {
                    preferredRecord = record;
                }
            }

            return preferredRecord;
        }

        private static bool ContainsInstrumentGroup(List<Instrument[]> groups, Instrument[] instruments)
        {
            foreach (var group in groups)
            {
                if (SameInstruments(first: group, second: instruments))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool SameInstruments(Instrument[] first, Instrument[] second)
        {
            if (first.Length != second.Length)
            {
                return false;
            }

            for (var index = 0; index < first.Length; index++)
            {
                if (first[index] != second[index])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
