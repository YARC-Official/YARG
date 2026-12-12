using System;
using System.Collections.Generic;
using Cysharp.Text;
using YARG.Career;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Localization;

namespace YARG.Menu.Career
{
    public class SongViewType : ViewType
    {
        public override BackgroundType Background => BackgroundType.Normal;
        public bool HasSongEntry => _songEntry != null;
        public Guid ShowId => _showId;
        public CareerSong Song => _song;
        public int ShowIndex => _showIndex;
        public int SongIndex => _songIndex;

        /// <summary>
        /// Driven by <see cref="CareerMenu"/> while the show expands or collapses.
        /// </summary>
        public float Reveal { get; set; } = 1f;

        /// <summary>
        /// The career uses fans: a completed song also shows the fans its best result earned.
        /// </summary>
        public bool ShowFans { get; set; }

        /// <summary>
        /// The song's show is played as a show (see <see cref="CareerFullSet"/>): clicking the song starts the
        /// whole set instead of the song alone.
        /// </summary>
        public Action StartFullSet { get; set; }

        /// <summary>
        /// The song's title and artist are hidden (a mystery setlist's song or an encore not yet played,
        /// see <see cref="CareerSetlists.IsHidden"/>); the show tells what to show instead.
        /// </summary>
        public TourShow HiddenBy { get; set; }

        private bool Hidden => HiddenBy is not null;

        /// <summary>
        /// The icon of the song's source (YARG, Rock Band, Guitar Hero, ...), as in the music library.
        /// None for a song that is hidden or not in the library.
        /// </summary>
#nullable enable
        public override UnityEngine.Sprite? GetIcon()
#nullable disable
        {
            return Hidden || _songEntry is null ? null : YARG.Song.SongSources.SourceToIcon(_songEntry.Source);
        }

        /// <summary>
        /// The players of the save's best result of this song (instrument, difficulty, percent), shown
        /// next to the stars like the music library's score display.
        /// </summary>
        public IReadOnlyList<MusicLibrary.ViewType.ScoreInfo> BandScores { get; set; }

        public SongEntry SongEntry => _songEntry;

        /// <summary>
        /// A user pick (see <see cref="TourShow.UserPicks"/>): what clicking it does (pick a song).
        /// </summary>
        public Action PickSong { get; set; }

        /// <summary>An empty user pick's line in place of the usual one.</summary>
        public string PickDetail { get; set; }

        /// <summary>
        /// The song's best result was played on another song in its place (a swap, see RetailMode):
        /// that song is shown, with the show's own song named under it.
        /// </summary>
        public SongEntry PlayedInstead
        {
            get => _playedInstead ? _songEntry : null;
            set
            {
                if (value is null || _song.IsUserPick)
                {
                    return;
                }

                _replaced = _songEntry;
                _songEntry = value;
                _playedInstead = true;
            }
        }

        private bool _playedInstead;
        private SongEntry _replaced;

        /// <summary>The show's own song when another was played in its place (a swap), else null.</summary>
        public SongEntry ReplacedSong => _playedInstead ? _replaced : null;

        /// <summary>This song's row of the setlist's evaluation (its best result), or null.</summary>
        public CareerEvaluation.SongResult Result => _result;

        /// <summary>
        /// A user pick: the song of its best result so far, shown in its place. Null: not played yet.
        /// </summary>
        public SongEntry PickedSong
        {
            get => _song.IsUserPick ? _songEntry : null;
            set
            {
                if (_song.IsUserPick)
                {
                    _songEntry = value;
                }
            }
        }

        /// <summary>
        /// Whether highlighting the row may play the song's preview (never for a hidden song, which
        /// the audio would give away).
        /// </summary>
        public bool CanPreview => !Hidden && _songEntry is not null;

        // An encore is only ever played after a show's set that earned it, never on its own.
        public override bool IsClickable => !_song.IsEncore;

        private readonly CareerSong _song;
        private SongEntry  _songEntry;
        private readonly Guid  _tourId;
        private readonly Guid  _showId;
        private readonly int   _showIndex;
        private readonly int   _songIndex;
        private readonly string _showVenueHint;
        private readonly bool  _lastInShow;
        private readonly CareerEvaluation.SongResult _result;
        private readonly Action _onPlay;

