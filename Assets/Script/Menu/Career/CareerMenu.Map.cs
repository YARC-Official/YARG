using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using YARG.Career;
using YARG.Helpers.Extensions;
using YARG.Localization;

namespace YARG.Menu.Career
{
    // The shows are picked on a map (TourMap) at the top of the right-hand panel; the list under
    // it holds only the selected show's songs; the show's name, progress, fans and rules are shown
    // between the two. Left/Right move along the route.
    public partial class CareerMenu
    {
        // Share of the panel's height the map takes; the song list gets the rest.
        private const float MAP_HEIGHT_SHARE = 0.5f;

        private TourMap _showMap;

        // Shows that unlocked since the map last showed them, waiting to be celebrated there. Kept
        // until the map exists (progress is loaded before the menu first shows).
        private readonly List<Guid> _freshUnlocks = new();

        /// <summary>
        /// Splits the list's panel: the map on top, and under it a new viewport that the rows are moved
        /// into (the list lays itself out inside whatever its rows' parent sits in).
        /// </summary>
        private void EnsureShowMap()
        {
            if (_showMap != null || ViewObjectParent is not RectTransform rows ||
                rows.parent is not RectTransform panel || _careerNameText == null)
            {
                return;
            }

            var viewport = new GameObject("Song List Viewport", typeof(RectTransform), typeof(RectMask2D))
                .GetComponent<RectTransform>();
            viewport.SetParent(panel, false);
            viewport.SetSiblingIndex(rows.GetSiblingIndex());
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = new Vector2(1f, 1f - MAP_HEIGHT_SHARE);
            viewport.offsetMin = Vector2.zero;
            viewport.offsetMax = Vector2.zero;
            rows.SetParent(viewport, false);

            var mapArea = new GameObject("Show Map Area", typeof(RectTransform)).GetComponent<RectTransform>();
            mapArea.SetParent(panel, false);
            mapArea.anchorMin = new Vector2(0f, 1f - MAP_HEIGHT_SHARE);
            mapArea.anchorMax = Vector2.one;
            mapArea.offsetMin = Vector2.zero;
            mapArea.offsetMax = Vector2.zero;
            if (panel.TryGetComponent<LayoutGroup>(out _))
            {
                viewport.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                mapArea.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            }

            _showMap = TourMap.Create(mapArea, _careerNameText, ExpandShow);
        }

        // The shows' own pictures (a show's image media), by show; loaded once per career.
        private readonly Dictionary<Guid, Texture2D> _showPictures = new();
        private Guid? _showPicturesTour;

        private static readonly string[] PICTURE_EXTENSIONS = { ".png", ".jpg", ".jpeg" };

        /// <summary>
        /// Loads the pictures of the career's shows (the image a show names as its media, in the
        /// career's content folder) for the map's stops. They appear as they finish decoding.
        /// </summary>
        private void LoadShowPictures(TourPreset tour)
        {
            if (_showPicturesTour == tour.Id)
            {
                return;
            }

            ClearShowPictures();
            _showPicturesTour = tour.Id;

            var folder = GetCareerContentFolder(tour);
            if (string.IsNullOrEmpty(folder))
            {
                return;
            }

            foreach (var show in tour.Shows)
            {
                var name = show.MediaFilename?.Name;
                if (string.IsNullOrEmpty(name) ||
                    !PICTURE_EXTENSIONS.Contains(System.IO.Path.GetExtension(name).ToLowerInvariant()))
                {
                    continue;
                }

                var file = System.IO.Path.Combine(folder, name);
                if (System.IO.File.Exists(file))
                {
                    LoadShowPicture(tour.Id, show.Id, file).Forget();
                }
            }
        }

        private async Cysharp.Threading.Tasks.UniTaskVoid LoadShowPicture(Guid tourId, Guid showId, string file)
        {
            Texture2D texture;
            try
            {
                using var image = await Cysharp.Threading.Tasks.UniTask.RunOnThreadPool(
                    () => YARG.Core.IO.YARGImage.Load(file));
                if (image is null)
                {
                    return;
                }

                texture = image.LoadTexture(true);
            }
            catch (Exception e)
            {
                YARG.Core.Logging.YargLogger.LogFormatWarning<string, string>(
                    "Career: could not load the show picture `{0}`: {1}", file, e.Message);
                return;
            }

            // The menu or the career may be gone by now.
            if (this == null || _showPicturesTour != tourId)
            {
                Destroy(texture);
                return;
            }

            _showPictures[showId] = texture;
            UpdateShowMap();
        }

        private void ClearShowPictures()
        {
            foreach (var texture in _showPictures.Values)
            {
                if (texture != null)
                {
                    Destroy(texture);
                }
            }

            _showPictures.Clear();
            _showPicturesTour = null;
        }

