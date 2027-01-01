using System;
using System.Collections.Generic;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Scores;
using YARG.Song;

namespace YARG.Menu.MusicLibrary
{
    internal static class LastPlayedSorting
    {
        private readonly struct PlayedSong
        {
            internal SongEntry Song { get; }
            internal DateTime Timestamp { get; }

            internal PlayedSong(SongEntry song, DateTime timestamp)
            {
                Song = song;
                Timestamp = timestamp;
            }
        }

        internal static SongCategory[] Sort(IReadOnlyList<SongEntry> songs, IEnumerable<GameRecord> records)
        {
            var latestPlays = GetLatestPlays(records);
            var played = new List<PlayedSong>();
            var neverPlayed = new List<SongEntry>();
            foreach (var song in songs)
            {
                if (latestPlays.TryGetValue(song.Hash, out var timestamp))
                {
                    played.Add(new PlayedSong(song: song, timestamp: timestamp));
                }
                else
                {
                    neverPlayed.Add(song);
                }
            }

            played.Sort(ComparePlays);
            neverPlayed.Sort(SongEntrySorting.MetadataComparer.Instance);
            return CreateCategories(played: played, neverPlayed: neverPlayed);
        }

        private static Dictionary<HashWrapper, DateTime> GetLatestPlays(IEnumerable<GameRecord> records)
        {
            var latestPlays = new Dictionary<HashWrapper, DateTime>();
            if (records == null)
            {
                return latestPlays;
            }

            foreach (var record in records)
            {
                var hash = HashWrapper.Create(record.SongChecksum);
                if (!latestPlays.TryGetValue(hash, out var previous) || record.Date > previous)
                {
                    latestPlays[hash] = record.Date;
                }
            }

            return latestPlays;
        }

        private static int ComparePlays(PlayedSong left, PlayedSong right)
        {
            var timestampOrder = right.Timestamp.CompareTo(left.Timestamp);
            return timestampOrder != 0
                ? timestampOrder
                : SongEntrySorting.MetadataComparer.Instance.Compare(left.Song, right.Song);
        }

        private static SongCategory[] CreateCategories(List<PlayedSong> played, List<SongEntry> neverPlayed)
        {
            var categories = new List<SongCategory>();
            var group = new List<SongEntry>();
            DateTime? currentDate = null;
            foreach (var play in played)
            {
                var date = play.Timestamp.Date;
                if (currentDate.HasValue && currentDate.Value != date)
                {
                    categories.Add(CreateDateCategory(date: currentDate.Value, songs: group));
                    group.Clear();
                }

                currentDate = date;
                group.Add(play.Song);
            }

            if (currentDate.HasValue)
            {
                categories.Add(CreateDateCategory(date: currentDate.Value, songs: group));
            }

            if (neverPlayed.Count > 0)
            {
                var label = Localize.Key("Menu.MusicLibrary.Sort.LastPlayed.NeverPlayed");
                categories.Add(new SongCategory(
                    category: label,
                    songs: neverPlayed.ToArray(),
                    categoryGroupName: label));
            }

            return categories.ToArray();
        }

        private static SongCategory CreateDateCategory(DateTime date, List<SongEntry> songs) => new(
            category: date.ToLongDateString(),
            songs: songs.ToArray(),
            categoryGroupName: date.ToString("y"));
    }
}
