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
    /// A device that a <see cref="CopyCheck"/>'s device might be copying, and how many of the checked device's presses
    /// it was not part of.
    /// </summary>
    internal sealed class SuspectedOriginal
    {
        public readonly InputDevice Device;
        public int Misses;

        public SuspectedOriginal(InputDevice device, int misses)
        {
            Device = device;
            Misses = misses;
        }
    }

    /// <summary>
    /// A joining device whose join press landed at the same moment as other devices' presses. Its slot shows
    /// "Detecting" until its next presses show whether it copies one of those devices.
    /// </summary>
    internal sealed class CopyCheck
    {
        public readonly InputDevice Device;
        public readonly double JoinPressTime;
        public readonly bool HasBoundProfile;
        public readonly List<SuspectedOriginal> Suspects;
        public double LastCountedPress;
        public int Presses;
        public bool IsConfirmed;

        public CopyCheck(InputDevice device, double joinPressTime, bool hasBoundProfile, List<SuspectedOriginal> suspects)
        {
            Device = device;
            JoinPressTime = joinPressTime;
            HasBoundProfile = hasBoundProfile;
            Suspects = suspects;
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
    /// listed several times. A copy never presses on its own: every press lands at the same moment as a press of the
    /// device it copies, though the original may press buttons the copy leaves out.
    ///
    /// When a device joins at the same moment other devices press, those devices become its suspected originals.
    /// Each later press of the joining device counts a miss against every suspect that did not press at the same
    /// moment, and two misses clear a suspect. After six presses, a suspect that is still not cleared is the original
    /// and the joining device is a copy. If every suspect is cleared first, it is a separate player.
    ///
    /// When two joining devices suspect each other, only the one that outranks the other (bound profile first, then
    /// earliest join press) can be the original, so one of them ends up the copy and the other keeps its slot.
    ///
    /// A copy is remembered with its original, and opens no slot while it keeps pressing along with it. If it ever
    /// presses on its own, it is checked again, starting with one miss against its original for that press.
    /// MIDI devices are left out, since a port's "All Channels" device repeats each channel on purpose.
    /// </summary>
    internal sealed class CopiedDeviceDetector
    {
        private const double SAME_MOMENT_SECONDS = 0.01;
        private const double QUIET_SECONDS = 0.5;
        private const int PRESSES_TO_PROVE_COPY = 6;
        private const int MISSES_TO_CLEAR_SUSPECT = 2;
        private const int REMEMBERED_PRESSES = 32;

        private readonly Dictionary<InputDevice, List<double>> _pressTimes = new();
        private readonly Dictionary<InputDevice, InputDevice> _originalOf = new();

        public void RecordPress(InputDevice device, double time)
        {
            if (device is MidiDevice or Keyboard or Pointer)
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

        public bool AnyPressedJustNow(List<InputDevice> devices, double now)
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

        public bool IsQuiet(InputDevice device, double now)
        {
            return !TryGetLastPress(device, out double pressTime) ||
                pressTime <= now - QUIET_SECONDS;
        }

        public bool IsPressingWithOriginal(InputDevice device)
        {
            return _originalOf.TryGetValue(device, out var original) &&
                TryGetLastPress(device, out double pressTime) &&
                PressedAt(original, pressTime);
        }

        public CopyCheck StartCheck(InputDevice device)
        {
            if (!TryGetLastPress(device, out double joinPressTime))
            {
                return null;
            }

            var suspects = new List<SuspectedOriginal>();
            foreach (var other in _pressTimes.Keys)
            {
                if (other != device && PressedAt(other, joinPressTime))
                {
                    suspects.Add(new SuspectedOriginal(other, misses: 0));
                }
            }

            if (_originalOf.TryGetValue(device, out var knownOriginal) && !PressedAt(knownOriginal, joinPressTime))
            {
                suspects.Add(new SuspectedOriginal(knownOriginal, misses: 1));
            }

            if (suspects.Count == 0)
            {
                return null;
            }

            return new CopyCheck(
                device: device,
                joinPressTime: joinPressTime,
                hasBoundProfile: PlayerContainer.GetProfileForDevice(device) != null,
                suspects: suspects);
        }

        public CopyVerdict Judge(CopyCheck check, List<CopyCheck> openChecks, double now)
        {
            CountSettledPresses(check, now);

            var original = FindUnclearedSuspect(check, openChecks);
            if (original == null)
            {
                _originalOf.Remove(check.Device);
                return CopyVerdict.Separate;
            }

            if (check.Presses < PRESSES_TO_PROVE_COPY)
            {
                return CopyVerdict.Undecided;
            }

            _originalOf[check.Device] = original;
            return CopyVerdict.Copy;
        }

        private void CountSettledPresses(CopyCheck check, double now)
        {
            double settledBefore = now - SAME_MOMENT_SECONDS;
            foreach (double pressTime in _pressTimes[check.Device])
            {
                if (pressTime <= check.LastCountedPress || pressTime > settledBefore)
                {
                    continue;
                }

                check.LastCountedPress = pressTime;
                check.Presses++;
                foreach (var suspect in check.Suspects)
                {
                    if (!PressedAt(suspect.Device, pressTime))
                    {
                        suspect.Misses++;
                    }
                }
            }
        }

        private InputDevice FindUnclearedSuspect(CopyCheck check, List<CopyCheck> openChecks)
        {
            foreach (var suspect in check.Suspects)
            {
                if (suspect.Misses < MISSES_TO_CLEAR_SUSPECT && CanBeOriginal(suspect.Device, check, openChecks))
                {
                    return suspect.Device;
                }
            }

            return null;
        }

        private bool CanBeOriginal(InputDevice device, CopyCheck check, List<CopyCheck> openChecks)
        {
            if (_originalOf.ContainsKey(device))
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

        private bool PressedAt(InputDevice device, double time)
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
    }
}
