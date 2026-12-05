using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Core.Game;
using YARG.Core.IO;
using YARG.Gameplay.HUD;
using YARG.Helpers.Extensions;
using YARG.Menu.DifficultySelect;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;

namespace YARG.Menu.Overshell
{
    internal enum CardRowStyle
    {
        Normal,
        Small,
        Ready,
        Instrument,
        Meter,
    }

    /// <summary>
    /// One row shown in a <see cref="CardView"/>, used for selection, stepper editing, and layout fitting.
    /// </summary>
    internal sealed class CardRow
    {
        public DifficultyItem Item;
        public ModifierItem Toggle;
        public Func<bool> IsToggleOn;
        public NavigatableBehaviour Navigatable;
        public RectTransform Divider;
        public Func<string> StepValue;
        public Action<int> Stepped;
        public string FocusKey;
        public bool WrapIfLong;
        public float BaseHeight;
        public VerticalLayoutGroup AvatarLayout;
        public InstrumentDifficultyView HighScoreBadge;
        public float HighScoreBadgeWidth;

        public bool IsStepper => Stepped != null;
    }

    /// <summary>
    /// Renders one band card's header, scrollable rows, selection, and collapse/dismiss animations.
    /// </summary>
    internal sealed class CardView : MonoBehaviour, IPointerClickHandler, IScrollHandler
    {
        public const float TWO_LINE_ROW_HEIGHT = 72f;
        private static readonly Color READY_COLOR = new Color32(0x00, 0xD3, 0xFF, 0xFF);

        private const float ROW_HEIGHT = 52f;
        private const float WRAPPED_LINE_HEIGHT = TWO_LINE_ROW_HEIGHT - ROW_HEIGHT;
        private const string DIVIDER_NAME = "Divider";
        private const float FOCUSED_BORDER_BRIGHTNESS = 0.75f;
        private const float UNFOCUSED_BORDER_BRIGHTNESS = 0.5f;
        private const float AVATAR_WIDTH_SHARE = 0.25f;
        private const float AVATAR_MARGIN = 6f;
        private const float AVATAR_EDGE = 6f;
        private const float SMALL_FONT_SIZE = 20f;
        private const float LABEL_FONT_SIZE = 18f;
        private const float VALUE_FONT_SIZE = 28f;
        private const float ICON_SIZE = 38f;
        private const float HEADER_MARGIN = 40f;
        private const float HEADER_SPACING = 10f;
        private const float ICON_MIN_CARD_WIDTH = 110f;
        private const float SCROLLBAR_WIDTH = 15f;
        private const float SCROLLBAR_WIDTH_SHARE = 0.08f;
        private const int COLLAPSED_BOTTOM_PADDING_TRIM = 18;
        private const float SCROLL_EDGE_TOLERANCE = 0.5f;

        [Header("Card")]
        [SerializeField]
        private CanvasGroup _canvasGroup;
        [SerializeField]
        private RectTransform _card;
        [SerializeField]
        private VerticalLayoutGroup _cardLayout;

        [Header("Heading")]
        [SerializeField]
        private HorizontalLayoutGroup _headerLayout;
        [SerializeField]
        private TextMeshProUGUI _heading;
        [SerializeField]
        private Image _icon;
        [SerializeField]
        private LayoutElement _iconLayout;
        [SerializeField]
        private GameObject _avatarMask;
        [SerializeField]
        private Image _avatar;

        [Header("Rows")]
        [SerializeField]
        private ScrollRect _scroll;
        [SerializeField]
        private RectMask2D _viewportMask;
        [SerializeField]
        private LayoutElement _viewportLayout;
        [SerializeField]
        private VerticalLayoutGroup _rowLayout;
        [SerializeField]
        private NavigationGroup _nav;

