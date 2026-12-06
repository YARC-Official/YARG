#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using YARG.Core.Logging;

namespace YARG.Input
{
    /// <summary>
    /// Finds out which USB device a controller is, for <see cref="DeviceIdentity"/>.
    /// </summary>
    /// <remarks>
    /// The input system describes a controller by name and version only, so it can't say which of two of
    /// the same model is which. A controller is matched to its joystick node in sysfs when there is only
    /// one it can be, and otherwise by a button press: the node that reported one at that moment.
    /// Until then the controller is unsettled, and its hash is not to be relied on.
    /// Nothing is told about a version that some joystick other than these nodes has as well.
    /// </remarks>
    public static class LinuxDeviceIdentifier
    {
        private const string USB_DEVICES = "/sys/bus/usb/devices";
        private const string INPUT_DEVICES = "/sys/class/input";

        // How long before the input system reports a press its node may have reported it
        private const double PRESS_WINDOW_SECONDS = 0.25;
        private const float SCAN_INTERVAL_SECONDS = 1f;

        // A new controller's node may show up a moment after the controller does
        private const int SCANS_PER_DEVICE_CHANGE = 5;

        // struct input_event: a timeval, then type (u16), code (u16) and value (s32)
        private static readonly int _eventSize = IntPtr.Size == 8 ? 24 : 16;

        private const ushort EV_KEY = 1;
        private const ushort EV_ABS = 3;
        private const ushort ABS_HAT_FIRST = 0x10;
        private const ushort ABS_HAT_LAST = 0x17;

        private const short POLLIN = 1;
        private const int POLL_TIMEOUT_MS = 500;

        [StructLayout(LayoutKind.Sequential)]
        private struct PollFd
        {
            public int Fd;
            public short Events;
            public short Revents;
        }

        [DllImport("libc", EntryPoint = "poll")]
        private static extern int Poll(ref PollFd fds, UIntPtr count, int timeoutMilliseconds);

        private sealed class Node
        {
            public readonly string EventPath;
            public readonly string? Version;
            public readonly string? Product;
            public readonly string? Serial;

            public InputDevice? Owner;

            public long LastPressTimestamp;
            public volatile bool Gone;
            public volatile bool Unreadable;

            public Node(string eventPath, string? version, string? product, string? serial)
            {
                EventPath = eventPath;
                Version = version;
                Product = product;
                Serial = serial;
            }
        }

        // By the node's path in sysfs
        private static readonly Dictionary<string, Node> _nodes = new();
        private static readonly Dictionary<InputDevice, bool> _wasPressed = new();
        private static readonly Dictionary<InputDevice, string?> _versions = new();

        // How many joysticks of each version there are, USB or not
        private static readonly Dictionary<string, int> _joystickCounts = new();

        private static readonly List<InputDevice> _unidentified = new();
        private static readonly List<InputDevice> _sameVersion = new();
        private static readonly List<Node> _free = new();

        // Controllers whose USB device is still to be found out: by a press, or once sysfs has their joystick
        private static readonly HashSet<InputDevice> _unsettled = new();
        private static readonly List<InputDevice> _wasUnsettled = new();

        private static bool _started;
        private static int _scansLeft;
        private static float _nextScanTime;
        private static bool _warnedUnreadable;

        public static void Start()
        {
            if (_started)
            {
                return;
            }

            _started = true;
            RequestScan();
            InputSystem.onDeviceChange += OnDeviceChange;

            // The controllers that are already connected, before anything asks for their hashes
            Update();
        }

        public static void Stop()
        {
            if (!_started)
            {
                return;
            }

            _started = false;
            InputSystem.onDeviceChange -= OnDeviceChange;

            foreach (var node in _nodes.Values)
            {
                node.Gone = true;
            }

            _nodes.Clear();
            _wasPressed.Clear();
            _versions.Clear();
            _joystickCounts.Clear();
            _unsettled.Clear();
        }

        private static void RequestScan()
        {
            _scansLeft = SCANS_PER_DEVICE_CHANGE;
            _nextScanTime = 0f;
        }

        /// <summary>
        /// Whether it is still to be found out which USB device the controller is, which would change
        /// its hash.
        /// </summary>
        public static bool IsUnsettled(InputDevice device)
        {
            return _unsettled.Contains(device) && !DeviceIdentity.HasUsbIdentity(device);
        }

