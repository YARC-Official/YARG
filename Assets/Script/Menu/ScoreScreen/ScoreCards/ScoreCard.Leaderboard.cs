using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Engine;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Scores;

namespace YARG.Menu.ScoreScreen
{
    // The embedded "Leaderboard" tab of the stats box. Its UI is built at runtime, like the offset histogram.
    public abstract partial class ScoreCard<T> where T : BaseStats
    {
        // Rows have a fixed height: a name that doesn't fit is cut off with an ellipsis, never wrapped.
        private const float LEADERBOARD_ROW_HEIGHT = 36f;
        private const float LEADERBOARD_FONT_SIZE = 22f;
        private const float LEADERBOARD_ROW_SPACING = 12f;

        // The row's layout spacing; wider gaps are made with spacers on top of it.
        private const float LEADERBOARD_ROW_INNER_SPACING = 4f;
        private const float LEADERBOARD_ROW_OUTER_SPACING = 8f;
        // Total gap between the difficulty/percent badge and the score.
        private const float LEADERBOARD_PERCENT_SCORE_SPACING = 8f;
        private const float LEADERBOARD_ICON_SIZE = 28f;

        // The difficulty icon and percent sit in a badge like the music library's song rows, with
        // the percent right-aligned. As in the library, the dark pill only shows on the highlighted
        // row (your own entry).
        private const float LEADERBOARD_BADGE_HEIGHT = 32f;
        private const int LEADERBOARD_BADGE_CORNER_RADIUS = (int) (LEADERBOARD_BADGE_HEIGHT / 2f);
        private const int LEADERBOARD_BADGE_ICON_PADDING = 2;
        private const int LEADERBOARD_BADGE_TEXT_PADDING = 10;
        private const float LEADERBOARD_BADGE_ICON_TEXT_SPACING = 4f;
        private static readonly Color LEADERBOARD_BADGE_COLOR = new Color32(7, 8, 16, 255);

        // Slack added to the measured column widths so sub-pixel rounding never clips text.
        private const float LEADERBOARD_COLUMN_WIDTH_PADDING = 2f;

        // The percent and score columns are never narrower than these sample values, so the badge
        // and score line up across cards (a vocals card with low scores matches a guitar card with
        // six-figure ones). Longer values still widen the columns.
        private const float LEADERBOARD_MIN_PERCENT_SAMPLE = 1f;
        private const int LEADERBOARD_MIN_SCORE_SAMPLE = 999999;
        private const float LEADERBOARD_SECTION_PADDING_HORIZONTAL = 24f;

        // Matches the "PERFORMANCE" header's top padding and top-aligned text so both titles sit on
        // the same pixel. The box is 13px shorter than that header's 50px (the difference is empty
        // space below the text) to keep the first row's position.
        private const float LEADERBOARD_SECTION_PADDING_TOP = 25f;
        private const float LEADERBOARD_HEADER_HEIGHT = 37f;

        // The title doesn't scroll away with the rows: once they reach it, it stays this far from the top.
        private const float LEADERBOARD_TITLE_PINNED_TOP = 8f;

        // Matches the card's other section headers ("PERFORMANCE", "NOTE OFFSETS").
        private const float SECTION_HEADER_FONT_SIZE = 20f;
        private static readonly Color SECTION_HEADER_COLOR = new Color(0.8509804f, 0.8509804f, 1f, 1f);

        // Your own entry gets white text on a translucent slate-blue box that fades out to the
        // right. A full combo uses gold text and a gold box instead.
        private static readonly Color LEADERBOARD_HIGHLIGHT_TEXT_COLOR = Color.white;
        private static readonly Color LEADERBOARD_HIGHLIGHT_START_COLOR =
            new Color(0x3A / 255f, 0x44 / 255f, 0x56 / 255f, 0.75f);
        private static readonly Color LEADERBOARD_HIGHLIGHT_END_COLOR =
            new Color(0x1E / 255f, 0x24 / 255f, 0x2E / 255f, 0.35f);

