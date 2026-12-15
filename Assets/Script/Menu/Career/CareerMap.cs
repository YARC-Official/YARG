using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Career;
using YARG.Helpers.Extensions;
using YARG.Localization;

namespace YARG.Menu.Career
{
    public class CareerMap : MonoBehaviour
    {
        private static readonly Color RING_COLOR = new(0.18f, 0.85f, 1f);
        private static readonly Color ROUTE_COLOR = RING_COLOR.WithAlpha(0.55f);
        private static readonly Color ROUTE_LOCKED_COLOR = new(1f, 1f, 1f, 0.12f);
        private static readonly Color RING_LOCKED_COLOR = new(1f, 1f, 1f, 0.22f);
        private static readonly Color FILL_COLOR = new(0.02f, 0.09f, 0.18f);
        private static readonly Color FILL_DONE_COLOR = new(0.08f, 0.46f, 0.72f);
        private static readonly Color FILL_LOCKED_COLOR = new(0.05f, 0.07f, 0.1f);

        private const float BONUS_SCALE = 0.62f;
        private const float SELECTED_SCALE = 1.28f;
        private const int FULL_WIDTH_COLUMNS = 5;
        private const float PULSE_SECONDS = 1.2f;
        private const int PULSE_COUNT = 3;

        private TextMeshProUGUI _template;
        private Sprite _circle;
        private Action<int> _onPick;

        private IReadOnlyList<CareerTier> _tiers;
        private List<CareerEvaluation.TierResult> _results;
        private int _selected;
        private Vector2 _size;

        private readonly List<Image> _pulses = new();
        private int[] _pulsing = Array.Empty<int>();
        private float _pulseStart;

        public void Initialize(TextMeshProUGUI template, Sprite circle, Action<int> onPick)
        {
            _template = template;
            _circle = circle;
            _onPick = onPick;
        }

        public void ShowTour(IReadOnlyList<CareerTier> tiers, List<CareerEvaluation.TierResult> results, int selected)
        {
            _tiers = tiers;
            _results = results;
            _selected = selected;
            Rebuild();
        }

        public void Pulse(IEnumerable<int> tiers)
        {
            _pulsing = tiers.ToArray();
            _pulseStart = Time.unscaledTime;
            Rebuild();
        }

        private void Update()
        {
            if (((RectTransform) transform).rect.size != _size)
            {
                Rebuild();
            }

            var elapsed = (Time.unscaledTime - _pulseStart) / PULSE_SECONDS;
            var phase = elapsed < PULSE_COUNT ? Mathf.Repeat(elapsed, 1f) : 1f;
            foreach (var pulse in _pulses)
            {
                pulse.transform.localScale = Vector3.one * (1f + phase);
                pulse.color = RING_COLOR.WithAlpha(1f - phase);
            }
        }


        private void Rebuild()
        {
            transform.DestroyChildren();
            _pulses.Clear();
            _size = ((RectTransform) transform).rect.size;

            //The map is divided into columns, going left to right. Shows (called tiers in code)
            //that unlock at the same time share a column. So we group the columns here.
            var columns = Enumerable.Range(0, _tiers.Count)
                .GroupBy(i => (_tiers[i].UnlockType, _tiers[i].UnlockCriteria))
                .Select(column => column.ToArray())
                .ToArray();


            var margin = _size.x * 0.075f;
            var distanceBetweenColumns = (_size.x - 2f * margin) / Mathf.Max(columns.Length - 1, FULL_WIDTH_COLUMNS - 1);
            var mapCircleDiameter = Mathf.Min(_size.y * 0.165f, distanceBetweenColumns * 1.5f);

            var centers = CalculateCircleLocations(columns, margin, distanceBetweenColumns);

            DrawLinesBetweenShows(columns, centers, mapCircleDiameter);

            DrawShowCirclesOnMap(centers, mapCircleDiameter);

            WriteBottomOfMapText();
        }

        private Vector2[] CalculateCircleLocations(int[][] columns, float margin, float distanceBetweenColumns)
        {
            var centers = new Vector2[_tiers.Count];
            for (var columnIndex = 0; columnIndex < columns.Length; columnIndex++)
            {
                var shows = columns[columnIndex];
                for (var k = 0; k < shows.Length; k++)
                {
                    var y = shows.Length > 1 ? Mathf.Lerp(0.165f, 0.445f, k / (shows.Length - 1f))
                        : columnIndex % 2 == 0 ? 0.4f : 0.21f;
                    centers[shows[k]] = new Vector2(margin + columnIndex * distanceBetweenColumns, -y * _size.y);
                }
            }
            return centers;
        }