        /// <param name="result">
        /// This song's row from the cached <see cref="CareerEvaluation"/>, or null when progress is
        /// not available (no completion is shown then).
        /// </param>
        /// <param name="onPlay">
        /// Invoked when the song is actually launched, so the menu knows its cached progress is stale
        /// and only reloads it when something could have changed.
        /// </param>
        public SongViewType(CareerSong song, Guid tourId, Guid showId, int showIndex, int songIndex,
            string showVenueHint, bool lastInShow, CareerEvaluation.SongResult result = null,
            Action onPlay = null)
        {
            _song = song;
            _songEntry = song.SongEntry;
            _tourId = tourId;
            _showId = showId;
            _showIndex = showIndex;
            _songIndex = songIndex;
            _showVenueHint = showVenueHint;
            _lastInShow = lastInShow;
            _result = result;
            _onPlay = onPlay;
        }

        public override CareerInfo? GetCareerInfo()
        {
            return new CareerInfo
            {
                Kind        = CareerRowKind.Song,
                Unlocked    = true, // songs are only listed once their show is unlocked
                Completed   = _result?.Completed ?? false,
                BestStars   = _result?.BestStars ?? 0,
                BestIsGold  = _result?.BestIsGold ?? false,
                Scores      = BandScores,
                Artist      = Hidden ? string.Empty : _songEntry?.Artist.ToString() ?? string.Empty,
                Album       = Hidden ? string.Empty : _songEntry?.Album.ToString() ?? string.Empty,
                LastInGroup = _lastInShow,
                Reveal      = Reveal,
            };
        }

        public override string GetPrimaryText(bool selected)
        {
            var name = Hidden
                ? CareerSetlistText.HiddenTitle(_song)
                : _songEntry?.Name ?? Localize.Key(_song.IsUserPick ? "Menu.Career.Theme.Pick" : "Menu.Career.SongMissing");

            // A song played in place of the show's own (a swap) is in italics; Song Details tells more.
            if (_playedInstead)
            {
                name = $"<i>{name}</i>";
            }
            return AddStrikethrough(FormatAs(name, TextType.Primary, selected));
        }

        public override string GetSecondaryText(bool selected)
        {
            // The song's fans and contract are in its details (Blue), not on the row.
            var detail = Hidden ? CareerSetlistText.HiddenDetail(HiddenBy, _song) : DetailLine();

            return AddStrikethrough(FormatAs(detail, TextType.Secondary, selected));
        }

        /// <summary>
        /// A song with its own contract shows it (the show header shows the show's); a song exempt from
        /// its show's contract says so; a song whose counted result met its contract says that.
        /// </summary>
        private string AddStrikethrough(string text)
        {
            // Finished songs used to be struck through; the stars show that well enough.
            return text;
        }

        /// <summary>
        /// The artist/album line shown under every song, played or not (D11).
        /// </summary>
        private string DetailLine()
        {
            if (_song.IsUserPick)
            {
                return _songEntry is null
                    ? PickDetail ?? string.Empty
                    : Localize.KeyFormat("Menu.Career.Theme.Picked", _songEntry.Artist.ToString());
            }

            if (_songEntry is null)
            {
                // Content fallback for songs that are not in the library.
                return _song.Description ?? string.Empty;
            }

            var artist = _songEntry.Artist.ToString();
            var album = _songEntry.Album.ToString();

            return artist;

            //
            // return string.IsNullOrEmpty(album)
            //     ? artist
            //     : Localize.KeyFormat("Menu.Career.SongArtistAlbum", artist, album);
        }

        // Start the song in career mode: carry the career context through to gameplay so the score
        // can be linked to a committed career completion.
        public override void ViewClick()
        {
            if (_song.IsEncore)
            {
                return;
            }

            if (_song.IsUserPick)
            {
                PickSong?.Invoke();
                return;
            }

            if (StartFullSet is not null)
            {
                StartFullSet();
                return;
            }

            // A swapped song shows what was played, but the show's own song is what it plays.
            var song = _playedInstead ? _replaced : _songEntry;
            if (song is null)
            {
                YargLogger.LogError("Career: cannot start song, it was not found in the library.");
                return;
            }

            GlobalVariables.State.SetPlaybackSong(song, new CareerContext
            {
                TourId = _tourId,
                ShowId = _showId,
                ShowIndex = _showIndex,
                VenueHint = _showVenueHint,
                CareerSongId = _song.Id,
                SongIndex = _songIndex,
                BandId = CareerBands.ActiveBandId,
            });

            _onPlay?.Invoke();

            MenuManager.Instance.PushMenu(MenuManager.Menu.DifficultySelect);
        }
    }
}