        // The project blends in linear color space, so a gold alpha looks much brighter on screen
        // than its value suggests. These keep the gold text above roughly 4.5:1 contrast.
        private static readonly Color LEADERBOARD_HIGHLIGHT_FC_COLOR = InstrumentDifficultyView.FcGold;
        private static readonly Color LEADERBOARD_HIGHLIGHT_FC_START_COLOR =
            new Color(LEADERBOARD_HIGHLIGHT_FC_COLOR.r, LEADERBOARD_HIGHLIGHT_FC_COLOR.g,
                LEADERBOARD_HIGHLIGHT_FC_COLOR.b, 0.10f);
        private static readonly Color LEADERBOARD_HIGHLIGHT_FC_END_COLOR =
            new Color(LEADERBOARD_HIGHLIGHT_FC_COLOR.r, LEADERBOARD_HIGHLIGHT_FC_COLOR.g,
                LEADERBOARD_HIGHLIGHT_FC_COLOR.b, 0.03f);

        // The box extends past the row on every side so text never touches its edges, staying
        // inside the section padding and half the row spacing so highlighted and plain rows' text
        // lines up exactly.
        private const int LEADERBOARD_HIGHLIGHT_CORNER_RADIUS = 10;
        private const float LEADERBOARD_HIGHLIGHT_HORIZONTAL_OUTSET = 10f;
        private const float LEADERBOARD_HIGHLIGHT_VERTICAL_OUTSET = 4f;

        // Another player's just-played entry (e.g. same instrument this session): light lavender
        // text and no box, so it's never mistaken for your own row or the gold full-combo accent.
        private static readonly Color LEADERBOARD_SESSION_HIGHLIGHT_COLOR = new Color32(0xB4, 0xB4, 0xD2, 0xFF);

        private GameObject _leaderboardSectionObject;
        private RectTransform _leaderboardSectionRect;
        private TextMeshProUGUI _leaderboardTitleLabel;
        private TextMeshProUGUI _leaderboardEmptyLabel;
        private readonly List<LeaderboardRowHandles> _leaderboardRowPool = new();
        private RectTransform _leaderboardOwnRow;
        private bool _leaderboardFocusPending;
        private RectMask2D _statsViewportMask;

        /// <summary>
        /// Populates this card's embedded Leaderboard tab with every local score saved
        /// for this card's song/instrument. Not called for replays, since those aren't saved to the database.
        /// </summary>
        /// <param name="sessionBotEntries">
        /// Display-only entries for bots that just played (never saved to the database); only the
        /// ones for this card's instrument are shown.
        /// </param>
        public void SetLeaderboardData(HashWrapper songChecksum, IReadOnlyCollection<Guid> highlightedPlayerIds,
            IReadOnlyList<LeaderboardEntryRecord> sessionBotEntries)
        {
            var instrument = Player.Profile.CurrentInstrument;
            var entries = ScoreContainer.GetSongLeaderboard(songChecksum, instrument, Player.VocalSession?.EffectiveSelection);

            var botEntries = sessionBotEntries.Where(entry => entry.Instrument == instrument).ToList();
            if (botEntries.Count > 0)
            {
                entries = entries.Concat(botEntries).OrderByDescending(entry => entry.Score).ToList();
            }

            BuildLeaderboard(entries, highlightedPlayerIds);
        }

        private void SetLeaderboardShown(bool shown)
        {
            if (_leaderboardSectionObject != null)
            {
                _leaderboardSectionObject.SetActive(shown);
                _leaderboardTitleLabel.gameObject.SetActive(shown);

                if (!shown)
                {
                    SetLeaderboardClipTop(0f);
                }
            }

            // The section's layout isn't computed until the frame after it's activated, so the
            // scroll to the card's own entry happens in LateUpdate.
            _leaderboardFocusPending = shown;
        }

