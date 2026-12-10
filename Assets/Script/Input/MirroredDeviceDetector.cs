using System;
using System.Collections.Generic;
using System.Linq;
using Minis;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

namespace YARG.Input
{
    /// <summary>
    /// Spots devices that copy another device's input, such as the Steam Virtual Gamepad that mirrors a real
    /// controller, or one instrument that the system lists several times. Two devices count as copies once their
    /// buttons go down and back up together, within a few milliseconds, several times in a row; two people pressing
    /// at once never stay in step that long. The device that reacted later is the copy, unless a player owns it and
    /// not the other one. A device is never marked as a copy of a device that is already a copy, so one device of
    /// every mirrored group always remains. MIDI devices are left out: a port's All Channels device repeats every
    /// channel device on purpose, and <see cref="YARG.Helpers.MidiPortHelper"/> decides which of them can join.
    /// </summary>
    internal sealed class MirroredDeviceDetector
    {
        private const double MIRROR_WINDOW_SECONDS = 0.05;
        private const int MATCHING_EDGES_TO_CONFIRM = 6;

        private sealed class DeviceState
        {
            public readonly ButtonControl[] Buttons;
            public bool IsHeld;
            public int EdgeCount;
            public double LastEdgeTime;

            public DeviceState(ButtonControl[] buttons)
            {
                Buttons = buttons;
            }
        }

        private readonly struct DevicePair : IEquatable<DevicePair>
        {
            public readonly InputDevice Lower;
            public readonly InputDevice Upper;

            public DevicePair(InputDevice first, InputDevice second)
            {
                bool firstIsLower = first.deviceId < second.deviceId;
                Lower = firstIsLower ? first : second;
                Upper = firstIsLower ? second : first;
            }

            public bool Contains(InputDevice device) => Lower == device || Upper == device;
            public bool Equals(DevicePair other) => Lower == other.Lower && Upper == other.Upper;
            public override bool Equals(object obj) => obj is DevicePair other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(Lower.deviceId, Upper.deviceId);
        }

        private sealed class Streak
        {
            public int LowerEdgeCount;
            public int UpperEdgeCount;
            public int Length;
        }

        private readonly Dictionary<InputDevice, DeviceState> _devices = new();
        private readonly Dictionary<DevicePair, Streak> _streaks = new();
        private readonly HashSet<InputDevice> _copies = new();
        private readonly Predicate<InputDevice> _isClaimed;

        public event Action<InputDevice> CopyFound;

        public MirroredDeviceDetector(Predicate<InputDevice> isClaimed)
        {
            _isClaimed = isClaimed;
        }

        public bool IsCopy(InputDevice device) => _copies.Contains(device);

        public void Observe(InputEventPtr eventPtr, InputDevice device, double time)
        {
            if (device is MidiDevice)
            {
                return;
            }

            var state = GetState(device);
            bool isHeld = IsAnyButtonHeld(state.Buttons, eventPtr);
            if (isHeld == state.IsHeld)
            {
                return;
            }

            state.IsHeld = isHeld;
            state.EdgeCount++;
            state.LastEdgeTime = time;

            foreach (var other in _devices)
            {
                if (other.Key != device && IsSameEdge(state, other.Value))
                {
                    RecordMatch(later: device, earlier: other.Key);
                }
            }
        }

        public void Forget(InputDevice device)
        {
            _devices.Remove(device);
            _copies.Remove(device);

            foreach (var pair in _streaks.Keys.Where(pair => pair.Contains(device)).ToList())
            {
                _streaks.Remove(pair);
            }
        }

        private DeviceState GetState(InputDevice device)
        {
            if (!_devices.TryGetValue(device, out var state))
            {
                state = new DeviceState(FindPhysicalButtons(device));
                _devices.Add(device, state);
            }

            return state;
        }

        private void RecordMatch(InputDevice later, InputDevice earlier)
        {
            var pair = new DevicePair(later, earlier);
            if (!_streaks.TryGetValue(pair, out var streak))
            {
                streak = new Streak();
                _streaks.Add(pair, streak);
            }

            int lowerEdgeCount = _devices[pair.Lower].EdgeCount;
            int upperEdgeCount = _devices[pair.Upper].EdgeCount;
            bool continuesStreak = streak.LowerEdgeCount == lowerEdgeCount - 1 &&
                streak.UpperEdgeCount == upperEdgeCount - 1;

            streak.Length = continuesStreak ? streak.Length + 1 : 1;
            streak.LowerEdgeCount = lowerEdgeCount;
            streak.UpperEdgeCount = upperEdgeCount;

            if (streak.Length >= MATCHING_EDGES_TO_CONFIRM)
            {
                MarkCopy(later, earlier);
            }
        }

        private void MarkCopy(InputDevice later, InputDevice earlier)
        {
            var copy = _isClaimed(later) && !_isClaimed(earlier) ? earlier : later;
            var original = copy == later ? earlier : later;
            if (_copies.Contains(copy) || _copies.Contains(original))
            {
                return;
            }

            _copies.Add(copy);
            CopyFound?.Invoke(copy);
        }

        private static bool IsSameEdge(DeviceState state, DeviceState other)
        {
            return other.EdgeCount > 0 && other.IsHeld == state.IsHeld &&
                Math.Abs(state.LastEdgeTime - other.LastEdgeTime) <= MIRROR_WINDOW_SECONDS;
        }

        private static bool IsAnyButtonHeld(ButtonControl[] buttons, InputEventPtr eventPtr)
        {
            foreach (var button in buttons)
            {
                bool isPressed = button.ReadValueFromEvent(eventPtr, out float value)
                    ? button.IsValueConsideredPressed(value)
                    : button.isPressed;
                if (isPressed)
                {
                    return true;
                }
            }

            return false;
        }

        private static ButtonControl[] FindPhysicalButtons(InputDevice device)
        {
            var buttons = new List<ButtonControl>();
            foreach (var control in device.allControls)
            {
                if (control is ButtonControl button && !button.synthetic && !button.noisy)
                {
                    buttons.Add(button);
                }
            }

            return buttons.ToArray();
        }
    }
}
