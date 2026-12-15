using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using YARG.Input;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Reports presses and meaningful control movements on seated players' controllers so their
    /// cards can react. A press reports activity; a release only updates held state (reporting a
    /// hold ending when the last button goes up), so letting go does not pulse the card. Axis
    /// movement reports only once it has moved past the threshold from the last reported value.
    /// Event-driven off the global raw-input hooks while listening.
    /// </summary>
    internal sealed class DeviceActivity
    {
        private const float AXIS_ACTIVITY_THRESHOLD = 0.2f;
        private const float VECTOR_ACTIVITY_THRESHOLD = 0.25f;

        private readonly Band _band;
        private readonly Dictionary<InputControl, Vector3> _lastValues = new();
        private readonly Dictionary<Card, HashSet<ButtonControl>> _heldButtons = new();
        private bool _listening;

        public DeviceActivity(Band band)
        {
            _band = band;
            _band.CardsChanged += PruneHeldCards;
        }

        private void PruneHeldCards()
        {
            if (_heldButtons.Count == 0)
            {
                return;
            }

            foreach (var card in _heldButtons.Keys.ToList())
            {
                if (!_band.Seating.CardsInSeatOrder.Contains(card))
                {
                    EndHold(card);
                }
            }
        }

        public event Action<Card> ButtonPressed;
        public event Action<Card> ButtonHeld;
        public event Action<Card> HeldCleared;

        public void SetListening(bool active)
        {
            if (_listening == active)
            {
                return;
            }

            _listening = active;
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
                isActive |= ProcessControl(
                    control: control,
                    eventPtr: eventPtr,
                    card: card);
            }

            if (isActive)
            {
                ButtonPressed?.Invoke(card);
            }
        }

        private bool ProcessControl(InputControl control, InputEventPtr eventPtr, Card card)
        {
            if (control.noisy)
            {
                return false;
            }

            if (control is ButtonControl button)
            {
                return UpdateButton(
                    card: card,
                    button: button,
                    eventPtr: eventPtr);
            }

            return IsActivity(
                control: control,
                eventPtr: eventPtr);
        }

        private bool UpdateButton(Card card, ButtonControl button, InputEventPtr eventPtr)
        {
            float value = button.ReadValueFromEvent(eventPtr);
            bool down = button.IsValueConsideredPressed(value);
            return down
                ? Press(
                    card: card,
                    button: button)
                : Release(
                    card: card,
                    button: button);
        }

        private bool Press(Card card, ButtonControl button)
        {
            if (!_heldButtons.TryGetValue(
                key: card,
                value: out var heldButtons))
            {
                heldButtons = new HashSet<ButtonControl>();
                _heldButtons[card] = heldButtons;
            }

            bool wasEmpty = heldButtons.Count == 0;
            bool pressed = heldButtons.Add(button);
            if (pressed && wasEmpty)
            {
                ButtonHeld?.Invoke(card);
            }

            return pressed;
        }

        private bool Release(Card card, ButtonControl button)
        {
            if (!_heldButtons.TryGetValue(
                key: card,
                value: out var heldButtons) || !heldButtons.Remove(button))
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

        private void EndHold(Card card)
        {
            _heldButtons.Remove(card);
            HeldCleared?.Invoke(card);
        }

        private Card FindCard(InputDevice device)
        {
            foreach (var card in _band.Seating.CardsInSeatOrder)
            {
                var deviceInfo = card.Player.DeviceInfo;
                if (deviceInfo != null && deviceInfo.ContainsController(device))
                {
                    return card;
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
            if (!_lastValues.TryGetValue(
                key: control,
                value: out var lastReportedValue))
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
}
