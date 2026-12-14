using System;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using YARG.Career;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Dialogs;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Song;

namespace YARG.Menu.Career
{
    public class CareerThemeEditor
    {
        private static readonly int?[] INTENSITIES = { null, 0, 1, 2, 3, 4, 5, 6 };

        private readonly CareerPreset _tour;
        private readonly Action<CareerTheme> _onSave;
        private readonly CareerTheme _theme = new();
        private readonly ListDialog _dialog;
        private readonly NavigationGroup _navGroup;
        private readonly ScrollRect _scroll;

        private readonly int?[] _decades = SongContainer.Songs.Where(song => song.YearAsNumber != int.MaxValue)
            .Select(song => (int?) (song.YearAsNumber / 10 * 10)).Distinct().OrderBy(year => year).Prepend(null)
            .ToArray();
        private readonly string[] _genres = Distinct(song => song.Genre);
        private readonly string[] _sources = Distinct(song => SongSources.SourceToGameName(song.Source));

        private CareerThemeEditor(CareerPreset tour, Action<CareerTheme> onSave)
        {
            _tour = tour;
            _onSave = onSave;
            _dialog = DialogManager.Instance.ShowList(null);
            _navGroup = _dialog.GetComponentInChildren<NavigationGroup>();
            _scroll = _dialog.GetComponentInChildren<ScrollRect>();
            _navGroup.SelectionChanged += (_, origin) =>
            {
                if (origin == SelectionOrigin.Navigation && _navGroup.SelectedIndex is { } index)
                {
                    Canvas.ForceUpdateCanvases();
                    _scroll.verticalNormalizedPosition =
                        1f - Mathf.Clamp01(index / Mathf.Max(1f, _scroll.content.childCount - 1));
                }
            };
        }

        public static async UniTaskVoid Open(CareerPreset tour, Action<CareerTheme> onSave)
        {
            await DialogManager.Instance.WaitUntilCurrentClosed();
            new CareerThemeEditor(tour, onSave).ShowMain(0);
        }

        private static string[] Distinct(Func<SongEntry, string> value) => SongContainer.Songs.Select(value)
            .Where(text => !string.IsNullOrEmpty(text)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(text => text).ToArray();

        private static string Label(string key) => Localize.Key("Menu.Career.Theme.Editor." + key);

        private static string Field(string key, string value) =>
            Localize.KeyFormat("Menu.Career.Theme.Editor.Field", Label(key), value ?? Label("Any"));

        private void ShowMain(int selected)
        {
            var songs = SongContainer.Songs.Count(CareerCustomTours.SongFilter(_tour, _theme));
            var fields = new[]
            {
                PickOne("FromYear", _theme.YearMin, _decades, year => _theme.YearMin = year),
                PickOne("ToYear", _theme.YearMax, _decades.Select(year => year + 9).ToArray(),
                    year => _theme.YearMax = year),
                PickMany("Genres", _theme.Genres, _genres, genres => _theme.Genres = genres),
                PickMany("Sources", _theme.Sources, _sources, sources => _theme.Sources = sources),
                PickOne("MinIntensity", _theme.BandIntensityMin, INTENSITIES, min => _theme.BandIntensityMin = min),
                PickOne("MaxIntensity", _theme.BandIntensityMax, INTENSITIES, max => _theme.BandIntensityMax = max),
            };
            ShowPage(Localize.KeyFormat("Menu.Career.Theme.Editor.Title", songs), selected,
                fields.Select(field => field.Text).ToArray(), _ => false, index => fields[index].Open(index));

            _dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.CancelButton,
                DialogManager.Instance.ClearDialog);
            _dialog.AddDialogButton("Menu.Common.Save", MenuData.Colors.ConfirmButton, () =>
            {
                if (songs == 0)
                {
                    ToastManager.ToastWarning(Localize.Key("Menu.Career.Theme.NoSongs"));
                    return;
                }

                DialogManager.Instance.ClearDialog();
                _onSave(string.IsNullOrEmpty(_theme.Describe()) ? null : _theme);
            });
        }

        private (string Text, Action<int> Open) PickOne(string key, int? value, int?[] choices, Action<int?> set)
        {
            return (Field(key, value?.ToString()), row => ShowPage(Label(key), Array.IndexOf(choices, value),
                choices.Select(choice => choice?.ToString() ?? Label("Any")).ToArray(),
                index => choices[index] == value, index =>
                {
                    set(choices[index]);
                    ShowMain(row);
                }));
        }

        private (string Text, Action<int> Open) PickMany(string key, string[] value, string[] choices,
            Action<string[]> set)
        {
            return (Field(key, value is null ? null : string.Join(", ", value)), row =>
            {
                var picked = (value ?? Array.Empty<string>()).ToHashSet();
                ColoredButton[] buttons = null;
                buttons = ShowPage(Label(key), 0, choices, index => picked.Contains(choices[index]), index =>
                {
                    if (!picked.Remove(choices[index]))
                    {
                        picked.Add(choices[index]);
                    }

                    CareerListMenu.ShowMember(buttons[index], picked.Contains(choices[index]));
                });

                _dialog.AddDialogButton("Menu.Career.Theme.Editor.Done", MenuData.Colors.ConfirmButton, () =>
                {
                    set(picked.Count == 0 ? null : choices.Where(picked.Contains).ToArray());
                    ShowMain(row);
                });
            });
        }

        private ColoredButton[] ShowPage(string title, int selected, string[] rows, Func<int, bool> picked,
            Action<int> click)
        {
            _dialog.ClearDialog();
            _scroll.content.DetachChildren();
            _dialog.Title.text = title;

            var buttons = rows.Select((text, index) =>
            {
                var button = _dialog.AddListButton(text, () => click(index), false);
                CareerListMenu.ShowMember(button, picked(index));
                _navGroup.AddNavigatable(
                    RuntimeNavigatable.AttachTextHighlight(button.gameObject, button.OnClick.Invoke));
                return button;
            }).ToArray();
            _navGroup.SelectAt(selected, SelectionOrigin.Navigation);
            return buttons;
        }
    }
}