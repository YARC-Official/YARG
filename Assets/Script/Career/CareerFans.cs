using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Scores;

namespace YARG.Career
{
    /// <summary>A band's rank, derived from its fans. Lowest first: the order is the rank order.</summary>
    public enum CareerRank
    {
        GarageBand,
        LocalAct,
        ClubRegulars,
        TouringBand,
        Headliners,
        ArenaLegends,
        BiggestBand,
    }

    /// <summary>
    /// Every number that decides how many fans a song earns.
    ///
    /// <code>
    /// songFans = BASE_FANS * multiplier * starFactor(stars) * playedDifficultyFactor
    ///            * (bonus show ? BONUS_RATE : 1)
    /// </code>
    ///
    /// Only the song's best result counts (see <see cref="CareerEvaluation"/>), so replaying cannot farm fans.
    /// </summary>
    public static class CareerFans
    {
        /// <summary>Fans for a 5-star song of the easiest rating, played on Medium or below.</summary>
        public const int BASE_FANS = 1000;

        /// <summary>
        /// The cap on a result, a show, a save and a band. Well inside an int, so no total can overflow.
        /// </summary>
        public const int MAX_FANS = 1_000_000_000;

        public const float BONUS_RATE = 0.5f;

        /// <summary>The star value of a gold result.</summary>
        public const int GOLD_STARS = 6;

        /// <summary><paramref name="stars"/> is 0 to 5, or <see cref="GOLD_STARS"/>.</summary>
        public static float StarFactor(int stars)
        {
            return stars switch
            {
                >= GOLD_STARS => 1.25f,
                5             => 1f,
                4             => 0.75f,
                3             => 0.5f,
                1 or 2        => 0.25f,
                _             => 0f,
            };
        }

        /// <summary>
        /// <paramref name="lowest"/> is the lowest difficulty any player chose; null (an older result) counts
        /// as Medium.
        /// </summary>
        public static float PlayedDifficultyFactor(Difficulty? lowest)
        {
            return lowest switch
            {
                >= Difficulty.Expert => 1.5f,   // Expert and Expert+
                Difficulty.Hard      => 1.25f,
                _                    => 1f,     // Beginner, Easy, Medium
            };
        }

        /// <summary>Null if there are no players.</summary>
        public static Difficulty? LowestDifficulty(IEnumerable<PlayerScoreRecord> players)
        {
            Difficulty? lowest = null;
            foreach (var player in players ?? Enumerable.Empty<PlayerScoreRecord>())
            {
                if (lowest is null || player.Difficulty < lowest)
                {
                    lowest = player.Difficulty;
                }
            }

            return lowest;
        }

        /// <summary>Rating used for a song without any difficulty rating (or not in the library).</summary>
        public const int DEFAULT_INTENSITY = 1;

        public const int MAX_INTENSITY = 6;

        /// <summary>
        /// How many times <see cref="BASE_FANS"/> a song of this difficulty rating (0 to 6, clamped) is
        /// worth.
        /// </summary>
        public static float DifficultyMultiplier(int intensity)
        {
            // Each rating is worth 4 times the one below: a band that works its way up through the
            // hardest songs of a big library heads for a billion fans (see RANK_FANS).
            return Math.Clamp(intensity, 0, 6) switch
            {
                0 => 1f,     //     1,000 fans
                1 => 4f,     //     4,000 fans
                2 => 16f,    //    16,000 fans
                3 => 64f,    //    64,000 fans
                4 => 256f,   //   256,000 fans
                5 => 1024f,  // 1,024,000 fans
                _ => 4096f,  // 4,096,000 fans
            };
        }

        // A band's instruments, for a chart without a band difficulty. The first part of each that the song
        // has a chart and a rating for counts, so an instrument counts once.
        private static readonly YARG.Core.Instrument[][] INSTRUMENT_PARTS =
        {
            new[]
            {
                YARG.Core.Instrument.FiveFretGuitar, YARG.Core.Instrument.ProGuitar_17Fret,
                YARG.Core.Instrument.ProGuitar_22Fret, YARG.Core.Instrument.SixFretGuitar,
            },
            new[]
            {
                YARG.Core.Instrument.FiveFretBass, YARG.Core.Instrument.ProBass_17Fret,
                YARG.Core.Instrument.ProBass_22Fret, YARG.Core.Instrument.SixFretBass,
            },
            new[]
            {
                YARG.Core.Instrument.FourLaneDrums, YARG.Core.Instrument.ProDrums,
                YARG.Core.Instrument.FiveLaneDrums, YARG.Core.Instrument.EliteDrums,
            },
            new[] { YARG.Core.Instrument.Keys, YARG.Core.Instrument.ProKeys },
            new[] { YARG.Core.Instrument.Vocals, YARG.Core.Instrument.Harmony },
        };

        /// <summary>
        /// Its band difficulty, else the median of its instruments' ratings, else
        /// <see cref="DEFAULT_INTENSITY"/>.
        /// </summary>
        public static int Intensity(CareerSong song)
        {
            return Intensity(song?.SongEntry);
        }

        /// <summary>
        /// The rating of the song actually played, when another was played in the career song's place.
        /// </summary>
        public static int Intensity(CareerSong song, byte[] playedChecksum)
        {
            var entry = song?.SongEntry;
            if (playedChecksum is { Length: > 0 } &&
                (entry is null || !entry.Hash.HashBytes.AsSpan().SequenceEqual(playedChecksum)))
            {
                var played = YARG.Core.Song.HashWrapper.Create(playedChecksum);
                if (YARG.Song.SongContainer.SongsByHash.TryGetValue(played, out var songs) && songs.Count > 0)
                {
                    return Intensity(songs[0]);
                }
            }

            return Intensity(entry);
        }

