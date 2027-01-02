using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Song;
using YARG.Player;
using YARG.Scores;

namespace YARG.Menu.ScoreScreen
{
    public class LeaderboardView : MonoBehaviour
    {
        private const float TITLE_TOP = 25f;
        private const float PINNED_TITLE_TOP = 8f;

        private const float COLUMN_WIDTH_PADDING = 2f;
        private const float MIN_COLUMN_PERCENT = 1f;
        private const int MIN_COLUMN_SCORE = 999999;

        [SerializeField]
        private ScrollRect _scrollRect;
        [SerializeField]
        private RectMask2D _viewportMask;
        [SerializeField]
        private RectTransform _title;
        [SerializeField]
        private GameObject _emptyLabel;
        [SerializeField]
        private LeaderboardRow _rowPrefab;

        private readonly List<LeaderboardRow> _rows = new();
        private RectTransform _ownerRow;
        private bool _focusPending;

        public RectTransform Content => (RectTransform) transform;

        private void Awake()
        {
            _scrollRect.onValueChanged.AddListener(_ => UpdateTitle());
        }

        private void Start()
        {
            AlignColumns();
        }

        private void LateUpdate()
        {
            if (!_focusPending)
            {
                return;
            }

            _focusPending = false;
            if (_ownerRow != null)
            {
                ScrollToOwnerRow();
            }

            UpdateTitle();
        }

        public void LoadScores(HashWrapper songChecksum, YargPlayer cardOwner,
            IReadOnlyCollection<Guid> highlightedPlayerIds, IReadOnlyList<LeaderboardEntryRecord> sessionBotEntries)
        {
            var instrument = cardOwner.Profile.CurrentInstrument;
            var vocalSelection = cardOwner.VocalSession?.EffectiveSelection;

            var savedEntries = ScoreContainer.GetSongLeaderboard(songChecksum, instrument, vocalSelection);
            var botEntries = sessionBotEntries.Where(entry => entry.Instrument == instrument);
            var entries = savedEntries.Concat(botEntries).OrderByDescending(entry => entry.Score).ToList();

            CreateRows(entries, highlightedPlayerIds, cardOwner.Profile.Id);
        }

        public void SetShown(bool shown)
        {
            gameObject.SetActive(shown);
            _title.gameObject.SetActive(shown);
            _focusPending = shown;

            if (!shown)
            {
                SetClipTop(0f);
            }
        }

        private void CreateRows(IReadOnlyList<LeaderboardEntryRecord> entries,
            IReadOnlyCollection<Guid> highlightedPlayerIds, Guid cardOwnerId)
        {
            var latestEntries = FindLatestEntries(entries, highlightedPlayerIds);
            foreach (var entry in ChooseDisplayedEntries(entries, latestEntries))
            {
                var highlight = LeaderboardHighlight.None;
                if (latestEntries.Contains(entry))
                {
                    highlight = entry.PlayerId == cardOwnerId
                        ? LeaderboardHighlight.CardOwner
                        : LeaderboardHighlight.OtherPlayer;
                }

                var row = Instantiate(_rowPrefab, transform);
                _rows.Add(row);
                row.Initialize(entry, rank: _rows.Count, highlight);

                if (highlight == LeaderboardHighlight.CardOwner)
                {
                    _ownerRow = (RectTransform) row.transform;
                }
            }

            _emptyLabel.SetActive(_rows.Count == 0);
        }

        private static HashSet<LeaderboardEntryRecord> FindLatestEntries(IReadOnlyList<LeaderboardEntryRecord> entries,
            IReadOnlyCollection<Guid> highlightedPlayerIds)
        {
            return entries
                .Where(entry => highlightedPlayerIds.Contains(entry.PlayerId))
                .GroupBy(entry => entry.PlayerId)
                .Select(playerEntries => playerEntries.OrderByDescending(entry => entry.Id).First())
                .ToHashSet();
        }

        private static List<LeaderboardEntryRecord> ChooseDisplayedEntries(
            IReadOnlyList<LeaderboardEntryRecord> entriesByScore, HashSet<LeaderboardEntryRecord> latestEntries)
        {
            var bestOtherEntries = entriesByScore
                .Where(entry => !latestEntries.Contains(entry))
                .GroupBy(entry => entry.PlayerId)
                .Select(playerEntries => playerEntries.First());

            var displayedEntries = latestEntries.Concat(bestOtherEntries).ToHashSet();
            return entriesByScore.Where(entry => displayedEntries.Contains(entry)).ToList();
        }

        private void AlignColumns()
        {
            if (_rows.Count == 0)
            {
                return;
            }

            string percentSample = LeaderboardRow.FormatPercent(MIN_COLUMN_PERCENT);
            string scoreSample = MIN_COLUMN_SCORE.ToString("N0");

            AlignColumn(_rows.Select(row => row.PercentLabel).ToList(), percentSample);
            AlignColumn(_rows.Select(row => row.ScoreLabel).ToList(), scoreSample);
        }

        private static void AlignColumn(IReadOnlyList<TextMeshProUGUI> labels, string minWidthSample)
        {
            float sampleWidth = labels[0].GetPreferredValues($"<font-weight=600>{minWidthSample}</font-weight>").x;
            float widestLabel = labels.Max(label => label.preferredWidth);
            float columnWidth = Mathf.Max(sampleWidth, widestLabel) + COLUMN_WIDTH_PADDING;

            foreach (var label in labels)
            {
                var layoutElement = label.GetComponent<LayoutElement>();
                layoutElement.minWidth = columnWidth;
                layoutElement.preferredWidth = columnWidth;
            }
        }

        private void UpdateTitle()
        {
            if (!gameObject.activeSelf)
            {
                return;
            }

            float scrolled = Content.anchoredPosition.y;
            float top = Mathf.Max(TITLE_TOP - scrolled, PINNED_TITLE_TOP);
            float bottom = top + _title.rect.height;

            var viewport = _scrollRect.viewport;
            _title.offsetMin = new Vector2(viewport.offsetMin.x, -bottom);
            _title.offsetMax = new Vector2(viewport.offsetMax.x, -top);

            SetClipTop(bottom);
        }

        private void SetClipTop(float top)
        {
            var padding = _viewportMask.padding;
            if (!Mathf.Approximately(padding.w, top))
            {
                padding.w = top;
                _viewportMask.padding = padding;
            }
        }

        private void ScrollToOwnerRow()
        {
            Canvas.ForceUpdateCanvases();

            float viewportHeight = _scrollRect.viewport.rect.height;
            float scrollableHeight = Content.rect.height - viewportHeight;
            if (scrollableHeight <= 0f)
            {
                return;
            }

            var rowBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(Content, _ownerRow);
            float rowCenterFromTop = Content.rect.yMax - rowBounds.center.y;

            float pinnedTitleBottom = PINNED_TITLE_TOP + _title.rect.height;
            float visibleRowsCenter = (viewportHeight + pinnedTitleBottom) / 2f;
            float centeredOffset = rowCenterFromTop - visibleRowsCenter;
            float targetOffset = Mathf.Clamp(centeredOffset, 0f, scrollableHeight);

            _scrollRect.StopMovement();
            Content.anchoredPosition = new Vector2(Content.anchoredPosition.x, targetOffset);
        }
    }
}
