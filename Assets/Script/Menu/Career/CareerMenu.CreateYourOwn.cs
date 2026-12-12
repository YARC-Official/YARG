using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine;
using YARG.Career;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Persistent;
using YARG.Settings.Customization;

namespace YARG.Menu.Career
{
    // Tours the players build show by show (see CareerCustomTours): an open show lists the picks played
    // and one empty pick, until it is full, then Finish Show. Orange edits an open bonus show's theme, and
    // adds the next show after a finished one. Also the show's rule on the map.
    public partial class CareerMenu
    {
        private bool BuildsShows => _tour is { CreateYourOwn: true };

        private List<TourShowPlayViewType> BuildRows(TourShow show, int showIndex, CareerEvaluation.TourShowResult result)
        {
            var rows = new List<TourShowPlayViewType>();
            if (!BuildsShows)
            {
                return rows;
            }

            if (CareerCustomTours.IsOpen(show))
            {
                if (PlayedPicks(show, result).Count >= CareerCustomTours.SHOW_SONGS)
                {
                    rows.Add(new TourShowPlayViewType(show.Id, Localize.Key("Menu.Career.CreateTour.Finish"),
                        Localize.Key("Menu.Career.CreateTour.FinishReady"), true,
                        () => FinishShow(show, showIndex).Forget()));
                }
            }

            return rows;
        }