        private void BuildLeaderboard(IReadOnlyList<LeaderboardEntryRecord> entries,
            IReadOnlyCollection<Guid> highlightedPlayerIds)
        {
            if (!TryGetLeaderboardSection(out var sectionContainer, out int insertIndex))
            {
                return;
            }

            EnsureLeaderboardLayout(sectionContainer, insertIndex);

            // A player can appear many times (one row per past play), so only each highlighted
            // player's newest entry (highest auto-increment ID) counts as this session's.
            var latestEntryIdByPlayer = new Dictionary<Guid, int>();
            foreach (var entry in entries)
            {
                if (!highlightedPlayerIds.Contains(entry.PlayerId))
                {
                    continue;
                }

                if (!latestEntryIdByPlayer.TryGetValue(entry.PlayerId, out int latestId) || entry.Id > latestId)
                {
                    latestEntryIdByPlayer[entry.PlayerId] = entry.Id;
                }
            }

            // Collapse the history to one row per player (their best), except for whoever just
            // played: they keep their just-played entry plus their previous best, so the
            // comparison shows whether or not they beat it.
            var idsToShowByPlayer = new Dictionary<Guid, HashSet<int>>();
            foreach (var group in entries.GroupBy(e => e.PlayerId))
            {
                var idsToShow = new HashSet<int>();

                if (highlightedPlayerIds.Contains(group.Key) &&
                    latestEntryIdByPlayer.TryGetValue(group.Key, out int latestId))
                {
                    idsToShow.Add(latestId);

                    // Entries are ordered best-first, so the first one that isn't the just-played
                    // entry is the previous best.
                    var previousBest = group.FirstOrDefault(e => e.Id != latestId);
                    if (previousBest != null)
                    {
                        idsToShow.Add(previousBest.Id);
                    }
                }
                else
                {
                    idsToShow.Add(group.First().Id);
                }

                idsToShowByPlayer[group.Key] = idsToShow;
            }

            var displayedEntries = entries.Where(e => idsToShowByPlayer[e.PlayerId].Contains(e.Id)).ToList();

            _leaderboardOwnRow = null;

            for (int i = 0; i < displayedEntries.Count; i++)
            {
                var entry = displayedEntries[i];
                bool isLatestEntry = latestEntryIdByPlayer.TryGetValue(entry.PlayerId, out int latestEntryId) &&
                    entry.Id == latestEntryId;
                // Your own entry gets a box; another player's just-played entry only gets light text.
                bool isOwnHighlight = isLatestEntry && entry.PlayerId == Player.Profile.Id;
                bool isOtherSessionHighlight = isLatestEntry && !isOwnHighlight;
                var row = GetOrCreateLeaderboardRow(i);

                row.Highlight.enabled = isOwnHighlight;
                row.BadgePill.enabled = isOwnHighlight;
                var ownTextColor = entry.IsFc ? LEADERBOARD_HIGHLIGHT_FC_COLOR : LEADERBOARD_HIGHLIGHT_TEXT_COLOR;
                if (isOwnHighlight)
                {
                    row.HighlightGradient.SetColors(
                        entry.IsFc ? LEADERBOARD_HIGHLIGHT_FC_START_COLOR : LEADERBOARD_HIGHLIGHT_START_COLOR,
                        entry.IsFc ? LEADERBOARD_HIGHLIGHT_FC_END_COLOR : LEADERBOARD_HIGHLIGHT_END_COLOR);
                    _leaderboardOwnRow = row.Root;
                }

                Color? highlightColor = isOwnHighlight ? ownTextColor
                    : isOtherSessionHighlight ? LEADERBOARD_SESSION_HIGHLIGHT_COLOR
                    : null;
                string Style(object s) =>
                    highlightColor.HasValue ? ColorizeHighlight(s, highlightColor.Value) : ColorizeSecondary(s);

                string percentText = FormatPercent(entry.GetPercent());
                row.Label.text = $"{Style($"{i + 1}.")} {Style(entry.PlayerName)}";
                row.Score.text = Style(entry.Score.ToString("N0"));
                // A full combo reads gold on every row; on your own row that's already the text color.
                row.Percent.text = entry.IsFc && !isOwnHighlight
                    ? $"<color=#{ColorUtility.ToHtmlStringRGB(InstrumentDifficultyView.FcGold)}>{percentText}</color>"
                    : Style(percentText);
                row.DifficultyIcon.sprite = LeaderboardAssets.GetDifficultyIcon(entry.Difficulty);
                row.Root.gameObject.SetActive(true);
            }

            ApplyLeaderboardColumnWidths(displayedEntries.Count);

            for (int i = displayedEntries.Count; i < _leaderboardRowPool.Count; i++)
            {
                _leaderboardRowPool[i].Root.gameObject.SetActive(false);
            }

            _leaderboardEmptyLabel.gameObject.SetActive(displayedEntries.Count == 0);
        }

