using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Career;
using YARG.Core.IO;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Scores;
using Random = System.Random;

namespace YARG.Menu.Career
{
    public class CareerBandPanel : MonoBehaviour
    {
        private static readonly Color GOLD_COLOR = new(1f, 0.82f, 0.16f);
        private static readonly Color DIM_COLOR = new(0.62f, 0.78f, 0.9f);
        private static readonly Color TILE_COLOR = new(0.02f, 0.04f, 0.08f, 0.85f);
        private static readonly Color BAR_COLOR = new(0f, 0f, 0f, 0.35f);
        private static readonly Color BAR_FILL_COLOR = new(0.18f, 0.85f, 1f);
        private static readonly Color BACK_ROW_COLOR = new(0.42f, 0.52f, 0.68f);

        private const int MAX_CROWD = 240;
        private const double CROWD_CURVE = 0.23;
        private const int MAX_ROWS = 8;
        private const float CROWD_HEIGHT = 330f;
        private const float MAX_FAN_HEIGHT = 258f;
        private const float FAN_ASPECT = 0.5f;
        private const float COLUMN_SPACING = 0.55f;
        private const float ROW_SPACING = 0.3f;
        private const float BACK_ROW_SCALE = 0.8f;
        private const float FAN_SINK = 0.25f;
        private const float X_JITTER = 0.12f;
        private const float MAX_TILT = 4f;
        private const float BOB_SPEED = 3f;
        private const float BOB_HEIGHT = 0.045f;

        private GameObject _textColumn;
        private Sprite[] _fanSprites;

        private Button _tile;
        private TextMeshProUGUI _name;
        private RawImage _logo;
        private (Guid, DateTime) _logoKey;
        private TextMeshProUGUI _subtitle;
        private TextMeshProUGUI _members;
        private TextMeshProUGUI _rank;
        private RectTransform _rankFill;
        private TextMeshProUGUI _nextRank;
        private TextMeshProUGUI _stars;
        private TextMeshProUGUI _fanCount;

        private RectTransform _crowd;
        private readonly List<(RectTransform Rect, Vector2 Position)> _fans = new();
        private float _crowdWidth;
        private int _crowdSize;
        private int _crowdSeed;

        public static CareerBandPanel Create(TextMeshProUGUI title, TextMeshProUGUI body, Sprite[] fanSprites)
        {
            var panel = new GameObject("Band Panel", typeof(RectTransform)).AddComponent<CareerBandPanel>();
            panel.Build(title, body, fanSprites);
            return panel;
        }

