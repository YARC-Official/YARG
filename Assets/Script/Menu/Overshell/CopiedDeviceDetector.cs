using System;
using System.Collections.Generic;
using Minis;
using UnityEngine.InputSystem;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    internal enum CopyVerdict
    {
        Undecided,
        Separate,
        Copy,
    }

    /// <summary>
    /// A device that might be the original of a <see cref="CopyCheck"/>'s device, and how many of the checked device's
    /// presses it did not press along with.
    /// </summary>
    internal sealed class CopyCandidate
    {
        public readonly InputDevice Device;
        public int Misses;

        public CopyCandidate(InputDevice device, int misses)
        {
            Device = device;
            Misses = misses;
        }
    }

    /// <summary>
    /// A joining device whose join press landed at the same moment as other devices' presses, waiting for more presses
    /// to show whether it is a separate player or a copy of one of them.
    /// </summary>
    internal sealed class CopyCheck
    {
        public readonly InputDevice Device;
        public readonly double JoinPressTime;
        public readonly bool HasBoundProfile;
        public readonly List<CopyCandidate> Candidates;
        public double LastCountedPress;
        public int Presses;

        public CopyCheck(InputDevice device, double joinPressTime, bool hasBoundProfile, List<CopyCandidate> candidates)
        {
            Device = device;
            JoinPressTime = joinPressTime;
            HasBoundProfile = hasBoundProfile;
            Candidates = candidates;
            LastCountedPress = joinPressTime;
        }

        public bool Outranks(CopyCheck other)
        {
            if (HasBoundProfile != other.HasBoundProfile)
            {
                return HasBoundProfile;
            }

            if (JoinPressTime != other.JoinPressTime)
            {
                return JoinPressTime < other.JoinPressTime;
            }

            return Device.deviceId < other.Device.deviceId;
        }
    }

    /// <summary>
    /// Tells a second player apart from a copy of a controller, such as the Steam Virtual Gamepad or one controller
    /// listed several times, from when buttons are pressed. A copy never presses on its own: every press lands at the
    /// same moment as a press of the device it copies, though the original may press buttons the copy leaves out.
    /// A device found to be a copy opens no slot while it keeps pressing along with its original, and is checked
    /// again if it ever presses on its own.
    /// MIDI devices are left out, since a port's "All Channels" device repeats each channel on purpose.
    /// </summary>
    internal sealed class CopiedDeviceDetector
    {
        private const double SAME_MOMENT_SECONDS = 0.01;
        private const int PRESSES_TO_PROVE_COPY = 6;
        private const int MISSES_TO_PROVE_SEPARATE = 2;
        private const int REMEMBERED_PRESSES = 32;

        private readonly Dictionary<InputDevice, List<double>> _pressTimes = new();
        private readonly Dictionary<InputDevice, InputDevice> _originals = new();

        public void RecordPress(InputDevice device, double time)
        {
            if (!IsCheckable(device))
            {
                return;
            }

            if (!_pressTimes.TryGetValue(device, out var times))
            {
                times = new List<double>(REMEMBERED_PRESSES);
                _pressTimes[device] = times;
            }

            if (times.Count == REMEMBERED_PRESSES)
            {
                times.RemoveAt(0);
            }

            times.Add(time);
        }

        public bool HasUnsettledPress(IEnumerable<InputDevice> devices, double now)
        {
            foreach (var device in devices)
            {
                if (TryGetLastPress(device, out double pressTime) && pressTime > now - SAME_MOMENT_SECONDS)
                {
                    return true;
                }
            }

            return false;
        }

        public bool IsKnownCopyPress(InputDevice device)
        {
            return _originals.TryGetValue(device, out var original) &&
                TryGetLastPress(device, out double pressTime) &&
                PressedNear(original, pressTime);
        }

        public CopyCheck StartCheck(InputDevice device)
        {
            if (!TryGetLastPress(device, out double joinPressTime))
            {
                return null;
            }

            _originals.TryGetValue(device, out var knownOriginal);
            var candidates = new List<CopyCandidate>();
            foreach (var other in _pressTimes.Keys)
            {
                bool pressedTogether = PressedNear(other, joinPressTime);
                if (other != device && (pressedTogether || other == knownOriginal))
                {
                    candidates.Add(new CopyCandidate(other, misses: pressedTogether ? 0 : 1));
                }
            }

            if (candidates.Count == 0)
            {
                return null;
            }

            return new CopyCheck(
                device: device,
                joinPressTime: joinPressTime,
                hasBoundProfile: PlayerContainer.GetProfileForDevice(device) != null,
                candidates: candidates);
        }

        public CopyVerdict Judge(CopyCheck check, List<CopyCheck> openChecks, double now)
        {
            CountNewPresses(check, settledBefore: now - SAME_MOMENT_SECONDS);

            bool undecided = false;
            foreach (var candidate in check.Candidates)
            {
                if (candidate.Misses >= MISSES_TO_PROVE_SEPARATE || !CanBeOriginal(candidate.Device, check, openChecks))
                {
                    continue;
                }

                if (check.Presses >= PRESSES_TO_PROVE_COPY)
                {
                    _originals[check.Device] = candidate.Device;
                    return CopyVerdict.Copy;
                }

                undecided = true;
            }

            if (undecided)
            {
                return CopyVerdict.Undecided;
            }

            _originals.Remove(check.Device);
            return CopyVerdict.Separate;
        }

        private void CountNewPresses(CopyCheck check, double settledBefore)
        {
            foreach (double pressTime in _pressTimes[check.Device])
            {
                if (pressTime <= check.LastCountedPress || pressTime > settledBefore)
                {
                    continue;
                }

                check.LastCountedPress = pressTime;
                check.Presses++;
                foreach (var candidate in check.Candidates)
                {
                    if (!PressedNear(candidate.Device, pressTime))
                    {
                        candidate.Misses++;
                    }
                }
            }
        }

        private bool CanBeOriginal(InputDevice device, CopyCheck check, List<CopyCheck> openChecks)
        {
            if (_originals.ContainsKey(device))
            {
                return false;
            }

            foreach (var other in openChecks)
            {
                if (other.Device == device)
                {
                    return other.Outranks(check);
                }
            }

            return true;
        }

        private bool PressedNear(InputDevice device, double time)
        {
            if (!_pressTimes.TryGetValue(device, out var times))
            {
                return false;
            }

            foreach (double pressTime in times)
            {
                if (Math.Abs(pressTime - time) <= SAME_MOMENT_SECONDS)
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryGetLastPress(InputDevice device, out double pressTime)
        {
            if (_pressTimes.TryGetValue(device, out var times) && times.Count > 0)
            {
                pressTime = times[times.Count - 1];
                return true;
            }

            pressTime = 0;
            return false;
        }

        private static bool IsCheckable(InputDevice device)
        {
            return device is not (MidiDevice or Keyboard or Pointer);
        }
    }
}
