using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using YARG.Career;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Persistent;
using YARG.Settings.Customization;

namespace YARG.Menu.Career
{
    // Tours the players build show by show (see CareerCustomTours): the rows under an open show (Edit
    // Theme, Finish Show), the row that adds the next show, and the show's rule on the map.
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
                if (tier.IsBonus)
                {
                    rows.Add(new ShowViewType(tier.Id, Localize.Key("Menu.Career.CreateTour.EditTheme"),
                        CareerSetlistText.ThemeLine(tier.Theme) ?? Localize.Key("Menu.Career.CreateTour.AnySong"),
                        false, () => EditTheme(tier).Forget()));
                }

                var played = PlayedPicks(tier, result).Count;
                rows.Add(new ShowViewType(tier.Id, Localize.Key("Menu.Career.CreateTour.Finish"),
                    played >= CareerCustomTours.SHOW_SONGS
                        ? Localize.Key("Menu.Career.CreateTour.FinishReady")
                        : Localize.KeyFormat("Menu.Career.CreateTour.FinishLocked", played, CareerCustomTours.SHOW_SONGS),
                    true, () => FinishShow(tier, tierIndex).Forget()));
            }
            else if (CareerCustomTours.CanAdd(_career, tier, false) || CareerCustomTours.CanAdd(_career, tier, true))
            {
                rows.Add(new ShowViewType(tier.Id, Localize.Key("Menu.Career.CreateTour.AddNext"),
                    Localize.Key("Menu.Career.CreateTour.AddNextDetail"), true, () => AddNextShow(tier).Forget()));
            }

            return rows;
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

        private async UniTaskVoid AddNextShow(CareerTier tier)
        {
            if (DialogManager.Instance.IsDialogShowing)
            {
                return;
            }

            await AddNextShowAsync(tier);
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

            CareerGigTheme theme = null;
            if (bonus.Value)
            {
                theme = await CareerThemeEditor.Edit(null);
                if (theme is null)
                {
                    return;
                }
            }

            var name = bonus.Value
                ? Localize.KeyFormat("Menu.Career.CreateTour.BonusName", number)
                : Localize.KeyFormat("Menu.Career.CreateTour.ShowName", number + 1);
            var show = CareerCustomTours.Add(_career, tier, bonus.Value, name, theme is { IsEmpty: false } ? theme : null);
            if (show is not null)
            {
                SaveTour(show);
            }
        }

        private async UniTaskVoid EditTheme(CareerTier tier)
        {
            if (DialogManager.Instance.IsDialogShowing)
            {
                return;
            }

            var theme = await CareerThemeEditor.Edit(tier.Theme);
            if (theme is null)
            {
                return;
            }

            tier.Theme = theme.IsEmpty ? null : theme;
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
