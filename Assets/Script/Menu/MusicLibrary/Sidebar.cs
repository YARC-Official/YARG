using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Input;
using YARG.Core.Song;
using YARG.Core.Utility;
using YARG.Helpers.Extensions;
using YARG.Helpers.UI;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Settings;
using YARG.Song;
using static System.Globalization.CultureInfo;

namespace YARG.Menu.MusicLibrary
{
    public class Sidebar : MonoBehaviour
    {
        private const float ALBUM_COVER_HEIGHT = 500f;
        private const float COMPACT_ALBUM_COVER_HEIGHT = 431f;
        private const float SOURCE_ROW_HEIGHT = 45f;
        private const float COMPACT_SOURCE_ROW_HEIGHT = 38f;
        private const float SOURCE_ROWS_HEIGHT = 105f;
        private const float SOURCE_ROWS_SPACING = 15f;

        [SerializeField]
        private Transform _difficultyRingsTopContainer;
        [SerializeField]
        private Transform _difficultyRingsBottomContainer;

        [SerializeField]
        private TextMeshProUGUI _album;
        [SerializeField]
        private TextMeshProUGUI _source;
        [SerializeField]
        private TextMeshProUGUI _charter;
        [SerializeField]
        private TextMeshProUGUI _genre;
        [SerializeField]
        private TextMeshProUGUI _subgenre;
        [SerializeField]
        private TextMeshProUGUI _year;
        [SerializeField]
        private TextMeshProUGUI _length;
        [SerializeField]
        private RawImage _albumCover;
        [SerializeField]
        private RawImage _albumCoverSmall;
        [SerializeField]
        private Image _sourceBackground;
        [SerializeField]
        private HelpBarButton _playButton;

        [Space]
        [SerializeField]
        private HoverButton _favoriteButton;
        [SerializeField]
        private Image _favoriteButtonImage;

        [SerializeField]
        private GameObject _sidebarContents;
        [SerializeField]
        private GameObject _difficultiesContainer;
        [SerializeField]
        private GameObject _difficultiesDisplay;
        [SerializeField]
        private GameObject _albumTitleContainer;
        [SerializeField]
        private GameObject _timeContainer;
        [SerializeField]
        private GameObject _sourceContainer;
        [SerializeField]
        private GameObject _charterContainer;
        [SerializeField]
        private GameObject _genreContainer;
        [SerializeField]
        private GameObject _genreSpacer;
        [SerializeField]
        private GameObject _genreVerticalLayoutGroup;
        [SerializeField]
        private GameObject _genreHorizontalLayoutGroup;
        [SerializeField]
        private Image _contentRatingImage;
        [SerializeField]
        private Sprite[] _contentRatingIcons;


        [FormerlySerializedAs("difficultyRingPrefab")]
        [Space]
        [SerializeField]
        private GameObject _difficultyRingPrefab;

        public void SetDifficultiesVisible(bool visible)
        {
            _difficultiesContainer.SetActive(visible);
        }

        private readonly List<DifficultyRing> _difficultyRings = new();
        private CancellationTokenSource _cancellationToken;
        private ViewType _currentView;

        private MusicLibraryMenu _musicLibraryMenu;
        private SongSearchingField _songSearchingField;

        private readonly Color _bandDifficultyGray = new Color(20 / 255f, 20 / 255f, 20 / 255f, 1f);
        private readonly Color _bandDifficultyRed  = new Color(251 / 255f, 68 / 255f, 63 / 255f, 1);
        private readonly Color _bandDifficultyBlue = new Color(46 / 255f, 217 / 255f, 255 / 255f, 1);

        private readonly Color _unfilledFavoritesHeart = new Color(60 / 255f, 0 / 255f, 11 / 255f);
        private readonly Color _filledFavoritesHeart = new Color(255 / 255f, 89 / 255f, 119 / 255f);

        private float _albumBaseFontSize;
        private float _charterBaseFontSize;
        private float _sourceBaseFontSize;

