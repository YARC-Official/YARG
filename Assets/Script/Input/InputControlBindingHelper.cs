using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Input.Bindings;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Input
{
    /// <summary>
    /// Contains the bits that capture input keypresses when creating control bindings
    /// </summary>
    public class InputControlBindingHelper : MonoSingleton<InputControlBindingHelper>
    {
        private enum State
        {
            Waiting,
            Select,
            Done
        }

        [Flags]
        private enum AllowedControl
        {
            None = 0,

            // Control types
            Axis   = 0x01,
            Button = 0x02,
            // Doesn't really make sense unless we want to allow things like binding specific
            // values to a button binding or using a range of values as an axis
            // Integer = 0x04,

            // Control attributes
            Noisy     = 0x0100,
            Synthetic = 0x0200,

            All = Axis | Button | Noisy | Synthetic
        }

        private const float GROUP_TIME_THRESHOLD = 0.1f;

        private State             _state;
        private InputDevice       _dummyController;
        private AllowedControl    _allowedControls = AllowedControl.All;

        private          float?             _bindGroupingTimer;
        private readonly List<InputControl> _possibleControls = new();
        private readonly HashSet<InputControl> _heldAtCaptureStart = new();

        // Screens whether a control is A) of a valid type to be quick-bound to the current binding, and
        // B) whether it is currently being actuated
        private Func<InputControl, bool> _quickBindScreener;

        private HashSet<string> _allowedControlPaths;

        public async UniTask<List<InputControl>> GetControl(InputDevice controller, CancellationToken token, BindingType bindingType)
        {
            _quickBindScreener = BindingSetHelper.GetQuickBindScreener(bindingType);
            _dummyController = controller;
            _allowedControlPaths = GetAllowedControlPaths(controller, bindingType);

            _state = State.Waiting;
            _possibleControls.Clear();
            _heldAtCaptureStart.Clear();
            foreach (var control in controller.allControls)
            {
                if (ControlAllowed(control) && _quickBindScreener(control))
                {
                    _heldAtCaptureStart.Add(control);
                }
            }

            try
            {
                // Listen until we cancel or an input is grabbed
                InputState.onChange += Listen;
                await UniTask.WaitUntil(() => _state != State.Waiting, cancellationToken: token);
                InputState.onChange -= Listen;

                return _possibleControls;
            }
            finally
            {
                _state = State.Done;
                _bindGroupingTimer = null;
                InputState.onChange -= Listen;
            }
        }

        public void Update()
        {
            // The grouping timer has not started yet
            if (_bindGroupingTimer is null) return;

            if (_bindGroupingTimer <= 0f)
            {
                _state = State.Select;
                _bindGroupingTimer = null;
            }
            else
            {
                _bindGroupingTimer -= Time.deltaTime;
            }
        }

        public void Listen(InputDevice controller, InputEventPtr iep)
        {
            // Ignore controls for devices that aren't the dummy
            if (controller != _dummyController)
            {
                return;
            }

            // The eventPtr is not used here, as it is not guaranteed to be valid,
            // and even if it were, it would no longer be useful for determining which controls changed
            // since the state from that event has already been written to the device buffers by this time
            foreach (var control in controller.allControls)
            {
                // Ignore globally-disallowed controls
                if (!ControlAllowed(control))
                {
                    continue;
                }

                var controlPath = BindingSetHelper.TrimControllerName(control, controller);

                // Ignore controls that are disallowed for this binding type
                if (_allowedControlPaths is not null && !_allowedControlPaths.Contains(controlPath))
                {
                    continue;
                }

                // Ignore controls that aren't being actuated
                if (!_quickBindScreener(control))
                {
                    _heldAtCaptureStart.Remove(control);
                    continue;
                }

                // The controller button that opened Record may still be held.
                if (_heldAtCaptureStart.Contains(control))
                {
                    continue;
                }

                if (!_possibleControls.Contains(control))
                {
                    _possibleControls.Add(control);
                }

                // Reset timer
                _bindGroupingTimer = GROUP_TIME_THRESHOLD;
            }
        }

        private static HashSet<string> GetAllowedControlPaths(InputDevice controller, BindingType bindingType)
        {
            var family = LayoutHelper.InputDeviceToControllerFamily(controller);

            if (family is ControllerFamily.Other)
            {
                return null;
            }

            return BindingSetHelper.GetAllowedControlPaths(family, bindingType);
        }

        private bool ControlAllowed(InputControl control)
        {
            // AnyKeyControl is excluded as it would always be active
            if (control is AnyKeyControl)
            {
                return false;
            }

            // Check that the control is allowed
            if ((control.noisy && (_allowedControls & AllowedControl.Noisy) == 0) ||
                (control.synthetic && (_allowedControls & AllowedControl.Synthetic) == 0) ||
                // Buttons must be checked before axes, as ButtonControl inherits from AxisControl
                (control is ButtonControl && (_allowedControls & AllowedControl.Button) == 0) ||
                (control is AxisControl && (_allowedControls & AllowedControl.Axis) == 0))
            {
                return false;
            }

            // Modifier keys on keyboard have both individual left/right controls and combined controls,
            // we want to ignore the combined controls to prevent ambiguity
            if (control.device is Keyboard keyboard &&
                (control == keyboard.shiftKey ||
                control == keyboard.ctrlKey ||
                control == keyboard.altKey))
            {
                return false;
            }

            return true;
        }
    }
}
