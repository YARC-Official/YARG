using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

#nullable enable

namespace YARG.Input
{
    /// <summary>
    /// Tells connected devices apart on screen, where several of the same model share one name.
    /// </summary>
    public static class DeviceIdentity
    {
        // Controllers known to be a particular USB device (see LinuxDeviceIdentifier)
        private static readonly Dictionary<InputDevice, (string Name, string? Serial)> _usbIdentities = new();

        /// <summary>
        /// It is settled which USB device a controller is, and with that its name and its hash.
        /// </summary>
        public static event Action<InputDevice>? Identified;

        public static bool HasUsbIdentity(InputDevice device) => _usbIdentities.ContainsKey(device);

        public static void ClearUsbIdentity(InputDevice device) => _usbIdentities.Remove(device);

        /// <summary>
        /// The serial number of the USB device a controller is. Null when that isn't known or it has none.
        /// </summary>
        public static string? GetUsbSerial(InputDevice device)
        {
            return _usbIdentities.TryGetValue(device, out var usb) ? usb.Serial : null;
        }

        /// <summary>
        /// Whether it is still to be found out which USB device a controller is. Until then its hash
        /// may change, so nothing should be decided by it.
        /// </summary>
        public static bool IsAwaitingIdentity(InputDevice device)
        {
#if UNITY_STANDALONE_LINUX || UNITY_EDITOR_LINUX
            return LinuxDeviceIdentifier.IsUnsettled(device);
#else
            return false;
#endif
        }

        /// <summary>
        /// Whether a USB device is a wireless receiver. Its name and serial number are its own, not those
        /// of the controllers on it.
        /// </summary>
        public static bool IsReceiver(string? product)
        {
            return product is not null && product.Contains("Receiver", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Says which USB device a controller is. It is named after that device, with the end of the serial
        /// number so that two of the same model read differently, and the same way every session.
        /// </summary>
        /// <param name="serial">Null if the device has none, or none that is the controller's own.</param>
        public static void SetUsbIdentity(InputDevice device, string? product, string? serial)
        {
            string name = device.displayName;

            // Many XInput devices call themselves just "Controller"; the input system's name says more
            if (product is { Length: > 0 } && !IsReceiver(product) &&
                !product.Equals("Controller", StringComparison.OrdinalIgnoreCase))
            {
                name = product;
            }

            if (serial is not null)
            {
                name += $" (\u2026{serial[Math.Max(0, serial.Length - 4)..]})";
            }

            _usbIdentities[device] = (name, serial);
            NotifyIdentified(device);
        }

        /// <summary>
        /// Call when a controller's identity is settled without one having been found.
        /// </summary>
        public static void NotifyIdentified(InputDevice device)
        {
            Identified?.Invoke(device);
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
            return _usbIdentities.TryGetValue(device, out var usb) ? usb.Name : device.displayName;
        }

        /// <summary>
        /// Whether any button of the device is held right now. For showing which physical device is which.
        /// </summary>
        public static bool IsAnyButtonPressed(InputDevice? device)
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
