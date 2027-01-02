using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using YARG.Gameplay.HUD;
using YARG.Gameplay.Visuals;
using YARG.Helpers.Extensions;

namespace YARG.Gameplay.Player
{
    public enum NoteOffsetMode
    {
        Off,
        OverallMedian,
        RollingMedian,
        OverallAverage,
        RollingAverage
    }

    public class NoteOffsetDisplay : MonoBehaviour
    {
        private const int    ROLLING_WINDOW           = 31;
        private const float  HOLD_SECONDS             = 2f;
        private const float  FADE_SECONDS             = 0.5f;
        private const float FONT_SIZE_TO_WIDTH_RATIO = 0.05f;

        private HighwayCameraRendering _highwayRenderer;
        private int _highwayIndex;

        private Canvas          _canvas;
        private RectTransform   _canvasRect;
        private RectTransform   _rect;
        private TextMeshProUGUI _bar;
        private TextMeshProUGUI _left;
        private TextMeshProUGUI _right;
        private CanvasGroup     _canvasGroup;
        private Sequence        _sequence;

        private NoteOffsetMode _mode;

        private readonly List<double> _history = new();
        private readonly List<double> _sorted  = new();
        private readonly double[] _values = new double[ROLLING_WINDOW];
        private double _total;

        public void Init(TrackView trackView, int highwayIndex, NoteOffsetMode mode)
        {
            _mode = mode;
            _highwayIndex = highwayIndex;
            _highwayRenderer = trackView.HighwayRenderer;
            _canvas = trackView.GetComponentInParent<Canvas>();
            _canvasRect = (RectTransform) _canvas.transform;

            var go = new GameObject("NoteOffsetDisplay", typeof(RectTransform));
            _rect = (RectTransform) go.transform;
            _rect.SetParent(_canvasRect, false);
            _rect.pivot = new Vector2(0.5f, 0.5f);

            _canvasGroup = go.AddComponent<CanvasGroup>();
            _canvasGroup.alpha = 0f;

            _bar = AddLabel(0f, 1f, TextAlignmentOptions.Center);
            _left = AddLabel(0f, 0.48f, TextAlignmentOptions.Right);
            _right = AddLabel(0.52f, 1f, TextAlignmentOptions.Left);
            _bar.text = "|";
        }

        private TextMeshProUGUI AddLabel(float minX, float maxX, TextAlignmentOptions alignment)
        {
            var go = new GameObject("NoteOffsetText", typeof(RectTransform));
            var rect = (RectTransform) go.transform;
            rect.SetParent(_rect, false);
            rect.anchorMin = new Vector2(minX, 0f);
            rect.anchorMax = new Vector2(maxX, 1f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;

            var label = go.AddComponent<TextMeshProUGUI>();
            label.alignment = alignment;
            label.fontStyle = FontStyles.Bold;
            label.enableWordWrapping = false;
            label.outlineWidth = 0.2f;
            label.outlineColor = Color.black;
            label.raycastTarget = false;
            return label;
        }

        public void Show(double offset)
        {
            double result = AddOffset(offset);

            var bounds = _highwayRenderer.GetTrackBoundsScreenSpace(_highwayIndex);
            if (bounds == null)
            {
                return;
            }

            Rect vp = bounds.Value;

            float screenFontSize = vp.width * FONT_SIZE_TO_WIDTH_RATIO;
            float screenBoxHeight = screenFontSize * 2f;
            float scaleFactor = _canvas.scaleFactor;

            _bar.fontSize = _left.fontSize = _right.fontSize = screenFontSize / scaleFactor;
            _rect.sizeDelta = new Vector2(vp.width / scaleFactor, screenBoxHeight / scaleFactor);

            var centerScreen = new Vector2(vp.x + vp.width / 2f, vp.y + screenBoxHeight / 2f);

            var local = _canvasRect.ScreenPointToLocalPoint(centerScreen);
            if (local != null)
            {
                _rect.anchoredPosition = local.Value;
            }

            _left.text = $"{offset * 1000:+0;-0;0} ms";
            _right.text = $"{result * 1000:+0;-0;0} ms";

            _sequence?.Kill();
            _canvasGroup.alpha = 1f;
            _sequence = DOTween.Sequence()
                .AppendInterval(HOLD_SECONDS)
                .Append(_canvasGroup.DOFade(0f, FADE_SECONDS))
                .SetLink(gameObject)
                .SetUpdate(true);
        }

        public void Clear()
        {
            _history.Clear();
            _sorted.Clear();
            _total = 0;
            _sequence?.Kill();
            if (_canvasGroup != null)
            {
                _canvasGroup.alpha = 0f;
            }
        }

        private double AddOffset(double offset)
        {
            _history.Add(offset);
            _total += offset;

            return _mode switch
            {
                NoteOffsetMode.OverallMedian  => OverallMedian(offset),
                NoteOffsetMode.RollingMedian  => RollingMedian(),
                NoteOffsetMode.OverallAverage => _total / _history.Count,
                _                             => RollingAverage()
            };
        }

        private double OverallMedian(double offset)
        {
            int index = _sorted.BinarySearch(offset);
            _sorted.Insert(index < 0 ? ~index : index, offset);
            return (_sorted[(_sorted.Count - 1) / 2] + _sorted[_sorted.Count / 2]) / 2;
        }

        private double RollingMedian()
        {
            int size = Mathf.Min(_history.Count, ROLLING_WINDOW);
            _history.CopyTo(_history.Count - size, _values, 0, size);
            Array.Sort(_values, 0, size);
            return (_values[(size - 1) / 2] + _values[size / 2]) / 2;
        }

        private double RollingAverage()
        {
            int size = Mathf.Min(_history.Count, ROLLING_WINDOW);
            double sum = 0;
            for (int i = _history.Count - size; i < _history.Count; i++)
            {
                sum += _history[i];
            }
            return sum / size;
        }

        private void OnDestroy()
        {
            _sequence?.Kill();
            if (_rect != null)
            {
                Destroy(_rect.gameObject);
            }
        }
    }
}