        /// <summary>
        /// Sizes the percent and score columns to the widest text being shown, but never below a
        /// typical value's width (see LEADERBOARD_MIN_*_SAMPLE). The width is shared by every row
        /// so the columns line up, and by default by every card so their badges and scores do too.
        /// Sizing for a theoretical worst case instead would leave dead space between the percent
        /// and score and steal room from names.
        /// </summary>
        private void ApplyLeaderboardColumnWidths(int rowCount)
        {
            if (rowCount == 0)
            {
                return;
            }

            // The sample is measured in the widest style a row uses.
            var firstRow = _leaderboardRowPool[0];
            float percentWidth = MeasureLabelWidth(firstRow.Percent,
                ColorizeHighlight(FormatPercent(LEADERBOARD_MIN_PERCENT_SAMPLE), Color.white));
            float scoreWidth = MeasureLabelWidth(firstRow.Score,
                ColorizeHighlight(LEADERBOARD_MIN_SCORE_SAMPLE.ToString("N0"), Color.white));

            for (int i = 0; i < rowCount; i++)
            {
                var row = _leaderboardRowPool[i];
                percentWidth = Mathf.Max(percentWidth, row.Percent.preferredWidth);
                scoreWidth = Mathf.Max(scoreWidth, row.Score.preferredWidth);
            }

            percentWidth += LEADERBOARD_COLUMN_WIDTH_PADDING;
            scoreWidth += LEADERBOARD_COLUMN_WIDTH_PADDING;

            for (int i = 0; i < rowCount; i++)
            {
                var row = _leaderboardRowPool[i];
                row.PercentLayoutElement.minWidth = percentWidth;
                row.PercentLayoutElement.preferredWidth = percentWidth;
                row.ScoreLayoutElement.minWidth = scoreWidth;
                row.ScoreLayoutElement.preferredWidth = scoreWidth;
            }
        }

        /// <summary>
        /// The width <paramref name="label"/> would need for <paramref name="text"/>, leaving the
        /// label showing what it was showing before.
        /// </summary>
        private static float MeasureLabelWidth(TextMeshProUGUI label, string text)
        {
            string original = label.text;
            label.text = text;
            float width = label.preferredWidth;
            label.text = original;
            return width;
        }

        private bool TryGetLeaderboardSection(out Transform sectionContainer, out int insertIndex)
        {
            sectionContainer = null;
            insertIndex = 0;

            if (_basicStatsRect == null || _basicStatsRect.parent == null)
            {
                return false;
            }

            // A sibling of the Basic and Advanced sections.
            sectionContainer = _basicStatsRect.parent;
            insertIndex = _basicStatsRect.GetSiblingIndex() + 1;
            return true;
        }

        private void EnsureLeaderboardLayout(Transform sectionContainer, int insertIndex)
        {
            if (_leaderboardSectionObject == null)
            {
                CreateLeaderboardLayout();
            }

            _leaderboardSectionRect.SetParent(sectionContainer, false);
            _leaderboardSectionRect.SetSiblingIndex(insertIndex);
        }

        private void CreateLeaderboardLayout()
        {
            _leaderboardSectionObject = new GameObject("Leaderboard", typeof(RectTransform),
                typeof(VerticalLayoutGroup), typeof(LayoutElement), typeof(ContentSizeFitter));
            _leaderboardSectionRect = (RectTransform) _leaderboardSectionObject.transform;

            // Stretch to the parent's full width and pin to the top, like the Basic/Advanced
            // sections; a section inserted at runtime doesn't get this from the layout above it.
            _leaderboardSectionRect.anchorMin = new Vector2(0f, 1f);
            _leaderboardSectionRect.anchorMax = new Vector2(1f, 1f);
            _leaderboardSectionRect.pivot = new Vector2(0.5f, 1f);
            _leaderboardSectionRect.anchoredPosition = Vector2.zero;
            _leaderboardSectionRect.sizeDelta = new Vector2(0f, _leaderboardSectionRect.sizeDelta.y);

            var sizeFitter = _leaderboardSectionObject.GetComponent<ContentSizeFitter>();
            sizeFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            sizeFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var layoutGroup = _leaderboardSectionObject.GetComponent<VerticalLayoutGroup>();
            layoutGroup.childAlignment = TextAnchor.UpperLeft;
            layoutGroup.spacing = LEADERBOARD_ROW_SPACING;
            // The title isn't part of the section (see UpdateLeaderboardTitle), so the top padding
            // also reserves its space and the gap below it.
            layoutGroup.padding = new RectOffset((int) LEADERBOARD_SECTION_PADDING_HORIZONTAL,
                (int) LEADERBOARD_SECTION_PADDING_HORIZONTAL,
                (int) (LEADERBOARD_SECTION_PADDING_TOP + LEADERBOARD_HEADER_HEIGHT + LEADERBOARD_ROW_SPACING),
                (int) LEADERBOARD_HIGHLIGHT_VERTICAL_OUTSET);
            layoutGroup.childControlWidth = true;
            layoutGroup.childControlHeight = true;
            layoutGroup.childForceExpandWidth = true;
            layoutGroup.childForceExpandHeight = false;

            // A sibling of the viewport, so it isn't scrolled or clipped with the section.
            _leaderboardTitleLabel = CreateSectionHeaderLabel(_statsRect.transform, "Leaderboard Title",
                LEADERBOARD_HEADER_HEIGHT);
            _leaderboardTitleLabel.text = Localize.Key("Menu.ScoreScreen.Leaderboard");
            _leaderboardTitleLabel.gameObject.SetActive(false);
            _statsRect.onValueChanged.AddListener(_ => UpdateLeaderboardTitle());

            _leaderboardEmptyLabel = CreateHistogramLabel(_leaderboardSectionRect, "Empty State",
                TextAlignmentOptions.Left);
            _leaderboardEmptyLabel.text = Localize.Key("Menu.ScoreScreen.NoLeaderboardScores");
            _leaderboardEmptyLabel.fontSize = LEADERBOARD_FONT_SIZE;
            _leaderboardEmptyLabel.gameObject.AddComponent<LayoutElement>().preferredHeight = LEADERBOARD_ROW_HEIGHT;

            var emptyLabelRect = (RectTransform) _leaderboardEmptyLabel.transform;
            emptyLabelRect.anchorMin = new Vector2(0f, 1f);
            emptyLabelRect.anchorMax = new Vector2(1f, 1f);
            emptyLabelRect.pivot = new Vector2(0.5f, 1f);

            _leaderboardSectionObject.SetActive(false);
        }

