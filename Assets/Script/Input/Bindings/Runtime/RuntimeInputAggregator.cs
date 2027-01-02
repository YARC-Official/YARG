using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using YARG.Core.Input;
using YARG.Core.Logging;

namespace YARG.Input.Bindings
{
    public delegate void CalibratedGameInputProcessed(ref GameInput input, double calibrationSeconds);

    public class RuntimeInputAggregator
    {
        private readonly struct AggregatedValue<T>
        {
            public readonly T Value;
            public readonly RuntimeBindingSet Source;

            public AggregatedValue(T value, RuntimeBindingSet source)
            {
                Value = value;
                Source = source;
            }
        }

        private readonly struct ButtonTransition
        {
            public readonly RuntimeBindingSet Source;
            public readonly RuntimeButtonBinding Button;
            public readonly GameInput Input;
            public double Time => Input.Time - CalibrationSeconds(Source);

            public ButtonTransition(RuntimeBindingSet source, RuntimeButtonBinding button, GameInput input)
            {
                Source = source;
                Button = button;
                Input = input;
            }
        }

        private readonly List<RuntimeBindingSet> _sources = new();
        private readonly List<ButtonTransition> _pendingButtons = new();

        private readonly Dictionary<int, HashSet<RuntimeButtonBinding>> _pressedButtons = new();
        private readonly Dictionary<RuntimeButtonBinding, GameInputProcessed> _buttonHandlers = new();

        private readonly Dictionary<int, AggregatedValue<float>> _axisStates = new();
        private readonly Dictionary<int, AggregatedValue<float>> _newAxisStates = new();

        private readonly Dictionary<int, AggregatedValue<int>> _integerStates = new();
        private readonly Dictionary<int, AggregatedValue<int>> _newIntegerStates = new();

        public event GameInputProcessed InputProcessed;
        public event CalibratedGameInputProcessed CalibratedInputProcessed;

        private InputDevice _suppressedController;
        public void SuppressController(InputDevice controller) {
            _suppressedController = controller;
        }

        public void UnsuppressController()
        {
            _suppressedController = null;
        }

        public void Add(RuntimeBindingSet source)
        {
            if (_sources.Contains(source))
            {
                return;
            }

            _sources.Add(source);

            foreach (var binding in source)
            {
                if (binding is RuntimeImpulseBinding impulse)
                {
                    GameInputProcessed handler = (ref GameInput input) => Emit(source, ref input);
                    _buttonHandlers[impulse] = handler;
                    impulse.Pressed += handler;
                }
                else if (binding is RuntimeButtonBinding button)
                {
                    GameInputProcessed handler = (ref GameInput input) => ReceiveButtonInput(source, button, ref input);
                    _buttonHandlers[button] = handler;
                    button.InputProcessed += handler;

                    if (button.State)
                    {
                        GetPressedButtons(button.Action).Add(button);
                    }
                }
            }
        }

        public void Remove(RuntimeBindingSet source)
        {
            _sources.Remove(source);
            _pendingButtons.RemoveAll(transition => transition.Source == source);

            var releasedActions = new List<int>();
            foreach (var binding in source)
            {
                if (binding is RuntimeImpulseBinding impulse)
                {
                    impulse.Pressed -= _buttonHandlers[impulse];
                    _buttonHandlers.Remove(impulse);
                }
                else if (binding is RuntimeButtonBinding button)
                {
                    button.InputProcessed -= _buttonHandlers[button];
                    _buttonHandlers.Remove(button);

                    var pressed = GetPressedButtons(button.Action);
                    bool wasPressed = pressed.Remove(button);
                    if (wasPressed && pressed.Count == 0)
                    {
                        releasedActions.Add(button.Action);
                    }
                }
            }

            foreach (int action in releasedActions)
            {
                var input = new GameInput(InputManager.CurrentInputTime, action, false);
                InputProcessed?.Invoke(ref input);
            }
        }

        public void UpdateForFrame(double time)
        {
            ProcessPendingButtons(time);
            CollectSampledInputs();
            ReleaseMissingAxes(time);
            ReleaseMissingIntegers(time);
            EmitChangedAxes(time);
            EmitChangedIntegers(time);
        }

        private void CollectSampledInputs()
        {
            _newAxisStates.Clear();
            _newIntegerStates.Clear();

            foreach (var source in _sources)
            {
                if (source.Controller == _suppressedController)
                {
                    continue;
                }

                foreach (var binding in source)
                {
                    switch (binding)
                    {
                        case RuntimeAxisBinding axis:
                            CollectAxis(axis: axis, source: source);
                            break;
                        case RuntimeIntegerBinding integer:
                            CollectInteger(integer: integer, source: source);
                            break;
                    }
                }
            }
        }

        private void CollectAxis(RuntimeAxisBinding axis, RuntimeBindingSet source)
        {
            if (!_newAxisStates.TryGetValue(axis.Action, out var current) || Math.Abs(axis.State) > Math.Abs(current.Value))
            {
                _newAxisStates[axis.Action] = new(value: axis.State, source: source);
            }
        }

