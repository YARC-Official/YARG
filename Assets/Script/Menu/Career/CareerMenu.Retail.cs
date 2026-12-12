using System.Linq;
using YARG.Career;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Persistent;
using YARG.Scores;
using YARG.Song;

namespace YARG.Menu.Career
{
    // The two ways to play a song that is in no setlist (and, in retail mode, to unlock it: see
    // YARG.Career.RetailMode). They are offered whether or not retail mode is on. A show's finale (called its finale on screen): once every song of the show has 3 stars, the players pick any song
    // to close it out. A bonus show's songs: any song can be played in place of one of them (not in a tour the
    // players build).
    public partial class CareerMenu
    {
        /// <summary>
        /// The row that ends a show's list: what its finale was, or the offer to pick one, or what it
        /// takes to get to. Null for a show without songs.
        /// </summary>
        private TourShowPlayViewType FinaleRow(TourShow show, int showIndex, CareerEvaluation.TourShowResult result)
        {
            if (show.Songs is null || show.Songs.Length == 0)
            {
                return null;
            }

            // Already played: the show keeps its finale, which can be played again.
            var finale = _careerSaveId > 0 ? ScoreContainer.Careers?.GetFinale(_careerSaveId, show.Id) : null;
            if (finale is not null)
            {
                var song = finale.SongChecksum is null ? null : FindSong(HashWrapper.Create(finale.SongChecksum));
                var name = song is null ? Localize.Key("Menu.Career.SongMissing") : song.Name.ToString();
                return new TourShowPlayViewType(show.Id, Localize.KeyFormat("Menu.Retail.FinalePlayed", name),
                    // Unlocking only means something in retail mode
                    song is null ? string.Empty : RetailMode.Enabled
                        ? Localize.KeyFormat("Menu.Retail.FinalePlayedDetail", song.Artist)
                        : song.Artist.ToString(),
                    true, () =>
                    {
                        if (song is not null)
                        {
                            StartPicked(song, FinaleContext(show, showIndex), false);
                        }
                    });
            }

            if (!FinaleEarned(show, result))
            {
                return new TourShowPlayViewType(show.Id, Localize.Key("Menu.Retail.Finale"),
                    Localize.Key("Menu.Career.Locked"), true, () =>
                        ToastManager.ToastInformation(
                            Localize.KeyFormat("Menu.Retail.FinaleLocked", RetailMode.FINALE_MIN_STARS)));
            }

            return new TourShowPlayViewType(show.Id, Localize.Key("Menu.Retail.FinalePick"), string.Empty, true, () =>
                    MusicLibraryMenu.OpenSongPicker(Localize.Key("Menu.Retail.FinalePick"),
                        song => StartPicked(song, FinaleContext(show, showIndex), true)));
        }