        private LeaderboardRowHandles GetOrCreateLeaderboardRow(int index)
        {
            while (_leaderboardRowPool.Count <= index)
            {
                var rowObject = new GameObject($"Row {_leaderboardRowPool.Count}", typeof(RectTransform),
                    typeof(LayoutElement), typeof(HorizontalLayoutGroup));
                var rowRect = (RectTransform) rowObject.transform;
                rowRect.SetParent(_leaderboardSectionRect, false);

                // Same top-stretch fallback as the section root.
                rowRect.anchorMin = new Vector2(0f, 1f);
                rowRect.anchorMax = new Vector2(1f, 1f);
                rowRect.pivot = new Vector2(0.5f, 1f);

                var rowLayoutElement = rowObject.GetComponent<LayoutElement>();
                rowLayoutElement.minHeight = LEADERBOARD_ROW_HEIGHT;
                rowLayoutElement.preferredHeight = LEADERBOARD_ROW_HEIGHT;

                var rowLayoutGroup = rowObject.GetComponent<HorizontalLayoutGroup>();
                rowLayoutGroup.childAlignment = TextAnchor.MiddleLeft;
                rowLayoutGroup.spacing = LEADERBOARD_ROW_INNER_SPACING;
                rowLayoutGroup.childControlWidth = true;
                rowLayoutGroup.childControlHeight = true;
                rowLayoutGroup.childForceExpandWidth = false;
                rowLayoutGroup.childForceExpandHeight = true;

                // The own-entry box ignores the layout group and extends past the row, so it never
                // moves the text. It's created first so it renders behind the other children.
                var highlightObject = new GameObject("Highlight", typeof(RectTransform), typeof(Image),
                    typeof(LayoutElement), typeof(HorizontalGradientEffect));
                var highlightRect = (RectTransform) highlightObject.transform;
                highlightRect.SetParent(rowRect, false);
                highlightRect.anchorMin = Vector2.zero;
                highlightRect.anchorMax = Vector2.one;
                highlightRect.offsetMin = new Vector2(-LEADERBOARD_HIGHLIGHT_HORIZONTAL_OUTSET,
                    -LEADERBOARD_HIGHLIGHT_VERTICAL_OUTSET);
                highlightRect.offsetMax = new Vector2(LEADERBOARD_HIGHLIGHT_HORIZONTAL_OUTSET,
                    LEADERBOARD_HIGHLIGHT_VERTICAL_OUTSET);
                highlightObject.GetComponent<LayoutElement>().ignoreLayout = true;
                var highlight = highlightObject.GetComponent<Image>();
                highlight.sprite = LeaderboardAssets.GetRoundedRect(LEADERBOARD_HIGHLIGHT_CORNER_RADIUS);
                highlight.type = Image.Type.Sliced;
                highlight.raycastTarget = false;
                highlight.enabled = false;

                // Rank + name. It takes whatever width the badge and score columns leave over.
                var label = CreateHistogramLabel(rowRect, "Label", TextAlignmentOptions.Left);
                label.fontSize = LEADERBOARD_FONT_SIZE;
                label.overflowMode = TextOverflowModes.Ellipsis;
                var labelLayoutElement = label.gameObject.AddComponent<LayoutElement>();
                labelLayoutElement.flexibleWidth = 1f;

                CreateRowSpacer(rowRect, LEADERBOARD_ROW_OUTER_SPACING - LEADERBOARD_ROW_INNER_SPACING);

                var badgeObject = new GameObject("Badge", typeof(RectTransform), typeof(HorizontalLayoutGroup),
                    typeof(LayoutElement));
                var badgeRect = (RectTransform) badgeObject.transform;
                badgeRect.SetParent(rowRect, false);
                badgeObject.GetComponent<LayoutElement>().flexibleWidth = 0f;

                var badgeLayoutGroup = badgeObject.GetComponent<HorizontalLayoutGroup>();
                badgeLayoutGroup.childAlignment = TextAnchor.MiddleLeft;
                badgeLayoutGroup.spacing = LEADERBOARD_BADGE_ICON_TEXT_SPACING;
                badgeLayoutGroup.padding = new RectOffset(LEADERBOARD_BADGE_ICON_PADDING,
                    LEADERBOARD_BADGE_TEXT_PADDING, 0, 0);
                badgeLayoutGroup.childControlWidth = true;
                badgeLayoutGroup.childControlHeight = true;
                badgeLayoutGroup.childForceExpandWidth = false;
                badgeLayoutGroup.childForceExpandHeight = true;

                // A fixed-height pill centered in the row, created first so it renders behind the icon and percent.
                var pillObject = new GameObject("Pill", typeof(RectTransform), typeof(Image),
                    typeof(LayoutElement));
                var pillRect = (RectTransform) pillObject.transform;
                pillRect.SetParent(badgeRect, false);
                pillRect.anchorMin = new Vector2(0f, 0.5f);
                pillRect.anchorMax = new Vector2(1f, 0.5f);
                pillRect.pivot = new Vector2(0.5f, 0.5f);
                pillRect.sizeDelta = new Vector2(0f, LEADERBOARD_BADGE_HEIGHT);
                pillObject.GetComponent<LayoutElement>().ignoreLayout = true;
                var pill = pillObject.GetComponent<Image>();
                pill.sprite = LeaderboardAssets.GetRoundedRect(LEADERBOARD_BADGE_CORNER_RADIUS);
                pill.type = Image.Type.Sliced;
                pill.color = LEADERBOARD_BADGE_COLOR;
                pill.raycastTarget = false;
                pill.enabled = false;

                var iconObject = new GameObject("DifficultyIcon", typeof(RectTransform), typeof(Image),
                    typeof(LayoutElement));
                iconObject.transform.SetParent(badgeRect, false);
                var icon = iconObject.GetComponent<Image>();
                icon.preserveAspect = true;
                icon.raycastTarget = false;
                var iconLayoutElement = iconObject.GetComponent<LayoutElement>();
                iconLayoutElement.preferredWidth = LEADERBOARD_ICON_SIZE;
                iconLayoutElement.minWidth = LEADERBOARD_ICON_SIZE;
                iconLayoutElement.flexibleWidth = 0f;

                // Right-aligned, so every row's percent ends on the same edge; its width is set in
                // ApplyLeaderboardColumnWidths.
                var percent = CreateHistogramLabel(badgeRect, "Percent", TextAlignmentOptions.Right);
                percent.fontSize = LEADERBOARD_FONT_SIZE;
                var percentLayoutElement = percent.gameObject.AddComponent<LayoutElement>();
                percentLayoutElement.flexibleWidth = 0f;

                CreateRowSpacer(rowRect, LEADERBOARD_PERCENT_SCORE_SPACING - 2f * LEADERBOARD_ROW_INNER_SPACING);
                var score = CreateHistogramLabel(rowRect, "Score", TextAlignmentOptions.Right);
                score.fontSize = LEADERBOARD_FONT_SIZE;
                var scoreLayoutElement = score.gameObject.AddComponent<LayoutElement>();
                scoreLayoutElement.flexibleWidth = 0f;

                _leaderboardRowPool.Add(new LeaderboardRowHandles
                {
                    Root = rowRect,
                    Highlight = highlight,
                    HighlightGradient = highlightObject.GetComponent<HorizontalGradientEffect>(),
                    Label = label,
                    BadgePill = pill,
                    DifficultyIcon = icon,
                    Percent = percent,
                    PercentLayoutElement = percentLayoutElement,
                    Score = score,
                    ScoreLayoutElement = scoreLayoutElement,
                });
            }

            return _leaderboardRowPool[index];
        }