        [Header("Row Prefabs")]
        [SerializeField]
        private DifficultyItem _itemPrefab;
        [SerializeField]
        private DifficultyItem _readyPrefab;
        [SerializeField]
        private DifficultyItem _smallPrefab;
        [SerializeField]
        private DifficultyItem _profilePrefab;
        [SerializeField]
        private DifficultyItem _instrumentPrefab;
        [SerializeField]
        private DifficultyItem _stepperPrefab;
        [SerializeField]
        private DifficultyItem _meterPrefab;
        [SerializeField]
        private ModifierItem _modifierPrefab;
        [SerializeField]
        private InstrumentDifficultyView _highScoreBadgePrefab;

        [Header("Profile Avatars")]
        [SerializeField]
        private Sprite _profileGenericSprite;
        [SerializeField]
        private Sprite _profileBotSprite;

        private readonly List<CardRow> _rows = new();
        private readonly List<Texture2D> _avatarTextures = new();

        private PlayerCardHeader _playerHeader;
        private CardActivity _activity;
        private Color _headingColor;
        private int _expandedBottomPadding;

        private CardRow _defaultRow;
        private bool _showHeaderImage;
        private YARGImage _headerAvatarSource;
        private Sprite _headerAvatarSprite;
        private Tween _collapse;
        private bool _isLeaving;

        public bool IsCollapsing => _collapse != null && _collapse.IsActive();
        public float TopEdge => _card.anchoredPosition.y + _card.rect.height;
        public int? SelectedIndex => _nav.SelectedIndex;
        public CardRow SelectedRow => FindRow(_nav.SelectedBehaviour);

        public event Action<bool> Clicked;
        public event Action<CardRow, bool> SelectionChanged;

        private RectTransform Rows => _scroll.content;
        private float Width => ((RectTransform) transform).rect.width;
        private int CollapsedBottomPadding =>
            _expandedBottomPadding - COLLAPSED_BOTTOM_PADDING_TRIM;
        private float CollapsedHeight => _cardLayout.padding.top + CollapsedBottomPadding;

        private void Awake()
        {
            _activity = GetComponent<CardActivity>();
            _playerHeader = new PlayerCardHeader(_heading, _icon);
            _headingColor = _heading.color;
            _expandedBottomPadding = _cardLayout.padding.bottom;

            _scroll.onValueChanged.AddListener(_ => UpdateScrollFade());
            _nav.SelectionChanged += OnNavSelectionChanged;
        }

        private void OnRectTransformDimensionsChange()
        {
            if (_playerHeader == null)
            {
                return;
            }

            foreach (var row in _rows)
            {
                if (row.AvatarLayout != null)
                {
                    FitAvatar(row);
                }

                FitHighScoreBadge(row);
            }

            FitToggleCentering();
            FitHeader();
        }

        private void OnDestroy()
        {
            _card.DOKill();
            _nav.SelectionChanged -= OnNavSelectionChanged;
            _playerHeader.ReleaseIcon();
            ReleaseHeaderAvatar();
            DestroyAvatarTextures();
        }

        public void BeginContent(string headerText, YargProfile headerProfile, bool isHeaderReady)
        {
            if (_collapse != null)
            {
                _collapse.Kill();
                _collapse = null;
                _card.anchoredPosition = new Vector2(_card.anchoredPosition.x, 0f);
            }

            _nav.ClearNavigatables();
            DestroyAvatarTextures();
            _rows.Clear();
            _defaultRow = null;
            foreach (Transform child in Rows)
            {
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }

            ShowHeader(headerText, headerProfile, isHeaderReady);
        }

        public void AddLabel(string text, Color? textColor = null, bool wrapText = false, float? height = null)
        {
            var label = Instantiate(_itemPrefab, Rows);
            label.InitializeAsTitle(text);
            label.UseCompactText(SMALL_FONT_SIZE);
            if (textColor.HasValue)
            {
                label.SetTextColor(textColor.Value);
            }

            if (wrapText)
            {
                label.UseWrappedText();
            }

            if (height.HasValue)
            {
                label.GetComponent<LayoutElement>().preferredHeight = height.Value;
            }

            Track(new CardRow { Item = label }, label.transform);
        }

