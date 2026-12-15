using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Core.Audio;
using YARG.Core.Game;
using YARG.Core.IO;
using YARG.Gameplay.HUD;
using YARG.Helpers.Extensions;
using YARG.Menu.DifficultySelect;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Renders one band card: header, scrollable rows, selection, fitting, activity feedback, and
    /// collapse/dismiss animations. Row views are borrowed from the strip's pools; picking a row
    /// calls the card directly. The view owns which row is selected and which stepper is being
    /// edited, and handles the keys that only move or use that selection.
    /// </summary>
    internal sealed class CardView : MonoBehaviour, IPointerClickHandler, IScrollHandler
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
        private const float SMALL_FONT_SIZE = 20f;
        private const float SCROLLBAR_WIDTH = 15f;
        private const float SCROLLBAR_WIDTH_SHARE = 0.08f;
        private const int COLLAPSED_BOTTOM_PADDING_TRIM = 18;
        private const float SCROLL_EDGE_TOLERANCE = 0.5f;
        private const float ICON_SIZE = 38f;
        private const float HEADER_MARGIN = 40f;
        private const float HEADER_SPACING = 10f;
        private const float ICON_MIN_CARD_WIDTH = 110f;
        private const float AVATAR_MARGIN = 6f;
        private const float AVATAR_EDGE = 6f;
        private const float PUNCH_SCALE = 1.05f;
        private const float PUNCH_OUT_SECONDS = 0.08f;
        private const float PUNCH_BACK_SECONDS = 0.14f;
        private const float HOLD_SECONDS = 0.1f;
        private const float FADE_SECONDS = 0.08f;
        private const float MIC_GLOW_LEVEL = 0.25f;
        private const float MIC_FULL_SCALE_LEVEL = 0.9f;
        private const float MIC_MAX_PUNCH_SHARE = 0.5f;
        private const float NAME_TINT = 0.6f;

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

        private readonly List<RowView> _rows = new();
        private readonly Dictionary<RowView, MicDevice> _meterFills = new();

        private Card _cardModel;
        private MicMetering _metering;
        private RowPools _pools;
        private ScreenRows _screenRows;
        private DifficultyRing _ringTemplate;
        private Game _game;
        private int _expandedBottomPadding;

        private PlayerCardHeader _playerHeader;
        private Color _headingColor;
        private bool _hasHeaderImageToShow;
        private HeaderAvatar _headerAvatar;

        private Image _borderImage;
        private RectTransform _headerRect;
        private BorderColors _borderColors = new(Color.white, default);
        private Color _nameColor;
        private bool _controlHeld;
        private float _punchAmount;
        private float _micLevel;
        private float _micAmount;
        private Tween _holdTween;
        private Tween _punchTween;

        private RowView _defaultRow;
        private RowView _editing;
        private Tween _collapse;
        private Tween _fallTween;
        private bool _isLeaving;
        private bool _selectionFromMouse;

        public Card Card => _cardModel;
        public bool IsCollapsing => _collapse != null && _collapse.IsActive();
        public float TopEdge => _card.anchoredPosition.y + _card.rect.height;
        private RowView SelectedRow => FindRow(_nav.SelectedBehaviour);
        private RectTransform Rows => _scroll.content;
        private float Width => ((RectTransform) transform).rect.width;
        private int CollapsedBottomPadding => _expandedBottomPadding - COLLAPSED_BOTTOM_PADDING_TRIM;
        private float CollapsedHeight => _cardLayout.padding.top + CollapsedBottomPadding;

        private RowKey? SelectedRowKey => SelectedRow?.Shown?.Key;
        private RowKey? EditingRowKey => _editing?.Shown?.Key;

        private bool IsMicLit => _micLevel >= MIC_GLOW_LEVEL;
        private float MicAmount =>
            Mathf.InverseLerp(MIC_GLOW_LEVEL, MIC_FULL_SCALE_LEVEL, _micLevel) * MIC_MAX_PUNCH_SHARE;
        private bool IsHoldLit => _holdTween != null;
        private bool IsLit => IsHoldLit || _controlHeld || IsMicLit;
        private Color LitNameColor => Color.Lerp(_nameColor, _borderColors.Lit, NAME_TINT).WithAlpha(_nameColor.a);

        private void Awake()
        {
            Debug.Assert(
                _scroll.verticalScrollbar != null,
                "CardView needs a vertical scrollbar on its scroll rect prefab.");
            _borderImage = transform.Find("Card/Border")?.GetComponent<Image>();
            _headerRect = transform.Find("Card/Background/Header Gradient/Header Content") as RectTransform;
            _nameColor = _heading.color;
            if (_borderImage != null)
            {
                _borderColors = new BorderColors(_borderColors.Lit, _borderImage.color);
            }

            _playerHeader = new PlayerCardHeader(_heading, _icon);
            _headingColor = _heading.color;
            _expandedBottomPadding = _cardLayout.padding.bottom;
            _scroll.onValueChanged.AddListener(_ => UpdateScrollFade());
            _nav.SelectionChanged += OnNavSelectionChanged;
        }

        private void OnDisable()
        {
            _controlHeld = false;
            _micLevel = 0f;
            _micAmount = 0f;
            KillTweens();
            _punchAmount = 0f;
            if (_headerRect != null)
            {
                _headerRect.localScale = Vector3.one;
            }

            _heading.color = _nameColor;
            if (_borderImage != null)
            {
                _borderImage.color = _borderColors.Rest;
            }
        }

        private void OnDestroy()
        {
            _card.DOKill();
            _nav.SelectionChanged -= OnNavSelectionChanged;
            ReleaseHeader();
            DestroyAvatarTextures();
            KillTweens();
        }

        private void OnRectTransformDimensionsChange()
        {
            foreach (var row in _rows)
            {
                if (row.AvatarLayout != null)
                {
                    FitAvatar(row, Width);
                }
            }

            FitToggleCentering(_rows);
            FitHeader(Width);
        }

        private void Update()
        {
            if (_cardModel == null || _metering == null)
            {
                return;
            }

            foreach (var meter in _meterFills)
            {
                meter.Key.SetMeterLevel(_metering.LevelOf(meter.Value));
            }

            float level = _cardModel.Band.IsShowingCards && !_cardModel.IsJoining
                ? _metering.LevelOfPlayer(_cardModel.Player)
                : 0f;
            SetMicLevelInternal(level);
        }

        public void BindCard(Card card, MicMetering metering, RowPools pools, ScreenRows rows,
            DifficultyRing ringTemplate)
        {
            _cardModel = card;
            _metering = metering;
            _pools = pools;
            _screenRows = rows;
            _ringTemplate = ringTemplate;
            _game = card.Band.Game;
            card.Changed += OnCardChanged;
        }

        public void DisposeView()
        {
            if (_cardModel != null)
            {
                _cardModel.Changed -= OnCardChanged;
            }

            _card.DOKill();
        }

        public void SetFocused(bool focused, bool keyboardSuppressesFocus)
        {
            bool isFocused = _cardModel.Band.IsEverywhere ||
                (focused && !keyboardSuppressesFocus);
            var model = _cardModel;
            Color playerColor = model.IsJoining
                ? ProfileBorderColors.DefaultColor
                : ProfileBorderColors.ForProfile(model.Player.Profile.Id);
            SetBorderColors(playerColor, isFocused);
        }

        public void SetActivityLit(bool held, float micAmount)
        {
            _controlHeld = held;
            _micAmount = micAmount;
            ApplyHeaderScale();
            RefreshLit();
        }

        internal void SetControlHeld(bool isHeld)
        {
            if (!isActiveAndEnabled || _controlHeld == isHeld)
            {
                return;
            }

            SetActivityLit(
                held: isHeld,
                micAmount: _micAmount);
            if (!isHeld && _punchTween == null)
            {
                PunchBack();
                RefreshLit();
            }
        }

        public void Punch()
        {
            if (!isActiveAndEnabled)
            {
                return;
            }

            _holdTween?.Kill();
            _holdTween = DOVirtual.DelayedCall(HOLD_SECONDS, OnControlHoldElapsed)
                .SetUpdate(true)
                .SetLink(gameObject);
            PunchHeader();
            RefreshLit();
        }

        public bool Press(StripKey key)
        {
            bool endsEditing = key.Kind == KeyAction.Confirm ||
                key.Kind == KeyAction.Back ||
                key.Kind == KeyAction.Start;
            if (_editing != null && endsEditing)
            {
                EndEditing();
                return true;
            }

            switch (key.Kind)
            {
                case KeyAction.Up:
                    MoveSelection(
                        direction: -1,
                        isRepeat: key.IsHeldRepeat);
                    return true;
                case KeyAction.Down:
                    MoveSelection(
                        direction: 1,
                        isRepeat: key.IsHeldRepeat);
                    return true;
                case KeyAction.Left:
                    return StepSelectedStepper(-1);
                case KeyAction.Right:
                    return StepSelectedStepper(1);
                case KeyAction.Confirm:
                    Confirm();
                    return true;
                case KeyAction.Back:
                    _cardModel.Back();
                    return true;
                case KeyAction.Start:
                    _cardModel.ToggleExpanded();
                    return true;
                default:
                    return false;
            }
        }

        private void MoveSelection(int direction, bool isRepeat)
        {
            if (_editing != null)
            {
                _editing.Step(-direction);
                return;
            }

            if (direction < 0)
            {
                _nav.SelectPrevious(isRepeat);
            }
            else
            {
                _nav.SelectNext(isRepeat);
            }
        }

        private bool StepSelectedStepper(int direction)
        {
            var selected = SelectedRow;
            if (selected == null || !selected.IsStepper)
            {
                return false;
            }

            selected.Step(direction);
            return true;
        }

        private void Confirm()
        {
            if (_cardModel.Expand())
            {
                return;
            }

            var selected = SelectedRow;
            if (selected == null || !selected.IsStepper)
            {
                _nav.ConfirmSelection();
                return;
            }

            BeginEditing(selected);
        }

        private void EndEditing()
        {
            if (_editing == null)
            {
                return;
            }

            _editing.SetEditing(false);
            _editing = null;
        }

        internal void AnimateFromTopEdge(float topEdge)
        {
            if (_isLeaving)
            {
                return;
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_card);
            float offset = topEdge - _card.rect.height;
            if (offset <= 0f)
            {
                Rise(
                    card: _card,
                    offset: offset);
            }
            else
            {
                _fallTween = Fall(
                        card: _card,
                        viewportLayout: _viewportLayout,
                        offset: offset)
                    .OnUpdate(UpdateScrollFade)
                    .OnComplete(() =>
                    {
                        _fallTween = null;
                        ScrollToSelection();
                    });
            }
        }

        private void SlideDownAndCollapse(Action onComplete)
        {
            if (_isLeaving)
            {
                return;
            }

            _collapse = CollapseTween(
                    card: _card,
                    collapsedHeight: CollapsedHeight)
                .OnComplete(() =>
                {
                    _collapse = null;
                    _card.anchoredPosition = new Vector2(_card.anchoredPosition.x, 0f);
                    onComplete();
                });
        }

        internal Tween SlideOut()
        {
            Leave();
            return SlideOffScreen(_card);
        }

        internal void RiseFromBelowScreen()
        {
            if (!_isLeaving)
            {
                Rise(
                    card: _card,
                    offset: -StripView.SLIDE_DISTANCE);
            }
        }

        internal void DismissAndDestroy(Action onComplete = null)
        {
            _nav.SelectionChanged -= OnNavSelectionChanged;
            Leave();
            SlideOffAndDestroy(
                card: _card,
                onComplete: onComplete);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left ||
                eventData.pointerPressRaycast.gameObject == null ||
                _cardModel == null)
            {
                return;
            }

            var rowsRect = (RectTransform) _scroll.transform;
            bool onRows = RectTransformUtility.RectangleContainsScreenPoint(
                rowsRect,
                eventData.position,
                eventData.pressEventCamera);
            bool onHeader = !onRows;
            if (onHeader && _cardModel.Band.CanClickCards && _editing != null)
            {
                EndEditing();
                return;
            }

            _cardModel.ClickCard(onHeader);
        }

        public void OnScroll(PointerEventData eventData) => _scroll.OnScroll(eventData);

        private void OnCardChanged(Card card, CardUpdate update)
        {
            switch (update.Motion)
            {
                case CardMotion.FromTopEdge:
                    float topEdge = TopEdge;
                    Redraw(update);
                    AnimateFromTopEdge(topEdge);
                    break;
                case CardMotion.SlideDownThenShow:
                    if (update.NewScreen)
                    {
                        EndEditing();
                    }

                    SlideDownAndCollapse(() => Redraw(update));
                    break;
                default:
                    Redraw(update);
                    break;
            }
        }

        private void Redraw(CardUpdate update)
        {
            var restore = ChooseRowsToRestore(update);
            var content = _screenRows.For(_cardModel);
            BeginContent(content.Header);
            _meterFills.Clear();
            foreach (var shown in content.Rows)
            {
                var row = Render(shown);
                if (shown.IsCurrent && row.Item != null)
                {
                    MarkCurrent(row);
                }
                else if (shown.IsDefault)
                {
                    _defaultRow = row;
                }

                if (shown.Kind == RowKind.Instrument && shown.RingInstruments != null && row.Item != null)
                {
                    RenderRings(
                        row: row,
                        shown: shown);
                }

                if (shown.Kind == RowKind.Meter && shown.Pick.Mic.Held is MicDevice micDevice)
                {
                    _meterFills[row] = micDevice;
                }
            }

            EndContent(
                restore: restore,
                newScreen: update.NewScreen);
            Fit();
        }

        private RowsToRestore ChooseRowsToRestore(CardUpdate update)
        {
            if (update.NewScreen)
            {
                return new RowsToRestore(
                    selected: update.SelectRow,
                    editing: null);
            }

            return new RowsToRestore(
                selected: update.SelectRow ?? SelectedRowKey,
                editing: EditingRowKey);
        }

        private void BeginContent(ShownHeader header)
        {
            if (_collapse != null)
            {
                _collapse.Kill();
                _collapse = null;
                _card.anchoredPosition = new Vector2(_card.anchoredPosition.x, 0f);
            }

            _nav.ClearNavigatables();
            DestroyAvatarTextures();
            ReturnAllRows();
            _defaultRow = null;
            _editing = null;
            ShowHeader(header);
        }

        private void EndContent(RowsToRestore restore, bool newScreen)
        {
            var rootCanvas = GetComponentInParent<Canvas>()?.rootCanvas;
            Debug.Assert(rootCanvas != null, "CardView needs an ancestor Canvas on the card prefab.");
            SizeDividers(
                rows: _rows,
                canvasScale: rootCanvas.scaleFactor);
            if (_nav.Count > 0)
            {
                SelectRowInternal(FindRow(restore.Selected) ?? _defaultRow);
            }

            var editing = FindRow(restore.Editing);
            if (editing != null && editing.IsStepper)
            {
                BeginEditing(editing);
            }

            UpdateDividers(
                rows: _rows,
                selected: _nav.SelectedBehaviour);
            if (newScreen)
            {
                Rows.anchoredPosition = Vector2.zero;
            }
        }

        private void MarkCurrent(RowView row)
        {
            row.Item.SetTextColor(READY_COLOR);
            _defaultRow = row;
        }

        private void BeginEditing(RowView row)
        {
            _editing = row;
            row.SetEditing(true);
        }

        public void Fit()
        {
            _cardLayout.padding.bottom = _cardModel.IsCollapsed ? CollapsedBottomPadding : _expandedBottomPadding;
            WrapLongRows(
                rows: _rows,
                card: _card);
            LayoutRebuilder.ForceRebuildLayoutImmediate(Rows);
            float contentHeight = LayoutUtility.GetPreferredHeight(Rows);
            float maxCardHeight = ((RectTransform) transform.parent).rect.height;
            float maxHeight = Mathf.Max(ROW_HEIGHT, maxCardHeight - _cardLayout.padding.vertical);
            _fallTween?.Kill();
            _fallTween = null;
            _viewportLayout.preferredHeight = Mathf.Min(contentHeight, maxHeight);
            FitScrollbar(
                contentHeight: contentHeight,
                maxHeight: maxHeight);
            LayoutRebuilder.ForceRebuildLayoutImmediate(_card);
            FitToggleCentering(_rows);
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

        private void SetBorderColors(Color playerColor, bool focused)
        {
            float brightness = focused ? FOCUSED_BORDER_BRIGHTNESS : UNFOCUSED_BORDER_BRIGHTNESS;
            var restColor = (playerColor * brightness).WithAlpha(playerColor.a);
            _borderColors = new BorderColors(playerColor, restColor);
            if (IsLit)
            {
                ShowLit();
                return;
            }

            KillBorderTween();
            if (_borderImage != null)
            {
                _borderImage.color = restColor;
            }
        }

        private void SetMicLevelInternal(float level)
        {
            if (!isActiveAndEnabled)
            {
                _micLevel = 0f;
                _micAmount = 0f;
                return;
            }

            bool wasMicLit = IsMicLit;
            _micLevel = level;
            _micAmount = MicAmount;
            ApplyHeaderScale();
            if (IsMicLit == wasMicLit)
            {
                return;
            }

            RefreshLit();
        }

        private void OnControlHoldElapsed()
        {
            _holdTween = null;
            RefreshLit();
        }

        private void OnPunchOutComplete()
        {
            _punchTween = null;
            if (!_controlHeld)
            {
                PunchBack();
            }
        }

        private float GetPunchAmount() => _punchAmount;

        private void SetPunchAmount(float amount)
        {
            _punchAmount = amount;
            ApplyHeaderScale();
        }

        private void ApplyHeaderScale()
        {
            if (_headerRect == null)
            {
                return;
            }

            float amount = Mathf.Max(_punchAmount, _micAmount);
            float scale = Mathf.LerpUnclamped(1f, PUNCH_SCALE, amount);
            _headerRect.localScale = Vector3.one * scale;
        }

        private void PunchHeader()
        {
            _punchTween?.Kill();
            _punchTween = DOTween.To(GetPunchAmount, SetPunchAmount, 1f, PUNCH_OUT_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(gameObject)
                .OnComplete(OnPunchOutComplete);
        }

        private void PunchBack()
        {
            _punchTween = DOTween.To(GetPunchAmount, SetPunchAmount, 0f, PUNCH_BACK_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(gameObject)
                .OnComplete(() => _punchTween = null);
        }

        private void RefreshLit()
        {
            if (IsLit)
            {
                ShowLit();
                return;
            }

            FadeLit();
        }

        private void ShowLit()
        {
            KillNameTween();
            KillBorderTween();
            _heading.color = LitNameColor;
            if (_borderImage != null)
            {
                _borderImage.color = _borderColors.Lit;
            }
        }

        private void FadeLit()
        {
            KillNameTween();
            KillBorderTween();
            _heading.DOColor(_nameColor, FADE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(gameObject);
            if (_borderImage != null)
            {
                _borderImage.DOColor(_borderColors.Rest, FADE_SECONDS)
                    .SetEase(Ease.OutCubic)
                    .SetUpdate(true)
                    .SetLink(gameObject);
            }
        }

        private void KillNameTween() => _heading.DOKill();

        private void KillBorderTween()
        {
            if (_borderImage != null)
            {
                _borderImage.DOKill();
            }
        }

        private void KillTweens()
        {
            KillNameTween();
            KillBorderTween();
            _holdTween?.Kill();
            _holdTween = null;
            _punchTween?.Kill();
            _punchTween = null;
        }

        private void Leave()
        {
            _isLeaving = true;
            _canvasGroup.blocksRaycasts = false;
            _card.DOKill();
        }

        private void SelectRowInternal(RowView row)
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

        private RowView FindRow(RowKey? key)
        {
            if (!key.HasValue)
            {
                return null;
            }

            var wanted = key.Value;
            return _rows.Find(row => row.Shown != null && row.Shown.Key.HasValue &&
                row.Shown.Key.Value.Equals(wanted));
        }

        private RowView FindRow(NavigatableBehaviour navigatable)
        {
            if (navigatable == null)
            {
                return null;
            }

            return _rows.Find(row => row.Navigatable == navigatable);
        }

        private void OnNavSelectionChanged(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            var row = FindRow(selected);
            if (row != _editing)
            {
                EndEditing();
            }

            _selectionFromMouse = origin == SelectionOrigin.Mouse;
            row?.PointerEnter();
            UpdateDividers(
                rows: _rows,
                selected: _nav.SelectedBehaviour);
            if (origin != SelectionOrigin.Mouse)
            {
                ScrollToSelection();
            }
        }

        private void OnRowHoverEntered(RowView row) =>
            _cardModel.HoverRow(
                row: row.Shown?.Key,
                fromMouse: _selectionFromMouse);

        private void OnRowPicked(RowView row) =>
            _cardModel.Pick(
                pick: row.Shown.Pick,
                stepDirection: 0,
                toggleOn: false);

        private void OnRowStepped(RowView row, int direction) =>
            _cardModel.Pick(
                pick: row.Shown.Pick,
                stepDirection: direction,
                toggleOn: false);

        private void DestroyAvatarTextures()
        {
            foreach (var row in _rows)
            {
                if (row.AvatarSprite != null)
                {
                    Destroy(row.AvatarSprite);
                }

                if (row.AvatarTexture != null)
                {
                    Destroy(row.AvatarTexture);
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

            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                _scroll.viewport,
                selected.transform);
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

        private RowView Render(ShownRow shown)
        {
            return shown.Kind switch
            {
                RowKind.Label => RenderLabel(shown),
                RowKind.Toggle => RenderToggle(shown),
                RowKind.ReadyButton => RenderButton(
                    prefab: _readyPrefab,
                    shown: shown),
                RowKind.SmallButton => RenderSmallButton(shown),
                RowKind.Instrument => RenderButton(
                    prefab: _instrumentPrefab,
                    shown: shown),
                RowKind.Profile => RenderProfile(shown),
                RowKind.Stepper => RenderStepper(shown),
                RowKind.Meter => RenderButton(
                    prefab: _meterPrefab,
                    shown: shown),
                _ => RenderButton(
                    prefab: _itemPrefab,
                    shown: shown),
            };
        }

        private RowView RentRow(GameObject template)
        {
            var row = _pools.Borrow(
                template: template,
                parent: _scroll.content);
            row.Picked += OnRowPicked;
            row.Stepped += OnRowStepped;
            row.HoverEntered += OnRowHoverEntered;
            return row;
        }

        private RowView Track(RowView row, ShownRow shown)
        {
            row.BindRow(
                row: shown,
                cardWidth: Width);
            if (_rows.Count == 0)
            {
                row.Divider = null;
            }

            _rows.Add(row);
            return row;
        }

        private void ReturnAllRows()
        {
            foreach (var row in _rows)
            {
                row.Picked -= OnRowPicked;
                row.Stepped -= OnRowStepped;
                row.HoverEntered -= OnRowHoverEntered;
                row.ReturnToPool(_pools);
            }

            _rows.Clear();
        }

        private RowView RenderLabel(ShownRow shown)
        {
            var labelRow = RentRow(
                template: _itemPrefab.gameObject);
            var item = labelRow.Item;
            item.InitializeAsTitle(shown.Body);
            item.UseCompactText(SMALL_FONT_SIZE);
            if (shown.BodyColor.HasValue)
            {
                item.SetTextColor(shown.BodyColor.Value);
            }

            if (shown.WrapIfLong)
            {
                item.UseWrappedText();
            }

            if (shown.BaseHeight.HasValue)
            {
                item.GetComponent<LayoutElement>().preferredHeight = shown.BaseHeight.Value;
            }

            return Track(
                row: labelRow,
                shown: shown);
        }

        private RowView RenderToggle(ShownRow shown)
        {
            var row = RentRow(
                template: _modifierPrefab.gameObject);
            var toggle = row.Toggle;
            toggle.Initialize(
                title: shown.Body,
                active: shown.ToggleOn,
                activeChangedCallback: on => _cardModel.Pick(
                    pick: shown.Pick,
                    stepDirection: 0,
                    toggleOn: on));
            toggle.CenterTitle();
            _nav.AddNavigatable(toggle);
            return Track(
                row: row,
                shown: shown);
        }

        private RowView RenderSmallButton(ShownRow shown)
        {
            var row = RenderButton(
                prefab: _smallPrefab,
                shown: shown);
            if (shown.AccentColor.HasValue)
            {
                row.Item.SetAccentColors(
                    textColor: shown.AccentColor.Value,
                    selectedTextColor: shown.SelectedAccentColor ?? Color.white);
            }

            return row;
        }

        private RowView RenderProfile(ShownRow shown)
        {
            var profile = shown.Pick.Profile;
            var row = RentRow(
                template: _profilePrefab.gameObject);
            var item = row.Item;
            item.Initialize(
                body: shown.Body,
                action: () => row.Pick());
            EnableItem(
                item: item,
                enabled: true);
            var texture = _game.AvatarTextureFor(profile);
            var avatarSprite = texture != null ? CreateSquareSprite(texture) : null;
            row.AvatarLayout = item.GetComponent<VerticalLayoutGroup>();
            row.AvatarTexture = texture;
            row.AvatarSprite = avatarSprite;
            Track(
                row: row,
                shown: shown);
            if (avatarSprite != null)
            {
                item.SetAvatar(
                    sprite: avatarSprite,
                    flipped: true);
            }
            else
            {
                item.SetAvatar(
                    sprite: profile.IsBot ? _profileBotSprite : _profileGenericSprite,
                    flipped: false);
            }

            FitAvatar(
                row: row,
                cardWidth: Width);
            return row;
        }

        private RowView RenderStepper(ShownRow shown)
        {
            var row = RentRow(
                template: _stepperPrefab.gameObject);
            var item = row.Item;
            InitializeItem(
                item: item,
                header: shown.Header,
                body: RowView.FormatStepper(shown.StepperText),
                picked: null);
            EnableItem(
                item: item,
                enabled: true);
            Track(
                row: row,
                shown: shown);
            if (shown.AllowTinyText)
            {
                item.AllowTinyText();
            }

            row.SubscribeRelay();
            return row;
        }

        private RowView RenderButton(DifficultyItem prefab, ShownRow shown)
        {
            var row = RentRow(
                template: prefab.gameObject);
            var item = row.Item;
            InitializeItem(
                item: item,
                header: shown.Header,
                body: shown.Body,
                picked: () => row.Pick());
            if (shown.BaseHeight.HasValue)
            {
                item.GetComponent<LayoutElement>().preferredHeight = shown.BaseHeight.Value;
            }

            EnableItem(
                item: item,
                enabled: shown.IsEnabled);
            if (shown.BodyColor.HasValue)
            {
                item.SetBodyColor(shown.BodyColor.Value);
            }

            if (shown.AllowTinyText)
            {
                item.AllowTinyText();
            }

            return Track(
                row: row,
                shown: shown);
        }

        private static void InitializeItem(DifficultyItem item, string header, string body, Action picked)
        {
            if (header == null)
            {
                item.Initialize(
                    body: body,
                    action: () => picked?.Invoke());
            }
            else
            {
                item.Initialize(
                    header: header,
                    body: body,
                    action: () => picked?.Invoke());
                item.UseCompactText(
                    headerSize: LABEL_FONT_SIZE,
                    bodySize: VALUE_FONT_SIZE);
            }
        }

        private void EnableItem(DifficultyItem item, bool enabled)
        {
            item.SetInteractable(enabled);
            if (enabled)
            {
                _nav.AddNavigatable(item.Button);
            }
        }

        private void RenderRings(RowView row, ShownRow shown)
        {
            var itemRings = row.Item.GetComponent<DifficultyItemRings>();
            Debug.Assert(itemRings != null, "Instrument rows need DifficultyItemRings on the instrument prefab.");
            itemRings.ShowInstrumentTiers(
                template: _ringTemplate,
                instruments: shown.RingInstruments,
                currentInstrument: shown.RingSelected,
                song: shown.RingSong);
        }

        private void ShowHeader(ShownHeader header)
        {
            string text = header.Heading;
            if (header.Profile != null)
            {
                ShowProfileImage(header.Profile);
                text = header.Profile.Name;
            }

            _heading.text = text;
            bool isReadyProfile = header.Profile != null && header.IsReady;
            var headingColor = isReadyProfile ? READY_COLOR : _headingColor;
            _nameColor = headingColor;
            KillNameTween();
            _heading.color = IsLit ? LitNameColor : _nameColor;
            _heading.gameObject.SetActive(!string.IsNullOrEmpty(text));
            _hasHeaderImageToShow = header.Profile != null &&
                (_icon.sprite != null || _headerAvatar != null);
            FitHeader(Width);
        }

        private void FitHeader(float width)
        {
            _icon.gameObject.SetActive(_hasHeaderImageToShow && width >= ICON_MIN_CARD_WIDTH);
            float iconScale = Mathf.Clamp01(width * AVATAR_WIDTH_SHARE / ICON_SIZE);
            float iconSize = ICON_SIZE * iconScale;
            _iconLayout.minWidth = iconSize;
            _iconLayout.minHeight = iconSize;
            _iconLayout.preferredWidth = iconSize;
            _iconLayout.preferredHeight = iconSize;
            _icon.rectTransform.sizeDelta = new Vector2(iconSize, iconSize);
            float spacingScale = iconScale * iconScale;
            _headerLayout.spacing = HEADER_SPACING * spacingScale;
            _playerHeader.Fit(
                cardWidth: width,
                margin: HEADER_MARGIN * spacingScale);
        }

        private void ReleaseHeader()
        {
            _playerHeader.ReleaseIcon();
            ReleaseHeaderAvatar();
        }

        private void ShowProfileImage(YargProfile profile)
        {
            var avatar = profile.Avatar;
            bool profileHasAvatar = avatar != null && avatar.IsValid;
            if (!profileHasAvatar)
            {
                ReleaseHeaderAvatar();
                _avatarMask.SetActive(false);
                _icon.enabled = true;
                _icon.sprite = _game.ModeIconFor(profile.GameMode);
                return;
            }

            if (avatar != _headerAvatar?.Source)
            {
                ReleaseHeaderAvatar();
                _headerAvatar = new HeaderAvatar(
                    source: avatar,
                    sprite: CreateSquareSprite(avatar.LoadTexture(false)));
            }

            _playerHeader.ReleaseIcon();
            _icon.enabled = false;
            _avatar.sprite = _headerAvatar.Sprite;
            _avatarMask.SetActive(true);
        }

        private void ReleaseHeaderAvatar()
        {
            if (_headerAvatar == null)
            {
                return;
            }

            _avatar.sprite = null;
            Destroy(_headerAvatar.Sprite.texture);
            Destroy(_headerAvatar.Sprite);
            _headerAvatar = null;
        }

        private static Sprite CreateSquareSprite(Texture2D texture)
        {
            float side = Mathf.Min(texture.width, texture.height);
            var square = new Rect(
                x: (texture.width - side) / 2f,
                y: (texture.height - side) / 2f,
                width: side,
                height: side);
            return Sprite.Create(
                texture: texture,
                rect: square,
                pivot: new Vector2(0.5f, 0.5f));
        }

        private static void FitAvatar(RowView row, float cardWidth)
        {
            float fullSize = row.BaseHeight - AVATAR_EDGE * 2f;
            float size = Mathf.Min(fullSize, cardWidth * AVATAR_WIDTH_SHARE);
            float scale = size / fullSize;
            float edge = AVATAR_EDGE * 2f * scale;
            float gap = AVATAR_MARGIN * scale;
            row.Item.FitAvatar(
                rowHeight: row.BaseHeight,
                size: size,
                margin: edge);
            int horizontalPadding = Mathf.CeilToInt(edge + size + gap);
            row.AvatarLayout.padding = new RectOffset(horizontalPadding, horizontalPadding, 0, 0);
        }

        private void WrapLongRows(List<RowView> rows, RectTransform card)
        {
            if (!rows.Exists(row => row.WrapIfLong))
            {
                return;
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(card);
            foreach (var row in rows)
            {
                if (!row.WrapIfLong)
                {
                    continue;
                }

                bool wrapped = row.Item.WrapIfLong();
                float height = row.BaseHeight + (wrapped ? WRAPPED_LINE_HEIGHT : 0f);
                row.Item.GetComponent<LayoutElement>().preferredHeight = height;
            }
        }

        private static void SizeDividers(List<RowView> rows, float canvasScale)
        {
            float thickness = 1f / canvasScale;
            foreach (var row in rows)
            {
                if (row.Divider != null)
                {
                    row.Divider.offsetMin = new Vector2(0f, -thickness);
                }
            }
        }

        private static void UpdateDividers(List<RowView> rows, UnityEngine.Object selected)
        {
            int selectedIndex = rows.FindIndex(row => row.Navigatable == selected);
            for (int i = 0; i < rows.Count; i++)
            {
                var divider = rows[i].Divider;
                if (divider != null)
                {
                    divider.gameObject.SetActive(i != selectedIndex && i != selectedIndex + 1);
                }
            }
        }

        private static void FitToggleCentering(List<RowView> rows)
        {
            bool allTogglesFitCenteredOnRow = rows.TrueForAll(row =>
                row.Toggle == null || row.Toggle.FitsCenteredOnRow());
            foreach (var row in rows)
            {
                row.Toggle?.SetCenteredOnRow(allTogglesFitCenteredOnRow);
            }
        }

        private static Tween Rise(RectTransform card, float offset)
        {
            card.DOKill();
            card.anchoredPosition = new Vector2(card.anchoredPosition.x, offset);
            var rise = card.DOAnchorPosY(0f, StripView.SLIDE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(card.gameObject);
            return StartAfterRedrawFrame(
                tween: rise,
                card: card);
        }

        private static Tween StartAfterRedrawFrame(Tween tween, RectTransform card)
        {
            tween.Pause();
            DOVirtual.DelayedCall(0f, () => tween.Play(), ignoreTimeScale: true)
                .SetTarget(card)
                .SetLink(card.gameObject);
            return tween;
        }

        private static Tween Fall(RectTransform card, LayoutElement viewportLayout, float offset)
        {
            card.DOKill();
            card.anchoredPosition = new Vector2(card.anchoredPosition.x, 0f);
            float targetHeight = viewportLayout.preferredHeight;
            viewportLayout.preferredHeight = targetHeight + offset;
            LayoutRebuilder.ForceRebuildLayoutImmediate(card);
            var fall = DOTween.To(
                () => viewportLayout.preferredHeight,
                height =>
                {
                    viewportLayout.preferredHeight = height;
                    LayoutRebuilder.ForceRebuildLayoutImmediate(card);
                },
                targetHeight,
                StripView.SLIDE_SECONDS)
                .SetTarget(card)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(card.gameObject);
            return StartAfterRedrawFrame(
                tween: fall,
                card: card);
        }

        private static Tween CollapseTween(RectTransform card, float collapsedHeight)
        {
            card.DOKill();
            return card.DOAnchorPosY(collapsedHeight - card.rect.height, StripView.SLIDE_SECONDS)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(card.gameObject);
        }

        private static Tween SlideOffScreen(RectTransform card)
        {
            card.DOKill();
            return card.DOAnchorPosY(-StripView.SLIDE_DISTANCE, StripView.SLIDE_SECONDS)
                .SetEase(Ease.InCubic)
                .SetUpdate(true);
        }

        private static void SlideOffAndDestroy(RectTransform card, Action onComplete)
        {
            SlideOffScreen(card)
                .SetLink(card.gameObject)
                .OnComplete(() =>
                {
                    Destroy(card.gameObject);
                    onComplete?.Invoke();
                });
        }

        private sealed class HeaderAvatar
        {
            public readonly YARGImage Source;
            public readonly Sprite Sprite;

            public HeaderAvatar(YARGImage source, Sprite sprite)
            {
                Source = source;
                Sprite = sprite;
            }
        }

        private readonly struct RowsToRestore
        {
            public readonly RowKey? Selected;
            public readonly RowKey? Editing;

            public RowsToRestore(RowKey? selected, RowKey? editing)
            {
                Selected = selected;
                Editing = editing;
            }
        }

        private readonly struct BorderColors
        {
            public readonly Color Lit;
            public readonly Color Rest;

            public BorderColors(Color lit, Color rest)
            {
                Lit = lit;
                Rest = rest;
            }
        }
    }
}
