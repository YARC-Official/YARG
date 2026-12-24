using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Player;
using YARG.Settings;

namespace YARG.Gameplay.HUD
{
    public readonly struct PlayerMenuItem
    {
        public string     Label     { get; }
        public Action     OnConfirm { get; }
        public Func<bool> IsEnabled { get; }

        public PlayerMenuItem(string label, Action onConfirm, Func<bool> isEnabled = null)
        {
            Label = label;
            OnConfirm = onConfirm;
            IsEnabled = isEnabled;
        }
    }

    public class TrackPlayerMenu : MonoBehaviour
    {
        private const float OPEN_SECONDS        = 0.22f;
        private const float CLOSE_SECONDS       = 0.22f;
        private const float OPEN_BOTTOM_OFFSET  = 36f;
        private const float CLOSED_EXTRA_OFFSET = 8f;
        private const float DISABLED_ALPHA      = 0.35f;

        [SerializeField]
        private TextMeshProUGUI _headingText;

        [SerializeField]
        private Image _icon;

        [SerializeField]
        private Color _normalColor = new(0f, 0.23f, 0.36f, 0f);

        [SerializeField]
        private Color _selectedColor = Color.white;

        [SerializeField]
        private MenuSlot[] _slots;

        private Canvas                        _canvas;
        private float                         _defaultWidth;
        private RectTransform                 _panel;
        private YargPlayer                    _player;
        private PlayerCardHeader              _header;
        private Func<PlayerMenuAnchor?>       _getAnchor;
        private PlayerMenuAnchor?             _anchor;
        private IReadOnlyList<PlayerMenuItem> _items = Array.Empty<PlayerMenuItem>();
        private int                           _selectedIndex;
        private int                           _scrollOffset;

        public bool IsOpen { get; private set; }

        private Camera CanvasCamera    => _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
        private int    VisibleRowCount => _slots.Length;

        private GameManager _gameManager;
        private static int openCount = 0;

        private void Awake()
        {
            _panel = (RectTransform) transform;
            _canvas = GetComponentInParent<Canvas>();
            _defaultWidth = _panel.sizeDelta.x;
        }

        private void LateUpdate()
        {
            ApplyAnchor();
        }

        private void OnDisable()
        {
            _panel.DOKill();
            MarkClosed();
        }

        private void OnDestroy()
        {
            if (_player != null)
            {
                _player.MenuInput -= OnMenuInput;
            }

            _panel.DOKill();
            _header?.ReleaseIcon();
        }

        public void Initialize(YargPlayer player, GameManager gameManager, Func<PlayerMenuAnchor?> getAnchor)
        {
            _player = player;
            _player.MenuInput += OnMenuInput;
            _headingText.text = player.Profile.Name;

            _header = new PlayerCardHeader(_headingText, _icon);
            _header.SetIcon(player.GetInstrumentSprite(gameManager.Song));

            _gameManager = gameManager;
            _getAnchor = getAnchor;

            HideImmediate();
        }

        public void SetItems(IReadOnlyList<PlayerMenuItem> items)
        {
            _items = items;
            _selectedIndex = _items.FirstUsableIndex();
            _scrollOffset = 0;
            EnsureSelectionVisible();
            RefreshSelection();
            _header.Fit(_panel.sizeDelta.x);
        }

        public void Open(IReadOnlyList<PlayerMenuItem> items)
        {
            if (IsOpen || !ApplyAnchor())
            {
                return;
            }

            SetItems(items);

            IsOpen = true;
            ApplyPose(GetPose(isOpen: false));
            gameObject.SetActive(true);
            TweenTo(pose: GetPose(isOpen: true), duration: OPEN_SECONDS, ease: Ease.OutCubic);
            openCount++;

            if (SettingsManager.Settings.PauseOnMenuOpen.Value)
            {
                _gameManager.Pause(showMenu: false);
            }
        }

