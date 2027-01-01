using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Game;
using YARG.Scores;
using YARG.Settings;

namespace YARG.Menu.MusicLibrary
{
    internal sealed class SongScoreRotation
    {
        private const float SCORE_DISPLAY_TIME = 3f;
        private const float SCORE_ROLL_TIME = 0.35f;

        private readonly InstrumentDifficultyView _instrumentView;
        private readonly StarView _starView;
        private readonly TextMeshProUGUI _scoreText;
        private readonly RectTransform[] _scoreDisplayTransforms;
        private readonly ScoreRollOverlay _overlay;
        private IReadOnlyList<InstrumentScoreSlot> _records;
        private int? _displayedIndex;

        public SongScoreRotation(
            RectTransform instrumentContainer,
            InstrumentDifficultyView instrumentView,
            StarView starView,
            TextMeshProUGUI scoreText,
            RectTransform rollingInstrument,
            RectTransform rollingStars,
            RectTransform rollingScore)
        {
            _instrumentView = instrumentView;
            _starView = starView;
            _scoreText = scoreText;
            var stars = (RectTransform) starView.transform;
            var score = scoreText.rectTransform;
            _scoreDisplayTransforms = new[] { instrumentContainer, stars, score };
            _overlay = new ScoreRollOverlay(
                instrument: new RollColumn(source: instrumentContainer, overlay: rollingInstrument),
                stars: new RollColumn(source: stars, overlay: rollingStars),
                score: new RollColumn(source: score, overlay: rollingScore));
        }

        public void Show(IReadOnlyList<InstrumentScoreSlot> records)
        {
            _records = records;
            if (_records is { Count: > 0 })
            {
                UpdateScoreRotation();
            }
        }

        public void Tick()
        {
            if (_records is { Count: > 1 })
            {
                UpdateScoreRotation();
            }
        }

        private void UpdateScoreRotation()
        {
            var count = _records.Count;
            var duration = (double) (SCORE_DISPLAY_TIME + SCORE_ROLL_TIME);
            var elapsed = Time.unscaledTimeAsDouble % (duration * count);
            var index = (int) (elapsed / duration);
            var phase = (float) (elapsed % duration);
            if (_displayedIndex != index)
            {
                _displayedIndex = index;
                ApplyScoreRecord(
                    slot: _records[index],
                    instrumentView: _instrumentView,
                    starView: _starView,
                    scoreText: _scoreText);
            }

            if (count == 1 || phase < SCORE_DISPLAY_TIME)
            {
                SetScoreDisplayRoll(scale: 1f, pivot: 0.5f);
                _overlay.Hide();
                return;
            }

            var progress = Mathf.SmoothStep(
                from: 0f,
                to: 1f,
                t: (phase - SCORE_DISPLAY_TIME) / SCORE_ROLL_TIME);
            var nextIndex = (index + 1) % count;
            _overlay.Show(slot: _records[nextIndex], index: nextIndex);
            _overlay.SetProgress(progress);
            SetScoreDisplayRoll(scale: 1f - progress, pivot: 1f);
        }

        private static void ApplyScoreRecord(
            InstrumentScoreSlot slot,
            InstrumentDifficultyView instrumentView,
            StarView starView,
            TextMeshProUGUI scoreText)
        {
            var record = slot.Record;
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

            var scoreColor = record?.IsFc == true ? "#ffd029" : "#ffffff";
            scoreText.text = record == null
                ? "—"
                : $"<mspace=.5em><color={scoreColor}>{record.Score:N0}</color></mspace>";
        }

        private void SetScoreDisplayRoll(float scale, float pivot)
        {
            foreach (var rect in _scoreDisplayTransforms)
            {
                if (rect.pivot.y != pivot)
                {
                    rect.pivot = new Vector2(rect.pivot.x, pivot);
                    LayoutRebuilder.MarkLayoutForRebuild((RectTransform) rect.parent);
                }

                if (rect.localScale.y != scale)
                {
                    var currentScale = rect.localScale;
                    currentScale.y = scale;
                    rect.localScale = currentScale;
                }
            }
        }

        public void Clear()
        {
            _records = null;
            _displayedIndex = null;
            SetScoreDisplayRoll(scale: 1f, pivot: 0.5f);
            _overlay.Hide();
        }

        private sealed class ScoreRollOverlay
        {
            private readonly RollColumn[] _columns;
            private readonly RectTransform _instrumentOverlay;
            private readonly InstrumentDifficultyView _instrumentView;
            private readonly StarView _starView;
            private readonly TextMeshProUGUI _scoreText;
            private int? _index;

            public ScoreRollOverlay(RollColumn instrument, RollColumn stars, RollColumn score)
            {
                _columns = new[] { instrument, stars, score };
                _instrumentOverlay = instrument.Overlay;
                _instrumentView = _instrumentOverlay.GetComponentInChildren<InstrumentDifficultyView>(true);
                _starView = stars.Overlay.GetComponent<StarView>();
                _scoreText = score.Overlay.GetComponent<TextMeshProUGUI>();
            }

            public void Show(InstrumentScoreSlot slot, int index)
            {
                if (_index == index)
                {
                    return;
                }

                _index = index;
                _instrumentOverlay.gameObject.SetActive(true);
                ApplyScoreRecord(
                    slot: slot,
                    instrumentView: _instrumentView,
                    starView: _starView,
                    scoreText: _scoreText);
            }

            public void SetProgress(float progress)
            {
                foreach (var column in _columns)
                {
                    column.SetProgress(progress);
                }
            }

            public void Hide()
            {
                _index = null;
                foreach (var column in _columns)
                {
                    column.Overlay.gameObject.SetActive(false);
                }
            }
        }

        private readonly struct RollColumn
        {
            private readonly RectTransform _source;

            public RectTransform Overlay { get; }

            public RollColumn(RectTransform source, RectTransform overlay)
            {
                _source = source;
                Overlay = overlay;
            }

            public void SetProgress(float progress)
            {
                Overlay.anchorMin = _source.anchorMin;
                Overlay.anchorMax = _source.anchorMax;
                Overlay.pivot = new Vector2(x: _source.pivot.x, y: 0f);
                Overlay.sizeDelta = _source.sizeDelta;
                var bottomOffset = _source.rect.height * _source.pivot.y;
                Overlay.localPosition = _source.localPosition + Vector3.down * bottomOffset;
                Overlay.localScale = new Vector3(
                    x: _source.localScale.x,
                    y: progress,
                    z: _source.localScale.z);
            }
        }
    }
}