        private void CollectInteger(RuntimeIntegerBinding integer, RuntimeBindingSet source)
        {
            if (!_newIntegerStates.TryGetValue(integer.Action, out var current) || integer.State > current.Value)
            {
                _newIntegerStates[integer.Action] = new(value: integer.State, source: source);
            }
        }

        private void ReleaseMissingAxes(double time)
        {
            // Automatically zero-out axis actions that were nonzero last frame but no longer have
            // any active source reporting them
            var releasedAxes = new List<int>();
            foreach (var (action, oldState) in _axisStates)
            {
                if (oldState.Value is not 0 && !_newAxisStates.ContainsKey(action))
                {
                    releasedAxes.Add(action);
                }
            }
            foreach (var action in releasedAxes)
            {
                var source = _axisStates[action].Source;
                _axisStates.Remove(action);

                var input = new GameInput(time, action, 0f);
                Emit(source, ref input);
            }
        }

        private void ReleaseMissingIntegers(double time)
        {
            // Automatically zero-out integer actions that were nonzero last frame but no longer have
            // any active source reporting them
            var releasedIntegers = new List<int>();
            foreach (var (action, oldState) in _integerStates)
            {
                if (oldState.Value is not 0 && !_newIntegerStates.ContainsKey(action))
                {
                    releasedIntegers.Add(action);
                }
            }
            foreach (var action in releasedIntegers)
            {
                var source = _integerStates[action].Source;
                _integerStates.Remove(action);

                var input = new GameInput(time, action, 0);
                Emit(source, ref input);
            }
        }

        private void EmitChangedAxes(double time)
        {
            foreach (var (action, newState) in _newAxisStates)
            {
                _axisStates.TryGetValue(action, out var oldState);

                _axisStates[action] = newState;
                if (oldState.Value == newState.Value)
                {
                    continue;
                }

                var input = new GameInput(time, action, newState.Value);
                Emit(newState.Value == 0 ? oldState.Source : newState.Source, ref input);
            }
        }

        private void EmitChangedIntegers(double time)
        {
            foreach (var (action, newState) in _newIntegerStates)
            {
                _integerStates.TryGetValue(action, out var oldState);

                _integerStates[action] = newState;
                if (oldState.Value == newState.Value)
                {
                    continue;
                }

                var input = new GameInput(time, action, newState.Value);
                Emit(newState.Value == 0 ? oldState.Source : newState.Source, ref input);
            }
        }

        private void Emit(RuntimeBindingSet source, ref GameInput input)
        {
            InputProcessed?.Invoke(ref input);
            CalibratedInputProcessed?.Invoke(ref input, CalibrationSeconds(source));
        }

        private static double CalibrationSeconds(RuntimeBindingSet source) =>
            (source?.Source?.InputCalibrationMilliseconds ?? 0) / 1000.0;

        private void ReceiveButtonInput(RuntimeBindingSet source, RuntimeButtonBinding button, ref GameInput input)
        {
            if (CalibratedInputProcessed == null)
            {
                OnButtonInputProcessed(source, button, ref input);
                return;
            }

            var transition = new ButtonTransition(source, button, input);
            int index = _pendingButtons.Count;
            while (index > 0 && _pendingButtons[index - 1].Time > transition.Time)
                index--;
            _pendingButtons.Insert(index, transition);
        }

        private void ProcessPendingButtons(double time)
        {
            if (_pendingButtons.Count == 0)
                return;

            double maximum = double.NegativeInfinity;
            foreach (var source in _sources)
                maximum = Math.Max(maximum, CalibrationSeconds(source));

            double cutoff = time - maximum;
            int processed = 0;
            foreach (var transition in _pendingButtons)
            {
                if (transition.Time > cutoff)
                    break;

                var input = transition.Input;
                OnButtonInputProcessed(transition.Source, transition.Button, ref input);
                processed++;
            }
            _pendingButtons.RemoveRange(0, processed);
        }

        private void OnButtonInputProcessed(RuntimeBindingSet source, RuntimeButtonBinding button, ref GameInput input)
        {
            if (source.Controller == _suppressedController)
            {
                return;
            }

            var pressed = GetPressedButtons(input.Action);
            bool wasPressed = pressed.Count > 0;

            if (input.Button)
            {
                pressed.Add(button);
            }
            else
            {
                pressed.Remove(button);
            }

            bool isRetriggeredPress = input.Button && button is RuntimeRetriggerBinding;

            // Only the first press and the last release of an action are passed on, plus every retriggered press
            if (pressed.Count > 0 == wasPressed && !isRetriggeredPress)
            {
                return;
            }

            Emit(source, ref input);
        }

        private HashSet<RuntimeButtonBinding> GetPressedButtons(int action)
        {
            if (!_pressedButtons.TryGetValue(action, out var pressed))
            {
                pressed = new();
                _pressedButtons[action] = pressed;
            }

            return pressed;
        }
    }
}