        /// <summary>
        /// The show the map has selected: the remembered one, else the one the band is working on. It
        /// may be a locked one, which lists no songs.
        /// </summary>
        private Guid? SelectedShowId()
        {
            if (_evaluation is null)
            {
                return null;
            }

            if (_evaluation.ShowResults.Any(showResult => showResult.ShowId == _expandedShow))
            {
                return _expandedShow;
            }

            _expandedShow = CurrentShowId(_evaluation);
            return _expandedShow;
        }

        private void UpdateShowMap()
        {
            if (_showMap == null || _tour is null || _evaluation is null)
            {
                return;
            }

            var selected = SelectedShowId();
            string info = null;
            string story = null;

            var stops = new List<TourMap.Stop>();
            var column = 0;
            for (var i = 0; i < _tour.Shows.Count && i < _evaluation.ShowResults.Count; i++)
            {
                var show = _tour.Shows[i];
                var result = _evaluation.ShowResults[i];

                // A show that unlocks on the same terms as the one before it unlocks with it: the two
                // are a fork in the route (the first show is open from the start, so it never forks).
                if (i > 0 && !(i > 1 && UnlocksWith(show, _tour.Shows[i - 1])))
                {
                    column++;
                }

                // Stars, fans, and the show's contract and rules; for a locked show, what unlocks it.
                if (show.Id == selected)
                {
                    info = new TourShowViewType(show, result)
                    {
                        ShowFans = _evaluation.UsesFans,
                        HometownShow = IsHometown(show),
                        PicksText = ShowPicks(show),
                    }.GetSecondaryText(false);

                    // The show's own text (what the unlock dialog used to say).
                    story = string.Join("\n", new[] { show.CustomUnlockText, ShowRule(show) }
                        .Where(text => !string.IsNullOrWhiteSpace(text)));
                }
                stops.Add(new TourMap.Stop
                {
                    Id = show.Id,
                    Label = StopLabel(show),
                    Bonus = show.IsBonus,
                    Unlocked = result.Unlocked,
                    Completed = result.Unlocked && result.Completed,
                    Column = column,
                    Picture = _showPictures.GetValueOrDefault(show.Id),
                });
            }

            _showMap.Show(stops, selected, info, story);
            RefreshNavigationForShow();

            if (_freshUnlocks.Count > 0)
            {
                // Held back while the band panel is still counting in the new stars and fans.
                _showMap.Celebrate(_freshUnlocks, () => _bandHome != null && _bandHome.IsGaining);
                _freshUnlocks.Clear();
            }
        }

        private static bool UnlocksWith(TourShow show, TourShow previous)
        {
            return show.UnlockType == previous.UnlockType && show.UnlockCriteria == previous.UnlockCriteria;
        }

        /// <summary>
        /// A stop is named for its venue ("The Lantern Room, Westbridge"); a show without one, for itself.
        /// The setlist's first show is in the band's hometown (see <see cref="IsOpeningShow"/>).
        /// </summary>
        private string StopLabel(TourShow show)
        {
            if (IsOpeningShow(show))
            {
                var place = string.IsNullOrWhiteSpace(show.VenueName) ? show.Name : show.VenueName;
                return Localize.KeyFormat("Menu.Career.Venue", place, _bandHometown.Trim());
            }

            var venue = CareerBandSheetDialogs.VenueText(show);
            return string.IsNullOrWhiteSpace(venue) ? show.Name : venue;
        }

        /// <summary>
        /// Selects the show, from a click on its stop or Left/Right: an unlocked show lists its songs, a
        /// locked one says what unlocks it.
        /// </summary>
        private void ExpandShow(Guid showId)
        {
            if (_evaluation is null || _videoPlaying || showId == _expandedShow ||
                !_evaluation.ShowResults.Any(showResult => showResult.ShowId == showId))
            {
                return;
            }

            _expandedShow = showId;
            RequestViewListUpdate();
            SelectedIndex = 0;
        }

        /// <summary>
        /// Left/Right: the previous or next show along the route. Next from the last show goes back to the first.
        /// </summary>
        private void StepShow(int direction)
        {
            if (_evaluation is null)
            {
                return;
            }

            var shows = _evaluation.ShowResults.Select(showResult => showResult.ShowId).ToList();
            var index = shows.IndexOf(SelectedShowId() ?? Guid.Empty);
            var next = index + direction;
            if (next == shows.Count)
            {
                next = 0;
            }

            if (index >= 0 && next >= 0 && next < shows.Count)
            {
                ExpandShow(shows[next]);
            }
        }
    }
}