        /// <summary>
        /// Call when a button was pressed on a controller no player has, before acting on the press.
        /// </summary>
        /// <param name="eventPtr">The event with the press, which is not in the controller's state yet.</param>
        /// <returns>
        /// False if the press should be ignored: it did not tell which USB device the controller is, so
        /// the profile that remembers the controller can't be found yet. A later press will tell.
        /// </returns>
        public static bool OnUnclaimedPress(InputDevice device, InputEventPtr eventPtr)
        {
            if (!IsUnsettled(device))
            {
                return true;
            }

            if (HasNodeButtonPress(eventPtr) && FindPressedNode(GetVersion(device)) is { } node)
            {
                Bind(device, node);

                // This may leave only one node for another controller of the same model
                Update();
            }

            return !IsUnsettled(device);
        }

        private static void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            // Others have no joystick node, and come and go a lot: loading a binding makes a virtual device
            if (GetVersion(device) is null)
            {
                if (change == InputDeviceChange.Removed)
                {
                    _versions.Remove(device);
                }

                return;
            }

            switch (change)
            {
                case InputDeviceChange.Added:
                    // The input system reuses a device object when a controller of the same model is plugged in
                    DeviceIdentity.ClearUsbIdentity(device);
                    RequestScan();
                    Update();
                    break;
                case InputDeviceChange.Removed:
                    // The name is kept, for whoever still shows the unplugged controller
                    foreach (var node in _nodes.Values)
                    {
                        if (node.Owner == device)
                        {
                            node.Owner = null;
                        }
                    }

                    _wasPressed.Remove(device);
                    _versions.Remove(device);
                    _unsettled.Remove(device);
                    RequestScan();
                    break;
            }
        }

        /// <summary>
        /// Call once per input update, after the devices' state has been updated.
        /// </summary>
        public static void Update()
        {
            if (!_started)
            {
                return;
            }

            _unidentified.Clear();
            foreach (var device in InputSystem.devices)
            {
                if (!DeviceIdentity.HasUsbIdentity(device) && GetVersion(device) is not null)
                {
                    _unidentified.Add(device);
                }
            }

            _wasUnsettled.Clear();
            _wasUnsettled.AddRange(_unsettled);
            _unsettled.Clear();

            if (_unidentified.Count > 0)
            {
                Identify();
            }

            // It will not be found out which USB device these are (their node did not show up, could not be
            // read, or went away)
            foreach (var device in _wasUnsettled)
            {
                if (device.added && !_unsettled.Contains(device) && !DeviceIdentity.HasUsbIdentity(device))
                {
                    DeviceIdentity.NotifyIdentified(device);
                }
            }
        }

        private static void Identify()
        {
            // Only for a while after a device came or went, as a controller without a node stays unidentified
            if (_scansLeft > 0 && Time.unscaledTime >= _nextScanTime)
            {
                _scansLeft--;
                _nextScanTime = Time.unscaledTime + SCAN_INTERVAL_SECONDS;

                try
                {
                    Scan();
                }
                catch (Exception e)
                {
                    YargLogger.LogException(e, "Could not look for the USB devices of the connected controllers");
                }
            }

            // The kernel's joystick module is loaded when the first one is plugged in, which takes a moment
            if (_scansLeft > 0 && _joystickCounts.Count == 0)
            {
                _unsettled.UnionWith(_unidentified);
                return;
            }

            // The controllers that only just had a button pressed
            InputDevice? pressed = null;
            int pressedCount = 0;
            foreach (var device in _unidentified)
            {
                bool isPressed = device.enabled && IsAnyNodeButtonPressed(device);
                bool wasPressed = _wasPressed.GetValueOrDefault(device);
                _wasPressed[device] = isPressed;

                if (isPressed && !wasPressed)
                {
                    pressed = device;
                    pressedCount++;
                }
            }

            while (_unidentified.Count > 0)
            {
                string? version = GetVersion(_unidentified[0]);

                _sameVersion.Clear();
                for (int i = _unidentified.Count - 1; i >= 0; i--)
                {
                    if (GetVersion(_unidentified[i]) == version)
                    {
                        _sameVersion.Add(_unidentified[i]);
                        _unidentified.RemoveAt(i);
                    }
                }

                _free.Clear();
                foreach (var node in _nodes.Values)
                {
                    if (node.Owner is null && !node.Gone && node.Version == version)
                    {
                        _free.Add(node);
                    }
                }

                // A joystick that is not one of the nodes (Bluetooth, virtual) may be any of these controllers
                if (!IsEveryJoystickANode(version))
                {
                    continue;
                }

                if (_sameVersion.Count == 1 && _free.Count == 1)
                {
                    // It can only be this one
                    Bind(_sameVersion[0], _free[0]);
                    continue;
                }

                // A press tells only if each controller has a node that would have reported it
                if (_free.Count < _sameVersion.Count || _free.Exists(node => node.Unreadable))
                {
                    continue;
                }

                // One press, on one controller and on one node. Two at once say nothing; the next will.
                if (pressed is not null && pressedCount == 1 && _sameVersion.Contains(pressed) &&
                    FindPressedNode(version) is { } match)
                {
                    Bind(pressed, match);
                    _sameVersion.Remove(pressed);
                    _free.Remove(match);
                }

                // Which of the rest is which only matters if it would change a hash
                if (_free.Exists(node => node.Serial is not null))
                {
                    _unsettled.UnionWith(_sameVersion);
                }
            }
        }

