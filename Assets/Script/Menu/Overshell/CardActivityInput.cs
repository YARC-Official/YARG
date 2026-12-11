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
        private readonly Dictionary<InputControl, float> _axisValues = new();
        private readonly Dictionary<InputControl, Vector2> _vector2Values = new();
        private readonly Dictionary<InputControl, Vector3> _vector3Values = new();
        private readonly Dictionary<CardModel, HashSet<ButtonControl>> _heldButtons = new();

        private bool _isListening;

        public CardActivityInput(OvershellSession session)
        {
            _session = session;
        }

        public event Action<CardModel> ControlActivity;

        public event Action<CardModel, bool> HoldChanged;

        public void StartListening()
        {
            if (_isListening)
            {
                return;
            }

            _isListening = true;
            InputSystem.onEvent += OnEvent;
        }

        public void StopListening()
        {
            if (!_isListening)
            {
                return;
            }

            _isListening = false;
            InputSystem.onEvent -= OnEvent;
            _axisValues.Clear();
            _vector2Values.Clear();
            _vector3Values.Clear();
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
            for (int i = 0; i < _session.Seats.Count; i++)
            {
                var seat = _session.Seats[i];
                if (seat == null)
                {
                    continue;
                }

                var deviceInfo = seat.Player.DeviceInfo;
                if (deviceInfo != null && deviceInfo.ContainsController(device))
                {
                    return seat;
                }
            }

            return null;
        }

        private bool IsActivity(InputControl control, InputEventPtr eventPtr)
        {
            if (control is InputControl<float> value)
            {
                return IsFloatActivity(value, eventPtr);
            }

            if (control is Vector2Control vector2)
            {
                return IsVector2Activity(vector2, eventPtr);
            }

            if (control is Vector3Control vector3)
            {
                return IsVector3Activity(vector3, eventPtr);
            }

            return false;
        }

        private bool IsFloatActivity(InputControl<float> control, InputEventPtr eventPtr)
        {
            float value = control.ReadValueFromEvent(eventPtr);
            if (!_axisValues.TryGetValue(control, out var lastValue))
            {
                _axisValues[control] = value;
                return true;
            }

            if (Mathf.Abs(value - lastValue) < AXIS_ACTIVITY_THRESHOLD)
            {
                return false;
            }

            _axisValues[control] = value;
            return true;
        }

        private bool IsVector2Activity(Vector2Control control, InputEventPtr eventPtr)
        {
            var value = control.ReadValueFromEvent(eventPtr);
            if (!_vector2Values.TryGetValue(control, out var lastValue))
            {
                _vector2Values[control] = value;
                return true;
            }

            if (Vector2.Distance(value, lastValue) < VECTOR_ACTIVITY_THRESHOLD)
            {
                return false;
            }

            _vector2Values[control] = value;
            return true;
        }

        private bool IsVector3Activity(Vector3Control control, InputEventPtr eventPtr)
        {
            var value = control.ReadValueFromEvent(eventPtr);
            if (!_vector3Values.TryGetValue(control, out var lastValue))
            {
                _vector3Values[control] = value;
                return true;
            }

            if (Vector3.Distance(value, lastValue) < VECTOR_ACTIVITY_THRESHOLD)
            {
                return false;
            }

            _vector3Values[control] = value;
            return true;
        }
    }
}
