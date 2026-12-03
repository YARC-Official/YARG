using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.IO;
using YARG.Gameplay.HUD;
using YARG.Helpers.Extensions;
using YARG.Menu.DifficultySelect;
using YARG.Menu.Navigation;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The view for one band card. It draws whatever <see cref="CardContent"/> it is given, moves the
    /// selection, scrolls, and plays animations when told. It makes no decisions about what the card shows.
    /// </summary>
    internal sealed class CardView : MonoBehaviour, IPointerClickHandler, IScrollHandler
    {
        public const float TWO_LINE_ROW_HEIGHT = 72f;
        public const float PROFILE_ROW_HEIGHT = 64f;
        public static readonly Color READY_COLOR = new Color32(0x00, 0xD3, 0xFF, 0xFF);

        private const float ROW_HEIGHT = 52f;
        private const float WRAPPED_LINE_HEIGHT = TWO_LINE_ROW_HEIGHT - ROW_HEIGHT;
        private const string ROW_BACKGROUND_NAME = "Background";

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
        private const float HEADING_FONT_SIZE_MIN = 6f;
        private const float ICON_MIN_CARD_WIDTH = 110f;

        private const float SCROLLBAR_WIDTH = 15f;
        private const int SCROLL_FADE = 28;
        private const float SCROLLBAR_WIDTH_SHARE = 0.08f;
        private const int COLLAPSED_PADDING_TRIM = 19;
        private const float SCROLL_EDGE_TOLERANCE = 0.5f;
        private static readonly Color DIVIDER_COLOR = new Color(0f, 0.48f, 0.72f, 0.3f);

        private sealed class ShownRow
        {
            public CardMenuItem Item;
            public Transform Root;
            public GameObject Divider;
            public DifficultyItem Row;
            public ModifierItem Toggle;
            public NavigatableBehaviour Navigatable;
            public VerticalLayoutGroup AvatarLayout;
        }

        [Header("Card")]
        [SerializeField]
        private RectTransform _card;
        [SerializeField]
        private VerticalLayoutGroup _cardLayout;
        [SerializeField]
        private LayoutElement _layout;
        [SerializeField]
        private Image _border;

        [Header("Heading")]
        [SerializeField]
        private TextMeshProUGUI _heading;
        [SerializeField]
        private Image _icon;
        [SerializeField]
        private GameObject _avatarMask;
        [SerializeField]
        private Image _avatar;

        [Header("Rows")]
        [SerializeField]
        private ScrollRect _scroll;
        [SerializeField]
        private VerticalLayoutGroup _rowLayout;
        [SerializeField]
        private LayoutElement _viewportLayout;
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
        private ModifierItem _modifierPrefab;

        [Header("Profile Avatars")]
        [SerializeField]
        private Sprite _profileGenericSprite;
        [SerializeField]
        private Sprite _profileBotSprite;

        private readonly List<ShownRow> _shownRows = new();
        private readonly List<Texture2D> _avatarTextures = new();

        private PlayerCardHeader _playerHeader;
        private LayoutElement _iconLayout;
        private HorizontalLayoutGroup _headerContent;
        private Color _headingColor;
        private bool _showHeaderImage;

        private YARGImage _headerAvatarSource;
        private Sprite _headerAvatarSprite;

        private RectMask2D _viewportMask;
        private int _expandedBottomPadding;

        private Color _borderColor;
        private float _appliedWidth = -1f;
        private Tween _rise;
        private Tween _collapse;
        private bool _hasSlidOut;

        public bool IsCollapsing => _collapse != null && _collapse.IsActive();

        public event Action<bool> Clicked;

        public event Action<CardMenuItem, bool> SelectionChanged;

        public RectTransform Card => _card;

        public float TopEdge => _card.anchoredPosition.y + _card.rect.height;

        public int? SelectedIndex => _nav.SelectedIndex;

        public CardMenuItem SelectedItem => FindShownRow(_nav.SelectedBehaviour)?.Item;

        private RectTransform Rows => _scroll.content;
        private int CollapsedBottomPadding => _expandedBottomPadding - COLLAPSED_PADDING_TRIM;
        private float CollapsedHeight => _cardLayout.padding.top + CollapsedBottomPadding;

        private void Awake()
        {
            _playerHeader = new PlayerCardHeader(_heading, _icon);
            _iconLayout = _icon.GetComponent<LayoutElement>();
            _headerContent = _icon.GetComponentInParent<HorizontalLayoutGroup>(true);
            _heading.fontSizeMin = HEADING_FONT_SIZE_MIN;
            _headingColor = _heading.color;

            _viewportMask = _scroll.viewport.GetComponent<RectMask2D>();
            _viewportMask.softness = new Vector2Int(0, SCROLL_FADE);
            _scroll.onValueChanged.AddListener(_ => UpdateScrollFade());
            _expandedBottomPadding = _cardLayout.padding.bottom;

            _borderColor = _border.color;
            _border.raycastTarget = true;
            _nav.SelectionChanged += OnNavSelectionChanged;
        }

        private void OnDestroy()
        {
            _card.DOKill();
            _nav.SelectionChanged -= OnNavSelectionChanged;
            _playerHeader.ReleaseIcon();
            ReleaseHeaderAvatar();
            ReleaseAvatars();
        }

        public void Show(CardContent content)
        {
            Refresh(content, restoreIndex: null);
            Rows.anchoredPosition = Vector2.zero;
        }

        public void Refresh(CardContent content, int? restoreIndex)
        {
            CancelCollapse();
            ClearRows();
            ShowHeader(content);
            foreach (var item in content.Items)
            {
                AddRow(item);
            }

            StyleRows();
            SelectInitial(content, restoreIndex);
            UpdateDividers();
        }

        public void Select(CardMenuItem item)
        {
            if (!TrySelect(item))
            {
                _nav.SelectAt(0);
            }
        }

        public bool TrySelect(CardMenuItem item)
        {
            var navigatable = FindShownRow(item)?.Navigatable;
            if (navigatable == null)
            {
                return false;
            }

            for (int navIndex = 0; navIndex < _nav.Navigatables.Count; navIndex++)
            {
                if (_nav.Navigatables[navIndex] == navigatable)
                {
                    _nav.SelectAt(navIndex);
                    return true;
                }
            }

            return false;
        }

        public void SelectPrevious(bool isRepeat)
        {
            _nav.SelectPrevious(isRepeat);
        }

        public void SelectNext(bool isRepeat)
        {
            _nav.SelectNext(isRepeat);
        }

        public void ConfirmSelection()
        {
            _nav.ConfirmSelection();
        }

        public void SetEditing(CardMenuItem item, bool editing)
        {
            var shown = FindShownRow(item);
            if (shown?.Row == null)
            {
                return;
            }

            Color? bodyColor = editing ? READY_COLOR : null;
            shown.Row.SetBodyColor(bodyColor);
        }

        public void Step(CardMenuItem item, int direction)
        {
            item.Stepped(direction);

            var shown = FindShownRow(item);
            if (shown?.Row != null)
            {
                shown.Row.SetBody(FormatStepper(item.Value()));
            }
        }

        public void Fit(bool collapsed, float maxCardHeight)
        {
            _cardLayout.padding.bottom = collapsed ? CollapsedBottomPadding : _expandedBottomPadding;

            WrapLongRows();

            LayoutRebuilder.ForceRebuildLayoutImmediate(Rows);

            float contentHeight = LayoutUtility.GetPreferredHeight(Rows);
            float maxHeight = Mathf.Max(ROW_HEIGHT, maxCardHeight - _cardLayout.padding.vertical);
            _viewportLayout.preferredHeight = Mathf.Min(contentHeight, maxHeight);
            UpdateScrollbarLayout(contentHeight > maxHeight);

            LayoutRebuilder.ForceRebuildLayoutImmediate(_card);
            ScrollToSelection();
            UpdateScrollFade();
        }

        public void SetFocused(bool focused)
        {
            _border.color = focused
                ? _borderColor
                : (_borderColor * UNFOCUSED_BORDER_BRIGHTNESS).WithAlpha(_borderColor.a);
        }

        public void SetWidth(float width)
        {
            if (Mathf.Approximately(_appliedWidth, width))
            {
                return;
            }

            _appliedWidth = width;
            _layout.preferredWidth = width;
            foreach (var shown in _shownRows)
            {
                if (shown.Item.Avatar != null)
                {
                    FitAvatar(shown);
                }
            }

            _card.sizeDelta = new Vector2(width, _card.sizeDelta.y);
            FitHeader();
        }

        public void RiseFrom(float offset)
        {
            if (_hasSlidOut)
            {
                return;
            }

            _rise?.Kill();
            _card.anchoredPosition = new Vector2(_card.anchoredPosition.x, offset);
            _rise = _card.DOAnchorPosY(0f, StripAnimator.SLIDE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true);
        }

        /// <summary>
        /// Slides the card off the bottom of the screen and stops it taking clicks. Later rises and collapses are
        /// ignored, so a card that readies up as the song starts stays off screen.
        /// </summary>
        public void SlideOut()
        {
            _hasSlidOut = true;
            KillRiseAndCollapse();
            StopBlockingRaycasts();
            SlideOffScreen();
        }

        public void SlideDownAndCollapse(Action onComplete)
        {
            if (_hasSlidOut)
            {
                return;
            }

            KillRiseAndCollapse();
            _collapse = _card.DOAnchorPosY(CollapsedHeight - _card.rect.height, StripAnimator.SLIDE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .OnComplete(() =>
                {
                    _collapse = null;
                    ResetCardPosition();
                    onComplete();
                });
        }

        private void CancelCollapse()
        {
            if (_collapse == null)
            {
                return;
            }

            _collapse.Kill();
            _collapse = null;
            ResetCardPosition();
        }

        private void ResetCardPosition()
        {
            _card.anchoredPosition = new Vector2(_card.anchoredPosition.x, 0f);
        }

        public void DismissAndDestroy()
        {
            _nav.SelectionChanged -= OnNavSelectionChanged;
            _layout.ignoreLayout = true;
            StopBlockingRaycasts();

            _card.DOKill();
            SlideOffScreen().OnComplete(() => Destroy(gameObject));
        }

        private Tween SlideOffScreen()
        {
            return _card.DOAnchorPosY(-StripAnimator.SLIDE_DISTANCE, StripAnimator.SLIDE_SECONDS)
                .SetEase(Ease.InCubic)
                .SetUpdate(true)
                .SetLink(gameObject);
        }

        private void KillRiseAndCollapse()
        {
            _rise?.Kill();
            _collapse?.Kill();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            if (eventData.pointerPressRaycast.gameObject == null)
            {
                return;
            }

            var rowsRect = (RectTransform) _scroll.transform;
            bool onRows = RectTransformUtility.RectangleContainsScreenPoint(rowsRect, eventData.position,
                eventData.pressEventCamera);
            bool onHeader = !onRows;
            Clicked?.Invoke(onHeader);
        }

        public void OnScroll(PointerEventData eventData)
        {
            _scroll.OnScroll(eventData);
        }

        private void StopBlockingRaycasts()
        {
            if (!TryGetComponent(out CanvasGroup group))
            {
                group = gameObject.AddComponent<CanvasGroup>();
            }

            group.blocksRaycasts = false;
        }

        private void OnNavSelectionChanged(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            bool fromMouse = origin == SelectionOrigin.Mouse;
            SelectionChanged?.Invoke(FindShownRow(selected)?.Item, fromMouse);
            UpdateDividers();

            if (!fromMouse)
            {
                ScrollToSelection();
            }
        }

        private void ShowHeader(CardContent content)
        {
            var profile = content.HeaderProfile;
            if (profile == null)
            {
                SetHeaderText(content.HeaderText, _headingColor, showImage: false);
                return;
            }

            if (HasValidAvatar(profile))
            {
                ShowHeaderAvatar(profile.Avatar);
            }
            else
            {
                ShowGameModeIcon(profile);
            }

            var color = content.IsHeaderReady ? READY_COLOR : _headingColor;
            SetHeaderText(profile.Name, color, showImage: true);
        }

        private void ShowGameModeIcon(YargProfile profile)
        {
            ReleaseHeaderAvatar();
            _avatarMask.SetActive(false);
            _icon.enabled = true;

            string mode = profile.GameMode.ToResourceName();
            string iconKey = mode == null ? null : $"InstrumentIcons[{mode}]";
            _playerHeader.SetIcon(iconKey);
        }

        private void ShowHeaderAvatar(YARGImage avatar)
        {
            if (avatar != _headerAvatarSource)
            {
                ReleaseHeaderAvatar();
                _headerAvatarSource = avatar;
                var texture = avatar.LoadTexture(false);
                _headerAvatarSprite = CreateSquareSprite(texture);
            }

            _playerHeader.ReleaseIcon();
            _icon.enabled = false;
            _avatar.sprite = _headerAvatarSprite;
            _avatarMask.SetActive(true);
        }

        /// <summary>
        /// Crops the texture's center square, so tall or wide avatars fill the circle without stretching.
        /// </summary>
        private static Sprite CreateSquareSprite(Texture2D texture)
        {
            float side = Mathf.Min(texture.width, texture.height);
            float x = (texture.width - side) / 2f;
            float y = (texture.height - side) / 2f;
            var bounds = new Rect(x, y, side, side);
            var pivot = new Vector2(0.5f, 0.5f);
            return Sprite.Create(texture, bounds, pivot);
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

        private void SetHeaderText(string text, Color color, bool showImage)
        {
            _heading.text = text;
            _heading.color = color;
            _heading.gameObject.SetActive(!string.IsNullOrEmpty(text));
            bool hasImage = _icon.sprite != null || _headerAvatarSprite != null;
            _showHeaderImage = showImage && hasImage;
            FitHeader();
        }

        private void FitHeader()
        {
            float width = _layout.preferredWidth;
            _icon.gameObject.SetActive(_showHeaderImage && width >= ICON_MIN_CARD_WIDTH);

            float iconScale = Mathf.Clamp01(width * AVATAR_WIDTH_SHARE / ICON_SIZE);
            SetIconSize(ICON_SIZE * iconScale);

            float spacingScale = iconScale * iconScale;
            _headerContent.spacing = HEADER_SPACING * spacingScale;
            _playerHeader.Fit(width, HEADER_MARGIN * spacingScale);
        }

        private void SetIconSize(float size)
        {
            _iconLayout.minWidth = size;
            _iconLayout.minHeight = size;
            _iconLayout.preferredWidth = size;
            _iconLayout.preferredHeight = size;
            _icon.rectTransform.sizeDelta = new Vector2(size, size);
        }

        private void ClearRows()
        {
            _nav.ClearNavigatables();
            ReleaseAvatars();
            _shownRows.Clear();
            for (int childIndex = Rows.childCount - 1; childIndex >= 0; childIndex--)
            {
                var child = Rows.GetChild(childIndex).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
        }

        private void ReleaseAvatars()
        {
            foreach (var texture in _avatarTextures)
            {
                Destroy(texture);
            }

            _avatarTextures.Clear();
        }

        private void AddRow(CardMenuItem item)
        {
            switch (item.Kind)
            {
                case CardMenuItemKind.Label:
                    AddLabel(item);
                    break;
                case CardMenuItemKind.Toggle:
                    AddToggle(item);
                    break;
                default:
                    AddButton(item);
                    break;
            }
        }

        private void AddLabel(CardMenuItem item)
        {
            var label = Instantiate(_itemPrefab, Rows);
            label.InitializeAsTitle(item.Body);
            label.UseCompactText(SMALL_FONT_SIZE);

            if (item.TextColor is { } color)
            {
                label.SetTextColor(color);
            }

            if (item.WrapText)
            {
                label.UseWrappedText();
            }

            if (item.Height is { } height)
            {
                label.GetComponent<LayoutElement>().preferredHeight = height;
            }

            _shownRows.Add(new ShownRow { Item = item, Root = label.transform, Row = label });
        }

        private void AddToggle(CardMenuItem item)
        {
            var toggle = Instantiate(_modifierPrefab, Rows);
            toggle.Initialize(item.Body, item.IsOn(), on =>
            {
                item.Toggled(on);
                RefreshToggles();
            });
            toggle.CenterTitle();

            _nav.AddNavigatable(toggle);
            _shownRows.Add(new ShownRow
            {
                Item = item, Root = toggle.transform, Toggle = toggle, Navigatable = toggle,
            });
        }

        private void AddButton(CardMenuItem item)
        {
            var row = Instantiate(PrefabFor(item.Style), Rows);

            bool isStepper = item.Kind == CardMenuItemKind.Stepper;
            string body = isStepper ? FormatStepper(item.Value()) : item.Body;
            if (item.Header == null)
            {
                row.Initialize(body, () => item.Picked?.Invoke());
            }
            else
            {
                row.Initialize(item.Header, body, () => item.Picked?.Invoke());
                row.UseCompactText(LABEL_FONT_SIZE, VALUE_FONT_SIZE);
            }

            row.GetComponent<LayoutElement>().preferredHeight = item.Height ?? ROW_HEIGHT;
            row.SetInteractable(item.IsEnabled);
            var shown = new ShownRow { Item = item, Root = row.transform, Row = row };
            if (item.IsEnabled)
            {
                shown.Navigatable = row.Button;
                _nav.AddNavigatable(row.Button);
            }

            _shownRows.Add(shown);
            if (item.Avatar != null)
            {
                ShowAvatar(shown);
            }

            ApplyButtonStyle(item, row);
            if (isStepper)
            {
                ListenForStepperClicks(item, row);
            }
        }

        private static void ApplyButtonStyle(CardMenuItem item, DifficultyItem row)
        {
            if (item.AllowTinyText)
            {
                row.AllowTinyText();
            }

            if (item.TextColor is { } color)
            {
                row.SetTextColor(color);
            }

            if (item.RingTemplate != null)
            {
                var rings = row.gameObject.AddComponent<DifficultyItemRings>();
                rings.ShowInstrumentTiers(item.RingTemplate, item.RingInstruments, item.RingCurrent, item.RingSong);
            }
        }

        private void ListenForStepperClicks(CardMenuItem item, DifficultyItem row)
        {
            var relay = row.Button.gameObject.AddComponent<PointerClickRelay>();
            var buttonRect = (RectTransform) relay.transform;
            relay.Clicked += eventData => OnStepperClicked(item, buttonRect, eventData);
        }

        private void OnStepperClicked(CardMenuItem item, RectTransform rect, PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position,
                    eventData.pressEventCamera, out var point))
            {
                return;
            }

            int direction = point.x < rect.rect.center.x ? -1 : 1;
            Step(item, direction);
        }

        private void RefreshToggles()
        {
            foreach (var shown in _shownRows)
            {
                if (shown.Toggle != null)
                {
                    shown.Toggle.Active = shown.Item.IsOn();
                }
            }
        }

        private void ShowAvatar(ShownRow shown)
        {
            var profile = shown.Item.Avatar;
            var row = shown.Row;
            if (HasValidAvatar(profile))
            {
                var texture = profile.Avatar.LoadTexture(false);
                _avatarTextures.Add(texture);
                var sprite = CreateSquareSprite(texture);
                row.SetAvatar(sprite, flipped: true);
            }
            else
            {
                var placeholder = profile.IsBot ? _profileBotSprite : _profileGenericSprite;
                row.SetAvatar(placeholder, flipped: false);
            }

            shown.AvatarLayout = row.GetComponent<VerticalLayoutGroup>();
            FitAvatar(shown);
        }

        private void FitAvatar(ShownRow shown)
        {
            float rowHeight = shown.Item.Height ?? ROW_HEIGHT;
            float fullSize = rowHeight - AVATAR_EDGE * 2f;
            float size = Mathf.Min(fullSize, _layout.preferredWidth * AVATAR_WIDTH_SHARE);
            float scale = size / fullSize;
            float edge = AVATAR_EDGE * 2f * scale;
            float gap = AVATAR_MARGIN * scale;
            shown.Row.FitAvatar(rowHeight, size, edge);

            int inset = Mathf.CeilToInt(edge + size + gap);
            if (shown.AvatarLayout != null)
            {
                shown.AvatarLayout.padding = new RectOffset(inset, Mathf.CeilToInt(edge), 0, 0);
            }
        }

        private DifficultyItem PrefabFor(CardRowStyle style)
        {
            var prefab = style switch
            {
                CardRowStyle.Small   => _smallPrefab,
                CardRowStyle.Ready   => _readyPrefab,
                CardRowStyle.Profile => _profilePrefab,
                _                    => _itemPrefab,
            };

            return prefab != null ? prefab : _itemPrefab;
        }

        private void SelectInitial(CardContent content, int? restoreIndex)
        {
            if (content.FocusItem != null)
            {
                TrySelect(content.FocusItem);
            }

            bool isEmpty = _nav.Count == 0;
            bool hasSelection = _nav.SelectedIndex is not null;
            if (isEmpty || hasSelection)
            {
                return;
            }

            if (restoreIndex is { } index)
            {
                int clampedIndex = Mathf.Clamp(index, 0, _nav.Count - 1);
                _nav.SelectAt(clampedIndex);
            }
            else if (content.DefaultItem != null)
            {
                Select(content.DefaultItem);
            }
            else
            {
                _nav.SelectFirst();
            }
        }

        private void StyleRows()
        {
            float dividerThickness = GetOneScreenPixel();
            foreach (var shown in _shownRows)
            {
                var background = shown.Root.Find(ROW_BACKGROUND_NAME);
                HideBackground(background);

                bool isFirstRow = shown == _shownRows[0];
                if (!isFirstRow)
                {
                    shown.Divider = AddDivider(shown.Root, background, dividerThickness);
                }
            }
        }

        private static void HideBackground(Transform background)
        {
            if (background != null && background.TryGetComponent(out Image image))
            {
                image.sprite = null;
                image.color = Color.clear;
            }
        }

        /// <summary>
        /// Returns the canvas size of one screen pixel. A thinner divider can fall between pixels and disappear
        /// when the canvas is scaled down.
        /// </summary>
        private float GetOneScreenPixel()
        {
            var canvas = GetComponentInParent<Canvas>();
            if (canvas == null)
            {
                return 1f;
            }

            return 1f / canvas.rootCanvas.scaleFactor;
        }

        private static GameObject AddDivider(Transform row, Transform background, float thickness)
        {
            var divider = new GameObject("Divider", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            var rect = (RectTransform) divider.transform;
            rect.SetParent(row, false);
            if (background != null)
            {
                rect.SetSiblingIndex(background.GetSiblingIndex() + 1);
            }

            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(0f, -thickness);
            rect.offsetMax = Vector2.zero;

            var image = divider.GetComponent<Image>();
            image.color = DIVIDER_COLOR;
            image.raycastTarget = false;
            divider.GetComponent<LayoutElement>().ignoreLayout = true;
            return divider;
        }

        private void UpdateDividers()
        {
            int selectedRowIndex = _shownRows.IndexOf(FindShownRow(_nav.SelectedBehaviour));
            for (int rowIndex = 0; rowIndex < _shownRows.Count; rowIndex++)
            {
                var divider = _shownRows[rowIndex].Divider;
                if (divider == null)
                {
                    continue;
                }

                bool bordersSelectedRow = rowIndex == selectedRowIndex || rowIndex == selectedRowIndex + 1;
                divider.SetActive(!bordersSelectedRow);
            }
        }

        private void ScrollToSelection()
        {
            if (_nav.SelectedIndex is not { } index)
            {
                return;
            }

            var rows = Rows;
            var item = (RectTransform) _nav.Navigatables[index].transform;
            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(_scroll.viewport, item);
            var view = _scroll.viewport.rect;

            float scrollY = rows.anchoredPosition.y;
            if (bounds.max.y > view.yMax)
            {
                scrollY -= bounds.max.y - view.yMax;
            }
            else if (bounds.min.y < view.yMin)
            {
                scrollY += view.yMin - bounds.min.y;
            }

            float maxScroll = Mathf.Max(0f, rows.rect.height - view.height);
            float clampedScrollY = Mathf.Clamp(scrollY, 0f, maxScroll);
            rows.anchoredPosition = new Vector2(0f, clampedScrollY);
        }

        private void UpdateScrollbarLayout(bool scrollable)
        {
            var scrollbar = (RectTransform) _scroll.verticalScrollbar.transform;
            scrollbar.gameObject.SetActive(scrollable);
            float scrollbarWidth = Mathf.Min(SCROLLBAR_WIDTH, _layout.preferredWidth * SCROLLBAR_WIDTH_SHARE);
            scrollbar.sizeDelta = new Vector2(scrollbarWidth, scrollbar.sizeDelta.y);
            scrollbar.anchoredPosition = new Vector2(-scrollbarWidth / 2f, scrollbar.anchoredPosition.y);
            _rowLayout.padding.right = scrollable ? Mathf.CeilToInt(scrollbarWidth) : 0;
        }

        private void UpdateScrollFade()
        {
            float maxScroll = Rows.rect.height - _scroll.viewport.rect.height;
            float scrollY = Rows.anchoredPosition.y;
            bool isAtTop = scrollY <= SCROLL_EDGE_TOLERANCE;
            bool isAtBottom = scrollY >= maxScroll - SCROLL_EDGE_TOLERANCE;
            _viewportMask.padding = new Vector4(0f, FadePadding(hideFade: isAtBottom), 0f, FadePadding(hideFade: isAtTop));
        }

        private static float FadePadding(bool hideFade)
        {
            return hideFade ? -SCROLL_FADE : 0f;
        }

        private void WrapLongRows()
        {
            bool anyWrappable = _shownRows.Exists(shown => shown.Item.WrapIfLong);
            if (!anyWrappable)
            {
                return;
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_card);
            foreach (var shown in _shownRows)
            {
                if (!shown.Item.WrapIfLong)
                {
                    continue;
                }

                if (shown.Row.WrapIfLong())
                {
                    float singleLineHeight = shown.Item.Height ?? ROW_HEIGHT;
                    shown.Row.GetComponent<LayoutElement>().preferredHeight = singleLineHeight + WRAPPED_LINE_HEIGHT;
                }
            }
        }

        private ShownRow FindShownRow(NavigatableBehaviour navigatable)
        {
            if (navigatable == null)
            {
                return null;
            }

            foreach (var shown in _shownRows)
            {
                if (shown.Navigatable == navigatable)
                {
                    return shown;
                }
            }

            return null;
        }

        private ShownRow FindShownRow(CardMenuItem item)
        {
            foreach (var shown in _shownRows)
            {
                if (shown.Item == item)
                {
                    return shown;
                }
            }

            return null;
        }

        private static bool HasValidAvatar(YargProfile profile)
        {
            return profile.Avatar != null && profile.Avatar.IsValid;
        }

        private static string FormatStepper(string value)
        {
            return $"<noparse><</noparse>  {value}  <noparse>></noparse>";
        }
    }
}