        public void Initialize(MusicLibraryMenu musicLibraryMenu, SongSearchingField songSearchingField)
        {
            _musicLibraryMenu = musicLibraryMenu;
            _songSearchingField = songSearchingField;

            for (int i = 0; i < 5; ++i)
            {
                var go = Instantiate(_difficultyRingPrefab, _difficultyRingsTopContainer);
                _difficultyRings.Add(go.GetComponent<DifficultyRing>());
            }

            for (int i = 0; i < 5; ++i)
            {
                var go = Instantiate(_difficultyRingPrefab, _difficultyRingsBottomContainer);
                _difficultyRings.Add(go.GetComponent<DifficultyRing>());
            }

            UpdatePlayButtonLabel(_musicLibraryMenu.ShowPlaylist.Count > 0);

            void FavoriteClick()
            {
                _musicLibraryMenu.CurrentSelection.FavoriteClick();
                _musicLibraryMenu.RefreshViewsObjects();
                RefreshFavoriteState();
            }

            _favoriteButton.Initialize(FavoriteClick);
        }

        public void RefreshFavoriteState()
        {
            if (_musicLibraryMenu.CurrentSelection is SongViewType)
            {
                _favoriteButtonImage.color = _musicLibraryMenu.CurrentSelection.GetFavoriteInfo().IsFavorited ?
                    _filledFavoritesHeart : _unfilledFavoritesHeart;
            }
        }

        public void UpdateSidebar(bool force = false)
        {
            if (_musicLibraryMenu.ViewList.Count <= 0)
            {
                return;
            }

            var selected = _musicLibraryMenu.CurrentSelection;
            if (!force && _currentView != null && _currentView == selected)
                return;

            _currentView = selected;

            CancelAlbumLoad();

            switch (selected)
            {
                case SongViewType songViewType:
                    ShowSongInfo(songViewType);
                    break;
                case CategoryViewType categoryViewType:
                    ClearSidebar();
                    ShowCategoryInfo(categoryViewType);
                    break;
                case SortHeaderViewType sortHeaderViewType:
                    ClearSidebar();
                    ShowCategoryInfo(sortHeaderViewType);
                    break;
                default:
                    ClearSidebar();
                    break;
            }

            UpdatePlayButtonLabel(_musicLibraryMenu.ShowPlaylist.Count > 0);
            _musicLibraryMenu.RefreshGreenHint();
            RefreshFavoriteState();
        }

        private void ShowCategoryInfo(CategoryViewType categoryViewType)
        {
            _genreSpacer.SetActive(true);
            SetText(_sourceContainer, _source, categoryViewType.SourceCountText);
            SetText(_charterContainer, _charter, categoryViewType.CharterCountText);
            SetText(_genreContainer, _genre, categoryViewType.GenreCountText + ",");
            SetText(_genreContainer, _subgenre, categoryViewType.SubgenreCountText);
        }

        private void ShowCategoryInfo(SortHeaderViewType sortHeaderViewType)
        {
            _genreSpacer.SetActive(true);
            SetText(_sourceContainer, _source, sortHeaderViewType.SourceCountText);
            SetText(_charterContainer, _charter, sortHeaderViewType.CharterCountText);
            SetText(_genreContainer, _genre, sortHeaderViewType.GenreCountText + ",");
            SetText(_genreContainer, _subgenre, sortHeaderViewType.SubgenreCountText);
        }

        private void ClearSidebar()
        {
            ClearAlbumCoverTextures();
            _album.text = string.Empty;

            _sourceBackground.enabled = false;

            _difficultiesDisplay.SetActive(false);
            _playButton.DisableButton();
            _favoriteButton.DisableButton();

            _year.text = string.Empty;
            _length.text = string.Empty;

            _source.text = string.Empty;
            _charter.text = string.Empty;
            _genre.text = string.Empty;
            _subgenre.text = string.Empty;

            _albumTitleContainer.SetActive(false);
            _sourceContainer.SetActive(false);
            _genreContainer.SetActive(false);
            _charterContainer.SetActive(false);
            _timeContainer.SetActive(false);
        }