        // The free node of this version that reported a press just now. None if more than one did.
        private static Node? FindPressedNode(string? version)
        {
            long now = Stopwatch.GetTimestamp();
            Node? match = null;
            foreach (var node in _nodes.Values)
            {
                if (node.Owner is not null || node.Gone || node.Version != version)
                {
                    continue;
                }

                long last = Interlocked.Read(ref node.LastPressTimestamp);
                if (last != 0 && (now - last) / (double) Stopwatch.Frequency <= PRESS_WINDOW_SECONDS)
                {
                    if (match is not null)
                    {
                        return null;
                    }

                    match = node;
                }
            }

            return match;
        }

        private static bool IsEveryJoystickANode(string? version)
        {
            if (version is null || !_joystickCounts.TryGetValue(version, out int joysticks))
            {
                return false;
            }

            int nodes = 0;
            foreach (var node in _nodes.Values)
            {
                if (node.Version == version)
                {
                    nodes++;
                }
            }

            return nodes == joysticks;
        }

        // A press is matched on buttons the node reports as key presses or hat directions. An analog
        // trigger is a button to the input system too, but an axis to the node.
        private static bool IsNodeButton(ButtonControl button)
        {
            return !button.synthetic && !button.noisy && button.stateBlock.sizeInBits == 1;
        }