        public void AddToggle(string label, Func<bool> isOn, Action<bool> toggled)
        {
            var toggle = Instantiate(_modifierPrefab, Rows);
            toggle.Initialize(label, isOn(), on =>
            {
                toggled(on);
                RefreshToggles();
            });
            toggle.CenterTitle();
            _nav.AddNavigatable(toggle);

            var row = new CardRow
            {
                Toggle = toggle,
                IsToggleOn = isOn,
                Navigatable = toggle,
            };
            Track(row, toggle.transform);
        }

        public CardRow AddButton(string body, Action picked, bool enabled = true,
            CardRowStyle style = CardRowStyle.Normal, float? height = null, bool wrapIfLong = false,
            string focusKey = null, string header = null, Color? bodyColor = null)
        {
            var prefab = style switch
            {
                CardRowStyle.Small      => _smallPrefab,
                CardRowStyle.Ready      => _readyPrefab,
                CardRowStyle.Instrument => _instrumentPrefab,
                CardRowStyle.Meter      => _meterPrefab,
                _                       => _itemPrefab,
            };

            var row = AddItem(prefab, header, body, picked, enabled, height);
            if (bodyColor.HasValue)
            {
                row.Item.SetBodyColor(bodyColor.Value);
            }

            row.WrapIfLong = wrapIfLong;
            row.FocusKey = focusKey;
            return row;
        }

        public void ReserveHighScoreBadgeSpace(CardRow row)
        {
            row.HighScoreBadgeWidth = InstrumentDifficultyView.GetDisplayWidth(true);
            FitHighScoreBadge(row);
        }

        public void AddHighScoreBadge(CardRow row, ViewType.ScoreInfo scoreInfo)
        {
            var badge = Instantiate(_highScoreBadgePrefab, row.Item.transform);
            badge.SetInfo(scoreInfo);
            badge.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            // Badge graphics should not intercept clicks on the difficulty button.
            foreach (var graphic in badge.GetComponentsInChildren<Graphic>())
            {
                graphic.raycastTarget = false;
            }

            var rect = (RectTransform) badge.transform;
            rect.anchorMin = new Vector2(1f, 0.5f);
            rect.anchorMax = new Vector2(1f, 0.5f);
            rect.pivot = new Vector2(1f, 0.5f);
            rect.anchoredPosition = new Vector2(-8f, 0f);
            row.HighScoreBadge = badge;

            FitHighScoreBadge(row);
        }

        private static void FitHighScoreBadge(CardRow row)
        {
            if (row.HighScoreBadgeWidth <= 0f)
            {
                return;
            }

            var width = ((RectTransform) row.Item.transform).rect.width;
            float badgeWidth = Mathf.Min(row.HighScoreBadgeWidth, Mathf.Max(0f, width - 16f) * 0.45f);
            row.Item.SetBodyRightMargin(badgeWidth + 16f);
            if (row.HighScoreBadge != null)
            {
                float scale = badgeWidth / row.HighScoreBadgeWidth;
                row.HighScoreBadge.transform.localScale = new Vector3(scale, scale, 1f);
            }
        }

        public CardRow AddProfileButton(YargProfile profile, Action picked)
        {
            var row = AddItem(
                prefab: _profilePrefab,
                header: null,
                body: profile.Name,
                picked: picked,
                enabled: true,
                height: null);

            if (profile.Avatar != null && profile.Avatar.IsValid)
            {
                var texture = profile.Avatar.LoadTexture(false);
                _avatarTextures.Add(texture);
                row.Item.SetAvatar(CreateSquareSprite(texture), flipped: true);
            }
            else
            {
                row.Item.SetAvatar(profile.IsBot ? _profileBotSprite : _profileGenericSprite, flipped: false);
            }

            row.AvatarLayout = row.Item.GetComponent<VerticalLayoutGroup>();
            FitAvatar(row);
            return row;
        }

        public void AddStepper(string header, Func<string> value, Action<int> stepped)
        {
            var row = AddItem(
                prefab: _stepperPrefab,
                header: header,
                body: FormatStepper(value()),
                picked: null,
                enabled: true,
                height: null);
            row.StepValue = value;
            row.Stepped = stepped;
            row.Item.AllowTinyText();
            row.Item.GetComponent<PointerClickRelay>().Clicked += eventData => StepFromClick(row, eventData);
        }

