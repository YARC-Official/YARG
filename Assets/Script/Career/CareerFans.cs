using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Core.Song;
using YARG.Scores;

namespace YARG.Career
{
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

    public static class CareerFans
    {
        public const int MAX_FANS = 1_000_000_000;

        private const int BASE_FANS = 1000;
        private const int DEFAULT_INTENSITY = 1;
        private const int MAX_INTENSITY = 6;

        private static readonly Instrument[][] INSTRUMENT_PARTS =
        {
            new[]
            {
                Instrument.FiveFretGuitar, Instrument.ProGuitar_17Fret, Instrument.ProGuitar_22Fret,
                Instrument.SixFretGuitar,
            },
            new[]
            {
                Instrument.FiveFretBass, Instrument.ProBass_17Fret, Instrument.ProBass_22Fret,
                Instrument.SixFretBass,
            },
            new[] { Instrument.FourLaneDrums, Instrument.ProDrums, Instrument.FiveLaneDrums, Instrument.EliteDrums },
            new[] { Instrument.Keys, Instrument.ProKeys },
            new[] { Instrument.Vocals, Instrument.Harmony },
        };

        private static readonly int[] RANK_FANS =
        {
            0,
            10_000,
            100_000,
            1_000_000,
            10_000_000,
            100_000_000,
            MAX_FANS,
        };

        public static int SongFans(CareerTier tier, CareerSong song, CareerSongCompletions row)
        {
            var stars = row.IsGold ? 1.5 : row.BandStars switch
            {
                5      => 1.25,
                4      => 1,
                3      => 0.5,
                1 or 2 => 0.25,
                _      => 0,
            };
            var difficulty = row.LowestDifficulty switch
            {
                >= Difficulty.Expert => 1.5,
                Difficulty.Hard      => 1.25,
                _                    => 1,
            };
            var fans = (BASE_FANS << (2 * Intensity(song.SongEntry))) * stars * difficulty * (tier.IsBonus ? 0.5 : 1);
            return (int) Math.Round(fans, MidpointRounding.AwayFromZero);
        }

        public static int Total(IEnumerable<int> fans)
        {
            return (int) Math.Min(fans.Sum(amount => (long) amount), MAX_FANS);
        }

        public static CareerRank Rank(int fans)
        {
            return (CareerRank) Array.FindLastIndex(RANK_FANS, needed => fans >= needed);
        }

        public static (CareerRank rank, int fansNeeded) NextRank(int fans)
        {
            var next = Rank(fans) + 1;
            return next > CareerRank.BiggestBand ? (CareerRank.BiggestBand, 0) : (next, RANK_FANS[(int) next] - fans);
        }

        public static int Intensity(SongEntry entry)
        {
            if (entry is null)
            {
                return DEFAULT_INTENSITY;
            }

            if (entry.BandDifficulty >= 0)
            {
                return Math.Min((int) entry.BandDifficulty, MAX_INTENSITY);
            }

            //If a song is missing the full band difficuly, but has instrument difficulty,
            //Take the median instrument difficulty for the song difficulty.
            var ratings = INSTRUMENT_PARTS
                .SelectMany(parts =>
                    parts.Where(part => entry.HasInstrument(part) && entry[part].Intensity >= 0).Take(1))
                .Select(part => Math.Min((int) entry[part].Intensity, MAX_INTENSITY))
                .OrderBy(rating => rating)
                .ToList();
            return ratings.Count == 0
                ? DEFAULT_INTENSITY
                : (ratings[(ratings.Count - 1) / 2] + ratings[ratings.Count / 2] + 1) / 2;
        }
    }
}