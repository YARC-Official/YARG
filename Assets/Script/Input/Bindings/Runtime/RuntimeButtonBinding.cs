using System;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using YARG.Core.Input;
using YARG.Core.Logging;

namespace YARG.Input.Bindings
{
    public class RuntimeButtonBinding : RuntimeControlBinding<RuntimeSingleButtonBinding, float>
    {
        public bool State { get; protected set; }

        private readonly DebounceTimer<bool> _debounceTimer;

        public long DebounceThreshold
        {
            get => _debounceTimer.TimeThreshold;
        }

        public RuntimeButtonBinding(InputDevice controller, ReusableButtonBinding reusableBinding)
            : base(reusableBinding.Action, reusableBinding.Name)
        {
            _debounceTimer = new()
            {
                TimeThreshold = reusableBinding.DebounceThreshold
            };

            foreach (var singleBinding in reusableBinding.Bindings)
            {
                var singleRuntimeBinding = singleBinding.MakeRuntime(controller) as RuntimeSingleButtonBinding;

                if (singleRuntimeBinding is not null)
                {
                    _bindings.Add(singleRuntimeBinding);
                }
            }
        }

        public override bool IsControlActuated(InputControl<float> control)
        {
            var previousValue = control.ReadValueFromPreviousFrame();
            var currentValue = control.ReadValue();

            bool actuated = Math.Abs(currentValue - previousValue) >= AXIS_DELTA_THRESHOLD;

            if (control is ButtonControl button)
            {
                return actuated && currentValue >= button.pressPointOrDefault;
            }

            return actuated;
        }

        protected override void OnStateChanged(RuntimeSingleButtonBinding singleBinding, double time)
        {
            bool collectiveState = UpdateBindings(time, singleBinding);
            UpdateCollectiveState(time, collectiveState);
        }

        public override void UpdateForFrame(double updateTime)
        {
            bool previousState = State;
            bool collectiveState = UpdateBindings(updateTime);
            UpdateCollectiveState(updateTime, collectiveState);
            if (State != previousState)
            {
                FireStateChanged();
            }
        }

        protected bool UpdateBindings(double time, RuntimeSingleButtonBinding alreadyUpdated = null)
        {
            bool collectiveState = false;
            foreach (var binding in _bindings)
            {
                if (binding != alreadyUpdated)
                {
                    binding.UpdateDebounce(time);
                }

                collectiveState |= binding.IsPressed;
            }

            return collectiveState;
        }

        protected bool UpdateCollectiveState(double time, bool collectiveState)
        {
            _debounceTimer.UpdateValue(collectiveState);
            if (!_debounceTimer.HasElapsed(time))
            {
                return false;
            }

            bool nextState = _debounceTimer.Stop();
            if (nextState != State)
            {
                State = nextState;
                FireStateInputEvent(time, State);

                if (State)
                {
                    _debounceTimer.Start(time);
                }
            }

            return true;
        }

        protected virtual void FireStateInputEvent(double time, bool state)
        {
            FireInputEvent(time, state);
        }
    }

    // A retrigger binding is a button binding that also sends a Pressed event whenever one of its
    // SingleBindings is pressed while another is already held, so every press counts on its own.
    // Released events are still only fired when the last SingleBinding is released.
    public class RuntimeRetriggerBinding : RuntimeButtonBinding
    {
        public RuntimeRetriggerBinding(InputDevice controller, ReusableButtonBinding reusableBinding)
            : base(controller, reusableBinding)
        {
        }

        protected override void OnStateChanged(RuntimeSingleButtonBinding singleBinding, double time)
        {
            bool wasHeld = State;
            base.OnStateChanged(singleBinding, time);
            FireRetriggeredPress(time, wasHeld);
        }

        public override void UpdateForFrame(double updateTime)
        {
            bool wasHeld = State;
            base.UpdateForFrame(updateTime);
            FireRetriggeredPress(updateTime, wasHeld);
        }

        private void FireRetriggeredPress(double time, bool wasHeld)
        {
            if (!wasHeld || !State || !AnyBindingJustPressed())
            {
                return;
            }

            FireInputEvent(time, true);
        }

        private bool AnyBindingJustPressed()
        {
            foreach (var binding in _bindings)
            {
                if (binding.JustPressed)
                {
                    return true;
                }
            }

            return false;
        }
    }

    // An impulse binding is like a button binding, with two changes:
    //  * It sends a Pressed event whenever any of its SingleBindings is pressed, even if
    //       another is already held. State is still aggregated, and Released events are
    //       still only fired when the last SingleBinding is released, not per individual
    //       release
    //  * It includes velocity information
    public class RuntimeImpulseBinding : RuntimeButtonBinding
    {
        public event GameInputProcessed Pressed;

        private readonly DebounceTimer<bool> _pressTimer;

        public RuntimeImpulseBinding(InputDevice controller, ReusableButtonBinding reusableBinding)
            : base(controller, reusableBinding)
        {
            _pressTimer = new()
            {
                TimeThreshold = reusableBinding.DebounceThreshold
            };
        }

        protected override void OnStateChanged(RuntimeSingleButtonBinding singleBinding, double time)
        {
            bool collectiveState = UpdateBindings(time, singleBinding);
            if (UpdateCollectiveState(time, collectiveState))
            {
                FirePendingPresses(time);
            }
        }

        public override void UpdateForFrame(double updateTime)
        {
            bool previousState = State;
            bool collectiveState = UpdateBindings(updateTime);
            if (UpdateCollectiveState(updateTime, collectiveState))
            {
                FirePendingPresses(updateTime);
            }

            if (State != previousState)
            {
                FireStateChanged();
            }
        }

        private void FirePendingPresses(double time)
        {
            foreach (var binding in _bindings)
            {
                if (binding.JustPressed && _pressTimer.HasElapsed(time))
                {
                    _pressTimer.Start(time);
                    FirePressedEvent(binding, time);
                }
            }
        }

        protected override void FireStateInputEvent(double time, bool state)
        {
            if (!state)
            {
                base.FireStateInputEvent(time, state);
            }
        }

        protected virtual void FirePressedEvent(RuntimeSingleButtonBinding singleBinding, double time)
        {
            // Use the triggering binding's state rather than the live control values, so a held
            // sibling binding cannot donate its velocity to this press.
            var velocity = Math.Abs(singleBinding.State);

            var input = new GameInput(time, Action, velocity);

            if (!Enabled)
            {
                return;
            }

            try
            {
                Pressed?.Invoke(ref input);
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, $"Exception when firing input event for {Key}");
            }
        }
    }
}
