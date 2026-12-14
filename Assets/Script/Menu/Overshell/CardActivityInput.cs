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
    /// Reports presses, held buttons, and meaningful control movements on seated players' controllers so their cards
    /// can react.
    /// </summary>
    internal sealed class CardActivityInput
    {
        private const float AXIS_ACTIVITY_THRESHOLD = 0.2f;
        private const float VECTOR_ACTIVITY_THRESHOLD = 0.25f;

        private readonly OvershellSession _session;
        private readonly Dictionary<InputControl, Vector3> _lastValues = new();
        private readonly Dictionary<CardModel, HashSet<ButtonControl>> _heldButtons = new();

        public CardActivityInput(OvershellSession session)
        {
            _session = session;
        }

        public event Action<CardModel> ControlActivity;

        public event Action<CardModel, bool> HoldChanged;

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

        private bool ProcessControl(InputControl control, InputEventPtr eventPtr, CardModel card)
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

        private bool UpdateButton(CardModel card, ButtonControl button, InputEventPtr eventPtr)
        {
            float value = button.ReadValueFromEvent(eventPtr);
            bool down = button.IsValueConsideredPressed(value);
            return down ? Press(card, button) : Release(card, button);
        }

        private bool Press(CardModel card, ButtonControl button)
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

        private bool Release(CardModel card, ButtonControl button)
        {
            if (!_heldButtons.TryGetValue(card, out var heldButtons) || !heldButtons.Remove(button))
            {
                return false;
            }

            if (heldButtons.Count == 0)
            {
                _heldButtons.Remove(card);
                HoldChanged?.Invoke(card, false);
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
                    _heldButtons.Remove(card);
                    HoldChanged?.Invoke(card, false);
                }
            }
        }

        private void ReleaseAllHolds()
        {
            foreach (var card in _heldButtons.Keys)
            {
                HoldChanged?.Invoke(card, false);
            }

            _heldButtons.Clear();
        }

        private CardModel FindCard(InputDevice device)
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
            if (!_lastValues.TryGetValue(control, out var lastValue))
            {
                _lastValues[control] = value;
                return false;
            }

            bool moved = Vector3.Distance(value, lastValue) >= threshold;
            if (moved)
            {
                _lastValues[control] = value;
            }

            return moved;
        }
    }
}
