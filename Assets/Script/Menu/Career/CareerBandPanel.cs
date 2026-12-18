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

        private const int PANEL_PADDING = 40;
        private const float ITEM_SPACING = 8f;
        private const float TILE_SIZE = 220f;
        private const float TILE_PADDING = 15f;
        private const float RANK_BAR_WIDTH = 500f;
        private const float RANK_BAR_HEIGHT = 8f;

        private const int MAX_CROWD = 240;
        private const double CROWD_CURVE = 0.23;
        private const int MAX_ROWS = 8;
        private const float CROWD_HEIGHT = 330f;
        private const float MAX_FAN_HEIGHT = 258f;
        private const float COLUMN_SPACING = 0.55f;
        private const float ROW_SPACING = 0.3f;
        private const float BACK_ROW_SCALE = 0.8f;
        private const float FAN_SINK = 0.25f;
        private const float X_JITTER = 0.12f;
        private const float BOB_SPEED = 3f;
        private const float BOB_HEIGHT = 0.045f;
        private const float ARRIVAL_DELAY = 0.7f;
        private const float ARRIVAL_DURATION = 3f;
        private const float FAN_RISE_DURATION = 0.3f;

        private static readonly Dictionary<Guid, int> _lastShownFansByBand = new();

        private GameObject _textColumn;
        private ILookup<string, Sprite> _fanSpritesByPart;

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

        private int _fansBeforeArrival;
        private int _totalFans;
        private int _shownFans;
        private float _arrivalStartTime;

        public static CareerBandPanel Create(TextMeshProUGUI title, TextMeshProUGUI body, Sprite[] fanSprites)
        {
            var panel = new GameObject("Band Panel", typeof(RectTransform)).AddComponent<CareerBandPanel>();
            panel.Build(title, body, fanSprites);
            return panel;
        }

        private void Build(TextMeshProUGUI title, TextMeshProUGUI body, Sprite[] fanSprites)
        {
            _textColumn = title.transform.parent.gameObject;
            _fanSpritesByPart = FanHelper.GroupSpritesByPart(fanSprites);

            var rect = (RectTransform) transform;
            rect.SetParent(_textColumn.transform.parent.parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = Vector2.zero;

            var layout = gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(PANEL_PADDING, PANEL_PADDING, PANEL_PADDING, 0);
            layout.spacing = ITEM_SPACING;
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

            var tile = CreateBox("Tile", rect, TILE_COLOR, TILE_SIZE, TILE_SIZE);
            tile.GetComponent<Image>().raycastTarget = true;
            _tile = tile.gameObject.AddComponent<Button>();
            _name = CreateText(title, tile, Color.white, 60f);
            _name.rectTransform.anchorMin = Vector2.zero;
            _name.rectTransform.anchorMax = Vector2.one;
            _name.rectTransform.offsetMin = Vector2.one * TILE_PADDING;
            _name.rectTransform.offsetMax = Vector2.one * -TILE_PADDING;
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
            var bar = CreateBox("Rank Bar", rect, BAR_COLOR, RANK_BAR_WIDTH, RANK_BAR_HEIGHT);
            _rankFill = CreateBox("Fill", bar, BAR_FILL_COLOR, 0f, 0f);
            _rankFill.anchorMin = Vector2.zero;
            _rankFill.sizeDelta = Vector2.zero;
            _nextRank = CreateText(body, rect, DIM_COLOR, 20f);
            _stars = CreateText(title, rect, Color.white, 30f);
            _fanCount = CreateText(title, rect, Color.white, 34f);
        }

        public void ShowBandOrHidePanel(CareerBand band, string subtitle = null)
        {
            gameObject.SetActive(band is not null);
            _textColumn.SetActive(band is null);
            if (band is null)
            {
                return;
            }

            var evaluations = CareerBands.Evaluations(band.Id);
            var totalFans = CareerFans.Total(evaluations.Select(evaluation => evaluation.TotalFans));
            var totalStars = evaluations.Sum(evaluation => evaluation.Tiers.Sum(tier => tier.StarSum));

            ChooseLogoOnTileClick(band, subtitle);
            ShowBandNameAndMembers(band, subtitle);
            _stars.text = Localize.KeyFormat("Menu.Career.Band.Stars", totalStars.ToString("N0"));
            StartFanArrival(band.Id, totalFans);
            UpdateCrowdIfChanged(band.Id, totalFans);
            ShowLogoOrBandName(band.Id);
        }

        private void ChooseLogoOnTileClick(CareerBand band, string subtitle)
        {
            _tile.onClick.RemoveAllListeners();
            _tile.onClick.AddListener(() => CareerBands.ChooseLogo(band.Id, () => ShowBandOrHidePanel(band, subtitle)));
        }

        private void ShowBandNameAndMembers(CareerBand band, string subtitle)
        {
            var memberNames = CareerBands.MemberNames(band.Id);
            _name.text = band.Name;
            _subtitle.text = subtitle;
            _subtitle.gameObject.SetActive(subtitle is not null);
            _members.text = Localize.KeyFormat("Menu.Career.Band.Members", Localize.List(memberNames));
            _members.gameObject.SetActive(memberNames.Count > 0);
        }

        private void StartFanArrival(Guid bandId, int totalFans)
        {
            _totalFans = totalFans;
            _fansBeforeArrival = Math.Min(_lastShownFansByBand.GetValueOrDefault(bandId, totalFans), totalFans);
            _lastShownFansByBand[bandId] = totalFans;
            _arrivalStartTime = Time.unscaledTime + ARRIVAL_DELAY;
            ShowFanCountAndRank(_fansBeforeArrival);
        }

        private void ShowFanCountAndRank(int fans)
        {
            _shownFans = fans;
            _fanCount.text = Localize.KeyFormat("Menu.Career.Band.Fans", fans.ToString("N0"));
            ShowRankProgress(fans);
        }

        private void ShowRankProgress(int totalFans)
        {
            var (nextRank, fansNeeded) = CareerFans.NextRank(totalFans);
            _rank.text = Localize.Key("Menu.Career.Rank", CareerFans.Rank(totalFans));
            _rankFill.anchorMax = new Vector2(totalFans / (float) (totalFans + fansNeeded), 1f);
            _nextRank.text = Localize.KeyFormat("Menu.Career.Band.NextRank", fansNeeded.ToString("N0"),
                Localize.Key("Menu.Career.Rank", nextRank));
            _nextRank.gameObject.SetActive(fansNeeded > 0);
        }

        private void UpdateCrowdIfChanged(Guid bandId, int totalFans)
        {
            var crowdSize = CrowdSize(totalFans);
            if (crowdSize == _crowdSize && bandId.GetHashCode() == _crowdSeed)
            {
                return;
            }

            _crowdSize = crowdSize;
            _crowdSeed = bandId.GetHashCode();
            LayoutCrowd();
        }

        private static int CrowdSize(int totalFans)
        {
            return (int) Math.Round(MAX_CROWD * Math.Pow(totalFans / (double) CareerFans.MAX_FANS, CROWD_CURVE));
        }

        private void ShowLogoOrBandName(Guid bandId)
        {
            LoadLogoIfChanged(bandId);
            _logo.gameObject.SetActive(_logo.texture != null);
            _name.gameObject.SetActive(_logo.texture == null);
        }

        private void LoadLogoIfChanged(Guid bandId)
        {
            var logoPath = CareerBands.LogoPath(bandId);
            var logoKey = (bandId, File.GetLastWriteTimeUtc(logoPath));
            if (logoKey == _logoKey)
            {
                return;
            }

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

        private void Update()
        {
            if (_crowd.rect.width != _crowdWidth)
            {
                LayoutCrowd();
            }

            var arrivalElapsed = Mathf.Max(0f, Time.unscaledTime - _arrivalStartTime);
            if (_shownFans != _totalFans)
            {
                var arrivalProgress = Math.Min(1d, arrivalElapsed / ARRIVAL_DURATION);
                ShowFanCountAndRank(_fansBeforeArrival + (int) ((_totalFans - _fansBeforeArrival) * arrivalProgress));
            }

            var crowdSizeBeforeArrival = CrowdSize(_fansBeforeArrival);
            var secondsPerNewFan = ARRIVAL_DURATION / Mathf.Max(1, _fans.Count - crowdSizeBeforeArrival);
            for (var i = 0; i < _fans.Count; i++)
            {
                var (rect, position) = _fans[i];
                var bob = Mathf.Abs(Mathf.Sin(Time.unscaledTime * BOB_SPEED + i));
                var rise = i < crowdSizeBeforeArrival
                    ? 1f
                    : Mathf.Clamp01((arrivalElapsed - (i - crowdSizeBeforeArrival) * secondsPerNewFan) / FAN_RISE_DURATION);
                rect.gameObject.SetActive(rise > 0f);
                rect.anchoredPosition = position + Vector2.up * ((bob * BOB_HEIGHT + rise - 1f) * rect.sizeDelta.y);
            }
        }

        private void LayoutCrowd()
        {
            _crowd.DestroyChildren();
            _fans.Clear();
            _crowdWidth = _crowd.rect.width;

            var (rowCount, fansPerRow, frontRowFanHeight) = CalculateCrowdRows();
            var fanCount = Mathf.Min(_crowdSize, rowCount * fansPerRow);
            var random = new Random(_crowdSeed);

            for (var fanIndex = 0; fanIndex < fanCount; fanIndex++)
            {
                var row = fanIndex / fansPerRow;
                var positionInRow = fanIndex % fansPerRow;
                var rowDepth = rowCount > 1 ? row / (rowCount - 1f) : 0f;
                var fanHeight = frontRowFanHeight * Mathf.Lerp(1f, BACK_ROW_SCALE, rowDepth);

                var fan = FanHelper.CreateFan(_crowd, _fanSpritesByPart, random, rowDepth, fanHeight);
                var position = CalculateFanPosition(random, row, positionInRow, frontRowFanHeight, fanHeight);
                _fans.Add((fan, position));
            }
        }

        private (int RowCount, int FansPerRow, float FrontRowFanHeight) CalculateCrowdRows()
        {
            var rowCount = 0;
            var fansPerRow = 0;
            var frontRowFanHeight = 0f;
            while (rowCount < MAX_ROWS && rowCount * fansPerRow < _crowdSize)
            {
                rowCount++;
                frontRowFanHeight = Mathf.Min(MAX_FAN_HEIGHT, CROWD_HEIGHT / (1f + ROW_SPACING * (rowCount - 1)));
                fansPerRow = (int) (_crowdWidth / (frontRowFanHeight * FanHelper.FAN_ASPECT * COLUMN_SPACING)) - 1;
            }

            return (rowCount, fansPerRow, frontRowFanHeight);
        }

        private static Vector2 CalculateFanPosition(Random random, int row, int positionInRow, float frontRowFanHeight,
            float fanHeight)
        {
            var columnsFromCenter = (positionInRow + 1) / 2 * (positionInRow % 2 == 0 ? -1f : 1f) + row % 2 * 0.5f;
            var fanX = (columnsFromCenter * COLUMN_SPACING + FanHelper.RandomBetweenMinusOneAndOne(random) * X_JITTER) *
                frontRowFanHeight * FanHelper.FAN_ASPECT;
            var fanY = row * ROW_SPACING * frontRowFanHeight - fanHeight * FAN_SINK;
            return new Vector2(fanX, fanY);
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