        private static bool IsAnyNodeButtonPressed(InputDevice device)
        {
            foreach (var control in device.allControls)
            {
                if (control is ButtonControl { isPressed: true } button && IsNodeButton(button))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasNodeButtonPress(InputEventPtr eventPtr)
        {
            foreach (var control in eventPtr.EnumerateChangedControls())
            {
                if (control is ButtonControl button && IsNodeButton(button) &&
                    button.IsValueConsideredPressed(button.ReadValueFromEvent(eventPtr)))
                {
                    return true;
                }
            }

            return false;
        }

        private static void Bind(InputDevice device, Node node)
        {
            node.Owner = device;
            _wasPressed.Remove(device);

            YargLogger.LogInfo($"Controller {device.displayName} is USB device {node.Product} " +
                $"(serial {node.Serial ?? "none"})");

            DeviceIdentity.SetUsbIdentity(device, node.Product, node.Serial);
        }

        // The input system gives a controller's USB version number (bcdDevice) in decimal;
        // sysfs has it as four hex digits
        private static string? GetVersion(InputDevice device)
        {
            // Asked every frame while a controller is unidentified
            if (_versions.TryGetValue(device, out string? cached))
            {
                return cached;
            }

            var description = device.description;
            string? version = description.interfaceName == "SDL" && int.TryParse(description.version, out int number)
                ? number.ToString("x4")
                : null;

            _versions[device] = version;
            return version;
        }

        private static void Scan()
        {
            _joystickCounts.Clear();
            if (!Directory.Exists(USB_DEVICES) || !Directory.Exists(INPUT_DEVICES))
            {
                // Nothing to wait for
                _scansLeft = 0;
                return;
            }

            foreach (string input in Directory.GetDirectories(INPUT_DEVICES, "input*"))
            {
                if (Directory.GetDirectories(input, "js*").Length > 0 &&
                    ReadTrimmed(Path.Combine(input, "id", "version")) is { } version)
                {
                    _joystickCounts[version] = _joystickCounts.GetValueOrDefault(version) + 1;
                }
            }

            var seen = new HashSet<string>();
            foreach (string usbInterface in Directory.GetDirectories(USB_DEVICES, "*:*"))
            {
                string inputs = Path.Combine(usbInterface, "input");
                if (!Directory.Exists(inputs))
                {
                    continue;
                }

                foreach (string input in Directory.GetDirectories(inputs, "input*"))
                {
                    // Only joysticks, and the event node that carries their buttons
                    if (Directory.GetDirectories(input, "js*").Length == 0)
                    {
                        continue;
                    }

                    var events = Directory.GetDirectories(input, "event*");
                    if (events.Length == 0)
                    {
                        continue;
                    }

                    seen.Add(input);
                    if (_nodes.TryGetValue(input, out var known))
                    {
                        if (known.Unreadable)
                        {
                            StartReading(known);
                        }

                        continue;
                    }

                    // The interface "1-2:1.0" belongs to the USB device "1-2"
                    string usbDevice = Path.GetFileName(usbInterface);
                    usbDevice = Path.Combine(USB_DEVICES, usbDevice[..usbDevice.IndexOf(':')]);

                    string? product = ReadTrimmed(Path.Combine(usbDevice, "product"));
                    string? serial = ReadTrimmed(Path.Combine(usbDevice, "serial"));

                    // A wireless receiver's serial number is its own, not that of the controllers on it
                    if (string.IsNullOrEmpty(serial) || DeviceIdentity.IsReceiver(product))
                    {
                        serial = null;
                    }

                    var node = new Node(
                        "/dev/input/" + Path.GetFileName(events[0]),
                        ReadTrimmed(Path.Combine(input, "id", "version")),
                        product ?? ReadTrimmed(Path.Combine(input, "name")),
                        serial);

                    _nodes[input] = node;
                    StartReading(node);
                }
            }

            var gone = new List<string>();
            foreach (var (path, node) in _nodes)
            {
                if (!seen.Contains(path))
                {
                    node.Gone = true;
                    gone.Add(path);
                }
            }

            foreach (string path in gone)
            {
                _nodes.Remove(path);
            }
        }

        // Opened here and not on the reader's thread, so it is known at once whether the node can be read.
        // A node that can't be is tried again with each scan.
        private static void StartReading(Node node)
        {
            FileStream stream;
            try
            {
                stream = new FileStream(node.EventPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                node.Unreadable = true;
                if (!_warnedUnreadable)
                {
                    _warnedUnreadable = true;
                    YargLogger.LogWarning($"Cannot read {node.EventPath} ({e.Message}); " +
                        "identical controllers cannot be told apart by a button press");
                }

                return;
            }

            node.Unreadable = false;
            new Thread(() => ReadPresses(node, stream))
            {
                IsBackground = true,
                Name = "Controller press reader " + node.EventPath,
            }.Start();
        }

        // Runs on its own thread until the node goes away
        private static void ReadPresses(Node node, FileStream stream)
        {
            try
            {
                using (stream)
                {
                    var buffer = new byte[_eventSize * 32];
                    int valueOffset = _eventSize - 4;
                    var poll = new PollFd
                    {
                        Fd = (int) stream.SafeFileHandle.DangerousGetHandle(),
                        Events = POLLIN,
                    };

                    while (!node.Gone)
                    {
                        // A read waits for the next button press and nothing can interrupt it, so it is
                        // only started once there is something to read
                        poll.Revents = 0;
                        if (Poll(ref poll, (UIntPtr) 1, POLL_TIMEOUT_MS) == 0)
                        {
                            continue;
                        }

                        int read = stream.Read(buffer, 0, buffer.Length);
                        if (read <= 0)
                        {
                            break;
                        }

                        for (int i = 0; i + _eventSize <= read; i += _eventSize)
                        {
                            ushort type = BitConverter.ToUInt16(buffer, i + valueOffset - 4);
                            ushort code = BitConverter.ToUInt16(buffer, i + valueOffset - 2);
                            int value = BitConverter.ToInt32(buffer, i + valueOffset);

                            // A button going down, or a d-pad (strum bar) direction
                            bool press = (type == EV_KEY && value == 1) ||
                                (type == EV_ABS && code >= ABS_HAT_FIRST && code <= ABS_HAT_LAST && value != 0);
                            if (press)
                            {
                                Interlocked.Exchange(ref node.LastPressTimestamp, Stopwatch.GetTimestamp());
                            }
                        }
                    }
                }
            }
            catch (IOException)
            {
                // The controller was unplugged
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Stopped listening for button presses on " + node.EventPath);
            }

            node.Unreadable = !node.Gone;
        }

        private static string? ReadTrimmed(string path)
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
    }
}
#endif
