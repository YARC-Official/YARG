using System;
using TMPro;
using UnityEngine;
using YARG.Gameplay.HUD;
using YARG.Gameplay.Visuals;
using YARG.Helpers.Extensions;

namespace YARG.Gameplay.Player
{
    public class NoteOffsetDisplay : MonoBehaviour
    {
        private const int   WINDOW                   = 31;
        private const float FONT_SIZE_TO_WIDTH_RATIO = 0.05f;

        private HighwayCameraRendering _highwayRenderer;
        private int _highwayIndex;

        private Canvas          _canvas;
        private RectTransform   _canvasRect;
        private RectTransform   _rect;
        private TextMeshProUGUI _label;

        private readonly double[] _offsets = new double[WINDOW];
        private readonly double[] _sorted  = new double[WINDOW];
        private int _count;

        public void Init(TrackView trackView, int highwayIndex)
        {
            _highwayIndex = highwayIndex;
            _highwayRenderer = trackView.HighwayRenderer;
            _canvas = trackView.GetComponentInParent<Canvas>();
            _canvasRect = (RectTransform) _canvas.transform;

            var go = new GameObject("NoteOffsetLabel", typeof(RectTransform));
            _rect = (RectTransform) go.transform;
            _rect.SetParent(_canvasRect, false);
            _rect.pivot = new Vector2(0.5f, 0.5f);

            _label = go.AddComponent<TextMeshProUGUI>();
            _label.alignment = TextAlignmentOptions.Center;
            _label.fontStyle = FontStyles.Bold;
            _label.enableWordWrapping = false;
            _label.outlineWidth = 0.2f;
            _label.outlineColor = Color.black;
            _label.raycastTarget = false;
        }

        public void Show(double offset)
        {
            _offsets[_count++ % WINDOW] = offset;
            int size = Mathf.Min(_count, WINDOW);
            Array.Copy(_offsets, _sorted, size);
            Array.Sort(_sorted, 0, size);
            double median = (_sorted[(size - 1) / 2] + _sorted[size / 2]) / 2;

            var bounds = _highwayRenderer.GetTrackBoundsScreenSpace(_highwayIndex);
            if (bounds == null)
            {
                return;
            }

            Rect vp = bounds.Value;

            float screenFontSize = vp.width * FONT_SIZE_TO_WIDTH_RATIO;
            float screenBoxHeight = screenFontSize * 2f;
            float scaleFactor = _canvas.scaleFactor;

            _label.fontSize = screenFontSize / scaleFactor;
            _rect.sizeDelta = new Vector2(vp.width / scaleFactor, screenBoxHeight / scaleFactor);

            var centerScreen = new Vector2(vp.x + vp.width / 2f, vp.y + screenBoxHeight / 2f);

            var local = _canvasRect.ScreenPointToLocalPoint(centerScreen);
            if (local != null)
            {
                _rect.anchoredPosition = local.Value;
            }

            _label.text = $"{offset * 1000:+0;-0;0} ms  |  {median * 1000:+0;-0;0} ms";
        }

        public void Clear()
        {
            _count = 0;
            if (_label != null)
            {
                _label.text = string.Empty;
            }
        }

        private void OnDestroy()
        {
            if (_rect != null)
            {
                Destroy(_rect.gameObject);
            }
        }
    }
}