        private void ShowSongInfo(SongViewType songViewType)
        {
            var songEntry = songViewType.SongEntry;

            SetWrappedText(_albumTitleContainer, _album, songEntry.Album, ref _albumBaseFontSize);
            SetWrappedText(_sourceContainer, _source, SongSources.SourceToGameName(songEntry.Source), ref _sourceBaseFontSize);
            SetWrappedText(_charterContainer, _charter, songEntry.Charter, ref _charterBaseFontSize);

            SetWrappedGenreText(CurrentCulture.TextInfo.ToTitleCase(songEntry.Genre), songEntry.Subgenre);

            if (!string.IsNullOrEmpty(songEntry.YearSecondary))
            {
                _year.text = $"{songEntry.ParsedYear} ({songEntry.YearSecondary})";
            }
            else
            {
                _year.text = songEntry.ParsedYear;
            }

            _contentRatingImage.sprite = SongContainer.GetEffectiveSongRating(songEntry) switch
            {
                SongRating.Unspecified             => _contentRatingIcons[0],
                SongRating.Family_Friendly         => _contentRatingIcons[1],
                SongRating.Supervision_Recommended => _contentRatingIcons[2],
                SongRating.Mature                  => _contentRatingIcons[3],
                SongRating.No_Rating               => _contentRatingIcons[0],
                SongRating.Sensitive_Content       => _contentRatingIcons[4],
                _                                  => _contentRatingIcons[0],
            };

            // Format and show length
            _timeContainer.SetActive(true);
            var time = TimeSpan.FromMilliseconds(songEntry.SongLengthMilliseconds);
            if (time.Hours > 0)
            {
                _length.text = time.ToString(@"h\:mm\:ss");
            }
            else
            {
                _length.text = time.ToString(@"m\:ss");
            }

            UpdateDifficulties(songEntry);

            var icon = SongSources.SourceToIcon(songEntry.Source);

            if (icon is not null)
            {
                _sourceBackground.enabled = true;
                _sourceBackground.sprite = icon;
            }

            _playButton.EnableButton();
            _favoriteButton.EnableButton();

            // _sidebarContents.gameObject.SetActive(true);

            _cancellationToken = new();
            LoadAlbumCover(songEntry, _cancellationToken.Token).Forget();
        }

        // Wrap and shrink long sidebar fields (album/source/charter) if they are too long to fit
        private static void SetWrappedText(GameObject container, TextMeshProUGUI label, string text, ref float baseFontSize)
        {
            const int maxCharsBeforeShrink = 36; // number of characters before we shrink the text
            const int maxCharsBeforeWrap = 45;   // number of characters before we wrap the text
            const float shrinkFactor = 0.8f;     // percentage to shrink the font by after shrink threshold

            container.SetActive(true);

            if (string.IsNullOrEmpty(text))
            {
                label.text = string.Empty;
                return;
            }

            if (baseFontSize <= 0f)
            {
                if (label.enableAutoSizing && label.fontSizeMax > 0f)
                    baseFontSize = label.fontSizeMax;
                else
                    baseFontSize = label.fontSize > 0f ? label.fontSize : 20f;
            }

            var measureText = RichTextUtils.StripRichTextTags(text);
            var displayText = text;

            SetLabelSettings(label, baseFontSize);

            if (measureText.Length > maxCharsBeforeShrink)
                label.fontSize = baseFontSize * shrinkFactor;

            if (measureText.Length > maxCharsBeforeWrap && !displayText.Contains('\n'))
            {
                var wrapIndex = displayText.LastIndexOf(' ', maxCharsBeforeWrap);
                if (wrapIndex <= 0 || wrapIndex >= displayText.Length - 1)
                    wrapIndex = maxCharsBeforeWrap;

                displayText = displayText[..wrapIndex].TrimEnd() + "\n" + displayText[wrapIndex..].TrimStart();
            }

            label.text = displayText;
        }