        public void Close()
        {
            if (!IsOpen)
            {
                return;
            }

            MarkClosed();
            TweenTo(pose: GetPose(isOpen: false), duration: CLOSE_SECONDS, ease: Ease.InCubic)
                .OnComplete(() =>
                {
                    gameObject.SetActive(false);

                    if (SettingsManager.Settings.PauseOnMenuOpen.Value && openCount == 0)
                    {
                        _gameManager.Resume();
                    }
                });
        }

        private void MarkClosed()
        {
            if (!IsOpen)
            {
                return;
            }

            IsOpen = false;
            openCount--;
        }

        private Sequence TweenTo(MenuPose pose, float duration, Ease ease)
        {
            _panel.DOKill();
            return DOTween.Sequence()
                .Join(_panel.DOLocalMoveY(endValue: pose.Y, duration: duration).SetEase(ease))
                .Join(_panel.DOScaleY(endValue: pose.ScaleY, duration: duration).SetEase(ease))
                .SetTarget(_panel)
                .SetUpdate(isIndependentUpdate: true);
        }

        private void ApplyPose(MenuPose pose)
        {
            var position = _panel.localPosition;
            _panel.localPosition = new Vector3(x: position.x, y: pose.Y, z: 0f);
            _panel.localScale = new Vector3(x: _panel.localScale.x, y: pose.ScaleY, z: 1f);
        }

        private bool ApplyAnchor()
        {
            var anchor = _getAnchor();
            if (!anchor.HasValue)
            {
                HideImmediate();
                return false;
            }

            if (_anchor.HasValue && _anchor.Value.Approximately(anchor.Value))
            {
                return true;
            }

            _anchor = anchor;
            ApplyLayout(anchor.Value);
            return true;
        }

        private void ApplyLayout(PlayerMenuAnchor anchor)
        {
            var width = anchor.Width / _canvas.scaleFactor;
            _panel.sizeDelta = new Vector2(x: Mathf.Max(_defaultWidth, width), y: _panel.sizeDelta.y);

            var scale = TrackScale;
            _panel.localScale = new Vector3(x: scale, y: scale, z: 1f);
            _panel.localPosition = new Vector3(x: AnchorLocalPoint.x, y: _panel.localPosition.y, z: 0f);

            if (!DOTween.IsTweening(_panel))
            {
                ApplyPose(GetPose(IsOpen));
            }

            _header.Fit(_panel.sizeDelta.x);
        }

        private float TrackScale => Mathf.Min(1f, (_anchor.Value.Width / _canvas.scaleFactor) / _defaultWidth);