        private void Build(TextMeshProUGUI title, TextMeshProUGUI body, Sprite[] fanSprites)
        {
            _textColumn = title.transform.parent.gameObject;
            _fanSprites = fanSprites;

            var rect = (RectTransform) transform;
            rect.SetParent(_textColumn.transform.parent.parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = Vector2.zero;

            var layout = gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(40, 40, 40, 0);
            layout.spacing = 8f;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;

            _crowd = new GameObject("Crowd", typeof(RectTransform), typeof(LayoutElement), typeof(RectMask2D))
                .GetComponent<RectTransform>();
            _crowd.SetParent(rect, false);
            _crowd.gameObject.AddComponent<Canvas>();
            _crowd.GetComponent<LayoutElement>().ignoreLayout = true;
            _crowd.anchorMin = Vector2.zero;
            _crowd.anchorMax = Vector2.right;
            _crowd.pivot = new Vector2(0.5f, 0f);
            _crowd.sizeDelta = new Vector2(0f, CROWD_HEIGHT);

            var tile = CreateBox("Tile", rect, TILE_COLOR, 220f, 220f);
            tile.GetComponent<Image>().raycastTarget = true;
            _tile = tile.gameObject.AddComponent<Button>();
            _name = CreateText(title, tile, Color.white, 60f);
            _name.rectTransform.anchorMin = Vector2.zero;
            _name.rectTransform.anchorMax = Vector2.one;
            _name.rectTransform.offsetMin = new Vector2(15f, 15f);
            _name.rectTransform.offsetMax = new Vector2(-15f, -15f);
            _name.enableAutoSizing = true;
            _name.fontSizeMin = 18f;
            _name.fontSizeMax = 60f;

            _logo = new GameObject("Logo", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter))
                .GetComponent<RawImage>();
            _logo.rectTransform.SetParent(tile, false);
            _logo.uvRect = new Rect(0f, 1f, 1f, -1f);
            _logo.GetComponent<AspectRatioFitter>().aspectMode = AspectRatioFitter.AspectMode.FitInParent;

            _subtitle = CreateText(body, rect, DIM_COLOR, 28f);
            _members = CreateText(body, rect, DIM_COLOR, 24f);
            _rank = CreateText(title, rect, GOLD_COLOR, 32f);
            _rank.characterSpacing = 12f;
            var bar = CreateBox("Rank Bar", rect, BAR_COLOR, 500f, 8f);
            _rankFill = CreateBox("Fill", bar, BAR_FILL_COLOR, 0f, 0f);
            _rankFill.anchorMin = Vector2.zero;
            _rankFill.sizeDelta = Vector2.zero;
            _nextRank = CreateText(body, rect, DIM_COLOR, 20f);
            _stars = CreateText(title, rect, Color.white, 30f);
            _fanCount = CreateText(title, rect, Color.white, 34f);
        }

        public void Show(CareerBand band, string subtitle = null)
        {
            gameObject.SetActive(band is not null);
            _textColumn.SetActive(band is null);
            if (band is null)
            {
                return;
            }

            var evaluations = CareerBands.Evaluations(band.Id);
            var fans = CareerFans.Total(evaluations.Select(evaluation => evaluation.TotalFans));
            var stars = evaluations.Sum(evaluation => evaluation.Tiers.Sum(tier => tier.StarSum));
            var members = CareerBands.MemberNames(band.Id);
            var (nextRank, fansNeeded) = CareerFans.NextRank(fans);

            _tile.onClick.RemoveAllListeners();
            _tile.onClick.AddListener(() => CareerBands.ChooseLogo(band.Id, () => Show(band, subtitle)));
            _name.text = band.Name;
            _subtitle.text = subtitle;
            _subtitle.gameObject.SetActive(subtitle is not null);
            _members.text = Localize.KeyFormat("Menu.Career.Band.Members", Localize.List(members));
            _members.gameObject.SetActive(members.Count > 0);
            _rank.text = Localize.Key("Menu.Career.Rank", CareerFans.Rank(fans));
            _rankFill.anchorMax = new Vector2(fans / (float) (fans + fansNeeded), 1f);
            _nextRank.text = Localize.KeyFormat("Menu.Career.Band.NextRank", fansNeeded.ToString("N0"),
                Localize.Key("Menu.Career.Rank", nextRank));
            _nextRank.gameObject.SetActive(fansNeeded > 0);
            _stars.text = Localize.KeyFormat("Menu.Career.Band.Stars", stars.ToString("N0"));
            _fanCount.text = Localize.KeyFormat("Menu.Career.Band.Fans", fans.ToString("N0"));

            var crowdSize = (int) Math.Round(MAX_CROWD * Math.Pow(fans / (double) CareerFans.MAX_FANS, CROWD_CURVE));
            if (crowdSize != _crowdSize || band.Id.GetHashCode() != _crowdSeed)
            {
                _crowdSize = crowdSize;
                _crowdSeed = band.Id.GetHashCode();
                LayoutCrowd();
            }

            var logoPath = CareerBands.LogoPath(band.Id);
            var logoKey = (band.Id, File.GetLastWriteTimeUtc(logoPath));
            if (logoKey != _logoKey)
            {
                _logoKey = logoKey;
                Destroy(_logo.texture);
                using var image = File.Exists(logoPath) ? YARGImage.Load(logoPath) : null;
                _logo.texture = image?.LoadTexture(false);
                if (_logo.texture != null)
                {
                    _logo.GetComponent<AspectRatioFitter>().aspectRatio =
                        _logo.texture.width / (float) _logo.texture.height;
                }
            }

            _logo.gameObject.SetActive(_logo.texture != null);
            _name.gameObject.SetActive(_logo.texture == null);
        }