        /// <summary>
        /// An open show shows its picks up to the first one not played: each song played adds the next.
        /// </summary>
        private bool HidesPick(TourShow show, int songIndex, CareerEvaluation.TourShowResult result)
        {
            if (!BuildsShows || !CareerCustomTours.IsOpen(show) || !IsEmptyPick(show, songIndex, result))
            {
                return false;
            }

            for (var i = 0; i < songIndex; i++)
            {
                if (IsEmptyPick(show, i, result))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsEmptyPick(TourShow show, int songIndex, CareerEvaluation.TourShowResult result)
        {
            return show.Songs[songIndex].IsUserPick &&
                !(songIndex < result.Songs.Count && result.Songs[songIndex] is { Completed: true });
        }

        /// <summary>An empty pick's line in a regular show: the intensity its song must have.</summary>
        private string PickDetail(TourShow show)
        {
            if (!BuildsShows || show.IsBonus || !CareerCustomTours.IsOpen(show))
            {
                return null;
            }

            var (min, max) = CareerCustomTours.IntensityRange(CareerCustomTours.ShowNumber(_tour, show));
            return Localize.KeyFormat("Menu.Career.CreateTour.PickDetail", CareerSetlistText.IntensityRange(min, max));
        }

        /// <summary>How many songs an open show takes.</summary>
        private string ShowPicks(TourShow show)
        {
            return BuildsShows && CareerCustomTours.IsOpen(show)
                ? Localize.KeyFormat("Menu.Career.CreateTour.Picks", CareerCustomTours.SHOW_SONGS, show.UserPicks)
                : null;
        }

        /// <summary>The map's text for an open show: what the players have to play to finish it.</summary>
        private string ShowRule(TourShow show)
        {
            if (!BuildsShows || !CareerCustomTours.IsOpen(show))
            {
                return null;
            }

            if (show.IsBonus)
            {
                return Localize.KeyFormat("Menu.Career.CreateTour.RuleBonus", CareerCustomTours.SHOW_SONGS);
            }

            var (min, max) = CareerCustomTours.IntensityRange(CareerCustomTours.ShowNumber(_tour, show));
            return Localize.KeyFormat("Menu.Career.CreateTour.Rule", CareerCustomTours.SHOW_SONGS,
                CareerSetlistText.IntensityRange(min, max));
        }

        /// <summary>The show's pick slots that have been played, with the song each was played on.</summary>
        private List<CareerCustomTours.PlayedPick> PlayedPicks(TourShow show, CareerEvaluation.TourShowResult result)
        {
            var picks = new List<CareerCustomTours.PlayedPick>();
            for (var i = 0; i < show.Songs.Length && i < result.Songs.Count; i++)
            {
                if (!show.Songs[i].IsUserPick || result.Songs[i] is not { Completed: true } songResult ||
                    !_completionById.TryGetValue(songResult.CountedCompletionId, out var row) ||
                    row.SongChecksum is not { Length: > 0 } checksum)
                {
                    continue;
                }

                var song = FindSong(HashWrapper.Create(checksum));
                picks.Add(new CareerCustomTours.PlayedPick
                {
                    SlotId = show.Songs[i].Id,
                    Checksum = checksum,
                    Description = song is null ? null : $"{song.Artist.Original} - {song.Name.Original}",
                });
            }

            return picks;
        }

        private async UniTaskVoid FinishShow(TourShow show, int showIndex)
        {
            if (_tour is null || _evaluation is null || DialogManager.Instance.IsDialogShowing ||
                showIndex >= _evaluation.ShowResults.Count)
            {
                return;
            }

            if (!CareerCustomTours.Finish(show, PlayedPicks(show, _evaluation.ShowResults[showIndex])))
            {
                ToastManager.ToastInformation(Localize.KeyFormat("Menu.Career.CreateTour.FinishNeedsPicks",
                    CareerCustomTours.SHOW_SONGS));
                return;
            }

            SaveTour(show);
            await UniTask.Yield();
            await AddNextShowAsync(show);
        }

        /// <summary>The selected show, when it is finished and the next show can still be added after it.</summary>
        private TourShow NextShowAddable()
        {
            if (!BuildsShows)
            {
                return null;
            }

            var selected = SelectedShowId();
            return _tour.Shows.FirstOrDefault(show => show.Id == selected && !CareerCustomTours.IsOpen(show) &&
                (CareerCustomTours.CanAdd(_tour, show, false) || CareerCustomTours.CanAdd(_tour, show, true)));
        }

        private void AddNextToSelected()
        {
            if (!_videoPlaying && !DialogManager.Instance.IsDialogShowing && NextShowAddable() is { } show)
            {
                AddNextShowAsync(show).Forget();
            }
        }

        /// <summary>Asks which show comes next (regular or bonus, whichever is still free) and adds it.</summary>
        private async UniTask AddNextShowAsync(TourShow show)
        {
            var canRegular = CareerCustomTours.CanAdd(_tour, show, false);
            var canBonus = CareerCustomTours.CanAdd(_tour, show, true);
            if (!canRegular && !canBonus)
            {
                return;
            }

            var number = CareerCustomTours.ShowNumber(_tour, show);
            bool? bonus = null;
            var dialog = DialogManager.Instance.ShowList(Localize.Key("Menu.Career.CreateTour.AddTitle"));
            dialog.ClearButtons();
            if (canRegular)
            {
                var (min, max) = CareerCustomTours.IntensityRange(number + 1);
                CareerBandDialogs.AddNavigableListButton(dialog, Localize.KeyFormat("Menu.Career.CreateTour.AddRegular",
                    number + 1, CareerSetlistText.IntensityRange(min, max)), () => bonus = false);
            }

            if (canBonus)
            {
                CareerBandDialogs.AddNavigableListButton(dialog, Localize.Key("Menu.Career.CreateTour.AddBonus"),
                    () => bonus = true);
            }

            dialog.AddDialogButton("Menu.Career.CreateTour.NotNow", MenuData.Colors.CancelButton,
                DialogManager.Instance.ClearDialog);
            await dialog.WaitUntilClosed();

            if (bonus is null)
            {
                return;
            }

            CareerThemeEditor.Result edited = null;
            if (bonus.Value)
            {
                edited = await ThemePage(null, null);
                if (edited is null)
                {
                    return;
                }
            }

            var name = bonus.Value
                ? Localize.KeyFormat("Menu.Career.CreateTour.BonusName", number)
                : Localize.KeyFormat("Menu.Career.CreateTour.ShowName", number + 1);
            var theme = edited?.Theme;
            var added = CareerCustomTours.Add(_tour, show, bonus.Value, name, theme is { IsEmpty: false } ? theme : null);
            if (added is not null)
            {
                added.CustomUnlockText = edited?.Description;
                SaveTour(added);
            }
        }

        /// <summary>The Theme Editor page, over the tour screen; null if cancelled.</summary>
        private async UniTask<CareerThemeEditor.Result> ThemePage(TourShowTheme current, string description)
        {
            var host = GetComponentInChildren<YARG.Menu.Overshell.OvershellInset>(true)?.transform as RectTransform ??
                (RectTransform) transform;
            _title ??= new CareerHeaderTitle(this);
            _title.ShowName(Localize.Key("Menu.Career.ThemeEditor.Title"));
            try
            {
                return await CareerThemeEditor.Edit(host, current, description);
            }
            finally
            {
                UpdateHeader();
            }
        }

        /// <summary>The selected show, when it is an open bonus show of a built tour (Orange edits its theme).</summary>
        private TourShow ThemeEditableShow()
        {
            if (!BuildsShows)
            {
                return null;
            }

            var selected = SelectedShowId();
            return _tour.Shows.FirstOrDefault(show => show.Id == selected && show.IsBonus && CareerCustomTours.IsOpen(show));
        }

        private void EditSelectedTheme()
        {
            if (!_videoPlaying && ThemeEditableShow() is { } show)
            {
                EditTheme(show).Forget();
            }
        }

        private async UniTaskVoid EditTheme(TourShow show)
        {
            if (DialogManager.Instance.IsDialogShowing)
            {
                return;
            }

            var edited = await ThemePage(show.Theme, show.CustomUnlockText);
            if (edited is null)
            {
                return;
            }

            show.Theme = edited.Theme.IsEmpty ? null : edited.Theme;
            show.CustomUnlockText = edited.Description;
            SaveTour(show);
        }

        /// <summary>Writes the tour, then shows <paramref name="select"/> with the progress as it now is.</summary>
        private void SaveTour(TourShow select)
        {
            CustomContentManager.Careers.SavePresetFile(_tour);
            _tour.RefreshSongEntries();
            ApplyProgress(Evaluate(_tour, _careerSaveId));
            CheckUnlocks();
            _expandedShow = select.Id;
            RequestViewListUpdate();
            SelectedIndex = 0;
        }
    }
}
