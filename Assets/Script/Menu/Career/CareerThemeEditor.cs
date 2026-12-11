using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using YARG.Career;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Dialogs;
using YARG.Menu.Persistent;
using YARG.Song;

namespace YARG.Menu.Career
{
    /// <summary>
    /// The theme of a bonus show the players build (see <see cref="CareerCustomTours"/>): a range of
    /// years, artists, and genres picked from those of the library. One list dialog; the years and
    /// artists rows close it for a text dialog, then it opens again.
    /// </summary>
    public static class CareerThemeEditor
    {
        private enum Choice
        {
            Cancel,
            Years,
            Artists,
            Save,
        }

        /// <summary>The edited theme (a copy), or null if cancelled.</summary>
        public static async UniTask<CareerGigTheme> Edit(CareerGigTheme current)
        {
            var theme = current is null ? new CareerGigTheme() : new CareerGigTheme(current);
            var genres = Genres(theme);
            var chosen = new HashSet<string>((theme.Genres ?? Array.Empty<string>()).Select(CareerThemes.NormalizeGenre));

            while (true)
            {
                await DialogManager.Instance.WaitUntilCurrentClosed();
                await UniTask.Yield();

                var choice = Choice.Cancel;
                var dialog = DialogManager.Instance.ShowList(Localize.Key("Menu.Career.ThemeEditor.Title"));
                dialog.ClearButtons();

                CareerBandDialogs.AddNavigableListButton(dialog,
                    Localize.KeyFormat("Menu.Career.ThemeEditor.Years", YearsText(theme)), () => choice = Choice.Years);
                CareerBandDialogs.AddNavigableListButton(dialog,
                    Localize.KeyFormat("Menu.Career.ThemeEditor.Artists", ArtistsText(theme)), () => choice = Choice.Artists);

                foreach (var genre in genres)
                {
                    var key = CareerThemes.NormalizeGenre(genre);
                    ColoredButton row = null;
                    Menu.ColoredButton pill = null;
                    row = CareerBandDialogs.AddNavigableListButton(dialog, genre, () =>
                    {
                        if (!chosen.Remove(key))
                        {
                            chosen.Add(key);
                        }

                        ShowGenre(row, pill, genre, chosen.Contains(key));
                    }, false);

                    pill = CareerBandDialogs.AddTogglePill(row);
                    ShowGenre(row, pill, genre, chosen.Contains(key));
                }

                dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.CancelButton,
                    DialogManager.Instance.ClearDialog);
                dialog.AddDialogButton("Menu.Career.ThemeEditor.Save", MenuData.Colors.ConfirmButton, () =>
                {
                    choice = Choice.Save;
                    DialogManager.Instance.ClearDialog();
                });

                await dialog.WaitUntilClosed();
                theme.Genres = genres.Where(genre => chosen.Contains(CareerThemes.NormalizeGenre(genre))).ToArray();

                switch (choice)
                {
                    case Choice.Cancel:
                        return null;
                    case Choice.Save:
                        return theme;
                    case Choice.Years:
                        await AskYears(theme);
                        break;
                    case Choice.Artists:
                        var artists = await CareerBandDialogs.AskText(Localize.Key("Menu.Career.ThemeEditor.ArtistsTitle"),
                            string.Join(", ", theme.Artists ?? Array.Empty<string>()));
                        if (artists is not null)
                        {
                            theme.Artists = artists.Split(',').Select(artist => artist.Trim())
                                .Where(artist => artist.Length > 0).ToArray();
                        }

                        break;
                }
            }
        }

        private static async UniTask AskYears(CareerGigTheme theme)
        {
            var from = await CareerBandDialogs.AskText(Localize.Key("Menu.Career.ThemeEditor.FromTitle"),
                theme.YearMin?.ToString());
            if (from is null)
            {
                return;
            }

            var to = await CareerBandDialogs.AskText(Localize.Key("Menu.Career.ThemeEditor.ToTitle"),
                theme.YearMax?.ToString());
            if (to is null)
            {
                return;
            }

            theme.YearMin = Year(from);
            theme.YearMax = Year(to);
            if (theme.YearMin > theme.YearMax)
            {
                (theme.YearMin, theme.YearMax) = (theme.YearMax, theme.YearMin);
            }
        }

        private static int? Year(string text)
        {
            return int.TryParse(text?.Trim(), out var year) && year is > 0 and < 10000 ? year : null;
        }

        private static string YearsText(CareerGigTheme theme)
        {
            return (theme.YearMin, theme.YearMax) switch
            {
                ({ } from, { } to) => from == to ? from.ToString() : Localize.KeyFormat("Menu.Career.Theme.Years", from, to),
                ({ } since, null)  => Localize.KeyFormat("Menu.Career.Theme.Since", since),
                (null, { } until)  => Localize.KeyFormat("Menu.Career.Theme.Until", until),
                _                  => Localize.Key("Menu.Career.ThemeEditor.Any"),
            };
        }

        private static string ArtistsText(CareerGigTheme theme)
        {
            return theme.Artists is { Length: > 0 } artists
                ? string.Join(", ", artists)
                : Localize.Key("Menu.Career.ThemeEditor.Any");
        }

        /// <summary>Every genre of the library (and of the theme), one spelling each, sorted.</summary>
        private static List<string> Genres(CareerGigTheme theme)
        {
            return SongContainer.Genres.Keys.Select(genre => genre.Original)
                .Concat(theme.Genres ?? Array.Empty<string>())
                .Where(genre => CareerThemes.NormalizeGenre(genre).Length > 0)
                .GroupBy(CareerThemes.NormalizeGenre)
                .Select(group => group.First().Trim())
                .OrderBy(genre => genre, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static void ShowGenre(ColoredButton row, Menu.ColoredButton pill, string genre, bool on)
        {
            if (pill == null)
            {
                row.Text.text = Localize.KeyFormat(on ? "Menu.Career.ThemeEditor.GenreOn" : "Menu.Career.ThemeEditor.GenreOff", genre);
                return;
            }

            row.Text.text = genre;
            CareerBandDialogs.ShowTogglePill(pill, on,
                Localize.Key(on ? "Menu.Career.ThemeEditor.PillOn" : "Menu.Career.ThemeEditor.PillOff"));
        }
    }
}