        private void Update()
        {
            if (_crowd.rect.width != _crowdWidth)
            {
                LayoutCrowd();
            }

            for (var i = 0; i < _fans.Count; i++)
            {
                var (rect, position) = _fans[i];
                var bob = Mathf.Abs(Mathf.Sin(Time.unscaledTime * BOB_SPEED + i));
                rect.anchoredPosition = position + Vector2.up * (bob * BOB_HEIGHT * rect.sizeDelta.y);
            }
        }

        private void LayoutCrowd()
        {
            _crowd.DestroyChildren();
            _fans.Clear();
            _crowdWidth = _crowd.rect.width;

            var rows = 0;
            var perRow = 0;
            var height = 0f;
            while (rows < MAX_ROWS && rows * perRow < _crowdSize)
            {
                rows++;
                height = Mathf.Min(MAX_FAN_HEIGHT, CROWD_HEIGHT / (1f + ROW_SPACING * (rows - 1)));
                perRow = (int) (_crowdWidth / (height * FAN_ASPECT * COLUMN_SPACING)) - 1;
            }

            var random = new Random(_crowdSeed);
            float Jitter() => (float) random.NextDouble() * 2f - 1f;

            for (var i = 0; i < Mathf.Min(_crowdSize, rows * perRow); i++)
            {
                var row = i / perRow;
                var slot = i % perRow;
                var column = (slot + 1) / 2 * (slot % 2 == 0 ? -1f : 1f) + row % 2 * 0.5f;
                var depth = rows > 1 ? row / (rows - 1f) : 0f;
                var size = height * Mathf.Lerp(1f, BACK_ROW_SCALE, depth);

                var fan = new GameObject("Fan", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                fan.rectTransform.SetParent(_crowd, false);
                fan.rectTransform.SetAsFirstSibling();
                fan.sprite = _fanSprites[random.Next(_fanSprites.Length)];
                fan.useSpriteMesh = true;
                fan.raycastTarget = false;
                fan.color = Color.Lerp(Color.white, BACK_ROW_COLOR, depth);

                var rect = fan.rectTransform;
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0f);
                rect.sizeDelta = new Vector2(size * FAN_ASPECT, size);
                rect.localScale = new Vector3(random.Next(2) == 0 ? 1f : -1f, 1f, 1f);
                rect.localRotation = Quaternion.Euler(0f, 0f, Jitter() * MAX_TILT);
                var x = (column * COLUMN_SPACING + Jitter() * X_JITTER) * height * FAN_ASPECT;
                _fans.Add((rect, new Vector2(x, row * ROW_SPACING * height - size * FAN_SINK)));
            }
        }

        private static RectTransform CreateBox(string name, Transform parent, Color color, float width, float height)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(LayoutElement))
                .GetComponent<Image>();
            image.rectTransform.SetParent(parent, false);
            image.color = color;
            image.raycastTarget = false;
            var layout = image.GetComponent<LayoutElement>();
            layout.preferredWidth = width;
            layout.preferredHeight = height;
            return image.rectTransform;
        }

        private static TextMeshProUGUI CreateText(TextMeshProUGUI template, Transform parent, Color color,
            float fontSize)
        {
            var text = Instantiate(template, parent);
            text.GetComponent<LayoutElement>().preferredHeight = -1f;
            text.alignment = TextAlignmentOptions.Center;
            text.color = color;
            text.fontSize = fontSize;
            return text;
        }
    }
}