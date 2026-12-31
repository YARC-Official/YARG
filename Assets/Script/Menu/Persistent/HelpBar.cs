using System.Collections.Generic;
using TMPro;
using UnityEngine;
using YARG.Core.Extensions;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Helpers.Extensions;
using YARG.Menu.Data;
using YARG.Menu.Navigation;

namespace YARG.Menu.Persistent
{
    [DefaultExecutionOrder(-25)]
    public class HelpBar : MonoSingleton<HelpBar>
    {
        [SerializeField]
        private Transform _buttonContainer;

        [Space]
        [SerializeField]
        private GameObject _buttonPrefab;

        [field: SerializeField]
        public MusicPlayer MusicPlayer { get; private set; }

        private readonly List<HelpBarButton> _buttons = new();
        private HelpBarButton _directionButton;
        private MenuAction? _verticalDirectionsModifier;
        private NavigationScheme _scheme;
        private Canvas _canvas;

        protected override void SingletonAwake()
        {
            _canvas = GetComponentInParent<Canvas>();

            // Cache help bar buttons
            foreach (var _ in EnumExtensions<MenuAction>.Values)
            {
                var buttonObj = Instantiate(_buttonPrefab, _buttonContainer);
                var button = buttonObj.GetComponent<HelpBarButton>();
                _buttons.Add(button);
            }
        }

        protected override void SingletonDestroy()
        {
            _buttonContainer.DestroyChildren();
            _buttons.Clear();
        }

        private void ResetHelpBar()
        {
            _directionButton = null;
            _verticalDirectionsModifier = null;
            _scheme = null;
            foreach (var button in _buttons)
            {
                button.gameObject.SetActive(false);
            }
        }

        public float HeightPixels
        {
            get
            {
                float scale = _canvas != null ? _canvas.scaleFactor : 1f;

                return ((RectTransform) transform).rect.height * scale;
            }
        }

        public void SetBottomOffsetPixels(float pixels)
        {
            float scale = _canvas != null ? _canvas.scaleFactor : 1f;

            var rect = (RectTransform) transform;
            var position = rect.anchoredPosition;
            position.y = pixels / Mathf.Max(scale, 0.0001f);
            rect.anchoredPosition = position;
        }

        public void Reset()
        {
            ResetHelpBar();
            gameObject.SetActive(false);
        }

        public void SetInfoFromScheme(NavigationScheme scheme)
        {
            ResetHelpBar();
            _scheme = scheme;
            _verticalDirectionsModifier = scheme.VerticalDirectionsModifier;

            // Show/hide music player
            if (GlobalVariables.Instance.CurrentScene is SceneIndex.Menu or SceneIndex.Content)
            {
                // Preserve music player state if value is not set
                if (scheme.AllowsMusicPlayer is {} allowed)
                    MusicPlayer.gameObject.SetActive(allowed);
            }
            else
            {
                MusicPlayer.gameObject.SetActive(false);
            }

            if (scheme.SuppressHelpBar)
            {
                // We want the black bar, but no buttons
                gameObject.SetActive(true);
                return;
            }

            // Update buttons
            int buttonIndex = 0;
            // So we can coalesce left/right into one button
            bool hasLeft = false, hasRight = false;
            foreach (var entry in scheme.Entries)
            {
                if (buttonIndex >= _buttons.Count)
                {
                    YargLogger.LogWarning("Too many actions in navigation scheme! Some actions will be ignored and unavailable.");
                    break;
                }

                // Skip actions without icons
                if (!MenuData.NavigationIcons.HasIcon(entry.Action))
                {
                    continue;
                }

                // Don't create a button for hidden actions
                if (entry.Hide)
                {
                    continue;
                }

                // Coalesce left/right into one button
                if (entry.Action == MenuAction.Left)
                {
                    hasLeft = true;
                    continue;
                }

                if (entry.Action == MenuAction.Right)
                {
                    hasRight = true;
                    continue;
                }

                var button = _buttons[buttonIndex];
                button.gameObject.SetActive(true);
                button.SetInfoFromSchemeEntry(entry);
                if (scheme.IsActionDisabled(entry.Action))
                {
                    button.DisableButton(false);
                }

                buttonIndex++;
            }

            // If left or right exists, display the left/right button with the text of the first to appear
            // nb: this is done separately so that left/right is always the last button
            if (hasLeft || hasRight)
            {
                foreach (var entry in scheme.Entries)
                {
                    bool isDirection = entry.Action == MenuAction.Left || entry.Action == MenuAction.Right;
                    if (isDirection && !entry.Hide)
                    {
                        var button = _buttons[buttonIndex];
                        button.gameObject.SetActive(true);
                        button.SetInfoFromSchemeEntry(entry, false);
                        _directionButton = button;
                        break;
                    }
                }
            }

            gameObject.SetActive(true);
        }

        public void RefreshEntry(NavigationScheme scheme, NavigationScheme.Entry entry)
        {
            if (scheme != _scheme || scheme.SuppressHelpBar || entry.Hide)
            {
                return;
            }

            foreach (var button in _buttons)
            {
                if (button.gameObject.activeSelf && button.Action == entry.Action)
                {
                    button.SetInfoFromSchemeEntry(entry);
                    if (scheme.IsActionDisabled(entry.Action))
                    {
                        button.DisableButton(false);
                    }

                    return;
                }
            }
        }

        public void RefreshDisabledActions(NavigationScheme scheme)
        {
            if (scheme != _scheme)
            {
                return;
            }

            foreach (var button in _buttons)
            {
                if (!button.gameObject.activeSelf || button.Action is not { } action)
                {
                    continue;
                }

                bool disabled = scheme.IsActionDisabled(action);
                if (disabled && !button.IsDisabledState)
                {
                    button.DisableButton(false);
                }
                else if (!disabled && button.IsDisabledState)
                {
                    button.EnableButton();
                }
            }
        }

        private void Update()
        {
            if (_directionButton == null || _verticalDirectionsModifier is not { } modifier)
            {
                return;
            }

            _directionButton.SetDirectionalIconVertical(Navigator.Instance.IsActionHeld(modifier));
        }
    }
}