        private void SetWrappedGenreText(string genreText, string subgenreText)
        {
            const int maxCharsBeforeShrink = 36; // number of characters before we shrink the text
            const int maxCharsBeforeWrap = 45;   // number of characters before we wrap the text
            const int baseFontSize = 24;         // base font size for genre/subgenre labels
            const float shrinkFactor = 0.8f;     // percentage to shrink the font by after shrink threshold

            _genreContainer.SetActive(true);

            var text = genreText.Trim() + (string.IsNullOrEmpty(subgenreText) ? string.Empty : ", " + subgenreText.Trim());

            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            var measureText = RichTextUtils.StripRichTextTags(text);

            SetLabelSettings(_genre, baseFontSize);
            SetLabelSettings(_subgenre, baseFontSize);

            if (measureText.Length > maxCharsBeforeShrink)
            {
                _genre.fontSize = baseFontSize * shrinkFactor;
                _subgenre.fontSize = baseFontSize * shrinkFactor;
            }

            _genreSpacer.SetActive(!string.IsNullOrEmpty(subgenreText));

            if (measureText.Length > maxCharsBeforeWrap && !string.IsNullOrEmpty(subgenreText))
            {
                _genreVerticalLayoutGroup.SetActive(true);
                _genreHorizontalLayoutGroup.SetActive(false);
                _genre.transform.SetParent(_genreVerticalLayoutGroup.transform, false);
                _subgenre.transform.SetParent(_genreVerticalLayoutGroup.transform, false);
            }
            else
            {
                _genreVerticalLayoutGroup.SetActive(false);
                _genreHorizontalLayoutGroup.SetActive(true);
                _genre.transform.SetParent(_genreHorizontalLayoutGroup.transform, false);
                _subgenre.transform.SetParent(_genreHorizontalLayoutGroup.transform, false);
            }
            _genre.transform.SetAsFirstSibling();
            _subgenre.transform.SetAsLastSibling();
            _genre.text = genreText.Trim() + (string.IsNullOrEmpty(subgenreText) ? string.Empty : ", ");
            _subgenre.text = subgenreText is null ? string.Empty : subgenreText.Trim();
        }

        private static void SetLabelSettings(TextMeshProUGUI label, float baseFontSize)
        {
            label.enableAutoSizing = false;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Overflow;
            label.verticalAlignment = VerticalAlignmentOptions.Middle;
            label.fontSize = baseFontSize;
        }