        /// <summary>
        /// A fixed-width invisible spacer. A HorizontalLayoutGroup's spacing is uniform, so wider
        /// gaps (e.g. between the name and the badge) are made with a spacer; note the group's own
        /// spacing still applies on both sides of it.
        /// </summary>
        private static void CreateRowSpacer(Transform parent, float width)
        {
            var spacerObject = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
            spacerObject.transform.SetParent(parent, false);
            var spacerLayoutElement = spacerObject.GetComponent<LayoutElement>();
            spacerLayoutElement.preferredWidth = width;
            spacerLayoutElement.minWidth = width;
            spacerLayoutElement.flexibleWidth = 0f;
        }

        // The player name's font, uppercase, centered and top-aligned, like the card's other
        // section headers ("PERFORMANCE", "NOTE OFFSETS").
        private TextMeshProUGUI CreateSectionHeaderLabel(Transform parent, string name, float height)
        {
            var labelObject = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI),
                typeof(LayoutElement));
            labelObject.transform.SetParent(parent, false);

            var labelRect = (RectTransform) labelObject.transform;
            labelRect.anchorMin = new Vector2(0f, 1f);
            labelRect.anchorMax = new Vector2(1f, 1f);
            labelRect.pivot = new Vector2(0.5f, 1f);

            var label = labelObject.GetComponent<TextMeshProUGUI>();
            label.font = _playerName.font;
            label.fontSharedMaterial = _playerName.fontSharedMaterial;
            label.fontSize = SECTION_HEADER_FONT_SIZE;
            label.fontStyle = FontStyles.UpperCase;
            label.color = SECTION_HEADER_COLOR;
            label.alignment = TextAlignmentOptions.Top;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.richText = true;
            label.raycastTarget = false;

