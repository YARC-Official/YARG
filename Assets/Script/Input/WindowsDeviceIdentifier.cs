#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Core.Logging;
using static YARG.Input.WindowsNative;

namespace YARG.Input
{
    /// <summary>
    /// Finds out which USB device an XInput controller is, for <see cref="DeviceIdentity"/>.
    /// </summary>
    /// <remarks>
    /// The input system only knows a controller's XInput slot. The Xbox 360 driver (xusb22) knows which USB
    /// device, with its serial number, each of its controllers is, and lights the player LED of the slot
    /// XInput gave it. Asking the driver for each controller's LED therefore tells which slot it's in.
    /// </remarks>
    public static class WindowsDeviceIdentifier
    {
        private const float SCAN_INTERVAL_SECONDS = 1f;

        // A new controller's LED may settle a moment after the controller shows up
        private const float SETTLE_SECONDS = 5f;
        private const int PRESS_RETRIES = 3;

        private static readonly Guid GUID_DEVINTERFACE_XUSB = new("EC87F1E3-C13B-4100-B5F7-8B84D54260CB");
        private const uint IOCTL_XUSB_GET_INFORMATION = 0x80006000;
        private const uint IOCTL_XUSB_GET_LED_STATE = 0x8000E008;
        private const ushort XUSB_REQUEST_VERSION = 0x0101;

