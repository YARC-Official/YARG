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
        private bool BuildsShows => _career is { CreateYourOwn: true };

        private List<ShowViewType> BuildRows(CareerTier tier, int tierIndex, CareerEvaluation.TierResult result)
        {
            var rows = new List<ShowViewType>();
            if (!BuildsShows)
            {
                return rows;
            }

            if (CareerCustomTours.IsOpen(tier))
            {
                if (PlayedPicks(tier, result).Count >= CareerCustomTours.SHOW_SONGS)
                {
                    rows.Add(new ShowViewType(tier.Id, Localize.Key("Menu.Career.CreateTour.Finish"),
                        Localize.Key("Menu.Career.CreateTour.FinishReady"), true,
                        () => FinishShow(tier, tierIndex).Forget()));
                }
            }

            return rows;
        }

        /// <summary>
        /// An open show shows its picks up to the first one not played: each song played adds the next.
        /// </summary>
        private bool HidesPick(CareerTier tier, int songIndex, CareerEvaluation.TierResult result)
        {
            if (!BuildsShows || !CareerCustomTours.IsOpen(tier) || !IsEmptyPick(tier, songIndex, result))
            {
                return false;
            }

            for (var i = 0; i < songIndex; i++)
            {
                if (IsEmptyPick(tier, i, result))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsEmptyPick(CareerTier tier, int songIndex, CareerEvaluation.TierResult result)
        {
            return tier.Songs[songIndex].IsUserPick &&
                !(songIndex < result.Songs.Count && result.Songs[songIndex] is { Completed: true });
        }

        /// <summary>An empty pick's line in a regular show: the intensity its song must have.</summary>
        private string PickDetail(CareerTier tier)
        {
            if (!BuildsShows || tier.IsBonus || !CareerCustomTours.IsOpen(tier))
            {
                return null;
            }

            var (min, max) = CareerCustomTours.IntensityRange(CareerCustomTours.ShowNumber(_career, tier));
            return Localize.KeyFormat("Menu.Career.CreateTour.PickDetail", CareerSetlistText.IntensityRange(min, max));
        }

        /// <summary>How many songs an open show takes.</summary>
        private string ShowPicks(CareerTier tier)
        {
            return BuildsShows && CareerCustomTours.IsOpen(tier)
                ? Localize.KeyFormat("Menu.Career.CreateTour.Picks", CareerCustomTours.SHOW_SONGS, tier.UserPicks)
                : null;
        }

        /// <summary>The map's text for an open show: what the players have to play to finish it.</summary>
        private string ShowRule(CareerTier tier)
        {
            if (!BuildsShows || !CareerCustomTours.IsOpen(tier))
            {
                return null;
            }

            if (tier.IsBonus)
            {
                return Localize.KeyFormat("Menu.Career.CreateTour.RuleBonus", CareerCustomTours.SHOW_SONGS);
            }

            var (min, max) = CareerCustomTours.IntensityRange(CareerCustomTours.ShowNumber(_career, tier));
            return Localize.KeyFormat("Menu.Career.CreateTour.Rule", CareerCustomTours.SHOW_SONGS,
                CareerSetlistText.IntensityRange(min, max));
        }

        /// <summary>The show's pick slots that have been played, with the song each was played on.</summary>
        private List<CareerCustomTours.PlayedPick> PlayedPicks(CareerTier tier, CareerEvaluation.TierResult result)
        {
            var picks = new List<CareerCustomTours.PlayedPick>();
            for (var i = 0; i < tier.Songs.Length && i < result.Songs.Count; i++)
            {
                if (!tier.Songs[i].IsUserPick || result.Songs[i] is not { Completed: true } songResult ||
                    !_completionById.TryGetValue(songResult.CountedCompletionId, out var row) ||
                    row.SongChecksum is not { Length: > 0 } checksum)
                {
                    continue;
                }

                var song = FindSong(HashWrapper.Create(checksum));
                picks.Add(new CareerCustomTours.PlayedPick
                {
                    SlotId = tier.Songs[i].Id,
                    Checksum = checksum,
                    Description = song is null ? null : $"{song.Artist.Original} - {song.Name.Original}",
                });
            }

            return picks;
        }

        private async UniTaskVoid FinishShow(CareerTier tier, int tierIndex)
        {
            if (_career is null || _evaluation is null || DialogManager.Instance.IsDialogShowing ||
                tierIndex >= _evaluation.Tiers.Count)
            {
                return;
            }

            if (!CareerCustomTours.Finish(tier, PlayedPicks(tier, _evaluation.Tiers[tierIndex])))
            {
                ToastManager.ToastInformation(Localize.KeyFormat("Menu.Career.CreateTour.FinishNeedsPicks",
                    CareerCustomTours.SHOW_SONGS));
                return;
            }

            SaveTour(tier);
            await UniTask.Yield();
            await AddNextShowAsync(tier);
        }

        /// <summary>The selected show, when it is finished and the next show can still be added after it.</summary>
        private CareerTier NextShowAddable()
        {
            if (!BuildsShows)
            {
                return null;
            }

            var selected = SelectedGig();
            return _career.Tiers.FirstOrDefault(tier => tier.Id == selected && !CareerCustomTours.IsOpen(tier) &&
                (CareerCustomTours.CanAdd(_career, tier, false) || CareerCustomTours.CanAdd(_career, tier, true)));
        }

        private void AddNextToSelected()
        {
            if (!_videoPlaying && !DialogManager.Instance.IsDialogShowing && NextShowAddable() is { } tier)
            {
                AddNextShowAsync(tier).Forget();
            }
        }

        /// <summary>Asks which show comes next (regular or bonus, whichever is still free) and adds it.</summary>
        private async UniTask AddNextShowAsync(CareerTier tier)
        {
            var canRegular = CareerCustomTours.CanAdd(_career, tier, false);
            var canBonus = CareerCustomTours.CanAdd(_career, tier, true);
            if (!canRegular && !canBonus)
            {
                return;
            }

            var number = CareerCustomTours.ShowNumber(_career, tier);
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
            var show = CareerCustomTours.Add(_career, tier, bonus.Value, name, theme is { IsEmpty: false } ? theme : null);
            if (show is not null)
            {
                show.CustomUnlockText = edited?.Description;
                SaveTour(show);
            }
        }

        /// <summary>The Theme Editor page, over the tour screen; null if cancelled.</summary>
        private async UniTask<CareerThemeEditor.Result> ThemePage(CareerGigTheme current, string description)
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
        private CareerTier ThemeEditableShow()
        {
            if (!BuildsShows)
            {
                return null;
            }

            var selected = SelectedGig();
            return _career.Tiers.FirstOrDefault(tier => tier.Id == selected && tier.IsBonus && CareerCustomTours.IsOpen(tier));
        }

        private void EditSelectedTheme()
        {
            if (!_videoPlaying && ThemeEditableShow() is { } tier)
            {
                EditTheme(tier).Forget();
            }
        }

        private async UniTaskVoid EditTheme(CareerTier tier)
        {
            if (DialogManager.Instance.IsDialogShowing)
            {
                return;
            }

            var edited = await ThemePage(tier.Theme, tier.CustomUnlockText);
            if (edited is null)
            {
                return;
            }

            tier.Theme = edited.Theme.IsEmpty ? null : edited.Theme;
            tier.CustomUnlockText = edited.Description;
            SaveTour(tier);
        }

        /// <summary>Writes the tour, then shows <paramref name="select"/> with the progress as it now is.</summary>
        private void SaveTour(CareerTier select)
        {
            CustomContentManager.Careers.SavePresetFile(_career);
            _career.RefreshSongEntries();
            ApplyProgress(Evaluate(_career, _careerSaveId));
            CheckUnlocks();
            _expandedTier = select.Id;
            RequestViewListUpdate();
            SelectedIndex = 0;
        }
    }
}
