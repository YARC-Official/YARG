using System;
using System.Linq;
using YARG.Core.Song;
using YARG.Localization;

namespace YARG.Career
{
    public static class CareerCustomTours
    {
        public const int SONGS_TO_ADD_SHOW = 5;
        public const int MAX_SONGS = 10;
        public const int MAX_SHOWS = 10;

        //Custom Tour intensity requirements. The first stop songs must be intensity from 0 to 1,
        //while the last must be intensity 5 to 6.
        private static readonly (int Min, int Max)[] INTENSITIES =
        {
            (0, 1), (0, 1), (0, 2), (1, 2), (2, 3), (2, 4), (3, 4), (3, 5), (4, 6), (5, 6),
        };

        public static CareerPreset Create(string name)
        {
            var tour = new CareerPreset(Guid.NewGuid(), name, null, false) { CreateYourOwn = true };
            AddShow(tour, NextShowTheme(tour), false);
            return tour;
        }

        public static CareerTier LastShow(CareerPreset tour)
        {
            return tour.Tiers.LastOrDefault(tier => !tier.IsBonus);
        }

        public static bool IsOpen(CareerPreset tour, CareerTier show)
        {
            return tour.CreateYourOwn && show.Songs.Length < MAX_SONGS && (show.IsBonus || show == tour.Tiers.Last());
        }

        public static bool CanAddShow(CareerPreset tour, int completedSongsInLastShow, bool bonus)
        {
            if (!tour.CreateYourOwn || LastShow(tour) is not { } last)
            {
                return false;
            }

            return completedSongsInLastShow >= SONGS_TO_ADD_SHOW && (bonus
                ? !tour.Tiers.SkipWhile(tier => tier != last).Any(tier => tier.IsBonus)
                : tour.Tiers.Count(tier => !tier.IsBonus) < MAX_SHOWS);
        }

        public static CareerTheme NextShowTheme(CareerPreset tour)
        {
            var (min, max) = INTENSITIES[tour.Tiers.Count(tier => !tier.IsBonus)];
            return new CareerTheme { BandIntensityMin = min, BandIntensityMax = max };
        }

        public static void AddShow(CareerPreset tour, CareerTheme theme, bool bonus)
        {
            var number = tour.Tiers.Count(tier => !tier.IsBonus) + (bonus ? 0 : 1);
            tour.AddTier(new CareerTier
            {
                Id = Guid.NewGuid(),
                Name = Localize.KeyFormat("Menu.Career.CreateTour.ShowName", number),
                Songs = Array.Empty<CareerSong>(),
                IsBonus = bonus,
                Theme = theme,
            });
            UpdateUnlocks(tour);
        }

        public static Func<SongEntry, bool> SongFilter(CareerPreset tour, CareerTheme theme)
        {
            var used = tour.Tiers.SelectMany(tier => tier.Songs).Where(song => song.SongEntry is not null)
                .Select(song => song.SongEntry.Hash).ToHashSet();
            return song => !used.Contains(song.Hash) && theme?.DoesSongFitTheme(song) != false;
        }

        public static void AddSong(CareerTier show, SongEntry song)
        {
            show.AddSong(CareerSong.FromSongEntry(song, CareerSongIdentifier.SongHash));
        }

        public static void UpdateUnlocks(CareerPreset tour)
        {
            var requiredSongsInEarlierShows = 0;
            foreach (var tier in tour.Tiers)
            {
                tier.UnlockType = UnlockType.CompletionCount;
                tier.UnlockCriteria = requiredSongsInEarlierShows;
                requiredSongsInEarlierShows += tier.IsBonus ? 0 : Math.Min(tier.Songs.Length, SONGS_TO_ADD_SHOW);
            }
        }
    }
}