        // TODO: This kinda sucks - make it more extensible
        private void UpdateDifficulties(SongEntry entry)
        {
            // Make sure the display is visible
            _difficultiesDisplay.SetActive(true);

            // Show all difficulty rings
            foreach (var difficultyRing in _difficultyRings)
            {
                difficultyRing.gameObject.SetActive(true);
            }

            /*

                Guitar               ; Bass               ; 4 or 5 lane ; Keys     ; Vocals
                Pro Guitar or Co-op  ; Pro Bass or Rhythm ; True Drums  ; Pro Keys ; Harmony (dependent on mic count)

            */


            _difficultyRings[0].SetInfo("guitar", Instrument.FiveFretGuitar, entry[Instrument.FiveFretGuitar]);
            _difficultyRings[1].SetInfo("bass", Instrument.FiveFretBass, entry[Instrument.FiveFretBass]);

            // 5-lane or 4-lane
            if (entry.HasInstrument(Instrument.FiveLaneDrums))
            {
                _difficultyRings[2].SetInfo("ghDrums", Instrument.FiveLaneDrums, entry[Instrument.FiveLaneDrums]);
            }
            else if (entry.HasInstrument(Instrument.ProDrums))
            {
                _difficultyRings[2].SetInfo("realDrums", Instrument.ProDrums, entry[Instrument.ProDrums]);
            }
            else
            {
                _difficultyRings[2].SetInfo("drums", Instrument.FourLaneDrums, entry[Instrument.FourLaneDrums]);
            }

            _difficultyRings[3].SetInfo("keys", Instrument.Keys, entry[Instrument.Keys]);

            var vocalsPart = GetVocalsPartValues(entry);

            _difficultyRings[4].SetInfo(vocalsPart.PartIcon, Instrument.Vocals, vocalsPart.PartValues);

            // Protar or Co-op
            if (entry.HasInstrument(Instrument.ProGuitar_17Fret) || entry.HasInstrument(Instrument.ProGuitar_22Fret))
            {
                var values = entry[Instrument.ProGuitar_17Fret];
                var instrument = Instrument.ProGuitar_17Fret;
                if (values.Intensity == -1 && entry.HasInstrument(Instrument.ProGuitar_22Fret))
                {
                    values = entry[Instrument.ProGuitar_22Fret];
                    instrument = Instrument.ProGuitar_22Fret;
                }
                _difficultyRings[5].SetInfo("realGuitar", instrument, values);
            }
            else
            {
                _difficultyRings[5].SetInfo("guitarCoop", Instrument.FiveFretCoopGuitar, entry[Instrument.FiveFretCoopGuitar]);
            }

            // ProBass or Rhythm
            if (entry.HasInstrument(Instrument.ProBass_17Fret) || entry.HasInstrument(Instrument.ProBass_22Fret))
            {
                var values = entry[Instrument.ProBass_17Fret];
                var instrument = Instrument.ProBass_17Fret;
                if (values.Intensity == -1 && entry.HasInstrument(Instrument.ProBass_22Fret))
                {
                    values = entry[Instrument.ProBass_22Fret];
                    instrument = Instrument.ProBass_22Fret;
                }
                _difficultyRings[6].SetInfo("realBass", instrument, values);
            }
            else
            {
                _difficultyRings[6].SetInfo("rhythm", Instrument.FiveFretRhythm, entry[Instrument.FiveFretRhythm]);
            }

            // 6-fret guitar or 6-fret variants
            if (entry.HasInstrument(Instrument.SixFretGuitar))
            {
                _difficultyRings[7].SetInfo("guitar6", Instrument.SixFretGuitar, entry[Instrument.SixFretGuitar]);
            }
            else if (entry.HasInstrument(Instrument.SixFretBass))
            {
                _difficultyRings[7].SetInfo("bass6", Instrument.SixFretBass, entry[Instrument.SixFretBass]);
            }
            else if (entry.HasInstrument(Instrument.SixFretRhythm))
            {
                _difficultyRings[7].SetInfo("rhythm6", Instrument.SixFretRhythm, entry[Instrument.SixFretRhythm]);
            }
            else if (entry.HasInstrument(Instrument.SixFretCoopGuitar))
            {
                _difficultyRings[7].SetInfo("coop6", Instrument.SixFretCoopGuitar, entry[Instrument.SixFretCoopGuitar]);
            }
            else
            {
                _difficultyRings[7].SetInfo("eliteDrums", Instrument.EliteDrums, entry[Instrument.EliteDrums]);
            }

            if (entry.HasInstrument(Instrument.SixLaneKeys) && !entry.HasInstrument(Instrument.ProKeys))
            {
                _difficultyRings[8].SetInfo("keys6", Instrument.SixLaneKeys, entry[Instrument.SixLaneKeys]);
            }
            else
            {
                _difficultyRings[8].SetInfo("realKeys", Instrument.ProKeys, entry[Instrument.ProKeys]);
            }

            _difficultyRings[9].SetInfo("band", Instrument.Band, entry[Instrument.Band]);
            return;

            static (string PartIcon, PartValues PartValues) GetVocalsPartValues(SongEntry songEntry)
            {
                PartValues vocalsPart;

                if (!songEntry.HasInstrument(Instrument.Vocals) && songEntry.HasInstrument(Instrument.Harmony))
                {
                    vocalsPart = songEntry[Instrument.Harmony];
                }
                else
                {
                    vocalsPart = songEntry[Instrument.Vocals];
                }

                var partIcon = songEntry.VocalsCount switch
                {
                    >= 3 => "harmVocals",
                    2    => "twoVocals",
                    _    => "vocals",
                };

                return (partIcon, vocalsPart);
            }
        }