        private Vector2 AnchorLocalPoint
        {
            get
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    rect: (RectTransform) transform.parent,
                    screenPoint: _anchor.Value.ScreenPoint,
                    cam: CanvasCamera,
                    localPoint: out var localPoint);
                return localPoint;
            }
        }

        private MenuPose GetPose(bool isOpen)
        {
            return _anchor.Value.Opening switch
            {
                PlayerMenuOpening.RiseFromBelow => GetRisePose(isOpen),
                PlayerMenuOpening.DropDown      => GetDropDownPose(isOpen),
                _                               => throw new ArgumentOutOfRangeException()
            };
        }

        private MenuPose GetRisePose(bool isOpen)
        {
            var scale = TrackScale;
            var bottom = AnchorLocalPoint.y;
            var halfHeight = _panel.rect.height * scale * 0.5f;
            var y = isOpen
                ? bottom + halfHeight - (OPEN_BOTTOM_OFFSET * scale)
                : bottom - halfHeight - (CLOSED_EXTRA_OFFSET * scale);
            return new MenuPose(y: y, scaleY: scale);
        }

        private MenuPose GetDropDownPose(bool isOpen)
        {
            var scale = TrackScale;
            var top = AnchorLocalPoint.y;
            var halfHeight = _panel.rect.height * scale * 0.5f;
            return isOpen
                ? new MenuPose(y: top - halfHeight, scaleY: scale)
                : new MenuPose(y: top, scaleY: 0f);
        }

        public void HideImmediate()
        {
            MarkClosed();
            _panel.DOKill();
            gameObject.SetActive(false);
        }

        public void Refresh()
        {
            if (IsOpen)
            {
                RefreshSelection();
            }
        }

        private void ConfirmSelection()
        {
            var item = _items[_selectedIndex];
            if (item.IsUsable())
            {
                item.OnConfirm?.Invoke();
            }
            else
            {
                RefreshSelection();
            }
        }

        private void MoveSelection(int direction)
        {
            var nextIndex = _items.NextUsableIndex(_selectedIndex, direction);
            if (nextIndex.HasValue)
            {
                _selectedIndex = nextIndex.Value;
                EnsureSelectionVisible();
                RefreshSelection();
            }
        }

        private void OnMenuInput(YargPlayer _, ref GameInput input)
        {
            if (!IsOpen || !input.Button)
            {
                return;
            }

            var action = ((MenuAction) input.Action).AdjustForLeftyFlip(_player.Profile.LeftyFlip);
            switch (action)
            {
                case MenuAction.Up:
                    MoveSelection(direction: -1);
                    break;
                case MenuAction.Down:
                    MoveSelection(direction: 1);
                    break;
                case MenuAction.Green:
                    ConfirmSelection();
                    break;
                case MenuAction.Red:
                case MenuAction.Start:
                    Close();
                    break;
            }
        }

        private void EnsureSelectionVisible()
        {
            if (_selectedIndex < _scrollOffset)
            {
                _scrollOffset = _selectedIndex;
            }
            else if (_selectedIndex >= _scrollOffset + VisibleRowCount)
            {
                _scrollOffset = _selectedIndex - VisibleRowCount + 1;
            }
        }

        private void RefreshSelection()
        {
            for (var i = 0; i < VisibleRowCount; i++)
            {
                var itemIndex = _scrollOffset + i;
                if (itemIndex < _items.Count)
                {
                    var item = _items[itemIndex];
                    var isSelected = itemIndex == _selectedIndex;
                    var isEnabled = item.IsUsable();
                    var color = isSelected ? _selectedColor : _normalColor;
                    var alpha = isEnabled ? 1f : DISABLED_ALPHA;
                    _slots[i].Bind(item.Label, color, alpha);
                }
                else
                {
                    _slots[i].Hide();
                }
            }
        }

        private readonly struct MenuPose
        {
            public float Y      { get; }
            public float ScaleY { get; }

            public MenuPose(float y, float scaleY)
            {
                Y = y;
                ScaleY = scaleY;
            }
        }

        [Serializable]
        public struct MenuSlot
        {
            [SerializeField]
            private GameObject _root;

            [SerializeField]
            private Image _background;

            [SerializeField]
            private TextMeshProUGUI _label;

            public void Bind(string label, Color backgroundColor, float textAlpha)
            {
                _label.text = label;
                _label.alpha = textAlpha;
                _background.color = backgroundColor;
                _root.SetActive(true);
            }

            public void Hide() => _root.SetActive(false);
        }
    }

    internal static class TrackPlayerMenuExtensions
    {
        public static MenuAction AdjustForLeftyFlip(this MenuAction action, bool isLeftyFlip)
        {
            if (!isLeftyFlip)
            {
                return action;
            }

            return action switch
            {
                MenuAction.Up    => MenuAction.Down,
                MenuAction.Down  => MenuAction.Up,
                MenuAction.Left  => MenuAction.Right,
                MenuAction.Right => MenuAction.Left,
                _                => action
            };
        }

        public static bool IsUsable(this PlayerMenuItem item) => item.IsEnabled?.Invoke() ?? true;

        public static bool HasUsable(this IReadOnlyList<PlayerMenuItem> items)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].IsUsable())
                {
                    return true;
                }
            }

            return false;
        }

        public static int FirstUsableIndex(this IReadOnlyList<PlayerMenuItem> items)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].IsUsable())
                {
                    return i;
                }
            }

            return 0;
        }

        public static int? NextUsableIndex(this IReadOnlyList<PlayerMenuItem> items, int startIndex, int direction)
        {
            var count = items.Count;
            var index = startIndex;
            for (var i = 0; i < count; i++)
            {
                index = (index + direction + count) % count;
                if (items[index].IsUsable())
                {
                    return index;
                }
            }

            return null;
        }
    }
}
