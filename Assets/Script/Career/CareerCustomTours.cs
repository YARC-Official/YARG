using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Song;

namespace YARG.Career
{
    /// <summary>
    /// Tours the players build show by show ("Create Your Own", <see cref="TourPreset.CreateYourOwn"/>).
    /// A show is up to <see cref="MAX_SHOW_SONGS"/> user picks; a regular show's picks must have a band
    /// intensity in its range (<see cref="IntensityRange"/>), a bonus show's must fit the theme the
    /// players gave it. Once at least <see cref="SHOW_SONGS"/> picks are played, the show can be
    /// finished: the songs played become the show's own songs (so the tour can be shared), and it can be
    /// followed by one regular show and one bonus show. Bonus shows and the last regular show
    /// (<see cref="MAX_SHOWS"/>) lead nowhere.
    /// </summary>
    public static class CareerCustomTours
    {
        public const int SHOW_SONGS = 5;
        public const int MAX_SHOW_SONGS = 10;
        public const int MAX_SHOWS = 10;

        // Band intensity allowed in each regular show, from the first.
        private static readonly (int Min, int Max)[] INTENSITY =
        {
            (0, 0), (0, 1), (0, 2), (1, 2), (2, 3), (2, 4), (3, 4), (3, 5), (4, 6), (5, 6),
        };

        private static readonly VenueSize[] VENUES =
        {
            VenueSize.Starter, VenueSize.Starter, VenueSize.Small, VenueSize.Small, VenueSize.Medium,
            VenueSize.Medium, VenueSize.Large, VenueSize.Large, VenueSize.Epic, VenueSize.Epic,
        };

        /// <summary>A pick slot that was played, and the song it was played on.</summary>
        public struct PlayedPick
        {
            public Guid SlotId;
            public byte[] Checksum;
            // "Artist - Title", shown where the song is not in the library.
            public string Description;
        }

        public static (int Min, int Max) IntensityRange(int showNumber)
        {
            return INTENSITY[Math.Clamp(showNumber, 1, MAX_SHOWS) - 1];
        }

        public static TourPreset NewTour(string name, string description, string firstShowName)
        {
            var tour = new TourPreset(Guid.NewGuid(), name, description, null, false, null)
            {
                CreateYourOwn = true,
            };
            tour.AddShow(NewShow(firstShowName, 1, null, false, null, 0));
            return tour;
        }

        public static TourShow Parent(TourPreset tour, TourShow show)
        {
            return show?.ParentId is { } id ? tour.Shows.FirstOrDefault(other => other.Id == id) : null;
        }

        /// <summary>
        /// A regular show's place in the tour, from 1. A bonus show has the number of the show it
        /// follows.
        /// </summary>
        public static int ShowNumber(TourPreset tour, TourShow show)
        {
            var number = 0;
            var steps = 0;
            for (var current = show; current is not null && steps <= tour.Shows.Count; current = Parent(tour, current))
            {
                if (!current.IsBonus)
                {
                    number++;
                }

                steps++;
            }

            return Math.Max(1, number);
        }

        /// <summary>The players still pick the show's songs.</summary>
        public static bool IsOpen(TourShow show) => (show?.UserPicks ?? 0) > 0;

        public static TourShow Child(TourPreset tour, TourShow show, bool bonus)
        {
            return tour.Shows.FirstOrDefault(other => other.ParentId == show.Id && other.IsBonus == bonus);
        }

        public static bool CanAdd(TourPreset tour, TourShow show, bool bonus)
        {
            return tour is { CreateYourOwn: true } && show is { IsBonus: false } && !IsOpen(show) &&
                tour.Shows.Contains(show) && ShowNumber(tour, show) < MAX_SHOWS && Child(tour, show, bonus) is null;
        }