        private void DrawLinesBetweenShows(int[][] columns, Vector2[] centers, float mapCircleDiameter)
        {
            for (var column = 1; column < columns.Length; column++)
            {
                foreach (var previous in columns[column - 1])
                {
                    foreach (var next in columns[column])
                    {
                        var delta = centers[next] - centers[previous];
                        var color = _results[next].Unlocked ? ROUTE_COLOR : ROUTE_LOCKED_COLOR;
                        var line = CreateImage(transform, null, color, (centers[previous] + centers[next]) / 2f,
                            new Vector2(delta.magnitude, Mathf.Max(2f, mapCircleDiameter * 0.07f)));
                        line.rectTransform.localRotation =
                            Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
                    }
                }
            }
        }


        private void DrawShowCirclesOnMap(Vector2[] centers, float mapCircleDiameter)
        {
            var number = 0;
            for (var i = 0; i < _tiers.Count; i++)
            {
                var index = i;
                var unlocked = _results[i].Unlocked;
                var size = mapCircleDiameter * (_tiers[i].IsBonus ? BONUS_SCALE : 1f) * (i == _selected ? SELECTED_SCALE : 1f);
                if (i == _selected)
                {
                    CreateImage(transform, _circle, Color.white, centers[i], Vector2.one * size * 1.32f);
                }

                if (_pulsing.Contains(i))
                {
                    _pulses.Add(CreateImage(transform, _circle, Color.clear, centers[i], Vector2.one * size));
                    _pulses[^1].raycastTarget = false;
                }

                var ring = CreateImage(transform, _circle, unlocked ? RING_COLOR : RING_LOCKED_COLOR, centers[i],
                    Vector2.one * size);
                ring.gameObject.AddComponent<Button>().onClick.AddListener(() => _onPick(index));

                var middle = new Vector2(size / 2f, -size / 2f);
                var fill = !unlocked ? FILL_LOCKED_COLOR : _results[i].Completed ? FILL_DONE_COLOR : FILL_COLOR;
                CreateImage(ring.transform, _circle, fill, middle, Vector2.one * size * 0.8f);

                var label = CreateText(ring.transform, middle, Vector2.one * size, size * 0.42f);
                label.alignment = TextAlignmentOptions.Center;
                label.color = unlocked ? Color.white : RING_LOCKED_COLOR;
                label.text = _tiers[i].IsBonus ? "+" : (++number).ToString();
            }
        }


        private void WriteBottomOfMapText()
        {
            if (_selected >= 0)
            {
                var view = new TierViewType(_tiers[_selected], _results[_selected]);
                var text = CreateText(transform, new Vector2(_size.x / 2f, -_size.y * 0.795f),
                    new Vector2(_size.x * 0.95f, _size.y * 0.39f), _size.y * 0.042f);
                text.fontStyle = FontStyles.Normal;
                text.paragraphSpacing = 20f;
                text.overflowMode = TextOverflowModes.Ellipsis;
                var theme = _tiers[_selected].Theme?.DescribeRules();
                var themeLine = string.IsNullOrEmpty(theme)
                    ? null
                    : "\n" + Localize.KeyFormat("Menu.Career.Theme.Line", theme);
                text.text = ZString.Format("<size=150%>{0}</size>\n{1}{2}\n{3}", view.GetPrimaryText(false),
                    view.GetSecondaryText(false), themeLine, _tiers[_selected].CustomUnlockText);
            }
        }


        private static Image CreateImage(Transform parent, Sprite sprite, Color color, Vector2 position, Vector2 size)
        {
            var image = new GameObject("Image", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.rectTransform.SetParent(parent, false);
            Place(image.rectTransform, position, size);
            image.sprite = sprite;
            image.color = color;
            return image;
        }

        private TextMeshProUGUI CreateText(Transform parent, Vector2 position, Vector2 size, float fontSize)
        {
            var text = Instantiate(_template, parent);
            Place(text.rectTransform, position, size);
            text.fontSize = fontSize;
            return text;
        }

        private static void Place(RectTransform rect, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }
    }
}