        public void SetCompact(bool compact)
        {
            var albumContainer = _albumCover.transform.parent;
            albumContainer.GetComponent<LayoutElement>().preferredHeight =
                compact ? COMPACT_ALBUM_COVER_HEIGHT : ALBUM_COVER_HEIGHT;
            if (albumContainer.TryGetComponent<LayoutElementFitParent>(out var fitParent))
            {
                fitParent.AspectRatio = compact ? ALBUM_COVER_HEIGHT / COMPACT_ALBUM_COVER_HEIGHT : 1f;
            }

            float rowHeight = compact ? COMPACT_SOURCE_ROW_HEIGHT : SOURCE_ROW_HEIGHT;
            foreach (var row in new[] { _sourceContainer, _charterContainer })
            {
                row.GetComponent<LayoutElement>().preferredHeight = rowHeight;
                var rect = (RectTransform) row.transform;
                rect.sizeDelta = new Vector2(rect.sizeDelta.x, rowHeight);
            }

            var sourceRows = _sourceContainer.transform.parent;
            var sourceRowsElement = sourceRows.GetComponent<LayoutElement>();
            sourceRowsElement.preferredHeight = compact ? -1f : SOURCE_ROWS_HEIGHT;
            sourceRowsElement.minHeight = compact ? -1f : SOURCE_ROWS_HEIGHT;

            var sourceRowsLayout = sourceRows.GetComponent<VerticalLayoutGroup>();
            sourceRowsLayout.spacing = compact ? 0f : SOURCE_ROWS_SPACING;
            sourceRowsLayout.childControlHeight = compact;
            sourceRowsLayout.childForceExpandHeight = !compact;
        }

        public void UpdatePlayButtonLabel(bool setListNotEmpty)
        {
            bool visible = !MenuManager.IsOvershellEverywhere;
            _playButton.transform.parent.gameObject.SetActive(visible);
            if (!visible)
            {
                return;
            }

            string key;
            bool enableButton;
            Action<NavigationContext> holdHandler = null;

            if (_musicLibraryMenu.CurrentSelection is SortHeaderViewType sortHeader)
            {
                if (setListNotEmpty)
                {
                    key = sortHeader.Collapsed
                        ? "Menu.MusicLibrary.ExpandHeaderHoldStartSet"
                        : "Menu.MusicLibrary.CollapseHeaderHoldStartSet";
                    holdHandler = _ => _musicLibraryMenu.ExecuteGreenHoldAction();
                }
                else
                {
                    key = sortHeader.Collapsed
                        ? "Menu.MusicLibrary.ExpandHeaderHoldAddToSet"
                        : "Menu.MusicLibrary.CollapseHeaderHoldAddToSet";
                }

                enableButton = true;
            }
            else
            {
                key = setListNotEmpty
                    ? "Menu.MusicLibrary.AddHoldStartSet"
                    : "Menu.MusicLibrary.PlayHoldAddToSet";
                enableButton = _musicLibraryMenu.CurrentSelection is SongViewType;
                holdHandler = _ => _musicLibraryMenu.ExecuteGreenHoldAction();
            }

            _playButton.SetInfoFromSchemeEntry(new NavigationScheme.Entry(
                MenuAction.Green,
                key,
                _ => _musicLibraryMenu.ExecuteGreenTapAction(),
                holdSeconds: 1f,
                onHoldHandler: holdHandler
            ));
            _playButton.SetDefaultButtonState(HelpBarButton.ButtonState.HOVER);

            if (enableButton) {
                _playButton.EnableButton();
            }
            else
            {
                _playButton.DisableButton();
            }
        }

