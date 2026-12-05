using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace YARG.Input
{
    /// <summary>
    /// Tells connected devices apart on screen, where several of the same model share one name.
    /// </summary>
    public static class DeviceIdentity
    {
        // Controllers known to be a particular USB device (see LinuxDeviceIdentifier)
        private static readonly Dictionary<InputDevice, string> _usbNames = new();

        public static bool HasUsbName(InputDevice device) => _usbNames.ContainsKey(device);

        public static void ClearUsbName(InputDevice device) => _usbNames.Remove(device);

        /// <summary>
        /// Names a controller after the USB device it is, with the end of the serial number so that two of
        /// the same model read differently, and the same way every session.
        /// </summary>
        public static void SetUsbName(InputDevice device, string product, string serial)
        {
            string name = device.displayName;

            // A wireless receiver's name and serial number are its own, not those of the controllers on it
            if (!string.IsNullOrEmpty(product) && !product.Contains("Receiver", StringComparison.OrdinalIgnoreCase))
            {
                // Many XInput devices call themselves just "Controller"; the input system's name says more
                if (!product.Equals("Controller", StringComparison.OrdinalIgnoreCase))
                {
                    name = product;
                }

                if (!string.IsNullOrEmpty(serial))
                {
                    name += $" (\u2026{serial[Math.Max(0, serial.Length - 4)..]})";
                }
            }

            _usbNames[device] = name;
        }

        /// <summary>
        /// The name to show for a device: that of the USB device it is where that is known and otherwise
        /// its own, numbered in the order the devices were connected when several connected devices share it.
        /// </summary>
        public static string GetName(InputDevice device)
        {
            string name = GetBaseName(device);

            int index = 0;
            int count = 0;
            foreach (var other in InputSystem.devices)
            {
                if (GetBaseName(other) != name)
                {
                    continue;
                }

                count++;
                if (other == device)
                {
                    index = count;
                }
            }

            return count > 1 && index > 0 ? $"{name} (#{index})" : name;
        }

        private static string GetBaseName(InputDevice device)
        {
            return _usbNames.TryGetValue(device, out string name) ? name : device.displayName;
        }

        /// <summary>
        /// Whether any button of the device is held right now. For showing which physical device is which.
        /// </summary>
        public static bool IsAnyButtonPressed(InputDevice device)
        {
            if (device is null || !device.added)
            {
                return false;
            }

            foreach (var control in device.allControls)
            {
                if (control is ButtonControl { synthetic: false, isPressed: true })
                {
                    return true;
                }
            }

            return false;
        }
    }
}
