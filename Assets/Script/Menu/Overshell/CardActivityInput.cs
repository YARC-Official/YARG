using System;
using System.Collections.Generic;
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

        private bool _isListening;

        public CardActivityInput(OvershellSession session)
        {
            _session = session;
        }

        public event Action<CardModel> ControlActivity;

        public event Action<CardModel, bool> HoldChanged;

        public void SetListening(bool active)
        {
            if (active)
            {
                StartListening();
                return;
            }

            StopListening();
        }

        private void StartListening()
        {
            if (_isListening)
            {
                return;
            }

            _isListening = true;
            InputSystem.onEvent += OnEvent;
        }

        private void StopListening()
        {
            if (!_isListening)
            {
                return;
            }

            _isListening = false;
            InputSystem.onEvent -= OnEvent;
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

            var heldButtons = GetHeldButtons(card);
            bool wasHeld = heldButtons.Count > 0;
            bool isActive = false;
            foreach (var control in eventPtr.EnumerateChangedControls())
            {
                if (control.noisy)
                {
                    continue;
                }

                if (control is ButtonControl button)
                {
                    isActive |= UpdateHeldButton(heldButtons, button, eventPtr);
                    continue;
                }

                isActive |= IsActivity(control, eventPtr);
            }

            bool isHeld = heldButtons.Count > 0;
            if (isHeld != wasHeld)
            {
                HoldChanged?.Invoke(card, isHeld);
            }

            if (isActive)
            {
                ControlActivity?.Invoke(card);
            }
        }

        private HashSet<ButtonControl> GetHeldButtons(CardModel card)
        {
            if (!_heldButtons.TryGetValue(card, out var heldButtons))
            {
                heldButtons = new HashSet<ButtonControl>();
                _heldButtons[card] = heldButtons;
            }

            return heldButtons;
        }

        private static bool UpdateHeldButton(HashSet<ButtonControl> heldButtons, ButtonControl button,
            InputEventPtr eventPtr)
        {
            if (button.IsValueConsideredPressed(button.ReadValueFromEvent(eventPtr)))
            {
                return heldButtons.Add(button);
            }

            heldButtons.Remove(button);
            return false;
        }

        private void ReleaseAllHolds()
        {
            foreach (var pair in _heldButtons)
            {
                if (pair.Value.Count > 0)
                {
                    HoldChanged?.Invoke(pair.Key, false);
                }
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
                return true;
            }

            bool moved = Vector3.Distance(value, lastValue) >= threshold;
            if (!moved)
            {
                return false;
            }

            _lastValues[control] = value;
            return true;
        }
    }
}