        private void OnDisable()
        {
            CancelAlbumLoad();
            ClearAlbumCoverTextures();
        }

        private async UniTaskVoid LoadAlbumCover(SongEntry songEntry, CancellationToken cancellationToken)
        {
            Texture2D texture = null;

            // We explicity don't use the cancellation token here as we need control to resume
            // in *this method* to ensure that image gets disposed since it is backed by a FixedArray
            // ReSharper disable once MethodSupportsCancellation
            using var image = await UniTask.RunOnThreadPool(songEntry.LoadAlbumData);
            if (image != null)
            {
                texture = image.LoadTexture(false);
            }

            if (cancellationToken.IsCancellationRequested
                || _currentView is not SongViewType currentView
                || currentView.SongEntry != songEntry)
            {
                if (texture != null)
                {
                    Destroy(texture);
                }
                return;
            }

            ClearAlbumCoverTextures();

            SetAlbumCover(_albumCover, texture, 0.05f);
            SetAlbumCover(_albumCoverSmall, texture, 1f);
        }

        private void CancelAlbumLoad()
        {
            if (_cancellationToken == null)
            {
                return;
            }

            _cancellationToken.Cancel();
            _cancellationToken.Dispose();
            _cancellationToken = null;
        }

        private void ClearAlbumCoverTextures()
        {
            var mainTexture = _albumCover.texture;
            var smallTexture = _albumCoverSmall.texture;

            if (mainTexture != null)
            {
                Destroy(mainTexture);
            }

            if (smallTexture != null && !ReferenceEquals(mainTexture, smallTexture))
            {
                Destroy(smallTexture);
            }

            SetAlbumCover(_albumCover, null, 0.05f);
            SetAlbumCover(_albumCoverSmall, null, 1f);
        }

        private static void SetAlbumCover(RawImage image, Texture2D texture, float alpha)
        {
            image.texture = texture;
            image.uvRect = new Rect(0f, 0f, 1f, -1f);
            image.color = texture != null ? Color.white.WithAlpha(alpha) : Color.clear;
        }

        public void PrimaryButtonClick()
        {
            _musicLibraryMenu.CurrentSelection.PrimaryButtonClick();
        }

        public void SearchFilter(string type)
        {
            var viewType = _musicLibraryMenu.CurrentSelection;

            if (viewType is not SongViewType songViewType)
            {
                return;
            }

            var songEntry = songViewType.SongEntry;

            switch (type)
            {
                case "source":
                    _songSearchingField.SetSearchInput(SortAttribute.Source, $"\"{songEntry.Source.SearchStr}\"");
                    break;
                case "album":
                    _songSearchingField.SetSearchInput(SortAttribute.Album, $"\"{songEntry.Album.SearchStr}\"");
                    break;
                case "year":
                    _songSearchingField.SetSearchInput(SortAttribute.Year, $"\"{songEntry.ParsedYear}\"");
                    break;
                case "charter":
                    _songSearchingField.SetSearchInput(SortAttribute.Charter, $"\"{songEntry.Charter.SearchStr}\"");
                    break;
                case "genre":
                    _songSearchingField.SetSearchInput(SortAttribute.Genre, $"\"{songEntry.Genre.SearchStr}\"");
                    break;
                case "subgenre":
                    _songSearchingField.SetSearchInput(SortAttribute.Subgenre, $"\"{songEntry.Subgenre.SearchStr}\"");
                    break;
            }
        }

        private static void SetText(GameObject container, TextMeshProUGUI label, string text)
        {
            if (!string.IsNullOrEmpty(text))
            {
                container.SetActive(true);
                label.text = text;
            }
            else
            {
                container.SetActive(false);
            }
        }
    }
}
