using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using YARG.Core.Input;
using YARG.Helpers.Extensions;
using YARG.Menu.Data;
using YARG.Menu.Navigation;

namespace YARG.Menu.Persistent
{
    public class HelpBarButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        [SerializeField]
        private Image _buttonImage;
        [SerializeField]
        private Sprite _verticalDirectionalIcon;
        [SerializeField]
        private Image _buttonBackground;
        [SerializeField]
        private Image _buttonHoldFill;
        [SerializeField]
        private Image _buttonOutline;

        [SerializeField]
        private Button _button;

        [SerializeField]
        private TextMeshProUGUI _buttonLabel;
        [SerializeField]
        private TextMeshProUGUI _buttonText;

        private HoldTracker _holdTracker;

        private NavigationScheme.Entry? _entry;

        private bool  _isSpecialButton;
        private Color _buttonBackgroundColor;
        private Color _buttonImageColor;
        private Color _buttonBackgroundColorOnDown;
        private Color _buttonFillColor;

        // Visually transparent, but not affected by the mask component
        private readonly Color _maskableClear = new(0f, 0f, 0f, 0.01f);
        private readonly Color _coolGrey      = new(123 / 255f, 127 / 255f, 154 / 255f, 1f);
        private readonly Color _darkCoolGrey = new(123 / 255f, 127 / 255f, 154 / 255f, 0.05f);

        private bool _clickable = true;
        private bool _disabledOutlined = true;
        private bool _isPointerOver;
        private ButtonState _defaultState = ButtonState.NONE;

        private ButtonState _currentState = ButtonState.NONE;
        private Vector2 _buttonImageSize;
        private Vector2 _buttonImagePosition;
        private Sprite _defaultButtonIcon;
        private bool _directionalIconVertical;
        private bool IsPointerHolding => _entry?.HasHoldHandler == true && _holdTracker?.IsHolding == true;
        public bool IsDisabledState => _currentState == ButtonState.DISABLED;

        public enum ButtonState
        {
            NONE,
            HOVER,
            PRESS,
            HOLD,
            DISABLED,
        }

        public MenuAction? Action => _entry?.Action;

        public void SetInfoFromSchemeEntry(NavigationScheme.Entry entry, bool clickable = true)
        {
            _clickable = clickable;
            _entry = entry;
            _buttonHoldFill.fillAmount = 0f;

            if (entry.HasHoldHandler)
            {
                ConfigureHoldTracker(entry.HoldSeconds);
            }

            _defaultState = ButtonState.NONE;

            var icons = MenuData.NavigationIcons;
            _buttonBackgroundColor = icons.GetColor(entry.Action).WithAlpha(0.05f);
            _buttonBackgroundColorOnDown = icons.GetColor(entry.Action).WithAlpha(0.02f);
            _buttonFillColor = icons.GetColor(entry.Action).WithAlpha(0.3f);;
            _buttonImageColor = icons.GetColor(entry.Action).WithAlpha(1f);;

            // Label
            _buttonLabel.text = entry.DisplayName;

            // An entry may reserve the width of another label (one that changes between two), so the
            // buttons beside it do not shift. In layout units, so it holds at any resolution.
            if (!_buttonLabel.TryGetComponent<LayoutElement>(out var labelLayout))
            {
                labelLayout = _buttonLabel.gameObject.AddComponent<LayoutElement>();
            }

            labelLayout.minWidth = string.IsNullOrEmpty(entry.WidthLocalizationKey)
                ? -1f
                : Mathf.Max(_buttonLabel.GetPreferredValues(entry.DisplayName).x,
                    _buttonLabel.GetPreferredValues(Localization.Localize.Key(entry.WidthLocalizationKey)).x);

            // Show/hide text and transitions
            _isSpecialButton = entry.Action is MenuAction.Select or MenuAction.Start or MenuAction.Left or MenuAction.Right;
            _buttonText.gameObject.SetActive(!_isSpecialButton);
            _button.transition = _isSpecialButton
                ? Selectable.Transition.None
                : Selectable.Transition.SpriteSwap;

            // Set sprite and fill color, then apply idle state
            _defaultButtonIcon = icons.GetIcon(entry.Action);
            _buttonImage.sprite = _defaultButtonIcon;
            _directionalIconVertical = false;
            if (_buttonImageSize == default)
            {
                _buttonImageSize = _buttonImage.rectTransform.sizeDelta;
                _buttonImagePosition = _buttonImage.rectTransform.anchoredPosition;
            }
            _buttonImage.rectTransform.anchoredPosition = _buttonImagePosition;
            _buttonImage.rectTransform.sizeDelta = _buttonImageSize;
            _buttonHoldFill.color = _buttonFillColor;
            _currentState = ButtonState.NONE;
            ApplyState(_defaultState);
        }

