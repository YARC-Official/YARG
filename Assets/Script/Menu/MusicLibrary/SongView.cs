using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Menu.Data;
using YARG.Core.Game;
using YARG.Menu.ListMenu;
using YARG.Settings;
using YARG.Scores;
using YARG.Song;

namespace YARG.Menu.MusicLibrary
{
    public class SongView : ViewObject<ViewType>
    {
        private static readonly Type[] MarqueeScrollTypes = { typeof(SongViewType) };
        private const float SCORE_DISPLAY_TIME = 3f;
        private const float SCORE_ROLL_TIME = 0.35f;

        protected override bool AllowMarqueeScroll => true;
        protected override Type[] AllowedMarqueeScrollTypes => MarqueeScrollTypes;

        [SerializeField]
        private GameObject _songNameContainer;
        [SerializeField]
        private GameObject _instrumentDifficultyViewContainer;
        [SerializeField]
        private HorizontalLayoutGroup _instrumentDifficultyLayout;
        [SerializeField]
        private LayoutElement _instrumentDifficultyColumn;
        [SerializeField]
        private InstrumentDifficultyView _instrumentDifficultyView;
        [SerializeField]
        private StarView _starView;

        [Space]
        [SerializeField]
        private GameObject _secondaryTextContainer;
        [SerializeField]
        private GameObject _asMadeFamousByTextContainer;

        [Space]
        [SerializeField]
        private GameObject _favoriteButtonContainer;
        [SerializeField]
        private GameObject _favoriteButtonContainerSelected;
        [SerializeField]
        private Image[] _favoriteButtons;

        [Space]
        [SerializeField]
        private Sprite _favoriteUnfilled;
        [SerializeField]
        private Sprite _favouriteFilled;
        [SerializeField]
        private Sprite _secondaryHeaderIcon;

        [Space]
        [SerializeField]
        private GameObject _categoryNameContainer;
        [SerializeField]
        private TextMeshProUGUI _categoryText;
        [SerializeField]
        private RectTransform _starsObtainedView;
        [SerializeField]
        private TextMeshProUGUI _starsObtainedText;
        [SerializeField]
        private Image _starsObtainedIcon;
        [SerializeField]
        private GameObject _fullComboView;
        [SerializeField]
        private GameObject _headerSongCount;
        [SerializeField]
        private TextMeshProUGUI _scoreText;
        [SerializeField]
        private TextMeshProUGUI _buttonHelpText;

        [Space]
        [SerializeField]
        private Image _trackGradient;
        [SerializeField]
        private Image _normalCategoryHeaderGradient;
        [SerializeField]
        private Image _secondaryHeaderBackground;
        [SerializeField]
        private GameObject _buttonHeaderBackground;

        [SerializeField]
        private Image _selectedSourceIconBackground;

        [SerializeField]
        private GameObject _starHeaderGroup;
        [SerializeField]
        private Image[] _starHeaderImages;

        [SerializeField]
        private Sprite _starGoldSprite;
        [SerializeField]
        private Sprite _starWhiteSprite;

        private RectTransform[] _scoreDisplayTransforms;
        private ScoreRollOverlay _scoreRollOverlay;
        private IReadOnlyList<InstrumentScoreSlot> _rotatingScoreRecords;
        private int? _scoreRecordIndex;

        private void Awake()
        {
            _scoreDisplayTransforms = new[]
            {
                (RectTransform) _instrumentDifficultyViewContainer.transform,
                (RectTransform) _starView.transform,
                _scoreText.rectTransform
            };
        }