        public void MarkDefault(CardRow row) => _defaultRow = row;

        public void MarkCurrent(CardRow row)
        {
            row.Item.SetTextColor(READY_COLOR);
            MarkDefault(row);
        }

        public void EndNewScreen(string focusKey)
        {
            SizeDividers();
            if (_nav.Count > 0)
            {
                SelectRow(FindRow(focusKey) ?? _defaultRow);
            }

            UpdateDividers();
            Rows.anchoredPosition = Vector2.zero;
        }

        public void EndSameScreen(int? previousIndex)
        {
            SizeDividers();
            if (_nav.Count > 0)
            {
                if (previousIndex.HasValue)
                {
                    _nav.SelectAt(Mathf.Clamp(previousIndex.Value, 0, _nav.Count - 1));
                }
                else
                {
                    SelectRow(_defaultRow);
                }
            }

            UpdateDividers();
        }

        public void Select(string focusKey) => SelectRow(FindRow(focusKey));

        public void SelectPrevious(bool isRepeat) => _nav.SelectPrevious(isRepeat);
        public void SelectNext(bool isRepeat) => _nav.SelectNext(isRepeat);
        public void ConfirmSelection() => _nav.ConfirmSelection();

        public void SetEditing(CardRow row, bool editing) => row.Item.SetBodyColor(editing ? READY_COLOR : null);

        public void Step(CardRow row, int direction)
        {
            row.Stepped(direction);
            row.Item.SetBody(FormatStepper(row.StepValue()));
        }

        public void Fit(bool collapsed)
        {
            _cardLayout.padding.bottom = collapsed ? CollapsedBottomPadding : _expandedBottomPadding;
            WrapLongRows();

            LayoutRebuilder.ForceRebuildLayoutImmediate(Rows);
            float contentHeight = LayoutUtility.GetPreferredHeight(Rows);
            float maxCardHeight = ((RectTransform) transform.parent).rect.height;
            float maxHeight = Mathf.Max(ROW_HEIGHT, maxCardHeight - _cardLayout.padding.vertical);
            _viewportLayout.preferredHeight = Mathf.Min(contentHeight, maxHeight);

            var scrollbar = (RectTransform) _scroll.verticalScrollbar.transform;
            float scrollbarWidth = Mathf.Min(SCROLLBAR_WIDTH, Width * SCROLLBAR_WIDTH_SHARE);
            scrollbar.sizeDelta = new Vector2(scrollbarWidth, scrollbar.sizeDelta.y);
            _rowLayout.padding.right = contentHeight > maxHeight ? Mathf.CeilToInt(scrollbarWidth) : 0;

            LayoutRebuilder.ForceRebuildLayoutImmediate(_card);
            FitToggleCentering();
            foreach (var row in _rows)
            {
                FitHighScoreBadge(row);
            }
            ScrollToSelection();
            UpdateScrollFade();
        }

        public void SetBorder(Color playerColor, bool focused)
        {
            float brightness = focused ? FOCUSED_BORDER_BRIGHTNESS : UNFOCUSED_BORDER_BRIGHTNESS;
            var restColor = (playerColor * brightness).WithAlpha(playerColor.a);
            _activity.SetBorderColors(
                litColor: playerColor,
                restColor: restColor);
        }

        public void Pulse() => _activity.Pulse();

        public void SetControlHeld(bool isHeld) => _activity.SetControlHeld(isHeld: isHeld);

        public void SetMicLevel(float level) => _activity.SetMicLevel(level);

        public void AnimateFromTopEdge(float topEdge)
        {
            if (_isLeaving)
            {
                return;
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_card);
            float offset = topEdge - _card.rect.height;
            if (offset <= 0f)
            {
                RiseFrom(offset);
            }
            else
            {
                FallFrom(offset);
            }
        }

