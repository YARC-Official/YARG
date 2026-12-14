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
    /// <summary>
    /// Renders one band card's header, scrollable rows, selection, and collapse/dismiss animations.
    /// </summary>
    internal sealed class CardView : MonoBehaviour, IPointerClickHandler, IScrollHandler
    {
        public const float TWO_LINE_ROW_HEIGHT = 72f;
        internal static readonly Color READY_COLOR = new Color32(0x00, 0xD3, 0xFF, 0xFF);

        private const float ROW_HEIGHT = 52f;
        internal const float WRAPPED_LINE_HEIGHT = TWO_LINE_ROW_HEIGHT - ROW_HEIGHT;
        private const string DIVIDER_NAME = "Divider";
        private const float FOCUSED_BORDER_BRIGHTNESS = 0.75f;
        private const float UNFOCUSED_BORDER_BRIGHTNESS = 0.5f;
        internal const float AVATAR_WIDTH_SHARE = 0.25f;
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

        private CardHeaderView _header;
        private CardActivity _activity;
        private int _expandedBottomPadding;

        private CardRow _defaultRow;
        private ItemCardRow _editing;
        private Tween _collapse;
        private bool _isLeaving;

        public bool IsCollapsing => _collapse != null && _collapse.IsActive();
        public float TopEdge => _card.anchoredPosition.y + _card.rect.height;
        public CardRow SelectedRow => FindRow(_nav.SelectedBehaviour);
        public ItemCardRow EditingRow => _editing;

        public RowRestore KeepSelection => RowRestore.SameScreen(SelectedRow?.Key, _editing?.Key);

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
                if (row is ItemCardRow itemRow && itemRow.AvatarLayout != null)
                {
                    CardLayout.FitAvatar(itemRow, Width);
                }
            }

            CardLayout.FitToggleCentering(_rows);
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
            _editing = null;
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

            _rows.Add(new ItemCardRow(label, key: null, enabled: false, FindDivider(label.transform)));
        }

        public void AddToggle(RowKey key, string label, Func<bool> isOn, Action<bool> toggled)
        {
            var toggle = Instantiate(_modifierPrefab, Rows);
            toggle.Initialize(label, isOn(), on =>
            {
                toggled(on);
                CardLayout.RefreshToggles(_rows);
            });
            toggle.CenterTitle();
            _nav.AddNavigatable(toggle);

            _rows.Add(new ToggleCardRow(toggle, key, FindDivider(toggle.transform), isOn));
        }

        public ItemCardRow AddButton(RowKey key, string body, Action picked, bool enabled = true) =>
            BuildButton(_itemPrefab, key, body, picked, enabled);

        public ItemCardRow AddTallButton(RowKey key, string body, Action picked, float height, bool enabled = true) =>
            BuildButton(_itemPrefab, key, body, picked, enabled, height: height);

        public ItemCardRow AddWrappingButton(RowKey key, string body, Action picked, string header = null) =>
            BuildButton(_itemPrefab, key, body, picked, enabled: true, wrapIfLong: true, header: header);

        public ItemCardRow AddScreenLinkButton(RowKey key, string body, Action picked, bool enabled = true,
            float? height = null, bool wrapIfLong = false, string header = null, Color? bodyColor = null) =>
            BuildButton(_itemPrefab, key, body, picked, enabled, height, wrapIfLong, header, bodyColor);

        public ItemCardRow AddSmallButton(RowKey key, string body, Action picked) =>
            BuildButton(_smallPrefab, key, body, picked, enabled: true);

        public ItemCardRow AddReadyButton(string body, Action picked) =>
            BuildButton(_readyPrefab, RowId.Ready, body, picked, enabled: true);

        public ItemCardRow AddInstrumentButton(RowKey key, string body, Action picked, bool enabled, float? height,
            bool wrapIfLong, string header, Color? bodyColor) =>
            BuildButton(_instrumentPrefab, key, body, picked, enabled, height, wrapIfLong, header, bodyColor);

        public ItemCardRow AddMeterButton(RowKey key, string body, Action picked) =>
            BuildButton(_meterPrefab, key, body, picked, enabled: true, wrapIfLong: true);

        private ItemCardRow BuildButton(DifficultyItem prefab, RowKey key, string body, Action picked, bool enabled,
            float? height = null, bool wrapIfLong = false, string header = null, Color? bodyColor = null)
        {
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

            return Track(new ItemCardRow(item, key, enabled, FindDivider(item.transform), wrapIfLong: wrapIfLong));
        }

        public ItemCardRow AddProfileButton(YargProfile profile, Action picked)
        {
            var key = new RowKey(RowId.Profile, profile);
            var item = CreateItem(_profilePrefab, header: null, profile.Name, picked);
            EnableItem(item, enabled: true);

            var texture = profile.Avatar != null && profile.Avatar.IsValid ? profile.Avatar.LoadTexture(false) : null;
            var avatarLayout = item.GetComponent<VerticalLayoutGroup>();
            var row = Track(new ItemCardRow(item, key, FindDivider(item.transform), avatarLayout, texture));
            if (texture != null)
            {
                item.SetAvatar(CardHeaderView.CreateSquareSprite(texture), flipped: true);
            }
            else
            {
                item.SetAvatar(profile.IsBot ? _profileBotSprite : _profileGenericSprite, flipped: false);
            }

            CardLayout.FitAvatar(row, Width);
            return row;
        }

        public void AddStepper(RowKey key, string header, Func<string> value, Action<int> stepped)
        {
            var item = CreateItem(_stepperPrefab, header, CardRow.FormatStepper(value()), picked: null);
            EnableItem(item, enabled: true);
            var row = Track(new ItemCardRow(item, key, enabled: true, FindDivider(item.transform),
                new StepperControl(value, stepped)));
            row.Item.AllowTinyText();
            row.Item.GetComponent<PointerClickRelay>().Clicked += row.StepFromClick;
        }

        public void MarkDefault(CardRow row) => _defaultRow = row;

        public void MarkCurrent(ItemCardRow row)
        {
            row.Item.SetTextColor(READY_COLOR);
            MarkDefault(row);
        }

        public void EndContent(RowRestore restore)
        {
            CardLayout.SizeDividers(_rows, GetComponentInParent<Canvas>().rootCanvas.scaleFactor);
            if (_nav.Count > 0)
            {
                SelectRow(FindRow(restore.Focus) ?? _defaultRow);
            }

            var editing = FindRow(restore.Editing);
            if (editing is ItemCardRow editingRow && editingRow.IsStepper)
            {
                BeginEditing(editingRow);
            }

            CardLayout.UpdateDividers(_rows, _nav.SelectedBehaviour);
            if (restore.IsNewScreen)
            {
                Rows.anchoredPosition = Vector2.zero;
            }
        }

        public void Select(RowKey key) => SelectRow(FindRow(key));

        public CardRow RowFor(RowKey key) => FindRow(key);

        public void SelectPrevious(bool isRepeat) => _nav.SelectPrevious(isRepeat);
        public void SelectNext(bool isRepeat) => _nav.SelectNext(isRepeat);
        public void ConfirmSelection() => _nav.ConfirmSelection();

        public void BeginEditing(ItemCardRow row)
        {
            _editing = row;
            row.Item.SetBodyColor(READY_COLOR);
        }

        public bool StopEditing()
        {
            if (_editing == null)
            {
                return false;
            }

            _editing.Item.SetBodyColor(null);
            _editing = null;
            return true;
        }

        public void Fit(bool collapsed)
        {
            _cardLayout.padding.bottom = collapsed ? CollapsedBottomPadding : _expandedBottomPadding;
            CardLayout.WrapLongRows(_rows, _card);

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
            CardLayout.FitToggleCentering(_rows);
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
                CardMotion.Rise(_card, offset);
            }
            else
            {
                CardMotion.Fall(_card, _viewportLayout, offset)
                    .OnUpdate(UpdateScrollFade)
                    .OnComplete(ScrollToSelection);
            }
        }

        public void RiseFromBelowScreen()
        {
            if (!_isLeaving)
            {
                CardMotion.Rise(_card, -OvershellStrip.SLIDE_DISTANCE);
            }
        }

        public void SlideDownAndCollapse(Action onComplete)
        {
            if (_isLeaving)
            {
                return;
            }

            _collapse = CardMotion.Collapse(_card, CollapsedHeight)
                .OnComplete(() =>
                {
                    _collapse = null;
                    _card.anchoredPosition = new Vector2(_card.anchoredPosition.x, 0f);
                    onComplete();
                });
        }

        public Tween SlideOut()
        {
            Leave();
            return CardMotion.SlideOffScreen(_card);
        }

        public void DismissAndDestroy(Action onComplete = null)
        {
            _nav.SelectionChanged -= OnNavSelectionChanged;
            Leave();
            CardMotion.SlideOffAndDestroy(_card, onComplete);
        }

        private void Leave()
        {
            _isLeaving = true;
            _canvasGroup.blocksRaycasts = false;
            _card.DOKill();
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

        private TRow Track<TRow>(TRow row)
            where TRow : CardRow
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

        private CardRow FindRow(RowKey? key)
        {
            if (!key.HasValue)
            {
                return null;
            }

            var wanted = key.Value;
            return _rows.Find(row => row.Key.HasValue && row.Key.Value.Equals(wanted));
        }

        /// <summary>Every row but the first draws a divider above it.</summary>
        private RectTransform FindDivider(Transform root)
        {
            return _rows.Count > 0 ? (RectTransform) root.Find(DIVIDER_NAME) : null;
        }

        private void OnNavSelectionChanged(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            bool fromMouse = origin == SelectionOrigin.Mouse;
            var row = FindRow(selected);
            if (row != _editing)
            {
                StopEditing();
            }

            SelectionChanged?.Invoke(row, fromMouse);
            CardLayout.UpdateDividers(_rows, _nav.SelectedBehaviour);
            if (!fromMouse)
            {
                ScrollToSelection();
            }
        }

        private void DestroyAvatarTextures()
        {
            foreach (var row in _rows)
            {
                if (row is ItemCardRow itemRow && itemRow.AvatarTexture != null)
                {
                    Destroy(itemRow.AvatarTexture);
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
    }
}