        public override void Show(bool selected, ViewType viewType)
        {
            StopScoreRotation();
            base.Show(selected, viewType);

            if (viewType is SecondaryHeaderViewType && viewType.GetIcon() == null)
            {
                SetIcon(_secondaryHeaderIcon);
            }

            bool showPercent = SettingsManager.Settings.ShowHighScorePercent.Value;
            bool showScore = SettingsManager.Settings.ShowHighScore.Value;
            bool showStars = SettingsManager.Settings.ShowHighScoreStars.Value;

            // use category header primary text (which supports wider text), when used as section header
            if (viewType.UseWiderPrimaryText)
            {
                _songNameContainer.SetActive(false);
                _categoryNameContainer.SetActive(true);
            }
            else
            {
                _songNameContainer.SetActive(true);
                _categoryNameContainer.SetActive(false);
            }

            _selectedSourceIconBackground.enabled = selected & viewType is SongViewType;

            // Set score and instrument display
            var scoreInfo = viewType.GetScoreInfo();
            bool isSong = viewType is SongViewType;
            bool isHeader = viewType is SortHeaderViewType or SecondaryHeaderViewType;
            if (viewType is SongViewType rotatingSongView)
            {
                _rotatingScoreRecords = rotatingSongView.GetActiveInstrumentScoreRecords();
            }
            // The centered FC badge leaves room inside its column for the header text.
            var categoryMargin = _categoryText.margin;
            categoryMargin.z = isHeader ? -24 : 0;
            _categoryText.margin = categoryMargin;

            _instrumentDifficultyLayout.childAlignment = isHeader ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
            _instrumentDifficultyViewContainer.SetActive(isHeader || isSong || scoreInfo is not null);
            _instrumentDifficultyView.gameObject.SetActive(scoreInfo is not null);
            if (scoreInfo is not null)
            {
                _instrumentDifficultyView.SetInfo(scoreInfo.Value);
                _instrumentDifficultyView.SetHeaderMode(isHeader, showPercent);
            }

            float iconColumnWidth = isHeader ? 185f : InstrumentDifficultyView.GetDisplayWidth(showPercent);
            _instrumentDifficultyColumn.minWidth = iconColumnWidth;
            _instrumentDifficultyColumn.preferredWidth = iconColumnWidth;

            // Set star view
            var starAmount = viewType.GetStarAmount();
            _starView.gameObject.SetActive(showStars && (isSong || starAmount is not null));
            _starView.SetStarsVisible(starAmount is not null);
            if (starAmount is not null)
            {
                _starView.SetStars(starAmount.Value);
            }

            // Set "As Made Famous By" text
            _asMadeFamousByTextContainer.SetActive(viewType.UseAsMadeFamousBy);
            if (viewType.UseAsMadeFamousBy)
            {
                _asMadeFamousByTextContainer.GetComponent<TextMeshProUGUI>().color = selected ? MenuData.Colors.BrightText : MenuData.Colors.TrackDefaultSecondary;
            }

            // Set stars obtained view
            _starsObtainedView.gameObject.SetActive(viewType is SortHeaderViewType or SecondaryHeaderViewType);
            if (viewType is SortHeaderViewType or SecondaryHeaderViewType)
            {
                _starsObtainedText.text = viewType.GetSideText(selected);
                bool hasGoldStars = viewType switch
                {
                    SortHeaderViewType sortHeader => sortHeader.HasGoldStars,
                    SecondaryHeaderViewType secondaryHeader => secondaryHeader.HasGoldStars,
                    _ => false,
                };
                _starsObtainedIcon.sprite = hasGoldStars ? _starGoldSprite : _starWhiteSprite;
            }

            _fullComboView.SetActive(isHeader && scoreInfo is { IsFc: true });
            _headerSongCount.SetActive(isHeader || viewType is PlaylistViewType);

            // Set help text for button views
            _buttonHelpText.gameObject.SetActive(viewType is ButtonViewType);
            if (viewType is ButtonViewType)
            {
                _buttonHelpText.text = viewType.GetSideText(selected);
            }

            _scoreText.gameObject.SetActive(showScore && isSong);
            if (showScore && viewType is SongViewType songViewType && scoreInfo is not null)
            {
                _scoreText.enableAutoSizing = songViewType.GetDisplayedScore() >= 10_000_000;
                if (!_scoreText.enableAutoSizing)
                {
                    _scoreText.fontSize = _scoreText.fontSizeMax;
                }

                _scoreText.text = viewType.GetSideText(selected);
            }
            else
            {
                _scoreText.text = string.Empty;
            }

            if (_rotatingScoreRecords is { Count: > 0 })
            {
                UpdateScoreRotation();
            }

            // Show/hide favorite button
            var favoriteInfo = viewType.GetFavoriteInfo();

            if (SettingsManager.Settings.ShowFavoriteButton.Value)
            {
                _favoriteButtonContainer.SetActive(!selected && favoriteInfo.ShowFavoriteButton);
                _favoriteButtonContainerSelected.SetActive(selected && favoriteInfo.ShowFavoriteButton);
                UpdateFavoriteSprite(favoriteInfo);
            }
            else
            {
                _favoriteButtonContainer.SetActive(false);
                _favoriteButtonContainerSelected.SetActive(false);
            }

            // Set height
            if (viewType is SortHeaderViewType)
            {
                gameObject.GetComponent<RectTransform>().SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 60);
            }
            else if (viewType is SecondaryHeaderViewType)
            {
                gameObject.GetComponent<RectTransform>().SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 50);
            }
            else
            {
                gameObject.GetComponent<RectTransform>().SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 70);
            }

            StarAmount starHeaderAmount = StarAmount.None;

            foreach (StarAmount amount in Enum.GetValues(typeof(StarAmount)))
            {
                if (amount == StarAmount.None || amount == StarAmount.NoPart)
                    continue; // skip irrelevant entries

                string displayName = amount.GetDisplayName();

                if (_categoryText.text.Contains(">" + displayName + "<"))
                {
                    starHeaderAmount = amount;
                    break;
                }
            }

            if (starHeaderAmount != StarAmount.None && SettingsManager.Settings.LibrarySort == SortAttribute.Stars)
            {
                int starCount = starHeaderAmount.GetStarCount();
                Sprite starSprite = starHeaderAmount == StarAmount.StarGold ? _starGoldSprite : _starWhiteSprite;

                _categoryText.gameObject.SetActive(false);
                _starHeaderGroup.SetActive(true);

                for (int i = 0; i < _starHeaderImages.Length; i++)
                {
                    bool show = i < starCount;
                    _starHeaderImages[i].gameObject.SetActive(show);
                    if (show)
                    {
                        _starHeaderImages[i].sprite = starSprite;
                    }
                }
            }
            else
            {
                _categoryText.gameObject.SetActive(true);
                _starHeaderGroup.SetActive(false);
            }
        }

        public override void Hide()
        {
            StopScoreRotation();
            base.Hide();
        }

        private void Update()
        {
            if (Showing && _rotatingScoreRecords is { Count: > 1 })
            {
                UpdateScoreRotation();
            }
        }

        private void UpdateScoreRotation()
        {
            int count = _rotatingScoreRecords.Count;
            double duration = SCORE_DISPLAY_TIME + SCORE_ROLL_TIME;
            double elapsed = Time.unscaledTimeAsDouble % (duration * count);
            int index = (int) (elapsed / duration);
            float phase = (float) (elapsed % duration);
            if (_scoreRecordIndex != index)
            {
                _scoreRecordIndex = index;
                ApplyScoreRecord(
                    slot: _rotatingScoreRecords[index],
                    instrumentView: _instrumentDifficultyView,
                    starView: _starView,
                    scoreText: _scoreText);
            }

            if (count == 1 || phase < SCORE_DISPLAY_TIME)
            {
                SetScoreDisplayRoll(1f, 0.5f);
                _scoreRollOverlay?.Hide();
                return;
            }

            float progress = Mathf.SmoothStep(0f, 1f, (phase - SCORE_DISPLAY_TIME) / SCORE_ROLL_TIME);
            int nextIndex = (index + 1) % count;
            _scoreRollOverlay ??= new ScoreRollOverlay(_scoreDisplayTransforms);
            _scoreRollOverlay.Show(_rotatingScoreRecords[nextIndex], nextIndex);
            _scoreRollOverlay.SetProgress(progress);
            SetScoreDisplayRoll(1f - progress, 0f);
        }

        private static void ApplyScoreRecord(
            InstrumentScoreSlot slot,
            InstrumentDifficultyView instrumentView,
            StarView starView,
            TextMeshProUGUI scoreText)
        {
            PlayerScoreRecord record = slot.Record;
            ViewType.ScoreInfo? scoreInfo = SongViewType.CreateScoreInfo(record);
            instrumentView.gameObject.SetActive(true);
            if (scoreInfo.HasValue)
            {
                instrumentView.SetInfo(scoreInfo.Value);
            }
            else
            {
                instrumentView.SetUnplayedInfo(slot.Instrument);
            }
            instrumentView.SetHeaderMode(
                headerMode: false,
                showPercent: SettingsManager.Settings.ShowHighScorePercent.Value);

            starView.gameObject.SetActive(SettingsManager.Settings.ShowHighScoreStars.Value);
            starView.SetStarsVisible(true);
            starView.SetStars(record?.Stars ?? StarAmount.None);

            scoreText.gameObject.SetActive(SettingsManager.Settings.ShowHighScore.Value);
            scoreText.enableAutoSizing = record != null && record.Score >= 10_000_000;
            if (!scoreText.enableAutoSizing)
            {
                scoreText.fontSize = scoreText.fontSizeMax;
            }

            string scoreColor = record?.IsFc == true ? "#ffd029" : "#ffffff";
            scoreText.text = record == null
                ? "—"
                : $"<mspace=.5em><color={scoreColor}>{record.Score:N0}</color></mspace>";
        }

        private void SetScoreDisplayRoll(float scale, float pivot)
        {
            foreach (RectTransform rect in _scoreDisplayTransforms)
            {
                if (rect.pivot.y != pivot)
                {
                    rect.pivot = new Vector2(rect.pivot.x, pivot);
                    LayoutRebuilder.MarkLayoutForRebuild((RectTransform) rect.parent);
                }

                if (rect.localScale.y != scale)
                {
                    Vector3 currentScale = rect.localScale;
                    currentScale.y = scale;
                    rect.localScale = currentScale;
                }
            }
        }

        private void StopScoreRotation()
        {
            _rotatingScoreRecords = null;
            _scoreRecordIndex = null;
            SetScoreDisplayRoll(1f, 0.5f);
            _scoreRollOverlay?.Hide();
        }

        private sealed class ScoreRollOverlay
        {
            private readonly RectTransform[] _sources;
            private readonly RectTransform[] _overlays;
            private readonly InstrumentDifficultyView _instrumentView;
            private readonly StarView _starView;
            private readonly TextMeshProUGUI _scoreText;
            private int? _index;

            public ScoreRollOverlay(RectTransform[] sources)
            {
                _sources = sources;
                _overlays = new RectTransform[sources.Length];
                for (int i = 0; i < sources.Length; i++)
                {
                    RectTransform source = sources[i];
                    RectTransform overlay = Instantiate(source, source.parent, false);
                    overlay.GetComponent<LayoutElement>().ignoreLayout = true;
                    foreach (Graphic graphic in overlay.GetComponentsInChildren<Graphic>(true))
                    {
                        graphic.raycastTarget = false;
                    }
                    _overlays[i] = overlay;
                }

                _instrumentView = _overlays[0].GetComponentInChildren<InstrumentDifficultyView>(true);
                _starView = _overlays[1].GetComponent<StarView>();
                _scoreText = _overlays[2].GetComponent<TextMeshProUGUI>();
                Hide();
            }

            public void Show(InstrumentScoreSlot slot, int index)
            {
                if (_index == index)
                {
                    return;
                }

                _index = index;
                _overlays[0].gameObject.SetActive(true);
                ApplyScoreRecord(
                    slot: slot,
                    instrumentView: _instrumentView,
                    starView: _starView,
                    scoreText: _scoreText);
            }

            public void SetProgress(float progress)
            {
                for (int i = 0; i < _sources.Length; i++)
                {
                    RectTransform source = _sources[i];
                    RectTransform overlay = _overlays[i];
                    overlay.anchorMin = source.anchorMin;
                    overlay.anchorMax = source.anchorMax;
                    overlay.pivot = new Vector2(source.pivot.x, 1f);
                    overlay.sizeDelta = source.sizeDelta;
                    overlay.localPosition = source.localPosition + Vector3.up * (source.rect.height * (1f - source.pivot.y));
                    overlay.localScale = new Vector3(source.localScale.x, progress, source.localScale.z);
                }
            }

            public void Hide()
            {
                _index = null;
                foreach (RectTransform overlay in _overlays)
                {
                    overlay.gameObject.SetActive(false);
                }
            }
        }

        protected override void SetBackground(bool selected, BaseViewType.BackgroundType type)
        {
            _trackGradient.gameObject.SetActive(selected);

            bool showSecondaryHeaderBackground = type == BaseViewType.BackgroundType.SecondaryHeader;
            _secondaryHeaderBackground.gameObject.SetActive(showSecondaryHeaderBackground);

            NormalBackground.SetActive(false);
            SelectedBackground.SetActive(false);
            CategoryBackground.SetActive(false);
            _buttonHeaderBackground.SetActive(false);

            switch (type)
            {
                case BaseViewType.BackgroundType.Normal:
                    if (selected)
                    {
                        SelectedBackground.SetActive(true);
                    }
                    else
                    {
                        NormalBackground.SetActive(true);
                    }

                    break;
                case BaseViewType.BackgroundType.SecondaryHeader:
                    break;
                case BaseViewType.BackgroundType.Category:
                    if (selected)
                    {
                        SelectedBackground.SetActive(true);
                    }
                    else
                    {
                        CategoryBackground.SetActive(true);
                    }

                    break;
                case BaseViewType.BackgroundType.Button:
                    if (selected)
                    {
                        SelectedBackground.SetActive(true);
                    }
                    else
                    {
                        _buttonHeaderBackground.SetActive(true);
                    }

                    break;
                default:
                    break;
            }
        }

        private void UpdateFavoriteSprite(ViewType.FavoriteInfo favoriteInfo)
        {
            if (!favoriteInfo.ShowFavoriteButton) return;

            foreach (var button in _favoriteButtons)
            {
                button.sprite = favoriteInfo.IsFavorited
                    ? _favouriteFilled
                    : _favoriteUnfilled;
            }
        }

        public void PrimaryTextClick()
        {
            if (!Showing) return;

            ViewType.PrimaryButtonClick();
        }

        public void SecondaryTextClick()
        {
            if (!Showing) return;

            ViewType.SecondaryTextClick();
        }

        public void FavoriteClick()
        {
            if (!Showing) return;

            ViewType.FavoriteClick();

            // Update the sprite after in case the state changed
            UpdateFavoriteSprite(ViewType.GetFavoriteInfo());
        }
    }
}
