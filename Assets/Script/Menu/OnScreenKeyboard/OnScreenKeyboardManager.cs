using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Input;
using YARG.Helpers;
using YARG.Input;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Menu.OnScreenKeyboard
{
    /// <summary>Which instructions the help bar shows while the keyboard is open.</summary>
    public enum KeyboardHints
    {
        Guitar,
        Gamepad,
        Drums,
    }

    /// <summary>
    /// Lets players without a computer keyboard type into text fields. It opens when a text field gets focus after a
    /// controller press (such as a rename dialog opened with Green), or when Select is held on a screen with a text
    /// field (such as the music library's search box, which controllers can't otherwise reach). While open it keeps
    /// the field unfocused, so the navigator keeps delivering menu input, and drives the help bar with its own scheme.
    /// </summary>
    public class OnScreenKeyboardManager : MonoBehaviour
    {
        private const float OPEN_HOLD_SECONDS = 0.5f;
        private const float CAPITAL_HOLD_SECONDS = 0.4f;
        private const float DELETE_HOLD_SECONDS = 0.5f;
        private const float DELETE_REPEAT_SECONDS = 0.12f;

        // Focus comes back a frame or two after it's handed to the computer keyboard, so remember the hand-off a little
        // longer than that.
        private const float HAND_OFF_SECONDS = 0.5f;

        private const string KEY_PREFIX = "Menu.OnScreenKeyboard.";

        // The hints read in the order the buttons sit on the instrument: a guitar's frets, or a kit's pads with the
        // kick last.
        private static readonly MenuAction[] FretOrder =
        {
            MenuAction.Green, MenuAction.Red, MenuAction.Yellow, MenuAction.Blue, MenuAction.Orange
        };

        private static readonly MenuAction[] PadOrder =
        {
            MenuAction.Red, MenuAction.Yellow, MenuAction.Blue, MenuAction.Green, MenuAction.Orange
        };

        public static OnScreenKeyboardManager Instance { get; private set; }

        public bool IsOpen => _model != null;

        /// <summary>
        /// Raised when the keyboard starts or stops typing into a field. The keyboard keeps the field unfocused while
        /// it types, so a field that changes its look on focus can follow this instead.
        /// </summary>
        public static event Action<TMP_InputField, bool> EditingChanged;

        public bool IsEditing(TMP_InputField field) => IsOpen && field != null && field == _field;

        private KeyboardModel _model;
        private TMP_InputField _field;
        private OnScreenKeyboardView _view;

        private NavigationScheme _scheme;
        private (KeyboardView View, bool BottomRow, KeyboardHints Hints)? _schemeShape;

        // The player the keyboard belongs to: who held Select to open it, or, when it opened on a focused field (a
        // click, a dialog), the first player to press a button on it. The last player to press anything may be busy
        // elsewhere, such as in their overshell card. Other players' presses are ignored, so nobody can type into or
        // close someone else's keyboard by accident. The computer keyboard (no player) always gets through.
        private YargPlayer _owner;
        private KeyboardHints _hints;

        private bool _lastPressFromController;
        private YargPlayer _lastPlayer;

        private YargPlayer _selectHolder;
        private bool _selectHeld;
        private bool _openedThisHold;
        private float _selectDownAt;

        private Keyboard _textSource;
        private TMP_InputField _leftToComputerKeyboard;
        private float _leftAt;

        private bool _deleting;
        private YargPlayer _deletingPlayer;
        private float _nextDeleteAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            var host = new GameObject("On-Screen Keyboard");
            DontDestroyOnLoad(host);
            Instance = host.AddComponent<OnScreenKeyboardManager>();
        }

        private void OnEnable()
        {
            InputManager.MenuInput += OnMenuInput;
        }

        private void OnDisable()
        {
            InputManager.MenuInput -= OnMenuInput;
            if (IsOpen)
            {
                Close();
            }
        }

        private void OnMenuInput(YargPlayer player, ref GameInput input)
        {
            var action = (MenuAction) input.Action;
            if (input.Button)
            {
                _lastPressFromController = player != null;
                _lastPlayer = player;
            }

            // The computer keyboard's Select is Backspace, so only controllers can hold it to open the keyboard.
            if (action != MenuAction.Select || player == null)
            {
                return;
            }

            if (input.Button)
            {
                if (_selectHeld)
                {
                    return;
                }

                _selectHeld = true;
                _selectHolder = player;
                _selectDownAt = Time.unscaledTime;
                // Select deletes inside the keyboard; holding it there mustn't reopen the keyboard after it closes.
                _openedThisHold = IsOpen;
            }
            else if (player == _selectHolder)
            {
                _selectHeld = false;
                _selectHolder = null;
            }
        }

        private void Update()
        {
            if (IsOpen)
            {
                UpdateOpen();
                return;
            }

            var focused = FocusedField();
            if (focused != _leftToComputerKeyboard && Time.unscaledTime - _leftAt > HAND_OFF_SECONDS)
            {
                _leftToComputerKeyboard = null;
            }

            if (focused != null && focused != _leftToComputerKeyboard && _lastPressFromController && !IsInputBlocked())
            {
                Open(focused, null, _lastPlayer);
                return;
            }

            if (_selectHeld && !_openedThisHold && Time.unscaledTime - _selectDownAt >= OPEN_HOLD_SECONDS)
            {
                _openedThisHold = true;
                var field = FindTargetField();
                if (field != null && !IsInputBlocked())
                {
                    Open(field, _selectHolder);
                }
            }
        }

        private void UpdateOpen()
        {
            if (_field == null || !_field.isActiveAndEnabled || IsInputBlocked())
            {
                Close();
                return;
            }

            // A mouse click on the field focuses it again, and a focused field would stop the navigator.
            if (_field.isFocused)
            {
                Unfocus(_field);
            }

            if (_deleting)
            {
                UpdateHeldDelete();
            }
        }

        /// <param name="owner">The player it belongs to, or null for the first player to press a button on it.</param>
        /// <param name="likelyPlayer">Whose hints to show until someone claims it.</param>
        public void Open(TMP_InputField field, YargPlayer owner, YargPlayer likelyPlayer = null)
        {
            if (IsOpen || Navigator.Instance == null)
            {
                return;
            }

            _field = field;
            _owner = owner;
            _hints = HintsFor(owner ?? likelyPlayer);
            _model = new KeyboardModel(field.text ?? string.Empty, field.characterLimit);
            _deleting = false;

            EditingChanged?.Invoke(field, true);
            Unfocus(field);

            if (_view == null)
            {
                _view = OnScreenKeyboardView.Create(transform);
            }

            _view.Show(_model, field);
            RefreshScheme();

            // Someone who starts typing on a computer keyboard gets the text field back.
            _textSource = Keyboard.current;
            if (_textSource != null)
            {
                _textSource.onTextInput += OnComputerKeyboardText;
            }
        }

        public void Close()
        {
            if (_scheme != null && Navigator.Instance != null)
            {
                Navigator.Instance.RemoveScheme(_scheme);
            }

            _scheme = null;
            _schemeShape = null;

            if (_textSource != null)
            {
                _textSource.onTextInput -= OnComputerKeyboardText;
                _textSource = null;
            }

            if (_view != null)
            {
                _view.Hide();
            }

            var field = _field;
            _model = null;
            _field = null;
            _owner = null;
            _deleting = false;

            if (field != null)
            {
                EditingChanged?.Invoke(field, false);
            }
        }

        private static KeyboardHints HintsFor(YargPlayer player)
        {
            // The computer keyboard moves with the arrow keys, like a d-pad.
            if (player == null)
            {
                return KeyboardHints.Gamepad;
            }

            if (player.Profile.GameMode is GameMode.FourLaneDrums or GameMode.FiveLaneDrums or GameMode.EliteDrums)
            {
                return KeyboardHints.Drums;
            }

            // Anything that isn't an instrument gets the gamepad's hints, including controllers that only show up as
            // generic joysticks.
            var controllers = player.DeviceInfo?.Controllers;
            if (controllers == null)
            {
                return KeyboardHints.Gamepad;
            }

            foreach (var device in controllers)
            {
                switch (device.GetFamily())
                {
                    case ControllerFamily.Gamepad:
                    case ControllerFamily.ComputerKeyboard:
                    case ControllerFamily.Mouse:
                    case ControllerFamily.Other:
                        break;
                    default:
                        return KeyboardHints.Guitar;
                }
            }

            return KeyboardHints.Gamepad;
        }

        #region Scheme

        // Rebuilt whenever the help bar should say something else: the labels follow the view and the instrument.
        private void RefreshScheme()
        {
            var shape = (_model.View, _model.IsOnBottomRow, _hints);
            if (_schemeShape == shape)
            {
                return;
            }

            _schemeShape = shape;

            if (_scheme != null)
            {
                Navigator.Instance.RemoveScheme(_scheme);
            }

            _scheme = BuildScheme();
            Navigator.Instance.PushSchemeImmediate(_scheme);
            _view.ShowHints(_scheme);
        }

        private NavigationScheme BuildScheme()
        {
            bool drums = _hints == KeyboardHints.Drums;
            bool guitar = _hints == KeyboardHints.Guitar;
            bool bottomRow = _model.IsOnBottomRow;
            bool root = _model.View == KeyboardView.Root && !bottomRow;
            bool group = _model.View == KeyboardView.Group && !bottomRow;

            var entries = new List<NavigationScheme.Entry>();

            if (drums)
            {
                // Drums have no left/right: the pads step rows and the kick steps columns.
                entries.Add(KeyEntry(MenuAction.Yellow, "Up", KeyboardKey.Up, true));
                entries.Add(KeyEntry(MenuAction.Blue, "Down", KeyboardKey.Down, true));
                entries.Add(KeyEntry(MenuAction.Orange, "NextColumn", KeyboardKey.CycleColumn, true));
            }
            else
            {
                string[] labels = root ? new[] { "Letters", "Clear", "Symbols" }
                    : bottomRow ? new[] { "Space", "Delete", "Shift" }
                    : group ? new[] { "TypeHoldCapital", "TypeHoldCapital", "TypeHoldCapital" }
                    : new[] { "Open", "Open", "Open" };

                entries.Add(KeyEntry(MenuAction.Yellow, labels[0], KeyboardKey.Yellow, guitar, group));
                entries.Add(KeyEntry(MenuAction.Blue, labels[1], KeyboardKey.Blue, guitar, group));
                entries.Add(KeyEntry(MenuAction.Orange, labels[2], KeyboardKey.Orange, guitar, group));
            }

            string green = group ? (drums ? "Type" : "TypeHoldCapital") : "Select";
            entries.Add(KeyEntry(MenuAction.Green, green, KeyboardKey.Green, !guitar, group && !drums));

            string red = root ? "Close" : "Back";
            if (drums)
            {
                // A pad can't be held, so drums delete with the bottom row.
                entries.Add(KeyEntry(MenuAction.Red, red, KeyboardKey.Red, true));
            }
            else
            {
                entries.Add(new NavigationScheme.Entry(MenuAction.Red, KEY_PREFIX + red + "HoldDelete",
                    ctx => Press(ctx, KeyboardKey.Red),
                    onHoldHandler: StartHeldDelete,
                    holdSeconds: DELETE_HOLD_SECONDS));
            }

            entries.Add(KeyEntry(MenuAction.Up, "Up", KeyboardKey.Up, false));
            entries.Add(KeyEntry(MenuAction.Down, "Down", KeyboardKey.Down, false));
            entries.Add(KeyEntry(MenuAction.Left, "Move", KeyboardKey.Left, _hints == KeyboardHints.Gamepad));
            entries.Add(KeyEntry(MenuAction.Right, "Move", KeyboardKey.Right, _hints == KeyboardHints.Gamepad));
            entries.Add(KeyEntry(MenuAction.Start, "Close", KeyboardKey.Start, false));
            entries.Add(KeyEntry(MenuAction.Select, "Delete", KeyboardKey.Select, false));

            var order = drums ? PadOrder : FretOrder;
            var ordered = entries
                .OrderBy(entry => Array.IndexOf(order, entry.Action) is var index and >= 0 ? index : order.Length)
                .ToList();

            return new NavigationScheme(ordered, null);
        }

        private NavigationScheme.Entry KeyEntry(MenuAction action, string label, KeyboardKey key, bool show,
            bool capitalOnHold = false)
        {
            if (capitalOnHold)
            {
                return new NavigationScheme.Entry(action, KEY_PREFIX + label,
                    ctx => Press(ctx, key),
                    onHoldHandler: ctx => TypeCapital(ctx, key),
                    holdSeconds: CAPITAL_HOLD_SECONDS,
                    hide: !show);
            }

            return new NavigationScheme.Entry(action, KEY_PREFIX + label, ctx => Press(ctx, key), hide: !show);
        }

        #endregion

        #region Input

        private bool Owns(NavigationContext context)
        {
            if (context.Player == null)
            {
                return true;
            }

            if (_owner == null)
            {
                _owner = context.Player;
                _hints = HintsFor(_owner);
            }

            return context.Player == _owner;
        }

        private void Press(NavigationContext context, KeyboardKey key)
        {
            if (!IsOpen || !Owns(context))
            {
                return;
            }

            AfterInput(_model.Apply(key));
        }

        private void TypeCapital(NavigationContext context, KeyboardKey key)
        {
            if (!IsOpen || !Owns(context))
            {
                return;
            }

            int index = key switch
            {
                KeyboardKey.Yellow => 0,
                KeyboardKey.Blue   => 1,
                KeyboardKey.Orange => 2,
                _                  => _model.Column,
            };
            AfterInput(_model.Type(index, true));
        }

        private void StartHeldDelete(NavigationContext context)
        {
            if (!IsOpen || !Owns(context))
            {
                return;
            }

            _deleting = true;
            _deletingPlayer = context.Player;
            _nextDeleteAt = Time.unscaledTime + DELETE_REPEAT_SECONDS;
            AfterInput(_model.Apply(KeyboardKey.Select));
        }

        private void UpdateHeldDelete()
        {
            if (!Navigator.Instance.IsActionHeld(_deletingPlayer, MenuAction.Red))
            {
                _deleting = false;
                return;
            }

            if (Time.unscaledTime < _nextDeleteAt)
            {
                return;
            }

            _nextDeleteAt = Time.unscaledTime + DELETE_REPEAT_SECONDS;
            AfterInput(_model.Apply(KeyboardKey.Select));
        }

        private void AfterInput(KeyboardResult result)
        {
            WriteText();

            if (result == KeyboardResult.Done)
            {
                var field = _field;
                Close();
                field.onEndEdit?.Invoke(field.text);
                return;
            }

            _view.Render(_model);
            RefreshScheme();
        }

        // Setting the text raises the field's change event, which is what makes searches update as the player types.
        private void WriteText()
        {
            if (_field != null && _model != null && _field.text != _model.Text)
            {
                _field.text = _model.Text;
            }
        }

        private void OnComputerKeyboardText(char c)
        {
            if (!IsOpen || char.IsControl(c))
            {
                return;
            }

            var field = _field;
            WriteText();
            Close();

            _leftToComputerKeyboard = field;
            _leftAt = Time.unscaledTime;
            if (field.characterLimit <= 0 || field.text.Length < field.characterLimit)
            {
                field.text += c;
            }

            StartCoroutine(FocusAtEnd(field));
        }

        // TMP activates a field on its next update and may select all of its text then; put the caret at the end.
        private static IEnumerator FocusAtEnd(TMP_InputField field)
        {
            bool selectAll = field.onFocusSelectAll;
            field.onFocusSelectAll = false;
            field.ActivateInputField();
            yield return null;
            yield return null;
            if (field != null)
            {
                field.MoveTextEnd(false);
                field.onFocusSelectAll = selectAll;
            }
        }

        #endregion

        #region Fields

        private static bool IsInputBlocked()
        {
            return Navigator.Instance == null || Navigator.Instance.IsInputBlocked;
        }

        private static void Unfocus(TMP_InputField field)
        {
            if (field.isFocused)
            {
                field.DeactivateInputField();
            }

            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == field.gameObject)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
        }

        private static TMP_InputField FocusedField()
        {
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            var field = selected != null ? selected.GetComponentInParent<TMP_InputField>() : null;
            return field != null && field.isFocused && IsTypeable(field) ? field : null;
        }

        // The selected field, else the music library's search box, else the screen's only text field.
        private static TMP_InputField FindTargetField()
        {
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            var field = selected != null ? selected.GetComponentInParent<TMP_InputField>() : null;
            if (IsTypeable(field))
            {
                return field;
            }

            var search = FindAnyObjectByType<SongSearchingField>(FindObjectsInactive.Exclude);
            if (search != null && IsTypeable(search.InputField))
            {
                return search.InputField;
            }

            var fields = FindObjectsByType<TMP_InputField>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(IsTypeable)
                .ToList();
            return fields.Count == 1 ? fields[0] : null;
        }

        // Number fields are left alone: typing into them would skip their validation. So are the profile screen's name
        // fields: they end the rename when they lose focus, and the keyboard has to take the focus to get menu input.
        private static bool IsTypeable(TMP_InputField field)
        {
            return field != null && field.isActiveAndEnabled && field.interactable && !field.readOnly &&
                field.GetComponentInParent<ProfilesMenu>(true) == null &&
                field.contentType is TMP_InputField.ContentType.Standard or TMP_InputField.ContentType.Autocorrected
                    or TMP_InputField.ContentType.Alphanumeric or TMP_InputField.ContentType.Name;
        }

        #endregion

        public static string Label(string name) => Localize.Key(KEY_PREFIX + name);
    }
}
