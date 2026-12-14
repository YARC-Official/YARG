using System;
using System.Linq;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Song;

namespace YARG.Career
{
    public class CareerTheme
    {
        public int?     YearMin;
        public int?     YearMax;
        public string[] Genres;
        public string[] Sources;
        public int?     BandIntensityMin;
        public int?     BandIntensityMax;

        public bool Fits(SongEntry song)
        {
            int? year = song.YearAsNumber == int.MaxValue ? null : song.YearAsNumber;
            int? intensity = song.BandDifficulty < 0 ? null : song.BandDifficulty;

            return InRange(year, YearMin, YearMax) && InRange(intensity, BandIntensityMin, BandIntensityMax) &&
                AnyOf(Genres, song.Genre) && AnyOf(Sources, SongSources.SourceToGameName(song.Source));
        }

        public CareerTheme Copy()
        {
            return (CareerTheme) MemberwiseClone();
        }

        public string Describe()
        {
            var or = $" {Localize.Key("Menu.Career.Theme.Or")} ";
            return string.Join(", ", new[]
            {
                Range(YearMin, YearMax),
                Genres is { Length: > 0 } ? string.Join(or, Genres) : null,
                Sources is { Length: > 0 } ? string.Join(or, Sources) : null,
                Range(BandIntensityMin, BandIntensityMax) is { } intensity
                    ? Localize.KeyFormat("Menu.Career.Theme.Intensity", intensity)
                    : null,
            }.Where(part => part is not null));
        }

        private static string Range(int? min, int? max)
        {
            return min is null && max is null ? null
                : min == max ? min.ToString()
                : max is null ? Localize.KeyFormat("Menu.Career.Theme.Since", min.Value)
                : min is null ? Localize.KeyFormat("Menu.Career.Theme.Until", max.Value)
                : Localize.KeyFormat("Menu.Career.Theme.Range", min.Value, max.Value);
        }

        private static bool InRange(int? value, int? min, int? max)
        {
            return min is null && max is null || value >= (min ?? int.MinValue) && value <= (max ?? int.MaxValue);
        }

        private static bool AnyOf(string[] values, string value)
        {
            return values is not { Length: > 0 } ||
                values.Any(wanted => string.Equals(wanted, value, StringComparison.OrdinalIgnoreCase));
        }
    }
}