        public void SetDirectionalIconVertical(bool vertical)
        {
            if (_directionalIconVertical == vertical) return;

            _directionalIconVertical = vertical;
            _buttonImage.sprite = vertical ? _verticalDirectionalIcon : _defaultButtonIcon;
            if (vertical)
            {
                float pixelsToUiScale = _buttonImageSize.x / _defaultButtonIcon.rect.width;
                Vector2 verticalSize = _verticalDirectionalIcon.rect.size * pixelsToUiScale;
                _buttonImage.rectTransform.anchoredPosition = _buttonImagePosition +
                    Vector2.right * ((_buttonImageSize.x - verticalSize.x) / 2f);
                _buttonImage.rectTransform.sizeDelta = verticalSize;
            }
            else
            {
                _buttonImage.rectTransform.anchoredPosition = _buttonImagePosition;
                _buttonImage.rectTransform.sizeDelta = _buttonImageSize;
            }
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _isPointerOver = true;
            if (!_clickable)
            {
                return;
            }
            ApplyState(ButtonState.HOVER);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _isPointerOver = false;
            if (!_clickable)
            {
                return;
            }
            ApplyState(_defaultState);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (!_clickable)
            {
                return;
            }

            if (_entry?.ShowHeldState == true)
            {
                // Modifier entries use the navigation hold tracker so chords can query their
                // physical held state, but intentionally show no timed progress animation.
                ApplyState(ButtonState.HOLD);
            }
            else if (_entry?.HasHoldHandler == true)
            {
                _holdTracker.StartHolding();
                ApplyState(ButtonState.HOLD);
            }
            else
            {
                ApplyState(ButtonState.PRESS);
                _entry?.Invoke();
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (!_clickable)
            {
                return;
            }

            if (IsPointerHolding)
            {
                _holdTracker.StopHolding();
            }

            _buttonHoldFill.fillAmount = 0f;
            ApplyState(_isPointerOver ? ButtonState.HOVER : _defaultState);
            _entry?.InvokeHoldOffHandler();
        }

        public void DisableButton(bool outlined = true)
        {
            _disabledOutlined = outlined;
            _clickable = false;
            ClearHoldState();
            ApplyState(ButtonState.DISABLED);
        }

        public void EnableButton()
        {
            _clickable = true;
            _currentState = ButtonState.NONE;
            ApplyState(_defaultState);
        }

        public void SetDefaultButtonState(ButtonState state)
        {
            _defaultState = state;
            ApplyState(_defaultState);
        }

        private void HandleHoldProgress(float visualProgress)
        {
            UpdateButtonFillAmount(visualProgress);
        }

        private void HandleClick()
        {
            _entry?.Invoke();
        }

        private void HandleHoldComplete()
        {
            _entry?.InvokeHoldHandler();
            _buttonHoldFill.fillAmount = 0f;
            ApplyState(_isPointerOver ? ButtonState.HOVER : _defaultState);
        }

        private void HandleHoldCancelled()
        {
            // Visual reset happens in OnPointerUp
        }

        private void ConfigureHoldTracker(float holdSeconds)
        {
            _holdTracker ??= new HoldTracker(holdSeconds);
            _holdTracker.ClearEvents();
            _holdTracker.StopHolding();
            _holdTracker.Configure(holdSeconds);
            _holdTracker.OnHoldProgress += HandleHoldProgress;
            _holdTracker.OnClick += HandleClick;
            _holdTracker.OnHoldComplete += HandleHoldComplete;
            _holdTracker.OnHoldCancelled += HandleHoldCancelled;
        }

        private void ClearHoldState()
        {
            _buttonHoldFill.fillAmount = 0f;
            if (_entry?.HasHoldHandler == true)
            {
                ConfigureHoldTracker(_entry.Value.HoldSeconds);
            }
        }

        private void ApplyState(ButtonState state)
        {
            if (IsDisabledState && state != ButtonState.DISABLED)
            {
                return;
            }

            _currentState = state;

            _button.transition = _isSpecialButton ? Selectable.Transition.None : Selectable.Transition.SpriteSwap;
            switch (state)
            {
                case ButtonState.NONE:
                    _buttonBackground.color = _maskableClear;
                    _buttonOutline.color = _maskableClear;
                    _buttonImage.color = _buttonImageColor;
                    _buttonLabel.color = _coolGrey;
                    _buttonText.color = _coolGrey;
                    break;
                case ButtonState.HOVER:
                    _buttonBackground.color = _buttonBackgroundColor;
                    _buttonOutline.color = _buttonBackgroundColor;
                    _buttonImage.color = _buttonImageColor;
                    _buttonLabel.color = Color.white;
                    _buttonText.color = Color.white;
                    break;
                case ButtonState.PRESS:
                    _buttonBackground.color = _buttonBackgroundColorOnDown;
                    _buttonOutline.color = _buttonBackgroundColorOnDown;
                    _buttonImage.color = _buttonImageColor;
                    _buttonLabel.color = Color.white;
                    _buttonText.color = Color.white;
                    break;
                case ButtonState.HOLD:
                    _buttonBackground.color = _buttonBackgroundColor;
                    _buttonOutline.color = _buttonBackgroundColor;
                    _buttonImage.color = _buttonImageColor;
                    _buttonLabel.color = Color.white;
                    _buttonText.color = Color.white;
                    break;
                case ButtonState.DISABLED:
                    var disabledBackground = _disabledOutlined ? _darkCoolGrey : _maskableClear;
                    _buttonBackground.color = disabledBackground;
                    _buttonOutline.color = disabledBackground;
                    _buttonImage.color = _coolGrey;
                    _buttonLabel.color = _coolGrey;
                    _buttonText.color = _coolGrey;
                    _button.transition = Selectable.Transition.None;
                    break;
            }
        }

        private void Update()
        {
            if (IsDisabledState)
            {
                return;
            }

            if (_entry?.ShowHeldState == true)
            {
                HandleControllerHeldState();
                return;
            }

            if (_entry?.HasHoldHandler != true)
            {
                return;
            }

            _holdTracker?.Tick();
            if (!IsPointerHolding)
            {
                HandleControllerHold();
            }
        }

        // Controller hold, not pointer hold.  This only handles visuals, the actual hold action is
        // triggered by the Navigator when the hold is complete
        private void HandleControllerHold()
        {
            if (!_entry.HasValue) return;

            var action = _entry.Value.Action;
            bool isHeld = Navigator.Instance.IsActionHeld(action);
            var rawHoldProgress = Navigator.Instance.GetHoldProgress(action);
            if (isHeld)
            {
                if (_currentState != ButtonState.HOLD)
                {
                    ApplyState(ButtonState.HOLD);
                }

                // A modifier chord can cancel the pending hold action while the physical button
                // remains pressed. Keep the pressed highlight, but clear the canceled hold fill.
                var visualProgress = rawHoldProgress >= 0f
                    ? _holdTracker.GetVisualHoldProgress(rawHoldProgress)
                    : 0f;
                UpdateButtonFillAmount(visualProgress);
            }
            else if (_buttonHoldFill.fillAmount > 0f || _currentState == ButtonState.HOLD)
            {
                _buttonHoldFill.fillAmount = 0f;
                ApplyState(_isPointerOver ? ButtonState.HOVER : _defaultState);
            }
        }

        private void HandleControllerHeldState()
        {
            if (!_entry.HasValue) return;

            _buttonHoldFill.fillAmount = 0f;
            bool isHeld = Navigator.Instance.IsActionHeld(_entry.Value.Action);
            if (isHeld && _currentState != ButtonState.HOLD)
            {
                ApplyState(ButtonState.HOLD);
            }
            else if (!isHeld && _currentState == ButtonState.HOLD)
            {
                ApplyState(_isPointerOver ? ButtonState.HOVER : _defaultState);
            }
        }

        private void UpdateButtonFillAmount(float amount)
        {
            _buttonHoldFill.fillAmount = amount;
            if (amount > 0f && _currentState != ButtonState.HOLD)
            {
                ApplyState(ButtonState.HOLD);
            }
        }
    }
}
