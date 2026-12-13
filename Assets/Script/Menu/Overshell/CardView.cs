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
        public readonly DifficultyItem Item;
        public readonly NavigatableBehaviour Navigatable;
        public readonly RectTransform Divider;
        public readonly RowControl Control;

        /// <summary>The item's preferred height when it was added, before any wrapping grew it.</summary>
        public readonly float BaseHeight;

        public readonly string FocusKey;
        public readonly bool WrapIfLong;
        public readonly VerticalLayoutGroup AvatarLayout;

        /// <summary>A row showing a <see cref="DifficultyItem"/>, navigatable only when enabled.</summary>
        public CardRow(DifficultyItem item, bool enabled, RectTransform divider, RowControl control = null)
        {
            Item = item;
            Navigatable = enabled ? item.Button : null;
            Divider = divider;
            Control = control;
            BaseHeight = item.GetComponent<LayoutElement>().preferredHeight;
        }

        /// <summary>A button row that can be focused by key and may wrap onto a second line.</summary>
        public CardRow(DifficultyItem item, bool enabled, RectTransform divider, string focusKey, bool wrapIfLong)
            : this(item, enabled, divider)
        {
            FocusKey = focusKey;
            WrapIfLong = wrapIfLong;
        }

        /// <summary>A profile row, whose avatar is refit whenever the card resizes.</summary>
        public CardRow(DifficultyItem item, RectTransform divider, VerticalLayoutGroup avatarLayout)
            : this(item, enabled: true, divider)
        {
            AvatarLayout = avatarLayout;
        }

        /// <summary>A row showing a toggle, which is always navigatable.</summary>
        public CardRow(ToggleControl toggle, RectTransform divider)
        {
            Navigatable = toggle.Toggle;
            Divider = divider;
            Control = toggle;
        }

        public bool IsStepper => Control is StepperControl;
    }

    /// <summary>
    /// What a row edits in place: a toggle's on state, or a stepper's value.
    /// </summary>
    internal abstract class RowControl
    {
    }

    internal sealed class ToggleControl : RowControl
    {
        public readonly ModifierItem Toggle;
        public readonly Func<bool> IsOn;

        public ToggleControl(ModifierItem toggle, Func<bool> isOn)
        {
            Toggle = toggle;
            IsOn = isOn;
        }
    }

    internal sealed class StepperControl : RowControl
    {
        public readonly Func<string> Value;
        public readonly Action<int> Stepped;

        public StepperControl(Func<string> value, Action<int> stepped)
        {
            Value = value;
            Stepped = stepped;
        }
    }

    /// <summary>
    /// Renders one band card's header, scrollable rows, selection, and collapse/dismiss animations.
    /// </summary>
    internal sealed class CardView : MonoBehaviour, IPointerClickHandler, IScrollHandler
    {
        public const float TWO_LINE_ROW_HEIGHT = 72f;
        internal static readonly Color READY_COLOR = new Color32(0x00, 0xD3, 0xFF, 0xFF);

        private const float ROW_HEIGHT = 52f;
        private const float WRAPPED_LINE_HEIGHT = TWO_LINE_ROW_HEIGHT - ROW_HEIGHT;
        private const string DIVIDER_NAME = "Divider";
        private const float FOCUSED_BORDER_BRIGHTNESS = 0.75f;
        private const float UNFOCUSED_BORDER_BRIGHTNESS = 0.5f;
        internal const float AVATAR_WIDTH_SHARE = 0.25f;
        private const float AVATAR_MARGIN = 6f;
        private const float AVATAR_EDGE = 6f;
        private const float SMALL_FONT_SIZE = 20f;
        private const float LABEL_FONT_SIZE = 18f;
        private const float VALUE_FONT_SIZE = 28f;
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

        [Header("Profile Avatars")]
        [SerializeField]
        private Sprite _profileGenericSprite;
        [SerializeField]
        private Sprite _profileBotSprite;

        private readonly List<CardRow> _rows = new();
        private readonly List<Texture2D> _avatarTextures = new();

        private CardHeaderView _header;
        private CardActivity _activity;
        private int _expandedBottomPadding;

        private CardRow _defaultRow;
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
            _header = new CardHeaderView(_headerLayout, _heading, _icon, _iconLayout, _avatarMask, _avatar, _activity);
            _expandedBottomPadding = _cardLayout.padding.bottom;

            _scroll.onValueChanged.AddListener(_ => UpdateScrollFade());
            _nav.SelectionChanged += OnNavSelectionChanged;
        }

        private void OnRectTransformDimensionsChange()
        {
            if (_header == null)
            {
                return;
            }

            foreach (var row in _rows)
            {
                if (row.AvatarLayout != null)
                {
                    FitAvatar(row);
                }
            }

            FitToggleCentering();
            _header.Fit(Width);
        }

        private void OnDestroy()
        {
            _card.DOKill();
            _nav.SelectionChanged -= OnNavSelectionChanged;
            _header.Release();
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

            _header.Show(headerText, headerProfile, isHeaderReady, Width);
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

            _rows.Add(new CardRow(label, enabled: false, FindDivider(label.transform)));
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

            _rows.Add(new CardRow(new ToggleControl(toggle, isOn), FindDivider(toggle.transform)));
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

            var item = CreateItem(prefab, header, body, picked);
            if (height.HasValue)
            {
                item.GetComponent<LayoutElement>().preferredHeight = height.Value;
            }

            EnableItem(item, enabled);
            if (bodyColor.HasValue)
            {
                item.SetBodyColor(bodyColor.Value);
            }

            return Track(new CardRow(item, enabled, FindDivider(item.transform), focusKey, wrapIfLong));
        }

        public CardRow AddProfileButton(YargProfile profile, Action picked)
        {
            var item = CreateItem(_profilePrefab, header: null, profile.Name, picked);
            EnableItem(item, enabled: true);

            if (profile.Avatar != null && profile.Avatar.IsValid)
            {
                var texture = profile.Avatar.LoadTexture(false);
                _avatarTextures.Add(texture);
                item.SetAvatar(CreateSquareSprite(texture), flipped: true);
            }
            else
            {
                item.SetAvatar(profile.IsBot ? _profileBotSprite : _profileGenericSprite, flipped: false);
            }

            var avatarLayout = item.GetComponent<VerticalLayoutGroup>();
            var row = Track(new CardRow(item, FindDivider(item.transform), avatarLayout));
            FitAvatar(row);
            return row;
        }

        public void AddStepper(string header, Func<string> value, Action<int> stepped)
        {
            var item = CreateItem(_stepperPrefab, header, FormatStepper(value()), picked: null);
            EnableItem(item, enabled: true);
            var row = Track(new CardRow(item, enabled: true, FindDivider(item.transform),
                new StepperControl(value, stepped)));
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
            var stepper = (StepperControl) row.Control;
            stepper.Stepped(direction);
            row.Item.SetBody(FormatStepper(stepper.Value()));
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

        /// <summary>
        /// Instantiates and initializes a row item. The caller finishes styling it, calls <see cref="EnableItem"/>,
        /// and then records it with <see cref="Track"/>.
        /// </summary>
        private DifficultyItem CreateItem(DifficultyItem prefab, string header, string body, Action picked)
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

            return item;
        }

        /// <summary>Makes the item interactable and navigatable, or greys it out.</summary>
        private void EnableItem(DifficultyItem item, bool enabled)
        {
            item.SetInteractable(enabled);
            if (enabled)
            {
                _nav.AddNavigatable(item.Button);
            }
        }

        private CardRow Track(CardRow row)
        {
            _rows.Add(row);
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

        /// <summary>Every row but the first draws a divider above it.</summary>
        private RectTransform FindDivider(Transform root)
        {
            return _rows.Count > 0 ? (RectTransform) root.Find(DIVIDER_NAME) : null;
        }

        private void RefreshToggles()
        {
            foreach (var row in _rows)
            {
                if (row.Control is ToggleControl toggle)
                {
                    toggle.Toggle.Active = toggle.IsOn();
                }
            }
        }

        private void FitToggleCentering()
        {
            bool centeredOnRow = _rows.TrueForAll(row =>
                row.Control is not ToggleControl toggle || toggle.Toggle.FitsCenteredOnRow());
            foreach (var row in _rows)
            {
                if (row.Control is ToggleControl toggle)
                {
                    toggle.Toggle.SetCenteredOnRow(centeredOnRow);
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

        internal static Sprite CreateSquareSprite(Texture2D texture)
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
