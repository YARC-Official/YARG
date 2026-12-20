using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace YARG.Input.Bindings
{
    public class RuntimeSingleButtonBinding : RuntimeSingleBinding<float>
    {
        public bool Inverted { get; }
        public DebounceMode DebounceMode { get; set; }
        public float PressPoint { get; }
        private DebounceTimer<float> _debounceTimer;
        public bool IsPressed => State >= PressPoint;
        public bool JustPressed { get; private set; }

        private float _invertSign => Inverted ? -1 : 1;

        public RuntimeSingleButtonBinding(
        InputControl<float> control,
        ReusableSingleButtonBinding reusableBinding)
        : base(control)
        {
            _debounceTimer = new()
            {
                TimeThreshold = reusableBinding.DebounceThreshold,
            };

            Inverted = reusableBinding.Inverted;
            DebounceMode = reusableBinding.DebounceMode;
            PressPoint = reusableBinding.HasPressPointOverride
                ? reusableBinding.PressPoint
                : control is ButtonControl button
                    ? button.pressPointOrDefault
                    : InputSystem.settings.defaultButtonPressPoint;
        }

        public void UpdateDebounce(double time)
        {
            if (!_debounceTimer.IsRunning)
            {
                JustPressed = false;
                return;
            }

            ResolveDebounce(time);
        }

        public override void UpdateState(double time, float value)
        {
            _debounceTimer.UpdateValue(value * _invertSign);
            ResolveDebounce(time);
        }

        private void ResolveDebounce(double time)
        {
            if (!_debounceTimer.HasElapsed(time))
            {
                JustPressed = false;
                return;
            }

            bool wasPressed = IsPressed;
            State = _debounceTimer.Stop();
            JustPressed = !wasPressed && IsPressed;
            InvokeStateChanged(State);

            if (ShouldArmDebounce(wasPressed))
            {
                _debounceTimer.Start(time);
            }
        }

        private bool ShouldArmDebounce(bool wasPressed)
        {
            if (IsPressed == wasPressed)
            {
                return false;
            }

            return DebounceMode switch
            {
                DebounceMode.Press => IsPressed,
                DebounceMode.Release => !IsPressed,
                DebounceMode.PressAndRelease => true,
                _ => false,
            };
        }
    }
}
