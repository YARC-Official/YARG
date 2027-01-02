using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu
{
    internal sealed class OffsetHistogram
    {
        private const int BIN_COUNT = 35;
        private const float BOUND_MS = 70f;
        private const float GRAPH_HEIGHT = 132f;
        private const float LABEL_HEIGHT = 22f;
        private const float LABEL_FONT_SIZE = 20f;

        private readonly RectTransform _root;
        private readonly RectTransform _axis;
        private readonly RectTransform _barContainer;
        private readonly bool _snapToPixels;
        private readonly List<Image> _bars = new(BIN_COUNT);
        private readonly int[] _bins = new int[BIN_COUNT];

        public GameObject Root => _root.gameObject;

        public OffsetHistogram(TextMeshProUGUI labelStyle, RectOffset padding = null,
            bool snapToPixels = true, float labelSize = LABEL_FONT_SIZE)
        {
            padding ??= new RectOffset(54, 54, 0, 0);
            _snapToPixels = snapToPixels;
            _root = new GameObject("Offset Histogram", typeof(RectTransform)).GetComponent<RectTransform>();
            var layout = Root.AddComponent<LayoutElement>();
            layout.preferredHeight = GRAPH_HEIGHT + LABEL_HEIGHT + padding.vertical;
            layout.minHeight = layout.preferredHeight;

            var content = CreateRect(_root, "Content");
            content.offsetMin = new Vector2(padding.left, padding.bottom);
            content.offsetMax = new Vector2(-padding.right, -padding.top);

            var graph = CreateRect(content, "Graph");
            graph.anchorMax = Vector2.right;
            graph.pivot = new Vector2(0.5f, 0f);
            graph.anchoredPosition = new Vector2(0f, LABEL_HEIGHT - 2f);
            graph.sizeDelta = new Vector2(0f, GRAPH_HEIGHT);

            const float halfThickness = 1.5f;
            _axis = CreateImage(graph, "XAxis", 0.25f).rectTransform;
            _axis.anchorMax = Vector2.right;
            _axis.sizeDelta = new Vector2(0f, 2f * halfThickness);

            var zero = CreateImage(graph, "Zero", 0.35f).rectTransform;
            zero.anchorMin = new Vector2(0.5f, 0f);
            zero.anchorMax = new Vector2(0.5f, 1f);
            zero.offsetMin = new Vector2(-halfThickness, halfThickness);
            zero.offsetMax = new Vector2(halfThickness, halfThickness);

            _barContainer = CreateRect(graph, "Bars");
            CreateLabel(content, labelStyle, TextAlignmentOptions.Left, labelSize, $"-{BOUND_MS} ms");
            CreateLabel(content, labelStyle, TextAlignmentOptions.Center, labelSize, "0");
            CreateLabel(content, labelStyle, TextAlignmentOptions.Right, labelSize, $"+{BOUND_MS} ms");
        }

        public void Show(Transform parent, int index, IReadOnlyList<double> samples, Color color,
            double calibration = 0)
        {
            _root.SetParent(parent, false);
            _root.SetSiblingIndex(index);
            SetActive(true);

            int maxCount = FillBins(samples, calibration);
            PopulateBars(maxCount, color);
        }

        public void SetActive(bool active) => Root.SetActive(active);

        private int FillBins(IReadOnlyList<double> samples, double calibration)
        {
            Array.Clear(_bins, 0, _bins.Length);
            int maxCount = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                float offsetMs = (float) ((samples[i] - calibration) * 1000d);
                float normalized = Mathf.InverseLerp(-BOUND_MS, BOUND_MS, offsetMs);
                int index = Mathf.Clamp(Mathf.FloorToInt(normalized * BIN_COUNT), 0, BIN_COUNT - 1);
                maxCount = Mathf.Max(maxCount, ++_bins[index]);
            }

            return maxCount;
        }

        private void PopulateBars(int maxCount, Color color)
        {
            const float barMaxHeight = GRAPH_HEIGHT - 2f;
            var barColor = color;
            barColor.a = 0.85f;
            int barPoolIndex = 0;

            if (_snapToPixels)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(_root);
            }

            float scaleFactor = GetCanvasScaleFactor(_barContainer);
            _axis.anchoredPosition = new Vector2(0f, -1f / scaleFactor);
            float graphWidthUnits = _barContainer.rect.width;
            bool canUsePixelSnapping = _snapToPixels && graphWidthUnits > 0.01f;
            float graphWidthPixels = canUsePixelSnapping ? Mathf.Max(1f, graphWidthUnits * scaleFactor) : 0f;
            float barBaseYPixels = Mathf.Round(scaleFactor);
            float halfGapUnits = 0.5f / scaleFactor;

            for (int i = 0; i < BIN_COUNT; i++)
            {
                int count = _bins[i];
                if (count <= 0)
                {
                    continue;
                }

                float normalizedHeight = (float) count / maxCount;
                var image = GetOrCreateBar(barPoolIndex);
                var barRect = image.rectTransform;

                if (canUsePixelSnapping)
                {
                    float barHeightPixels = Mathf.Max(1f, Mathf.Round(normalizedHeight * barMaxHeight * scaleFactor));
                    float barLeftPixels = Mathf.Round(i * graphWidthPixels / BIN_COUNT);
                    float barRightPixels = Mathf.Round((i + 1f) * graphWidthPixels / BIN_COUNT) - 1f;

                    if (barRightPixels <= barLeftPixels)
                    {
                        barRightPixels = Mathf.Min(graphWidthPixels, barLeftPixels + 1f);
                    }

                    if (barRightPixels <= barLeftPixels)
                    {
                        continue;
                    }

                    barRect.anchorMin = Vector2.zero;
                    barRect.anchorMax = Vector2.zero;
                    barRect.pivot = Vector2.zero;
                    barRect.anchoredPosition = new Vector2(barLeftPixels / scaleFactor, barBaseYPixels / scaleFactor);
                    barRect.sizeDelta = new Vector2((barRightPixels - barLeftPixels) / scaleFactor,
                        barHeightPixels / scaleFactor);
                }
                else
                {
                    float height = Mathf.Max(1f, normalizedHeight * barMaxHeight);
                    barRect.anchorMin = new Vector2(i / (float) BIN_COUNT, 0f);
                    barRect.anchorMax = new Vector2((i + 1f) / BIN_COUNT, 0f);
                    barRect.offsetMin = new Vector2(halfGapUnits, 1f);
                    barRect.offsetMax = new Vector2(-halfGapUnits, 1f + height);
                }

                barPoolIndex++;
                image.color = barColor;
                barRect.gameObject.SetActive(true);
            }

            for (int i = barPoolIndex; i < _bars.Count; i++)
            {
                _bars[i].gameObject.SetActive(false);
            }
        }

        private Image GetOrCreateBar(int index)
        {
            if (index == _bars.Count)
            {
                _bars.Add(CreateImage(_barContainer, $"Bar {index}", 1f));
            }

            return _bars[index];
        }

        private static float GetCanvasScaleFactor(Component component)
        {
            var canvas = component.GetComponentInParent<Canvas>();
            return canvas != null ? Mathf.Max(0.0001f, canvas.scaleFactor) : 1f;
        }

        private static RectTransform CreateRect(Transform parent, string name)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return rect;
        }

        private static Image CreateImage(Transform parent, string name, float alpha)
        {
            var image = CreateRect(parent, name).gameObject.AddComponent<Image>();
            image.color = new Color(1f, 1f, 1f, alpha);
            image.raycastTarget = false;
            return image;
        }

        private static void CreateLabel(Transform parent, TextMeshProUGUI style, TextAlignmentOptions alignment,
            float labelSize, string text)
        {
            var rect = CreateRect(parent, $"Axis {alignment}");
            rect.anchorMax = Vector2.right;
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, -3f);
            rect.sizeDelta = new Vector2(0f, LABEL_HEIGHT);

            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = style.font;
            label.fontSharedMaterial = style.fontSharedMaterial;
            label.color = style.color;
            label.fontSize = labelSize;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.alignment = alignment;
            label.raycastTarget = false;
            label.text = text;
        }
    }
}