        /// <summary>
        /// Adds the show that follows <paramref name="after"/>: the next regular show, or a bonus show
        /// with <paramref name="theme"/>. Null if it cannot be added.
        /// </summary>
        public static TourShow Add(TourPreset tour, TourShow after, bool bonus, string name,
            TourShowTheme theme = null)
        {
            if (!CanAdd(tour, after, bonus))
            {
                return null;
            }

            // Open once every song of the regular shows up to this one is played; the regular and
            // bonus shows that follow a show open together, and are drawn as a fork.
            var songsBefore = 0;
            for (var current = after; current is not null; current = Parent(tour, current))
            {
                if (!current.IsBonus)
                {
                    songsBefore += current.Songs?.Length ?? 0;
                }
            }

            var number = ShowNumber(tour, after);
            var show = NewShow(name, bonus ? number : number + 1, after.Id, bonus, theme, songsBefore);
            tour.AddShow(show);
            Order(tour);
            return show;
        }

        /// <summary>
        /// Makes the played picks the show's own songs, keeping each slot's Id so its progress stays, and
        /// drops the slots not played. False, changing nothing, unless <see cref="SHOW_SONGS"/> were played.
        /// </summary>
        public static bool Finish(TourShow show, IReadOnlyCollection<PlayedPick> played)
        {
            if (!IsOpen(show))
            {
                return false;
            }

            var bySlot = played.Where(pick => pick.Checksum is { Length: > 0 })
                .GroupBy(pick => pick.SlotId)
                .ToDictionary(group => group.Key, group => group.First());
            var songs = show.Songs ?? Array.Empty<CareerSong>();
            if (songs.Count(song => song.IsUserPick && bySlot.ContainsKey(song.Id)) < SHOW_SONGS)
            {
                return false;
            }

            show.Songs = songs.Where(song => !song.IsUserPick || bySlot.ContainsKey(song.Id)).Select(song =>
            {
                if (!song.IsUserPick)
                {
                    return song;
                }

                var pick = bySlot[song.Id];
                return new CareerSong
                {
                    Id = song.Id,
                    Identifier = CareerSongIdentifier.SongHash,
                    SongHash = HashWrapper.Create(pick.Checksum),
                    Description = pick.Description,
                    Parent = show,
                };
            }).ToArray();
            show.UserPicks = null;
            return true;
        }

        private static TourShow NewShow(string name, int number, Guid? parentId, bool bonus, TourShowTheme theme,
            int songsBefore)
        {
            if (!bonus)
            {
                var (min, max) = IntensityRange(number);
                theme = new TourShowTheme { BandIntensityMin = min, BandIntensityMax = max };
            }

            var show = new TourShow
            {
                Name = name,
                Id = Guid.NewGuid(),
                ParentId = parentId,
                IsBonus = bonus,
                Songs = Array.Empty<CareerSong>(),
                VenueSize = VENUES[Math.Clamp(number, 1, MAX_SHOWS) - 1],
                UnlockType = UnlockType.CompletionCount,
                UnlockCriteria = songsBefore,
                Theme = theme,
                UserPicks = MAX_SHOW_SONGS,
            };
            show.RefreshUserPicks();
            return show;
        }

        /// <summary>
        /// Regular shows in order, each followed by the bonus show of the one before it, so a fork
        /// stands together on the map. Progress is kept by Id, so the order can change.
        /// </summary>
        private static void Order(TourPreset tour)
        {
            var ordered = tour.Shows
                .Select((show, index) => (show, index))
                .OrderBy(entry => entry.show.UnlockCriteria)
                .ThenBy(entry => entry.show.IsBonus)
                .ThenBy(entry => entry.index)
                .Select(entry => entry.show)
                .ToList();

            for (var i = 0; i < ordered.Count; i++)
            {
                var from = IndexOf(tour.Shows, ordered[i]);
                tour.MoveShow(from, i);
            }
        }

        private static int IndexOf(IReadOnlyList<TourShow> shows, TourShow show)
        {
            for (var i = 0; i < shows.Count; i++)
            {
                if (ReferenceEquals(shows[i], show))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