        /// <summary>
        /// Every song of the show that can be played has the stars a finale takes.
        /// </summary>
        private static bool FinaleEarned(TourShow show, CareerEvaluation.TourShowResult result)
        {
            for (var i = 0; i < show.Songs.Length; i++)
            {
                if (!CareerSetlists.CanBePlayed(show, show.Songs[i]) || show.Songs[i].IsEncore)
                {
                    continue;
                }

                var song = i < result.Songs.Count ? result.Songs[i] : null;
                if (song is null || !song.Completed || song.BestStars < RetailMode.FINALE_MIN_STARS)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// The selected show offers "Play Another Song Instead": a bonus or themed show.
        /// </summary>
        private bool SubstituteOffered()
        {
            if (_tour is null)
            {
                return false;
            }

            var selected = SelectedShowId();
            // Only a show with songs of its own: user picks are chosen freely already.
            return _tour.Shows.Any(show => show.Id == selected && SwapsAllowed(show) &&
                show.Songs.Any(song => !song.IsUserPick && !song.IsEncore));
        }

        // What the button bar was last built for; it is rebuilt when the selected show changes that.
        private bool _navigationSet;
        private enum Orange
        {
            None,
            Substitute,
            EditTheme,
            AddNextShow,
        }

        // What Orange does in the navigation scheme now pushed.
        private Orange _navigationOrange;

        private Orange OrangeUse() =>
            ThemeEditableShow() is not null ? Orange.EditTheme
            : NextShowAddable() is not null ? Orange.AddNextShow
            : SubstituteOffered() ? Orange.Substitute
            : Orange.None;

        private void RefreshNavigationForShow()
        {
            if (_navigationSet && !_videoPlaying && _navigationOrange != OrangeUse())
            {
                SetMenuNavigation(true);
            }
        }

        private CareerContext FinaleContext(TourShow show, int showIndex)
        {
            return new CareerContext
            {
                TourId = _tour.Id,
                ShowId = show.Id,
                ShowIndex = showIndex,
                VenueHint = show.VenueHint,
                SongIndex = -1,
                BandId = CareerBands.ActiveBandId,
                Finale = true,
            };
        }

        private static SongEntry FindSong(HashWrapper hash)
        {
            return SongContainer.SongsByHash.TryGetValue(hash, out var songs) && songs.Count > 0 ? songs[0] : null;
        }

        /// <summary>
        /// Orange on a song of a bonus show: pick any song to play in its place. The result counts for
        /// that song of the show, and the song played is unlocked.
        /// </summary>
        private void PickSubstitute()
        {
            if (_tour is null || _videoPlaying || CurrentSelection is not SongViewType row ||
                row.ShowIndex >= _tour.Shows.Count)
            {
                return;
            }

            var show = _tour.Shows[row.ShowIndex];
            if (!SwapsAllowed(show) || row.Song.IsEncore || row.Song.IsUserPick || CareerSetlists.IsFullSet(show))
            {
                return;
            }

            var context = new CareerContext
            {
                TourId = _tour.Id,
                ShowId = show.Id,
                ShowIndex = row.ShowIndex,
                VenueHint = show.VenueHint,
                CareerSongId = row.Song.Id,
                SongIndex = row.SongIndex,
                BandId = CareerBands.ActiveBandId,
                Substitute = true,
            };

            var replaced = row.SongEntry?.Name.ToString() ?? Localize.Key("Menu.Career.SongMissing");
            MusicLibraryMenu.OpenSongPicker(Localize.KeyFormat("Menu.Retail.SubstituteTitle", replaced),
                song => StartPicked(song, context, true), CareerThemes.Filter(show.Theme));
        }

        /// <summary>
        /// A show whose songs can be swapped for others: any song in a bonus show, a song that fits the
        /// theme in a themed show. Never in a tour the players build: they picked its songs as they went.
        /// </summary>
        private bool SwapsAllowed(TourShow show)
        {
            return !BuildsShows && show is not null && (show.IsBonus || show.Theme is { IsEmpty: false });
        }

        /// <summary>
        /// One of a show's user picks: the players pick any song of their library that fits the show's
        /// theme, and play it as that song of the show. In every mode, not only retail mode.
        /// </summary>
        private void PickUserSong(TourShow show, int showIndex, int songIndex)
        {
            if (_tour is null || _videoPlaying || songIndex < 0 || songIndex >= show.Songs.Length)
            {
                return;
            }

            var filter = CareerThemes.Filter(show.Theme);
            if (filter is not null && !SongContainer.Songs.Any(filter))
            {
                ToastManager.ToastWarning(Localize.Key("Menu.Career.Theme.NoSongs"));
                return;
            }

            var context = new CareerContext
            {
                TourId = _tour.Id,
                ShowId = show.Id,
                ShowIndex = showIndex,
                VenueHint = show.VenueHint,
                CareerSongId = show.Songs[songIndex].Id,
                SongIndex = songIndex,
                BandId = CareerBands.ActiveBandId,
                Substitute = true,
            };

            MusicLibraryMenu.OpenSongPicker(Localize.Key("Menu.Career.Theme.PickTitle"),
                song => StartPicked(song, context, true), filter);
        }

        /// <summary>The song a result was played on, from its completion row.</summary>
        private SongEntry PlayedSong(CareerEvaluation.SongResult result)
        {
            if (result is not { Completed: true } ||
                !_completionById.TryGetValue(result.CountedCompletionId, out var row) ||
                row.SongChecksum is not { Length: > 0 } checksum)
            {
                return null;
            }

            return FindSong(HashWrapper.Create(checksum));
        }

        /// <summary>
        /// Plays a song of the library under the career context. <paramref name="fromLibrary"/>: the
        /// library is still open on top of this menu and is closed first (which re-enables this menu,
        /// clearing any career context, so the song is set after).
        /// </summary>
        private void StartPicked(SongEntry song, CareerContext context, bool fromLibrary)
        {
            if (fromLibrary)
            {
                MenuManager.Instance.PopMenu();
            }

            GlobalVariables.State.SetPlaybackSong(song, context);
            OnSongPlayed();
            MenuManager.Instance.PushMenu(MenuManager.Menu.DifficultySelect);
        }
    }
}