        public void RiseFromBelowScreen() => RiseFrom(-OvershellStrip.SLIDE_DISTANCE);

        public void SlideDownAndCollapse(Action onComplete)
        {
            if (_isLeaving)
            {
                return;
            }

            _card.DOKill();
            _collapse = _card.DOAnchorPosY(CollapsedHeight - _card.rect.height, OvershellStrip.SLIDE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .OnComplete(() =>
                {
                    _collapse = null;
                    _card.anchoredPosition = new Vector2(_card.anchoredPosition.x, 0f);
                    onComplete();
                });
        }

        public void SlideOut()
        {
            Leave();
            SlideOffScreen();
        }

        public void DismissAndDestroy(Action onComplete = null)
        {
            _nav.SelectionChanged -= OnNavSelectionChanged;
            Leave();
            SlideOffScreen().OnComplete(() =>
            {
                Destroy(gameObject);
                onComplete?.Invoke();
            });
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || eventData.pointerPressRaycast.gameObject == null)
            {
                return;
            }

            var rowsRect = (RectTransform) _scroll.transform;
            bool onRows = RectTransformUtility.RectangleContainsScreenPoint(rowsRect, eventData.position,
                eventData.pressEventCamera);
            Clicked?.Invoke(!onRows);
        }

        public void OnScroll(PointerEventData eventData) => _scroll.OnScroll(eventData);

        private CardRow AddItem(DifficultyItem prefab, string header, string body, Action picked, bool enabled,
            float? height)
        {
            var item = Instantiate(prefab, Rows);
            if (header == null)
            {
                item.Initialize(body, () => picked?.Invoke());
            }
            else
            {
                item.Initialize(header, body, () => picked?.Invoke());
                item.UseCompactText(LABEL_FONT_SIZE, VALUE_FONT_SIZE);
            }

            var layout = item.GetComponent<LayoutElement>();
            if (height.HasValue)
            {
                layout.preferredHeight = height.Value;
            }

            item.SetInteractable(enabled);

            var row = new CardRow
            {
                Item = item,
                BaseHeight = layout.preferredHeight,
            };

            if (enabled)
            {
                row.Navigatable = item.Button;
                _nav.AddNavigatable(item.Button);
            }

            Track(row, item.transform);
            return row;
        }

        private void SelectRow(CardRow row)
        {
            var target = row?.Navigatable;
            for (int i = 0; i < _nav.Count; i++)
            {
                if (_nav.Navigatables[i] == target)
                {
                    _nav.SelectAt(i);
                    return;
                }
            }

            _nav.SelectFirst();
        }

        private CardRow FindRow(string focusKey)
        {
            return focusKey == null ? null : _rows.Find(row => row.FocusKey == focusKey);
        }

        private void Track(CardRow row, Transform root)
        {
            if (_rows.Count > 0)
            {
                row.Divider = (RectTransform) root.Find(DIVIDER_NAME);
            }

            _rows.Add(row);
        }

        private void RefreshToggles()
        {
            foreach (var row in _rows)
            {
                if (row.Toggle != null)
                {
                    row.Toggle.Active = row.IsToggleOn();
                }
            }
        }

        private void FitToggleCentering()
        {
            bool centeredOnRow = _rows.TrueForAll(row => row.Toggle == null || row.Toggle.FitsCenteredOnRow());
            foreach (var row in _rows)
            {
                if (row.Toggle != null)
                {
                    row.Toggle.SetCenteredOnRow(centeredOnRow);
                }
            }
        }