            // Set both min and preferred height, like the card's other section headers; otherwise
            // the layout group uses the label's own, shorter auto-computed height.
            var headerLayoutElement = labelObject.GetComponent<LayoutElement>();
            headerLayoutElement.minHeight = height;
            headerLayoutElement.preferredHeight = height;

            return label;
        }

        private static string ColorizeHighlight(object s, Color color)
        {
            return $"<font-weight=600><color=#{ColorUtility.ToHtmlStringRGB(color)}>{s}</color></font-weight>";
        }

        private void LateUpdate()
        {
            if (!_leaderboardFocusPending || _leaderboardSectionObject == null ||
                !_leaderboardSectionObject.activeInHierarchy)
            {
                return;
            }

            _leaderboardFocusPending = false;
            if (_leaderboardOwnRow != null)
            {
                ScrollLeaderboardOwnRowIntoView();
            }

            UpdateLeaderboardTitle();
        }

        // Pins the title while the rows scroll. It starts at the section's top padding, then stops
        // LEADERBOARD_TITLE_PINNED_TOP from the top, and the viewport clips the rows right below it
        // so they scroll out of sight under the title.
        private void UpdateLeaderboardTitle()
        {
            if (_leaderboardSectionObject == null || !_leaderboardSectionObject.activeSelf)
            {
                return;
            }

            float scrolled = _leaderboardSectionRect.anchoredPosition.y;
            float top = Mathf.Max(LEADERBOARD_SECTION_PADDING_TOP - scrolled, LEADERBOARD_TITLE_PINNED_TOP);
            float bottom = top + LEADERBOARD_HEADER_HEIGHT;

            // Copy the viewport's horizontal extent, which narrows to make room for the scrollbar.
            var viewport = _statsRect.viewport;
            var titleRect = _leaderboardTitleLabel.rectTransform;
            titleRect.offsetMin = new Vector2(viewport.offsetMin.x, -bottom);
            titleRect.offsetMax = new Vector2(viewport.offsetMax.x, -top);

            SetLeaderboardClipTop(bottom);
        }

        // Clips everything in the viewport above this distance from its top.
        private void SetLeaderboardClipTop(float top)
        {
            if (_statsViewportMask == null)
            {
                _statsViewportMask = _statsRect.viewport.GetComponent<RectMask2D>();
                if (_statsViewportMask == null)
                {
                    return;
                }
            }

            // The padding is (left, bottom, right, top).
            var padding = _statsViewportMask.padding;
            if (!Mathf.Approximately(padding.w, top))
            {
                padding.w = top;
                _statsViewportMask.padding = padding;
            }
        }

        /// <summary>
        /// Scrolls the leaderboard so the card's own entry is centered in the view. Near either end
        /// of the list it stops at that end: a top rank stays at the top, a last place sits at the bottom.
        /// </summary>
        private void ScrollLeaderboardOwnRowIntoView()
        {
            // Make sure the freshly activated section has its final size before measuring it.
            Canvas.ForceUpdateCanvases();

            float viewportHeight = _statsRect.viewport.rect.height;
            float scrollableHeight = _leaderboardSectionRect.rect.height - viewportHeight;
            if (scrollableHeight <= 0f)
            {
                return;
            }

            // The bounds include the highlight box, which extends evenly past the row.
            var rowBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                _leaderboardSectionRect, _leaderboardOwnRow);
            float rowCenterFromTop = _leaderboardSectionRect.rect.yMax - rowBounds.center.y;

            // The section is anchored to the top, so its position is how far it has scrolled down.
            // Rows scroll under the pinned title, so the visible area starts below it.
            float pinnedTitleHeight = LEADERBOARD_TITLE_PINNED_TOP + LEADERBOARD_HEADER_HEIGHT;
            float targetOffset = Mathf.Clamp(rowCenterFromTop - (viewportHeight + pinnedTitleHeight) / 2f,
                0f, scrollableHeight);
            _statsRect.StopMovement();
            _leaderboardSectionRect.anchoredPosition = new Vector2(_leaderboardSectionRect.anchoredPosition.x, targetOffset);
        }

        private sealed class LeaderboardRowHandles
        {
            public RectTransform Root;
            public Image Highlight;
            public HorizontalGradientEffect HighlightGradient;
            public TextMeshProUGUI Label;
            public Image BadgePill;
            public Image DifficultyIcon;
            public TextMeshProUGUI Percent;
            public LayoutElement PercentLayoutElement;
            public TextMeshProUGUI Score;
            public LayoutElement ScoreLayoutElement;
        }
    }

    /// <summary>
    /// Sprites the leaderboard generates or loads. They live outside the generic <see cref="ScoreCard{T}"/>
    /// so each is created once, not once per stats type.
    /// </summary>
    internal static class LeaderboardAssets
    {
        private static readonly Dictionary<int, Sprite> _roundedRects = new();
        private static readonly Dictionary<Difficulty, Sprite> _difficultyIcons = new();

        /// <summary>
        /// A white rounded rectangle with the given corner radius, 9-sliced so it fits any size and
        /// tinted through <see cref="Image.color"/>. It's generated, so no art asset is needed.
        /// </summary>
        public static Sprite GetRoundedRect(int radius)
        {
            if (!_roundedRects.TryGetValue(radius, out var sprite) || sprite == null)
            {
                _roundedRects[radius] = sprite = CreateRoundedRect(radius);
            }

            return sprite;
        }

        public static Sprite GetDifficultyIcon(Difficulty difficulty)
        {
            if (!_difficultyIcons.TryGetValue(difficulty, out var sprite))
            {
                _difficultyIcons[difficulty] = sprite =
                    Addressables.LoadAssetAsync<Sprite>($"DifficultyIcons[{difficulty}]").WaitForCompletion();
            }

            return sprite;
        }

        private static Sprite CreateRoundedRect(int radius)
        {
            int size = radius * 2 + 2;

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Distance from this pixel to the nearest point of the inner (non-rounded)
                    // rectangle; anything farther than the radius is outside the rounded corner.
                    var pixelCenter = new Vector2(x + 0.5f, y + 0.5f);
                    var nearest = new Vector2(Mathf.Clamp(pixelCenter.x, radius, size - radius),
                        Mathf.Clamp(pixelCenter.y, radius, size - radius));
                    float alpha = Mathf.Clamp01(radius - Vector2.Distance(pixelCenter, nearest) + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte) Mathf.RoundToInt(alpha * 255f));
                }
            }

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = $"LeaderboardRoundedRect{radius}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            texture.SetPixels32(pixels);
            texture.Apply();

            var sprite = Sprite.Create(texture, new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(radius, radius, radius, radius));
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }
    }
}
