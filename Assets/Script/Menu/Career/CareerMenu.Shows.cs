using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using YARG.Career;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Dialogs;
using YARG.Menu.Persistent;

namespace YARG.Menu.Career
{
    /// <summary>
    /// Shows played as a show (<see cref="CareerCompletionMode.ShowSetlist"/>): the "Play the full set" or
    /// "Pick your set" row, the song picker of a make-your-own setlist, and starting the show (see
    /// <see cref="CareerFullSet"/>).
    /// </summary>
    public partial class CareerMenu
    {
        private TourShowPlayViewType FullSetRow(TourShow show, float reveal, Action startFullSet)
        {
            var set = CareerSetlists.SetSongIndexes(show).Count;
            var row = CareerSetlists.PicksSongs(show)
                ? new TourShowPlayViewType(show.Id, Localize.Key("Menu.Career.Show.PickRow"),
                    Localize.KeyFormat("Menu.Career.Show.PickDetail", CareerSetlists.RequiredSongs(show), set),
                    (show.Songs?.Length ?? 0) == 0, startFullSet)
                : TourShowPlayViewType.FullSet(show, set, (show.Songs?.Length ?? 0) == 0, startFullSet);
            row.Reveal = reveal;
            return row;
        }

        private void StartFullSet(int showIndex)
        {
            if (_tour is null || DialogManager.Instance.IsDialogShowing)
            {
                return;
            }

            var show = _tour.Shows[showIndex];
            if (CareerSetlists.PicksSongs(show))
            {
                PickAndStartFullSet(showIndex).Forget();
                return;
            }

            StartFullSet(showIndex, CareerSetlists.ShowSongIndexes(show));
        }

        private void StartFullSet(int showIndex, IReadOnlyList<int> songIndexes)
        {
            if (!CareerFullSet.TryStart(_tour, showIndex, songIndexes, CareerBands.ActiveBandId, out _))
            {
                ToastManager.ToastWarning(Localize.Key("Menu.Career.Show.Failed"));
                return;
            }

            OnSongPlayed();
            MenuManager.Instance.PushMenu(MenuManager.Menu.DifficultySelect);
        }

        /// <summary>
        /// Make your own setlist: a list of the set's songs to tick (mystery songs stay hidden), then the show
        /// of the picked songs.
        /// </summary>
        private async UniTaskVoid PickAndStartFullSet(int showIndex)
        {
            var tour = _tour;
            var show = tour.Shows[showIndex];
            var required = CareerSetlists.RequiredSongs(show);
            var evaluation = _evaluation;

            var chosen = new HashSet<int>();
            var confirmed = false;

            var dialog = DialogManager.Instance.ShowList(Localize.KeyFormat("Menu.Career.Show.PickTitle", required));
            dialog.ClearButtons();

            foreach (var songIndex in CareerSetlists.SetSongIndexes(show))
            {
                var index = songIndex;
                var name = PickName(show, showIndex, index, evaluation);
                ColoredButton button = null;
                button = CareerBandDialogs.AddNavigableListButton(dialog, PickText(name, false), () =>
                {
                    if (!chosen.Remove(index))
                    {
                        chosen.Add(index);
                    }

                    button.Text.text = PickText(name, chosen.Contains(index));
                }, false);
            }

            dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.CancelButton,
                DialogManager.Instance.ClearDialog);
            dialog.AddDialogButton("Menu.Career.Show.PickStart", MenuData.Colors.ConfirmButton, () =>
            {
                if (chosen.Count != required)
                {
                    ToastManager.ToastInformation(Localize.KeyFormat("Menu.Career.Show.PickNeed", required, chosen.Count));
                    return;
                }

                confirmed = true;
                DialogManager.Instance.ClearDialog();
            });

            await dialog.WaitUntilClosed();

            if (!confirmed || _tour != tour)
            {
                return;
            }

            var picked = CareerSetlists.ShowSongIndexes(show, chosen);
            if (picked is not null)
            {
                StartFullSet(showIndex, picked);
            }
        }

        private static string PickName(TourShow show, int showIndex, int songIndex, CareerEvaluation evaluation)
        {
            var song = show.Songs[songIndex];
            var completed = evaluation?.ShowResults[showIndex].Songs[songIndex].Completed ?? false;
            if (CareerSetlists.IsHidden(show, song, completed))
            {
                return CareerSetlistText.HiddenTitle(song);
            }

            return song.SongEntry is { } entry
                ? Localize.KeyFormat("Menu.Career.Sheet.ShowSong", entry.Name, entry.Artist)
                : song.Description ?? Localize.Key("Menu.Career.SongMissing");
        }

        private static string PickText(string name, bool chosen)
        {
            return Localize.KeyFormat(chosen ? "Menu.Career.Show.PickOn" : "Menu.Career.Show.PickOff", name);
        }
    }
}
