using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using YARG.Helpers;
using YARG.Input;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Reports presses, held buttons, and meaningful control movements on seated players' controllers so their cards
    /// can react. A press reports activity; a release only updates held state (reporting a hold ending when the last
    /// button goes up), so letting go does not pulse the card. Axis movement reports only once it has moved past the
    /// threshold from the last reported value.
    /// </summary>
    internal sealed class InputRouter
    {
        private const float AXIS_ACTIVITY_THRESHOLD = 0.2f;
        private const float VECTOR_ACTIVITY_THRESHOLD = 0.25f;

        private readonly StripSession _session;
        private readonly Dictionary<InputControl, Vector3> _lastValues = new();
        private readonly Dictionary<CardState, HashSet<ButtonControl>> _heldButtons = new();

        public InputRouter(StripSession session)
        {
            _session = session;
        }

        public event Action<CardState> ControlActivity;

        public event Action<CardState, bool> HoldChanged;

        public event Action<InputDevice> DeviceJoinPressed;

        public event Action<CardState, KeyAction, bool> CardKeyRequested;

        public event Action<RawButtonEvent> MenuKeyRequested;

        public void Tick(RawInputFrame frame, InputInfo info)
        {
            if (info.Mode != StripMode.Song || info.IsBlocked)
            {
                return;
            }

            foreach (var buttonEvent in frame.ButtonEvents)
            {
                if (!buttonEvent.IsPressed)
                {
                    continue;
                }

                var entry = FindEntry(info, buttonEvent.Player);
                bool canControl = buttonEvent.Player == null ||
                    entry == null || entry.CanControlOvershell;
                var card = canControl ? entry?.Card : null;
                bool isMenuExit = buttonEvent.Action == KeyAction.Back &&
                    (card == null || (entry != null && entry.IsAtTopLevel));
                if (isMenuExit)
                {
                    MenuKeyRequested?.Invoke(buttonEvent);
                }
                else if (card != null)
                {
                    CardKeyRequested?.Invoke(card, buttonEvent.Action, buttonEvent.IsRepeat);
                }
                else
                {
                    MenuKeyRequested?.Invoke(buttonEvent);
                }
            }
        }

        private static InputInfoEntry FindEntry(InputInfo info, YargPlayer player)
        {
            foreach (var entry in info.Entries)
            {
                bool isMatch = player == null ? entry.IsFocused : entry.Player == player;
                if (isMatch)
                {
                    return entry;
                }
            }

            return null;
        }

        public bool HandleUnclaimedDevice(InputDevice device)
        {
            var joinableDevice = MidiPortHelper.GetJoinableDevice(device);
            if (joinableDevice != null)
            {
                DeviceJoinPressed?.Invoke(joinableDevice);
            }

            return false;
        }

        public void ClearHeldInput() => SetListening(active: false);

        public void SetListening(bool active)
        {
            InputSystem.onEvent -= OnEvent;
            InputSystem.onDeviceChange -= OnDeviceChange;
            if (active)
            {
                InputSystem.onEvent += OnEvent;
                InputSystem.onDeviceChange += OnDeviceChange;
                return;
            }

            _lastValues.Clear();
            ReleaseAllHolds();
        }

        private void OnEvent(InputEventPtr eventPtr, InputDevice device)
        {
            if (InputManager.IsEditorUpdate)
            {
                return;
            }

            if (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>())
            {
                return;
            }

            var card = FindCard(device);
            if (card == null)
            {
                return;
            }

            bool isActive = false;
            foreach (var control in eventPtr.EnumerateChangedControls())
            {
                isActive |= ProcessControl(control, eventPtr, card);
            }

            if (isActive)
            {
                ControlActivity?.Invoke(card);
            }
        }

        private bool ProcessControl(InputControl control, InputEventPtr eventPtr, CardState card)
        {
            if (control.noisy)
            {
                return false;
            }

            if (control is ButtonControl button)
            {
                return UpdateButton(card, button, eventPtr);
            }

            return IsActivity(control, eventPtr);
        }

        private bool UpdateButton(CardState card, ButtonControl button, InputEventPtr eventPtr)
        {
            float value = button.ReadValueFromEvent(eventPtr);
            bool down = button.IsValueConsideredPressed(value);
            return down ? Press(card, button) : Release(card, button);
        }

        private bool Press(CardState card, ButtonControl button)
        {
            if (!_heldButtons.TryGetValue(card, out var heldButtons))
            {
                heldButtons = new HashSet<ButtonControl>();
                _heldButtons[card] = heldButtons;
            }

            bool wasEmpty = heldButtons.Count == 0;
            bool pressed = heldButtons.Add(button);
            if (pressed && wasEmpty)
            {
                HoldChanged?.Invoke(card, true);
            }

            return pressed;
        }

        private bool Release(CardState card, ButtonControl button)
        {
            if (!_heldButtons.TryGetValue(card, out var heldButtons) || !heldButtons.Remove(button))
            {
                return false;
            }

            if (heldButtons.Count == 0)
            {
                EndHold(card);
            }

            return false;
        }

        private void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (change is not (InputDeviceChange.Removed or InputDeviceChange.Disconnected))
            {
                return;
            }

            foreach (var control in _lastValues.Keys.Where(control => control.device == device).ToList())
            {
                _lastValues.Remove(control);
            }

            foreach (var card in _heldButtons.Keys.ToList())
            {
                var heldButtons = _heldButtons[card];
                heldButtons.RemoveWhere(button => button.device == device);
                if (heldButtons.Count == 0)
                {
                    EndHold(card);
                }
            }
        }

        private void ReleaseAllHolds()
        {
            foreach (var card in _heldButtons.Keys.ToList())
            {
                EndHold(card);
            }
        }

        private void EndHold(CardState card)
        {
            _heldButtons.Remove(card);
            HoldChanged?.Invoke(card, false);
        }

        private CardState FindCard(InputDevice device)
        {
            foreach (var seat in _session.Seats)
            {
                if (seat == null)
                {
                    continue;
                }

                var deviceInfo = seat.Player.DeviceInfo;
                if (deviceInfo == null)
                {
                    continue;
                }

                if (deviceInfo.ContainsController(device))
                {
                    return seat;
                }
            }

            return null;
        }

        private bool IsActivity(InputControl control, InputEventPtr eventPtr)
        {
            Vector3 value;
            float threshold;
            if (control is InputControl<float> floatControl)
            {
                float axis = floatControl.ReadValueFromEvent(eventPtr);
                value = new Vector3(axis, 0f, 0f);
                threshold = AXIS_ACTIVITY_THRESHOLD;
            }
            else if (control is Vector2Control vector2Control)
            {
                var axes = vector2Control.ReadValueFromEvent(eventPtr);
                value = new Vector3(axes.x, axes.y, 0f);
                threshold = VECTOR_ACTIVITY_THRESHOLD;
            }
            else if (control is Vector3Control vector3Control)
            {
                value = vector3Control.ReadValueFromEvent(eventPtr);
                threshold = VECTOR_ACTIVITY_THRESHOLD;
            }
            else
            {
                return false;
            }

            return HasMoved(
                control: control,
                value: value,
                threshold: threshold);
        }

        private bool HasMoved(InputControl control, Vector3 value, float threshold)
        {
            if (!_lastValues.TryGetValue(control, out var lastReportedValue))
            {
                _lastValues[control] = value;
                return false;
            }

            bool movedBeyondThreshold = Vector3.Distance(value, lastReportedValue) >= threshold;
            if (movedBeyondThreshold)
            {
                _lastValues[control] = value;
            }

            return movedBeyondThreshold;
        }
    }

    /// <summary>
    /// One key press in a frame: which player pressed it, which action it means, and whether it repeats.
    /// </summary>
    internal readonly struct RawButtonEvent
    {
        public readonly YargPlayer Player;
        public readonly KeyAction Action;
        public readonly bool IsPressed;
        public readonly bool IsRepeat;

        public RawButtonEvent(YargPlayer player, KeyAction action, bool isPressed, bool isRepeat)
        {
            Player = player;
            Action = action;
            IsPressed = isPressed;
            IsRepeat = isRepeat;
        }
    }

    /// <summary>One frame of raw key presses for the router to route.</summary>
    internal readonly struct RawInputFrame
    {
        public readonly float DeltaSeconds;
        public readonly IReadOnlyList<RawButtonEvent> ButtonEvents;

        public RawInputFrame(float deltaSeconds, IReadOnlyList<RawButtonEvent> buttonEvents)
        {
            DeltaSeconds = deltaSeconds;
            ButtonEvents = buttonEvents;
        }
    }

    /// <summary>
    /// One seated card as the router sees it: who controls it, where it stands, and whether it is focused.
    /// </summary>
    internal sealed class InputInfoEntry
    {
        public InputInfoEntry(YargPlayer player, CardState card, bool canControlOvershell,
            bool canControlMenus, bool isExpanded, Phase phase, Screen topScreen, bool isReady,
            bool isAtTopLevel, bool isFocused)
        {
            Player = player;
            Card = card;
            CanControlOvershell = canControlOvershell;
            CanControlMenus = canControlMenus;
            IsExpanded = isExpanded;
            Phase = phase;
            TopScreen = topScreen;
            IsReady = isReady;
            IsAtTopLevel = isAtTopLevel;
            IsFocused = isFocused;
        }

        public readonly YargPlayer Player;
        public readonly CardState Card;
        public readonly bool CanControlOvershell;
        public readonly bool CanControlMenus;
        public readonly bool IsExpanded;
        public readonly Phase Phase;
        public readonly Screen TopScreen;
        public readonly bool IsReady;
        public readonly bool IsAtTopLevel;
        public readonly bool IsFocused;
    }

    /// <summary>
    /// Everything the router needs to route a frame: the strip mode, whether input is blocked, and
    /// one entry per seated card.
    /// </summary>
    internal sealed class InputInfo
    {
        public InputInfo(StripMode mode, bool isBlocked, bool hasKeyboardProfile,
            bool anyExpandedControllerCard, IReadOnlyList<InputInfoEntry> entries)
        {
            Mode = mode;
            IsBlocked = isBlocked;
            HasKeyboardProfile = hasKeyboardProfile;
            AnyExpandedControllerCard = anyExpandedControllerCard;
            Entries = entries;
        }

        public readonly StripMode Mode;
        public readonly bool IsBlocked;
        public readonly bool HasKeyboardProfile;
        public readonly bool AnyExpandedControllerCard;
        public readonly IReadOnlyList<InputInfoEntry> Entries;
    }
}
