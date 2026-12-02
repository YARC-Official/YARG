using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace YARG.Input
{
    /// <summary>
    /// Tells connected devices apart on screen, where several of the same model share one name.
    /// </summary>
    public static class DeviceIdentity
    {
        /// <summary>
        /// The name to show for a device: its own name, numbered in the order the devices were connected
        /// when several connected devices share it.
        /// </summary>
        public static string GetName(InputDevice device)
        {
            string name = device.displayName;

            int index = 0;
            int count = 0;
            foreach (var other in InputSystem.devices)
            {
                if (other.displayName != name)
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