        private static readonly Regex _userIndexRegex = new(@"""userIndex""\s*:\s*(\d+)");

        // The unsettled controllers, and when to give up on each
        private static readonly Dictionary<InputDevice, float> _giveUpTimes = new();
        private static readonly Dictionary<InputDevice, int> _pressRetriesLeft = new();
        private static readonly List<InputDevice> _unidentified = new();
        private static readonly List<InputDevice> _wasUnsettled = new();
        private static readonly Dictionary<uint, UsbDevice> _bySlot = new();
        private static readonly HashSet<uint> _ambiguousSlots = new();

        // A scan that finds the same thing again doesn't log it again
        private static readonly HashSet<string> _logged = new();

        private static XInputGetCapabilitiesExFunc? _getCapabilitiesEx;
        private static bool _xinputExMissing;

        private static bool _started;
        private static float _nextScanTime;

        // Whether the driver may have a controller that none of ours is known to be
        private static bool _anyUnmatched;

        public static void Start()
        {
            if (_started)
            {
                return;
            }

            _started = true;
            InputSystem.onDeviceChange += OnDeviceChange;

            foreach (var device in InputSystem.devices)
            {
                if (TryGetUserIndex(device, out _))
                {
                    _giveUpTimes[device] = Time.unscaledTime + SETTLE_SECONDS;
                }
            }

            // The controllers that are already connected, before anything asks for their hashes
            _nextScanTime = 0f;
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
            _giveUpTimes.Clear();
            _pressRetriesLeft.Clear();
        }

        public static bool IsUnsettled(InputDevice device)
        {
            return _giveUpTimes.ContainsKey(device);
        }

        /// <summary>
        /// Call when a button was pressed on a controller no player has, before acting on the press.
        /// </summary>
        /// <returns>False if the press should be ignored: the controller is still unsettled.</returns>
        public static bool OnUnclaimedPress(InputDevice device)
        {
            if (IsUnsettled(device))
            {
                return false;
            }

            // The LED of a controller that was given up on may tell by now
            if (_anyUnmatched && Time.unscaledTime >= _nextScanTime &&
                _pressRetriesLeft.TryGetValue(device, out int retriesLeft))
            {
                if (retriesLeft > 1)
                {
                    _pressRetriesLeft[device] = retriesLeft - 1;
                }
                else
                {
                    _pressRetriesLeft.Remove(device);
                }

                ScanAndBind();
            }

            return true;
        }

        private static void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            switch (change)
            {
                case InputDeviceChange.Added when TryGetUserIndex(device, out _):
                    // The input system reuses a device object when a controller shows up in the same slot
                    DeviceIdentity.ClearUsbIdentity(device);
                    _pressRetriesLeft.Remove(device);
                    _giveUpTimes[device] = Time.unscaledTime + SETTLE_SECONDS;
                    _nextScanTime = 0f;
                    Update();
                    break;
                case InputDeviceChange.Removed:
                    // The name is kept, for whoever still shows the unplugged controller
                    _giveUpTimes.Remove(device);
                    _pressRetriesLeft.Remove(device);
                    break;
            }
        }

        public static void Update()
        {
            if (!_started || _giveUpTimes.Count == 0 || Time.unscaledTime < _nextScanTime)
            {
                return;
            }

            ScanAndBind();

            _wasUnsettled.Clear();
            _wasUnsettled.AddRange(_giveUpTimes.Keys);
            foreach (var device in _wasUnsettled)
            {
                // Only worth waiting for a controller the driver may have
                if (_anyUnmatched && Time.unscaledTime < _giveUpTimes[device])
                {
                    continue;
                }

                _giveUpTimes.Remove(device);
                _pressRetriesLeft[device] = PRESS_RETRIES;
                DeviceIdentity.NotifyIdentified(device);
            }
        }

        private static void ScanAndBind()
        {
            _nextScanTime = Time.unscaledTime + SCAN_INTERVAL_SECONDS;

            int? driverControllers = null;
            try
            {
                driverControllers = Scan();
            }
            catch (Exception e)
            {
                _bySlot.Clear();
                YargLogger.LogException(e, "Could not look for the USB devices of the connected controllers");
            }

            _unidentified.Clear();
            foreach (var device in InputSystem.devices)
            {
                if (!DeviceIdentity.HasUsbIdentity(device))
                {
                    _unidentified.Add(device);
                }
            }

            foreach (var device in _unidentified)
            {
                TryBind(device);
            }

            // After a scan that failed there is no telling
            _anyUnmatched = driverControllers is null || driverControllers > CountIdentified();
        }

        private static int CountIdentified()
        {
            int count = 0;
            foreach (var device in InputSystem.devices)
            {
                if (DeviceIdentity.HasUsbIdentity(device))
                {
                    count++;
                }
            }

            return count;
        }

        // Returns how many controllers the driver has that one of ours may be
        private static int Scan()
        {
            _bySlot.Clear();
            _ambiguousSlots.Clear();

            int driverControllers = 0;
            var usbDevices = GetUsbDevices(GUID_DEVINTERFACE_XUSB);
            foreach (var usb in usbDevices)
            {
                if (IsSerialShared(usb, usbDevices))
                {
                    LogOnce($"Xbox driver device {usb.InstanceId}: another of its model has the same serial " +
                        "number; not using either");
                    continue;
                }

                bool read = TryGetLedState(usb, out int led, out bool isReceiver, out string details);

                // One that could not be read now may be read by the next scan
                if (!isReceiver)
                {
                    driverControllers++;
                }

                if (!read)
                {
                    LogOnce($"Xbox driver device {usb.InstanceId}: {details}");
                    continue;
                }

                bool hasSlot = TryGetSlotFromLed(led, out uint slot);
                LogOnce($"Xbox driver device {usb.InstanceId}: {details}, LED state {led} " +
                    (hasSlot ? $"(slot {slot})" : "(no slot yet)"));

                if (hasSlot && !_bySlot.TryAdd(slot, usb))
                {
                    _ambiguousSlots.Add(slot);
                }
            }

            return driverControllers;
        }

        // Windows makes up an ID for the second of two devices with the same serial number, so which of the
        // two has it would depend on the order they were plugged in
        private static bool IsSerialShared(UsbDevice usb, List<UsbDevice> usbDevices)
        {
            foreach (var other in usbDevices)
            {
                if (other.VendorId == usb.VendorId && other.ProductId == usb.ProductId &&
                    (other.Serial is null) != (usb.Serial is null))
                {
                    return true;
                }
            }

            return false;
        }

        private static void TryBind(InputDevice device)
        {
            if (!TryGetUserIndex(device, out uint slot) || _ambiguousSlots.Contains(slot) ||
                !_bySlot.TryGetValue(slot, out var usb))
            {
                return;
            }

            // Make sure the slot holds the same kind of device, in case the LED and the slot disagree
            if (TryGetVendorProduct(slot, out ushort vendorId, out ushort productId) &&
                (vendorId != usb.VendorId || productId != usb.ProductId))
            {
                LogOnce($"XInput slot {slot} is {vendorId:x4}:{productId:x4}, but the controller with that LED " +
                    $"is {usb.VendorId:x4}:{usb.ProductId:x4}; not identifying it");
                return;
            }

            // A wireless receiver's serial number is its own, not that of the controllers on it
            string? serial = DeviceIdentity.IsReceiver(usb.Product) ? null : usb.Serial;

            YargLogger.LogInfo($"Controller {device.displayName} (XInput slot {slot}) is USB device {usb.Product} " +
                $"(serial {serial ?? "none"})");

            // It is settled by the time anyone hears of it
            _giveUpTimes.Remove(device);
            _pressRetriesLeft.Remove(device);
            DeviceIdentity.SetUsbIdentity(device, usb.Product, serial);
        }

        private static bool TryGetUserIndex(InputDevice device, out uint userIndex)
        {
            userIndex = 0;
            var description = device.description;
            if (description.interfaceName != "XInput")
            {
                return false;
            }

            var match = _userIndexRegex.Match(description.capabilities ?? "");
            return match.Success && uint.TryParse(match.Groups[1].Value, out userIndex);
        }

        private static bool TryGetVendorProduct(uint userIndex, out ushort vendorId, out ushort productId)
        {
            vendorId = 0;
            productId = 0;
            if (_xinputExMissing)
            {
                return false;
            }

            if (_getCapabilitiesEx is null)
            {
                // The export has no name, only an ordinal, which Mono's DllImport can't bind to
                var module = LoadLibrary("xinput1_4.dll");
                var function = module != IntPtr.Zero
                    ? GetProcAddress(module, new IntPtr(XINPUT_GET_CAPABILITIES_EX_ORDINAL))
                    : IntPtr.Zero;
                if (function == IntPtr.Zero)
                {
                    _xinputExMissing = true;
                    YargLogger.LogFormatWarning("XInputGetCapabilitiesEx is not available (error {0}); " +
                        "controllers are identified by their LED alone", Marshal.GetLastWin32Error());
                    return false;
                }

                _getCapabilitiesEx = Marshal.GetDelegateForFunctionPointer<XInputGetCapabilitiesExFunc>(function);
            }

            int result = _getCapabilitiesEx(1, userIndex, 0, out var capabilities);
            if (result != ERROR_SUCCESS)
            {
                return false;
            }

            vendorId = capabilities.VendorId;
            productId = capabilities.ProductId;
            return vendorId != 0 || productId != 0;
        }

        // The state of the player LED of a wired controller, which its driver lit
        private static bool TryGetLedState(UsbDevice usb, out int state, out bool isReceiver, out string details)
        {
            state = 0;
            isReceiver = false;
            var handle = CreateFile(usb.InterfacePath, GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (handle == INVALID_HANDLE_VALUE)
            {
                details = $"could not open it (error {Marshal.GetLastWin32Error()})";
                return false;
            }

            try
            {
                // Version (WORD), number of controllers behind it (BYTE), ..., vendor and product ID
                var information = new byte[12];
                if (!DeviceIoControl(handle, IOCTL_XUSB_GET_INFORMATION, null, 0, information,
                    (uint) information.Length, out uint informationSize, IntPtr.Zero))
                {
                    details = $"no information (error {Marshal.GetLastWin32Error()})";
                    return false;
                }

                string informationHex = BitConverter.ToString(information, 0, (int) informationSize);
                int count = informationSize >= 3 ? information[2] : 0;
                if (count != 1)
                {
                    // A wireless receiver, with one USB device (and serial number) for several controllers
                    isReceiver = true;
                    details = $"information {informationHex}, {count} controllers; not using it";
                    return false;
                }

                // In: version (WORD), index of the controller behind this device (BYTE).
                // Out: version (WORD), LED state (BYTE).
                var request = new byte[] { XUSB_REQUEST_VERSION & 0xFF, XUSB_REQUEST_VERSION >> 8, 0 };
                var led = new byte[3];
                if (!DeviceIoControl(handle, IOCTL_XUSB_GET_LED_STATE, request, (uint) request.Length, led,
                    (uint) led.Length, out uint ledSize, IntPtr.Zero) || ledSize < 3)
                {
                    details = $"information {informationHex}, no LED state " +
                        $"(error {Marshal.GetLastWin32Error()}, {ledSize} bytes)";
                    return false;
                }

                state = led[2];
                details = $"information {informationHex}";
                return true;
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        // The Xbox 360 LED patterns: 2-5 flash and then light quadrant 1-4, 6-9 light quadrant 1-4. The rest
        // (off, blinking, rotating) say nothing about the slot.
        private static bool TryGetSlotFromLed(int state, out uint slot)
        {
            slot = state switch
            {
                >= 2 and <= 5 => (uint) (state - 2),
                >= 6 and <= 9 => (uint) (state - 6),
                _ => uint.MaxValue,
            };
            return slot != uint.MaxValue;
        }

        private static void LogOnce(string message)
        {
            if (_logged.Add(message))
            {
                YargLogger.LogInfo(message);
            }
        }
    }
}
#endif
