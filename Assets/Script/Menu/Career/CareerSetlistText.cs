using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using YARG.Career;
using YARG.Localization;

namespace YARG.Menu.Career
{
    /// <summary>Text for how a show is played (lang <c>Menu.Career.Show.*</c>).</summary>
    public static class CareerSetlistText
    {
        /// <summary>"Full set · Pick 2 of 4 · Encore at 4 stars average · Mystery setlist · All Strums", or null.</summary>
        public static string ShowLine(TourShow show, string picks = null)
        {
            if (show is null)
            {
                return null;
            }

            var parts = new List<string>();
            var set = CareerSetlists.SetSongIndexes(show).Count;
            if (CareerSetlists.IsFullSet(show))
            {
                parts.Add(CareerSetlists.PicksSongs(show)
                    ? Localize.KeyFormat("Menu.Career.Show.Pick", CareerSetlists.RequiredSongs(show), set)
                    : Localize.Key("Menu.Career.Show.FullSet"));
            }
            else if (CareerSetlists.PicksSongs(show))
            {
                parts.Add(Localize.KeyFormat("Menu.Career.Show.Any", CareerSetlists.RequiredSongs(show), set));
            }

            if (CareerSetlists.HasEncore(show))
            {
                parts.Add(Localize.KeyFormat("Menu.Career.Show.Encore", Stars(show.EncoreMinStars.Value)));
            }

            if (ThemeLine(show.Theme) is { } theme)
            {
                parts.Add(Localize.KeyFormat("Menu.Career.Theme.Line", theme));
            }

            if (picks is not null)
            {
                parts.Add(picks);
            }
            else if (show.UserPicks is > 0 and var count)
            {
                parts.Add(Localize.KeyFormat(count == 1 ? "Menu.Career.Theme.PicksOne" : "Menu.Career.Theme.Picks", count));
            }

            if (show.Mystery)
            {
                parts.Add(Localize.Key("Menu.Career.Show.Mystery"));
            }

            if (RulesLine(show) is { } rules)
            {
                parts.Add(rules);
            }

            return parts.Count == 0 ? null : string.Join("  ·  ", parts);
        }

        /// <summary>
        /// "1980-1989, Metal or Punk, Rock Band 1, or 3 listed songs", or null without a theme.
        /// </summary>
        public static string ThemeLine(TourShowTheme theme)
        {
            if (theme is null || theme.IsEmpty)
            {
                return null;
            }

            var parts = new List<string>();
            if (theme.YearMin is { } from && theme.YearMax is { } to)
            {
                parts.Add(from == to ? from.ToString() : Localize.KeyFormat("Menu.Career.Theme.Years", from, to));
            }
            else if (theme.YearMin is { } since)
            {
                parts.Add(Localize.KeyFormat("Menu.Career.Theme.Since", since));
            }
            else if (theme.YearMax is { } until)
            {
                parts.Add(Localize.KeyFormat("Menu.Career.Theme.Until", until));
            }

            if (theme.HasIntensity)
            {
                parts.Add(Localize.KeyFormat("Menu.Career.Theme.Intensity",
                    IntensityRange(theme.BandIntensityMin, theme.BandIntensityMax)));
            }

            var who = (theme.Genres ?? Array.Empty<string>()).Concat(theme.Artists ?? Array.Empty<string>())
                .Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim()).ToList();
            if (who.Count > 0)
            {
                parts.Add(string.Join($" {Localize.Key("Menu.Career.Theme.Or")} ", who));
            }

            var sources = (theme.Sources ?? Array.Empty<string>()).Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => YARG.Song.SongSources.TryGetSource(value.Trim(), out var source)
                    ? source.GetDisplayName()
                    : value.Trim())
                .ToList();
            if (sources.Count > 0)
            {
                parts.Add(string.Join($" {Localize.Key("Menu.Career.Theme.Or")} ", sources));
            }

            var text = string.Join(", ", parts);
            var listed = theme.Songs?.Length ?? 0;
            if (listed > 0)
            {
                text = text.Length == 0
                    ? Localize.KeyFormat("Menu.Career.Theme.ListedOnly", listed)
                    : Localize.KeyFormat("Menu.Career.Theme.Listed", text, listed);
            }

            return text;
        }

        /// <summary>"2" or "2-4".</summary>
        public static string IntensityRange(int? min, int? max)
        {
            var from = min ?? 0;
            var to = max ?? 6;
            return from == to ? from.ToString() : $"{from}-{to}";
        }

        /// <summary>"All Strums, 125% speed or faster", or null if the show has no show rules.</summary>
        public static string RulesLine(TourShow show)
        {
            if (!TourShowRules.HasRules(show))
            {
                return null;
            }

            var parts = TourShowRules.Flags(TourShowRules.ForcedModifiers(show))
                .Select(modifier => modifier.ToLocalizedName())
                .ToList();
            if (show.MinSongSpeed is { } speed && speed > 100)
            {
                parts.Add(Localize.KeyFormat("Menu.Career.Show.RuleSpeed", speed));
            }

            return parts.Count == 0 ? null : string.Join(", ", parts);
        }

        /// <summary>
        /// "Show rules: ..." for the career song about to be played, or null if its show has none.
        /// </summary>
        public static string RulesForCurrentSong()
        {
            var context = GlobalVariables.State.CurrentCareer;
            if (context is null)
            {
                return null;
            }

            var tour = CareerBands.AllTours().FirstOrDefault(c => c.Id == context.TourId);
            var rules = RulesLine(tour?.Shows.FirstOrDefault(show => show.Id == context.ShowId));
            return rules is null ? null : Localize.KeyFormat("Menu.Career.Show.Rules", rules);
        }

        public static string Stars(float stars) => stars.ToString("0.#", CultureInfo.CurrentCulture);

        /// <summary>
        /// The career song about to be played is hidden (a mystery song or an encore, not yet played): what
        /// to show in place of its title and artist.
        /// </summary>
        public static bool HideCurrentSong(out string title, out string artist)
        {
            title = artist = null;
            var context = GlobalVariables.State.CurrentCareer;
            if (context is null)
            {
                return false;
            }

            var tour = CareerBands.AllTours().FirstOrDefault(c => c.Id == context.TourId);
            var showIndex = tour?.Shows.ToList().FindIndex(show => show.Id == context.ShowId) ?? -1;
            if (showIndex < 0)
            {
                return false;
            }

            var show = tour.Shows[showIndex];
            var songIndex = System.Array.FindIndex(show.Songs, song => song.Id == context.CareerSongId);
            if (songIndex < 0 || !(show.Mystery || show.Songs[songIndex].IsEncore))
            {
                return false;
            }

            var evaluation = CareerMenu.Evaluate(tour, CareerMenu.FindSaveId(tour));
            var completed = evaluation.ShowResults[showIndex].Songs[songIndex].Completed;
            if (!CareerSetlists.IsHidden(show, show.Songs[songIndex], completed))
            {
                return false;
            }

            title = HiddenTitle(show.Songs[songIndex]);
            artist = HiddenDetail(show, show.Songs[songIndex]);
            return true;
        }

        public static string HiddenTitle(CareerSong song)
        {
            return Localize.Key(song.IsEncore ? "Menu.Career.Show.EncoreTitle" : "Menu.Career.Show.MysteryTitle");
        }

        public static string HiddenDetail(TourShow show, CareerSong song)
        {
            return song.IsEncore && show.EncoreMinStars is { } bar
                ? Localize.KeyFormat("Menu.Career.Show.EncoreHidden", Stars(bar))
                : Localize.Key("Menu.Career.Show.MysteryDetail");
        }
    }
}
