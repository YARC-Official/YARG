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
using YARG.Core.Audio;
using YARG.Menu.DifficultySelect;
using YARG.Menu.Navigation;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Renders one band card's header, scrollable rows, selection, and collapse/dismiss animations. Row creation
    /// belongs to <see cref="CardRowFactory"/> (exposed as <see cref="RowFactory"/> for the screen builders);
    /// selection, layout fitting, and animation stay here.
    /// </summary>
    internal sealed class CardPresenter : MonoBehaviour, IPointerClickHandler, IScrollHandler
    {
        public const float TWO_LINE_ROW_HEIGHT = 72f;
        internal static readonly Color READY_COLOR = new Color32(0x00, 0xD3, 0xFF, 0xFF);

        private const float ROW_HEIGHT = 52f;
        internal const float WRAPPED_LINE_HEIGHT = TWO_LINE_ROW_HEIGHT - ROW_HEIGHT;
        private const float FOCUSED_BORDER_BRIGHTNESS = 0.75f;
        private const float UNFOCUSED_BORDER_BRIGHTNESS = 0.5f;
        internal const float AVATAR_WIDTH_SHARE = 0.25f;
        internal const float LABEL_FONT_SIZE = 18f;
        internal const float VALUE_FONT_SIZE = 28f;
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
        private CardActivityView _activity;
        private CardRowFactory _rowFactory;
        private int _expandedBottomPadding;

        private readonly Dictionary<LevelFill, MicDevice> _meterFills = new();

        private CardRow _defaultRow;
        private ItemCardRow _editing;
        private CardState _model;
        private StripPresenter _stripPresenter;
        private Tween _collapse;
        private bool _isLeaving;

        public bool IsCollapsing => _collapse != null && _collapse.IsActive();
        public float TopEdge => _card.anchoredPosition.y + _card.rect.height;
        public CardRow SelectedRow => FindRow(_nav.SelectedBehaviour);
        public ItemCardRow EditingRow => _editing;

        public RowRestore KeepSelection => RowRestore.SameScreen(SelectedRow?.Key, _editing?.Key);

        internal CardRowFactory RowFactory => _rowFactory;

        public event Action<bool> Clicked;
        public event Action<CardRow, bool> SelectionChanged;
        public event Action<RowAction> RowActionRequested;

        private RectTransform Rows => _scroll.content;
        private float Width => ((RectTransform) transform).rect.width;
        private int CollapsedBottomPadding =>
            _expandedBottomPadding - COLLAPSED_BOTTOM_PADDING_TRIM;
        private float CollapsedHeight => _cardLayout.padding.top + CollapsedBottomPadding;

        private void Awake()
        {
            _activity = GetComponent<CardActivityView>();
            Debug.Assert(_activity != null, "CardPresenter needs a sibling CardActivityView on the card prefab.");
            Debug.Assert(
                _scroll.verticalScrollbar != null,
                "CardPresenter needs a vertical scrollbar on its scroll rect prefab.");
            _header = new CardHeaderView(_headerLayout, _heading, _icon, _iconLayout, _avatarMask, _avatar, _activity);
            _rowFactory = new CardRowFactory(
                rowsParent: _scroll.content,
                nav: _nav,
                rows: _rows,
                cardRoot: (RectTransform) transform,
                itemPrefab: _itemPrefab,
                smallPrefab: _smallPrefab,
                readyPrefab: _readyPrefab,
                profilePrefab: _profilePrefab,
                instrumentPrefab: _instrumentPrefab,
                stepperPrefab: _stepperPrefab,
                meterPrefab: _meterPrefab,
                modifierPrefab: _modifierPrefab,
                profileGenericSprite: _profileGenericSprite,
                profileBotSprite: _profileBotSprite);
            _expandedBottomPadding = _cardLayout.padding.bottom;
            _rowFactory.RowPicked += OnRowPicked;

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

        public void Bind(CardState model, StripPresenter stripPresenter)
        {
            _model = model;
            _stripPresenter = stripPresenter;
            _rowFactory.PoolOwner = stripPresenter;
        }

        public void ShowContent(ScreenContent content, RowRestore restore)
        {
            BeginContent(content.Header);
            _meterFills.Clear();
            foreach (var info in content.Rows)
            {
                var row = _rowFactory.Render(info);
                if (info.IsCurrent && row is ItemCardRow currentRow)
                {
                    MarkCurrent(currentRow);
                }
                else if (info.IsDefault)
                {
                    MarkDefault(row);
                }

                if (info.Kind == RowKind.Instrument && info.RingInstruments != null &&
                    row is ItemCardRow instrumentRow)
                {
                    RenderRings(instrumentRow, info);
                }

                if (info.Kind == RowKind.Meter && info.Action.Mic is MicDevice micDevice &&
                    row is ItemCardRow meterRow)
                {
                    TrackMeterFill(meterRow, micDevice);
                }
            }

            EndContent(restore);
        }

        public void UpdateMeterFills(MicMeterService microphones)
        {
            foreach (var meter in _meterFills)
            {
                meter.Key.SetLevel(microphones.LevelOf(meter.Value)?.Level ?? 0f);
            }
        }

        public void SetMeterLevel(MicDevice device, float level)
        {
            foreach (var meter in _meterFills)
            {
                if (meter.Value == device)
                {
                    meter.Key.SetLevel(level);
                }
            }
        }

        private void OnRowPicked(RowAction action)
        {
            action.Card = _model;
            RowActionRequested?.Invoke(action);
        }

        private void RenderRings(ItemCardRow row, RowInfo info)
        {
            var itemRings = row.Item.GetComponent<DifficultyItemRings>();
            Debug.Assert(itemRings != null, "Instrument rows need DifficultyItemRings on the instrument prefab.");
            itemRings.ShowInstrumentTiers(
                _stripPresenter.RingTemplate,
                info.RingInstruments,
                info.RingSelected,
                info.RingSong);
        }

        private void TrackMeterFill(ItemCardRow row, MicDevice device)
        {
            var meter = row.Item.GetComponent<LevelFill>();
            Debug.Assert(meter != null, "Meter rows need a LevelFill on the meter prefab.");
            _meterFills[meter] = device;
        }

        public void ShowHeader(HeaderInfo header)
        {
            _header.Show(
                text: header.Heading,
                profile: header.Profile,
                isReady: header.IsReady,
                width: Width);
        }

        public void ResetForPool() => _rowFactory.ReturnAllRows();

        public void FitCard(bool collapsed) => Fit(collapsed);

        public void BeginContent(HeaderInfo header)
        {
            if (_collapse != null)
            {
                _collapse.Kill();
                _collapse = null;
                _card.anchoredPosition = new Vector2(_card.anchoredPosition.x, 0f);
            }

            _nav.ClearNavigatables();
            DestroyAvatarTextures();
            ResetForPool();
            _defaultRow = null;
            _editing = null;

            ShowHeader(header);
        }

        public void MarkDefault(CardRow row) => _defaultRow = row;

        public void MarkCurrent(ItemCardRow row)
        {
            row.Item.SetTextColor(READY_COLOR);
            MarkDefault(row);
        }

        public void EndContent(RowRestore restore)
        {
            var rootCanvas = GetComponentInParent<Canvas>()?.rootCanvas;
            Debug.Assert(rootCanvas != null, "CardPresenter needs an ancestor Canvas on the card prefab.");
            CardLayout.SizeDividers(_rows, rootCanvas.scaleFactor);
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

            FitScrollbar(contentHeight: contentHeight, maxHeight: maxHeight);

            LayoutRebuilder.ForceRebuildLayoutImmediate(_card);
            CardLayout.FitToggleCentering(_rows);
            ScrollToSelection();
            UpdateScrollFade();
        }

        private void FitScrollbar(float contentHeight, float maxHeight)
        {
            var scrollbar = (RectTransform) _scroll.verticalScrollbar.transform;
            float scrollbarWidth = Mathf.Min(SCROLLBAR_WIDTH, Width * SCROLLBAR_WIDTH_SHARE);
            scrollbar.sizeDelta = new Vector2(scrollbarWidth, scrollbar.sizeDelta.y);
            _rowLayout.padding.right = contentHeight > maxHeight ? Mathf.CeilToInt(scrollbarWidth) : 0;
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
                CardMotion.Rise(_card, -StripPresenter.SLIDE_DISTANCE);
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
                if (row is ItemCardRow itemRow)
                {
                    if (itemRow.AvatarSprite != null)
                    {
                        Destroy(itemRow.AvatarSprite);
                    }

                    if (itemRow.AvatarTexture != null)
                    {
                        Destroy(itemRow.AvatarTexture);
                    }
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