        private void StepFromClick(CardRow row, PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            var rect = (RectTransform) row.Item.transform;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position,
                eventData.pressEventCamera, out var point))
            {
                Step(row, point.x < rect.rect.center.x ? -1 : 1);
            }
        }

        private void Leave()
        {
            _isLeaving = true;
            _canvasGroup.blocksRaycasts = false;
            _card.DOKill();
        }

        private void RiseFrom(float offset)
        {
            if (_isLeaving)
            {
                return;
            }

            _card.DOKill();
            _card.anchoredPosition = new Vector2(_card.anchoredPosition.x, offset);
            _card.DOAnchorPosY(0f, OvershellStrip.SLIDE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true);
        }

        private void FallFrom(float offset)
        {
            if (_isLeaving)
            {
                return;
            }

            _card.DOKill();
            _card.anchoredPosition = new Vector2(_card.anchoredPosition.x, 0f);
            float targetHeight = _viewportLayout.preferredHeight;
            _viewportLayout.preferredHeight = targetHeight + offset;
            LayoutRebuilder.ForceRebuildLayoutImmediate(_card);
            DOTween.To(() => _viewportLayout.preferredHeight, height =>
                {
                    _viewportLayout.preferredHeight = height;
                    LayoutRebuilder.ForceRebuildLayoutImmediate(_card);
                    UpdateScrollFade();
                }, targetHeight, OvershellStrip.SLIDE_SECONDS)
                .SetTarget(_card)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .OnComplete(ScrollToSelection);
        }

        private Tween SlideOffScreen()
        {
            return _card.DOAnchorPosY(-OvershellStrip.SLIDE_DISTANCE, OvershellStrip.SLIDE_SECONDS)
                .SetEase(Ease.InCubic)
                .SetUpdate(true)
                .SetLink(gameObject);
        }

        private void OnNavSelectionChanged(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            bool fromMouse = origin == SelectionOrigin.Mouse;
            SelectionChanged?.Invoke(FindRow(selected), fromMouse);
            UpdateDividers();
            if (!fromMouse)
            {
                ScrollToSelection();
            }
        }

        private void ShowHeader(string text, YargProfile profile, bool isReady)
        {
            if (profile != null)
            {
                ShowProfileImage(profile);
                text = profile.Name;
            }

            _heading.text = text;
            bool isReadyProfile = profile != null && isReady;
            var headingColor = isReadyProfile ? READY_COLOR : _headingColor;
            _activity.SetNameColor(headingColor);
            _heading.gameObject.SetActive(!string.IsNullOrEmpty(text));
            _showHeaderImage = profile != null && (_icon.sprite != null || _headerAvatarSprite != null);
            FitHeader();
        }

        private void ShowProfileImage(YargProfile profile)
        {
            var avatar = profile.Avatar;
            if (avatar == null || !avatar.IsValid)
            {
                ReleaseHeaderAvatar();
                _avatarMask.SetActive(false);
                _icon.enabled = true;
                string mode = profile.GameMode.ToResourceName();
                _playerHeader.SetIcon(mode == null ? null : $"InstrumentIcons[{mode}]");
                return;
            }

            if (avatar != _headerAvatarSource)
            {
                ReleaseHeaderAvatar();
                _headerAvatarSource = avatar;
                _headerAvatarSprite = CreateSquareSprite(avatar.LoadTexture(false));
            }

            _playerHeader.ReleaseIcon();
            _icon.enabled = false;
            _avatar.sprite = _headerAvatarSprite;
            _avatarMask.SetActive(true);
        }

        private static Sprite CreateSquareSprite(Texture2D texture)
        {
            float side = Mathf.Min(texture.width, texture.height);
            var square = new Rect((texture.width - side) / 2f, (texture.height - side) / 2f, side, side);
            return Sprite.Create(texture, square, new Vector2(0.5f, 0.5f));
        }

        private void DestroyAvatarTextures()
        {
            foreach (var texture in _avatarTextures)
            {
                Destroy(texture);
            }

            _avatarTextures.Clear();
        }

        private void ReleaseHeaderAvatar()
        {
            if (_headerAvatarSource == null)
            {
                return;
            }

            _avatar.sprite = null;
            Destroy(_headerAvatarSprite.texture);
            Destroy(_headerAvatarSprite);
            _headerAvatarSprite = null;
            _headerAvatarSource = null;
        }

        private void FitHeader()
        {
            float width = Width;
            _icon.gameObject.SetActive(_showHeaderImage && width >= ICON_MIN_CARD_WIDTH);

            float iconScale = Mathf.Clamp01(width * AVATAR_WIDTH_SHARE / ICON_SIZE);
            float iconSize = ICON_SIZE * iconScale;
            _iconLayout.minWidth = iconSize;
            _iconLayout.minHeight = iconSize;
            _iconLayout.preferredWidth = iconSize;
            _iconLayout.preferredHeight = iconSize;
            _icon.rectTransform.sizeDelta = new Vector2(iconSize, iconSize);

            float spacingScale = iconScale * iconScale;
            _headerLayout.spacing = HEADER_SPACING * spacingScale;
            _playerHeader.Fit(width, HEADER_MARGIN * spacingScale);
        }

        private void FitAvatar(CardRow row)
        {
            float fullSize = row.BaseHeight - AVATAR_EDGE * 2f;
            float size = Mathf.Min(fullSize, Width * AVATAR_WIDTH_SHARE);
            float scale = size / fullSize;
            float edge = AVATAR_EDGE * 2f * scale;
            float gap = AVATAR_MARGIN * scale;
            row.Item.FitAvatar(row.BaseHeight, size, edge);

            int horizontalPadding = Mathf.CeilToInt(edge + size + gap);
            row.AvatarLayout.padding = new RectOffset(horizontalPadding, horizontalPadding, 0, 0);
        }

        private void WrapLongRows()
        {
            if (!_rows.Exists(row => row.WrapIfLong))
            {
                return;
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_card);
            foreach (var row in _rows)
            {
                if (row.WrapIfLong && row.Item.WrapIfLong())
                {
                    row.Item.GetComponent<LayoutElement>().preferredHeight = row.BaseHeight + WRAPPED_LINE_HEIGHT;
                }
            }
        }

        private void SizeDividers()
        {
            float thickness = 1f / GetComponentInParent<Canvas>().rootCanvas.scaleFactor;
            foreach (var row in _rows)
            {
                if (row.Divider != null)
                {
                    row.Divider.offsetMin = new Vector2(0f, -thickness);
                }
            }
        }

        private void UpdateDividers()
        {
            int selectedIndex = _rows.FindIndex(row => row.Navigatable == _nav.SelectedBehaviour);
            for (int i = 0; i < _rows.Count; i++)
            {
                var divider = _rows[i].Divider;
                if (divider != null)
                {
                    divider.gameObject.SetActive(i != selectedIndex && i != selectedIndex + 1);
                }
            }
        }

        private void ScrollToSelection()
        {
            var selected = _nav.SelectedBehaviour;
            if (selected == null)
            {
                return;
            }

            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(_scroll.viewport, selected.transform);
            var view = _scroll.viewport.rect;

            float scrollY = Rows.anchoredPosition.y;
            if (bounds.max.y > view.yMax)
            {
                scrollY -= bounds.max.y - view.yMax;
            }
            else if (bounds.min.y < view.yMin)
            {
                scrollY += view.yMin - bounds.min.y;
            }

            float maxScroll = Mathf.Max(0f, Rows.rect.height - view.height);
            Rows.anchoredPosition = new Vector2(0f, Mathf.Clamp(scrollY, 0f, maxScroll));
        }

        private void UpdateScrollFade()
        {
            float maxScroll = Rows.rect.height - _scroll.viewport.rect.height;
            float scrollY = Rows.anchoredPosition.y;
            float fade = _viewportMask.softness.y;
            float bottom = scrollY >= maxScroll - SCROLL_EDGE_TOLERANCE ? -fade : 0f;
            float top = scrollY <= SCROLL_EDGE_TOLERANCE ? -fade : 0f;
            _viewportMask.padding = new Vector4(0f, bottom, 0f, top);
        }

        private CardRow FindRow(NavigatableBehaviour navigatable)
        {
            if (navigatable == null)
            {
                return null;
            }

            return _rows.Find(row => row.Navigatable == navigatable);
        }

        private static string FormatStepper(string value) => $"<noparse><</noparse>  {value}  <noparse>></noparse>";
    }
}
