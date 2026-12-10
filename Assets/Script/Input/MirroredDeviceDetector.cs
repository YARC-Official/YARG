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
    /// controller, or one instrument that the system lists several times. A copy presses within a few milliseconds of
    /// the device it copies, so a press that lands that close to another device's press is not trusted to join a
    /// player, unless only this device has a profile bound to it; a person caught by this only has to press again.
    /// Two devices are remembered as copies once their buttons go down and back up together, within a few
    /// milliseconds, several times in a row; two people pressing at once never stay in step that long. Of the two,
    /// the device with a bound profile is kept, then the one a player owns, then the one that reacted first. A device
    /// is never marked as a copy of a device that is already a copy, so one device of every mirrored group always
    /// remains. MIDI devices are left out: a port's All Channels device repeats every channel device on purpose, and
    /// <see cref="YARG.Helpers.MidiPortHelper"/> decides which of them can join.
    /// </summary>
    internal sealed class MirroredDeviceDetector
    {
        private const double SIMULTANEOUS_PRESS_SECONDS = 0.01;
        private const double MIRROR_WINDOW_SECONDS = 0.05;
        private const int MATCHING_EDGES_TO_CONFIRM = 6;

        private sealed class DeviceState
        {
            public readonly ButtonControl[] Buttons;
            public bool IsHeld;
            public int EdgeCount;
            public double LastEdgeTime;
            public double LastPressTime = double.NegativeInfinity;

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

        private readonly struct ButtonScan
        {
            public readonly bool IsAnyHeld;
            public readonly bool AnyWentDown;

            public ButtonScan(bool isAnyHeld, bool anyWentDown)
            {
                IsAnyHeld = isAnyHeld;
                AnyWentDown = anyWentDown;
            }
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
        private readonly Predicate<InputDevice> _hasBoundProfile;

        public event Action<InputDevice> CopyFound;

        public MirroredDeviceDetector(Predicate<InputDevice> isClaimed, Predicate<InputDevice> hasBoundProfile)
        {
            _isClaimed = isClaimed;
            _hasBoundProfile = hasBoundProfile;
        }

        public bool IsCopy(InputDevice device) => _copies.Contains(device);

        public bool IsLikelyCopyPress(InputDevice device, double time)
        {
            foreach (var other in _devices)
            {
                if (other.Key == device || Math.Abs(time - other.Value.LastPressTime) > SIMULTANEOUS_PRESS_SECONDS)
                {
                    continue;
                }

                if (_hasBoundProfile(other.Key) || !_hasBoundProfile(device))
                {
                    return true;
                }
            }

            return false;
        }

        public void Observe(InputEventPtr eventPtr, InputDevice device, double time)
        {
            if (device is MidiDevice)
            {
                return;
            }

            var state = GetState(device);
            var scan = ScanButtons(state.Buttons, eventPtr);
            if (scan.AnyWentDown)
            {
                state.LastPressTime = time;
            }

            bool isHeld = scan.IsAnyHeld;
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
            var copy = ChooseCopy(later, earlier);
            var original = copy == later ? earlier : later;
            if (_copies.Contains(copy) || _copies.Contains(original))
            {
                return;
            }

            _copies.Add(copy);
            CopyFound?.Invoke(copy);
        }

        private InputDevice ChooseCopy(InputDevice later, InputDevice earlier)
        {
            bool laterIsBound = _hasBoundProfile(later);
            if (laterIsBound != _hasBoundProfile(earlier))
            {
                return laterIsBound ? earlier : later;
            }

            bool laterIsClaimed = _isClaimed(later);
            if (laterIsClaimed != _isClaimed(earlier))
            {
                return laterIsClaimed ? earlier : later;
            }

            return later;
        }

        private static bool IsSameEdge(DeviceState state, DeviceState other)
        {
            return other.EdgeCount > 0 && other.IsHeld == state.IsHeld &&
                Math.Abs(state.LastEdgeTime - other.LastEdgeTime) <= MIRROR_WINDOW_SECONDS;
        }

        private static ButtonScan ScanButtons(ButtonControl[] buttons, InputEventPtr eventPtr)
        {
            bool isAnyHeld = false;
            bool anyWentDown = false;
            foreach (var button in buttons)
            {
                bool wasPressed = button.isPressed;
                bool isPressed = button.ReadValueFromEvent(eventPtr, out float value)
                    ? button.IsValueConsideredPressed(value)
                    : wasPressed;
                isAnyHeld |= isPressed;
                anyWentDown |= isPressed && !wasPressed;
            }

            return new ButtonScan(isAnyHeld, anyWentDown);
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
