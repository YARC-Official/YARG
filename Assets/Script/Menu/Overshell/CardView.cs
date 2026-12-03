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
using YARG.Core.Song;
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
        Profile,
    }

    /// <summary>
    /// Handle to an interactive row created in <see cref="CardView"/> for selection and stepper editing.
    /// </summary>
    internal sealed class CardRowHandle
    {
        public NavigatableBehaviour Navigatable;
        public DifficultyItem Row;
        public Func<string> StepValue;
        public Action<int> Stepped;
        public string FocusKey;
        public bool IsStepper => Stepped != null;
    }

    /// <summary>
    /// Renders one band card's header, scrollable rows, selection, and collapse/dismiss animations.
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

        private sealed class ClickRelay : MonoBehaviour, IPointerClickHandler
        {
            public event Action<PointerEventData> Clicked;
            public void OnPointerClick(PointerEventData eventData) => Clicked?.Invoke(eventData);
        }

        private sealed class ShownRow
        {
            public Transform Root;
            public GameObject Divider;
            public DifficultyItem Row;
            public ModifierItem Toggle;
            public Func<bool> IsToggleOn;
            public CardRowHandle Handle;
            public bool WrapIfLong;
            public float BaseHeight;
            public bool HasAvatar;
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
        public RectTransform Card => _card;
        public float TopEdge => _card.anchoredPosition.y + _card.rect.height;
        public int? SelectedIndex => _nav.SelectedIndex;
        public CardRowHandle SelectedRow => FindHandle(_nav.SelectedBehaviour);

        public event Action<bool> Clicked;
        public event Action<CardRowHandle, bool> SelectionChanged;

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
            foreach (var texture in _avatarTextures)
            {
                Destroy(texture);
            }

            _avatarTextures.Clear();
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
            foreach (var texture in _avatarTextures)
            {
                Destroy(texture);
            }

            _avatarTextures.Clear();
            _shownRows.Clear();
            for (int i = Rows.childCount - 1; i >= 0; i--)
            {
                var child = Rows.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }

            ShowHeader(headerText, headerProfile, isHeaderReady);
        }

        public void AddLabel(string text, Color? textColor = null, bool wrapText = false, float? height = null)
        {
            var label = Instantiate(_itemPrefab, Rows);
            label.InitializeAsTitle(text);
            label.UseCompactText(SMALL_FONT_SIZE);
            if (textColor is { } color)
            {
                label.SetTextColor(color);
            }

            if (wrapText)
            {
                label.UseWrappedText();
            }

            if (height is { } h)
            {
                label.GetComponent<LayoutElement>().preferredHeight = h;
            }

            _shownRows.Add(new ShownRow { Root = label.transform, Row = label });
        }

        public void AddToggle(string label, Func<bool> isOn, Action<bool> toggled)
        {
            var toggle = Instantiate(_modifierPrefab, Rows);
            toggle.Initialize(label, isOn(), on =>
            {
                toggled(on);
                foreach (var shown in _shownRows)
                {
                    if (shown.Toggle != null)
                    {
                        shown.Toggle.Active = shown.IsToggleOn();
                    }
                }
            });
            toggle.CenterTitle();
            _nav.AddNavigatable(toggle);
            _shownRows.Add(new ShownRow
            {
                Root = toggle.transform,
                Toggle = toggle,
                IsToggleOn = isOn,
                Handle = new CardRowHandle { Navigatable = toggle },
            });
        }

        public CardRowHandle AddButton(string body, Action picked, bool enabled = true,
            CardRowStyle style = CardRowStyle.Normal, float? height = null, Color? textColor = null,
            bool allowTinyText = false, bool wrapIfLong = false, YargProfile avatar = null, string focusKey = null,
            string header = null, DifficultyRing ringTemplate = null, IReadOnlyList<Instrument> ringInstruments = null,
            Instrument ringCurrent = default, SongEntry ringSong = null)
        {
            return AddInteractiveRow(body, header, picked, null, null, enabled, style, height,
                textColor, allowTinyText, wrapIfLong, avatar, focusKey, ringTemplate, ringInstruments, ringCurrent, ringSong);
        }

        public CardRowHandle AddStepper(string header, Func<string> value, Action<int> stepped, string focusKey = null)
        {
            return AddInteractiveRow(null, header, null, value, stepped, true, CardRowStyle.Normal,
                TWO_LINE_ROW_HEIGHT, null, true, false, null, focusKey, null, null, default, null);
        }

        public void EndContent(bool resetScroll, int? restoreIndex, string restoreFocusKey,
            CardRowHandle focusItem, CardRowHandle defaultItem)
        {
            StyleRows();

            if (restoreFocusKey != null)
            {
                foreach (var shown in _shownRows)
                {
                    if (shown.Handle?.FocusKey == restoreFocusKey)
                    {
                        defaultItem = shown.Handle;
                    }
                }
            }

            if (focusItem != null)
            {
                TrySelect(focusItem);
            }

            if (_nav.Count > 0 && _nav.SelectedIndex is null)
            {
                if (restoreIndex is { } index)
                {
                    _nav.SelectAt(Mathf.Clamp(index, 0, _nav.Count - 1));
                }
                else if (defaultItem != null)
                {
                    Select(defaultItem);
                }
                else
                {
                    _nav.SelectFirst();
                }
            }

            UpdateDividers();
            if (resetScroll)
            {
                Rows.anchoredPosition = Vector2.zero;
            }
        }

        public void Select(CardRowHandle handle)
        {
            if (!TrySelect(handle))
            {
                _nav.SelectAt(0);
            }
        }

        public bool TrySelect(CardRowHandle handle)
        {
            if (handle?.Navigatable == null)
            {
                return false;
            }

            for (int i = 0; i < _nav.Navigatables.Count; i++)
            {
                if (_nav.Navigatables[i] == handle.Navigatable)
                {
                    _nav.SelectAt(i);
                    return true;
                }
            }

            return false;
        }

        public void SelectPrevious(bool isRepeat) => _nav.SelectPrevious(isRepeat);
        public void SelectNext(bool isRepeat) => _nav.SelectNext(isRepeat);
        public void ConfirmSelection() => _nav.ConfirmSelection();

        public void SetEditing(CardRowHandle handle, bool editing)
        {
            if (handle?.Row != null)
            {
                handle.Row.SetBodyColor(editing ? READY_COLOR : null);
            }
        }

        public void Step(CardRowHandle handle, int direction)
        {
            handle.Stepped(direction);
            if (handle.Row != null)
            {
                handle.Row.SetBody(FormatStepper(handle.StepValue()));
            }
        }

        public void Fit(bool collapsed, float maxCardHeight)
        {
            _cardLayout.padding.bottom = collapsed ? CollapsedBottomPadding : _expandedBottomPadding;

            if (_shownRows.Exists(shown => shown.WrapIfLong))
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(_card);
                foreach (var shown in _shownRows)
                {
                    if (shown.WrapIfLong && shown.Row.WrapIfLong())
                    {
                        shown.Row.GetComponent<LayoutElement>().preferredHeight = shown.BaseHeight + WRAPPED_LINE_HEIGHT;
                    }
                }
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(Rows);
            float contentHeight = LayoutUtility.GetPreferredHeight(Rows);
            float maxHeight = Mathf.Max(ROW_HEIGHT, maxCardHeight - _cardLayout.padding.vertical);
            _viewportLayout.preferredHeight = Mathf.Min(contentHeight, maxHeight);

            bool scrollable = contentHeight > maxHeight;
            var scrollbar = (RectTransform) _scroll.verticalScrollbar.transform;
            scrollbar.gameObject.SetActive(scrollable);
            float scrollbarWidth = Mathf.Min(SCROLLBAR_WIDTH, _layout.preferredWidth * SCROLLBAR_WIDTH_SHARE);
            scrollbar.sizeDelta = new Vector2(scrollbarWidth, scrollbar.sizeDelta.y);
            scrollbar.anchoredPosition = new Vector2(-scrollbarWidth / 2f, scrollbar.anchoredPosition.y);
            _rowLayout.padding.right = scrollable ? Mathf.CeilToInt(scrollbarWidth) : 0;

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
                if (shown.HasAvatar)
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
            _rise = _card.DOAnchorPosY(0f, OvershellStrip.SLIDE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true);
        }

        public void SlideOut()
        {
            _hasSlidOut = true;
            _rise?.Kill();
            _collapse?.Kill();
            DisableRaycasts();
            SlideOffScreen();
        }

        public void SlideDownAndCollapse(Action onComplete)
        {
            if (_hasSlidOut)
            {
                return;
            }

            _rise?.Kill();
            _collapse?.Kill();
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

        public void DismissAndDestroy()
        {
            _nav.SelectionChanged -= OnNavSelectionChanged;
            _layout.ignoreLayout = true;
            DisableRaycasts();
            _card.DOKill();
            SlideOffScreen().OnComplete(() => Destroy(gameObject));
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

        private CardRowHandle AddInteractiveRow(string body, string header, Action picked,
            Func<string> stepValue, Action<int> stepped, bool enabled, CardRowStyle style, float? height,
            Color? textColor, bool allowTinyText, bool wrapIfLong, YargProfile avatar, string focusKey,
            DifficultyRing ringTemplate, IReadOnlyList<Instrument> ringInstruments, Instrument ringCurrent, SongEntry ringSong)
        {
            var prefab = style switch
            {
                CardRowStyle.Small   => _smallPrefab,
                CardRowStyle.Ready   => _readyPrefab,
                CardRowStyle.Profile => _profilePrefab,
                _                    => _itemPrefab,
            };
            var row = Instantiate(prefab != null ? prefab : _itemPrefab, Rows);
            bool isStepper = stepped != null;
            string displayBody = isStepper ? FormatStepper(stepValue()) : body;

            if (header == null)
            {
                row.Initialize(displayBody, () => picked?.Invoke());
            }
            else
            {
                row.Initialize(header, displayBody, () => picked?.Invoke());
                row.UseCompactText(LABEL_FONT_SIZE, VALUE_FONT_SIZE);
            }

            float baseHeight = height ?? ROW_HEIGHT;
            row.GetComponent<LayoutElement>().preferredHeight = baseHeight;
            row.SetInteractable(enabled);

            var handle = new CardRowHandle
            {
                Row = row,
                StepValue = stepValue,
                Stepped = stepped,
                FocusKey = focusKey,
            };

            if (enabled)
            {
                handle.Navigatable = row.Button;
                _nav.AddNavigatable(row.Button);
            }

            var shown = new ShownRow
            {
                Root = row.transform,
                Row = row,
                Handle = handle,
                WrapIfLong = wrapIfLong,
                BaseHeight = baseHeight,
                HasAvatar = avatar != null,
            };
            _shownRows.Add(shown);

            if (avatar != null)
            {
                if (avatar.Avatar != null && avatar.Avatar.IsValid)
                {
                    var texture = avatar.Avatar.LoadTexture(false);
                    _avatarTextures.Add(texture);
                    row.SetAvatar(CreateSquareSprite(texture), flipped: true);
                }
                else
                {
                    row.SetAvatar(avatar.IsBot ? _profileBotSprite : _profileGenericSprite, flipped: false);
                }

                shown.AvatarLayout = row.GetComponent<VerticalLayoutGroup>();
                FitAvatar(shown);
            }

            if (allowTinyText)
            {
                row.AllowTinyText();
            }

            if (textColor is { } color)
            {
                row.SetTextColor(color);
            }

            if (ringTemplate != null)
            {
                var rings = row.gameObject.AddComponent<DifficultyItemRings>();
                rings.ShowInstrumentTiers(ringTemplate, ringInstruments, ringCurrent, ringSong);
            }

            if (isStepper)
            {
                var relay = row.Button.gameObject.AddComponent<ClickRelay>();
                var buttonRect = (RectTransform) relay.transform;
                relay.Clicked += eventData =>
                {
                    if (eventData.button == PointerEventData.InputButton.Left &&
                        RectTransformUtility.ScreenPointToLocalPointInRectangle(buttonRect, eventData.position,
                            eventData.pressEventCamera, out var point))
                    {
                        Step(handle, point.x < buttonRect.rect.center.x ? -1 : 1);
                    }
                };
            }

            return handle;
        }

        private Tween SlideOffScreen()
        {
            return _card.DOAnchorPosY(-OvershellStrip.SLIDE_DISTANCE, OvershellStrip.SLIDE_SECONDS)
                .SetEase(Ease.InCubic)
                .SetUpdate(true)
                .SetLink(gameObject);
        }

        private void DisableRaycasts()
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
            SelectionChanged?.Invoke(FindHandle(selected), fromMouse);
            UpdateDividers();
            if (!fromMouse)
            {
                ScrollToSelection();
            }
        }

        private void ShowHeader(string headerText, YargProfile profile, bool isHeaderReady)
        {
            bool showImage = false;
            Color color = _headingColor;
            string text = headerText;

            if (profile != null)
            {
                if (profile.Avatar != null && profile.Avatar.IsValid)
                {
                    if (profile.Avatar != _headerAvatarSource)
                    {
                        ReleaseHeaderAvatar();
                        _headerAvatarSource = profile.Avatar;
                        _headerAvatarSprite = CreateSquareSprite(profile.Avatar.LoadTexture(false));
                    }

                    _playerHeader.ReleaseIcon();
                    _icon.enabled = false;
                    _avatar.sprite = _headerAvatarSprite;
                    _avatarMask.SetActive(true);
                }
                else
                {
                    ReleaseHeaderAvatar();
                    _avatarMask.SetActive(false);
                    _icon.enabled = true;
                    string mode = profile.GameMode.ToResourceName();
                    _playerHeader.SetIcon(mode == null ? null : $"InstrumentIcons[{mode}]");
                }

                text = profile.Name;
                color = isHeaderReady ? READY_COLOR : _headingColor;
                showImage = true;
            }

            _heading.text = text;
            _heading.color = color;
            _heading.gameObject.SetActive(!string.IsNullOrEmpty(text));
            _showHeaderImage = showImage && (_icon.sprite != null || _headerAvatarSprite != null);
            FitHeader();
        }

        private static Sprite CreateSquareSprite(Texture2D texture)
        {
            float side = Mathf.Min(texture.width, texture.height);
            return Sprite.Create(texture, new Rect((texture.width - side) / 2f, (texture.height - side) / 2f, side, side),
                new Vector2(0.5f, 0.5f));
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
            float width = _layout.preferredWidth;
            _icon.gameObject.SetActive(_showHeaderImage && width >= ICON_MIN_CARD_WIDTH);

            float iconScale = Mathf.Clamp01(width * AVATAR_WIDTH_SHARE / ICON_SIZE);
            float iconSize = ICON_SIZE * iconScale;
            _iconLayout.minWidth = iconSize;
            _iconLayout.minHeight = iconSize;
            _iconLayout.preferredWidth = iconSize;
            _iconLayout.preferredHeight = iconSize;
            _icon.rectTransform.sizeDelta = new Vector2(iconSize, iconSize);

            float spacingScale = iconScale * iconScale;
            _headerContent.spacing = HEADER_SPACING * spacingScale;
            _playerHeader.Fit(width, HEADER_MARGIN * spacingScale);
        }

        private void FitAvatar(ShownRow shown)
        {
            float fullSize = shown.BaseHeight - AVATAR_EDGE * 2f;
            float size = Mathf.Min(fullSize, _layout.preferredWidth * AVATAR_WIDTH_SHARE);
            float scale = size / fullSize;
            float edge = AVATAR_EDGE * 2f * scale;
            float gap = AVATAR_MARGIN * scale;
            shown.Row.FitAvatar(shown.BaseHeight, size, edge);

            if (shown.AvatarLayout != null)
            {
                shown.AvatarLayout.padding = new RectOffset(Mathf.CeilToInt(edge + size + gap), Mathf.CeilToInt(edge), 0, 0);
            }
        }

        private void StyleRows()
        {
            var canvas = GetComponentInParent<Canvas>();
            float thickness = canvas == null ? 1f : 1f / canvas.rootCanvas.scaleFactor;

            for (int i = 0; i < _shownRows.Count; i++)
            {
                var shown = _shownRows[i];
                var background = shown.Root.Find(ROW_BACKGROUND_NAME);
                if (background != null && background.TryGetComponent(out Image image))
                {
                    image.sprite = null;
                    image.color = Color.clear;
                }

                if (i == 0)
                {
                    continue;
                }

                var divider = new GameObject("Divider", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                var rect = (RectTransform) divider.transform;
                rect.SetParent(shown.Root, false);
                if (background != null)
                {
                    rect.SetSiblingIndex(background.GetSiblingIndex() + 1);
                }

                rect.anchorMin = new Vector2(0f, 1f);
                rect.anchorMax = Vector2.one;
                rect.pivot = new Vector2(0.5f, 1f);
                rect.offsetMin = new Vector2(0f, -thickness);
                rect.offsetMax = Vector2.zero;

                var divImage = divider.GetComponent<Image>();
                divImage.color = DIVIDER_COLOR;
                divImage.raycastTarget = false;
                divider.GetComponent<LayoutElement>().ignoreLayout = true;
                shown.Divider = divider;
            }
        }

        private void UpdateDividers()
        {
            int selectedIndex = _shownRows.FindIndex(shown => shown.Handle?.Navigatable == _nav.SelectedBehaviour);
            for (int i = 0; i < _shownRows.Count; i++)
            {
                if (_shownRows[i].Divider != null)
                {
                    _shownRows[i].Divider.SetActive(i != selectedIndex && i != selectedIndex + 1);
                }
            }
        }

        private void ScrollToSelection()
        {
            if (_nav.SelectedIndex is not { } index)
            {
                return;
            }

            var item = (RectTransform) _nav.Navigatables[index].transform;
            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(_scroll.viewport, item);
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
            float bottom = scrollY >= maxScroll - SCROLL_EDGE_TOLERANCE ? -SCROLL_FADE : 0f;
            float top = scrollY <= SCROLL_EDGE_TOLERANCE ? -SCROLL_FADE : 0f;
            _viewportMask.padding = new Vector4(0f, bottom, 0f, top);
        }

        private CardRowHandle FindHandle(NavigatableBehaviour navigatable)
        {
            if (navigatable == null)
            {
                return null;
            }

            foreach (var shown in _shownRows)
            {
                if (shown.Handle?.Navigatable == navigatable)
                {
                    return shown.Handle;
                }
            }

            return null;
        }

        private static string FormatStepper(string value) => $"<noparse><</noparse>  {value}  <noparse>></noparse>";
    }
}