        private static int Intensity(YARG.Core.Song.SongEntry entry)
        {
            if (entry is null)
            {
                return DEFAULT_INTENSITY;
            }

            int intensity = entry.BandDifficulty;
            if (intensity < 0)
            {
                intensity = InstrumentIntensity(entry) ?? DEFAULT_INTENSITY;
            }

            return Math.Min(intensity, MAX_INTENSITY);
        }

        // The median rating of the song's charted instruments; with an even number, halfway between the
        // middle two, rounded up. Null: none is rated.
        private static int? InstrumentIntensity(YARG.Core.Song.SongEntry entry)
        {
            Span<int> ratings = stackalloc int[INSTRUMENT_PARTS.Length];
            int count = 0;
            foreach (var parts in INSTRUMENT_PARTS)
            {
                foreach (var part in parts)
                {
                    int rating = entry[part].Intensity;
                    if (rating >= 0 && entry.HasInstrument(part))
                    {
                        // Kept in order as they are added.
                        rating = Math.Min(rating, MAX_INTENSITY);
                        int at = count++;
                        for (; at > 0 && ratings[at - 1] > rating; at--)
                        {
                            ratings[at] = ratings[at - 1];
                        }

                        ratings[at] = rating;
                        break;
                    }
                }
            }

            if (count == 0)
            {
                return null;
            }

            return count % 2 == 1 ? ratings[count / 2] : (ratings[count / 2 - 1] + ratings[count / 2] + 1) / 2;
        }

        /// <summary>
        /// <paramref name="playedChecksum"/> is the song actually played: when it is not the career's own (a
        /// substitute), its rating decides.
        /// </summary>
        public static int SongFans(TourShow show, CareerSong song, int stars, Difficulty? lowestDifficulty = null,
            byte[] playedChecksum = null)
        {
            return Fans(DifficultyMultiplier(Intensity(song, playedChecksum)), show.IsBonus, stars, lowestDifficulty);
        }

        public static int SongFans(TourShow show, CareerSong song, CareerSongCompletions row)
        {
            return SongFans(show, song, row.IsGold ? GOLD_STARS : row.BandStars, row.LowestDifficulty,
                row.SongChecksum);
        }

        /// <summary>
        /// The most the song can earn: gold, every player on Expert. With <paramref
        /// name="unratedAsHardest"/>, a song whose rating is not known counts as the hardest there is, not
        /// <see cref="DEFAULT_INTENSITY"/>.
        /// </summary>
        public static int TopSongFans(TourShow show, CareerSong song, bool unratedAsHardest = false)
        {
            var intensity = unratedAsHardest && song?.SongEntry is null ? MAX_INTENSITY : Intensity(song);
            return Fans(DifficultyMultiplier(intensity), show.IsBonus, GOLD_STARS, Difficulty.Expert);
        }

        private static int Fans(float multiplier, bool bonusShow, int stars, Difficulty? lowestDifficulty)
        {
            double fans = BASE_FANS * multiplier * StarFactor(stars);
            fans *= PlayedDifficultyFactor(lowestDifficulty);
            if (bonusShow)
            {
                fans *= BONUS_RATE;
            }

            // Capped before the cast, which would wrap a value too large for an int.
            return (int) Math.Clamp(Math.Round(fans, MidpointRounding.AwayFromZero), -MAX_FANS, MAX_FANS);
        }

        /// <summary>Adds fans up, stopping at <see cref="MAX_FANS"/>.</summary>
        public static int Total(IEnumerable<int> fans)
        {
            long total = 0;
            foreach (var amount in fans)
            {
                total += amount;
            }

            return (int) Math.Min(total, MAX_FANS);
        }

        /// <summary>The tour gates a show on <see cref="UnlockType.FanCount"/>.</summary>
        public static bool FanGated(TourPreset tour)
        {
            if (tour?.Shows is null)
            {
                return false;
            }

            foreach (var show in tour.Shows)
            {
                if (show.UnlockType == UnlockType.FanCount)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Every tour earns and shows fans.</summary>
        public static bool UsesFans(TourPreset tour)
        {
            return tour?.Shows is not null;
        }

        /// <summary>Fans needed for each <see cref="CareerRank"/>, indexed by the rank.</summary>
        private static readonly int[] RANK_FANS =
        {
            0,             // Garage Band
            10_000,        // Local Act
            100_000,       // Club Regulars
            1_000_000,     // Touring Band
            10_000_000,    // Headliners
            100_000_000,   // Arena Legends
            1_000_000_000, // Biggest Band in the World
        };

        public static int RankFans(CareerRank rank)
        {
            return RANK_FANS[Math.Clamp((int) rank, 0, RANK_FANS.Length - 1)];
        }

        public static CareerRank Rank(int fans)
        {
            var rank = CareerRank.GarageBand;
            for (var i = 1; i < RANK_FANS.Length; i++)
            {
                if (fans >= RANK_FANS[i])
                {
                    rank = (CareerRank) i;
                }
            }

            return rank;
        }

        /// <summary>Null at the top rank.</summary>
        public static (CareerRank rank, int fansNeeded)? NextRank(int fans)
        {
            var current = Rank(fans);
            if ((int) current >= RANK_FANS.Length - 1)
            {
                return null;
            }

            var next = current + 1;
            return (next, RankFans(next) - Math.Max(0, fans));
        }

        /// <summary>The sum over the band's active saves, one evaluation per save.</summary>
        public static int BandFans(IEnumerable<CareerEvaluation> saveEvaluations)
        {
            return Total(saveEvaluations.Where(evaluation => evaluation is { UsesFans: true })
                .Select(evaluation => evaluation.TotalFans));
        }
    }
}
