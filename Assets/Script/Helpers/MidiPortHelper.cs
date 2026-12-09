using Minis;
using UnityEngine.InputSystem;
using YARG.Player;

namespace YARG.Helpers
{
    /// <summary>
    /// Decides which of the devices Minis creates for one MIDI port (an "All Channels" device plus one per channel
    /// that has sent data) joins when the port is played, since every note arrives on both. "All Channels" joins
    /// unless one of the port's channel devices is in use or bound to a profile, so a port is only split by channel
    /// when someone chose to. A player never gets both "All Channels" and a channel device of the same port, since
    /// every note would arrive twice.
    /// </summary>
    public static class MidiPortHelper
    {
        private const string ALL_CHANNELS_SUFFIX = " (All Channels)";
        private const string CHANNEL_SUFFIX = " Channel ";

        public static InputDevice GetJoinableDevice(InputDevice device)
        {
            if (device is not MidiDevice midiDevice)
            {
                return device;
            }

            string portName = GetPortName(midiDevice);
            if (IsAllChannels(midiDevice))
            {
                return IsAnyChannelClaimed(portName) ? null : midiDevice;
            }

            var allChannels = FindAllChannels(portName);
            if (allChannels == null)
            {
                return midiDevice;
            }

            if (PlayerContainer.IsControllerTaken(allChannels))
            {
                return null;
            }

            return IsAnyChannelClaimed(portName) ? midiDevice : null;
        }

        public static bool OverlapsPlayerDevice(InputDevice device, YargPlayer player)
        {
            if (device is not MidiDevice midiDevice)
            {
                return false;
            }

            string portName = GetPortName(midiDevice);
            foreach (var sibling in MidiDevice.all)
            {
                if (IsAllChannels(sibling) != IsAllChannels(midiDevice) && GetPortName(sibling) == portName &&
                    PlayerContainer.GetControllerUser(sibling) == player)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsAnyChannelClaimed(string portName)
        {
            foreach (var sibling in MidiDevice.all)
            {
                if (IsAllChannels(sibling) || GetPortName(sibling) != portName)
                {
                    continue;
                }

                if (PlayerContainer.IsControllerTaken(sibling) || PlayerContainer.GetProfileForDevice(sibling) != null)
                {
                    return true;
                }
            }

            return false;
        }

        private static MidiDevice FindAllChannels(string portName)
        {
            foreach (var sibling in MidiDevice.all)
            {
                if (IsAllChannels(sibling) && GetPortName(sibling) == portName)
                {
                    return sibling;
                }
            }

            return null;
        }

        private static bool IsAllChannels(MidiDevice device) => device.channel < 0;

        private static string GetPortName(MidiDevice device)
        {
            string product = device.description.product ?? string.Empty;
            string suffix = IsAllChannels(device) ? ALL_CHANNELS_SUFFIX : CHANNEL_SUFFIX + device.channel;
            return product.EndsWith(suffix)
                ? product.Substring(0, product.Length - suffix.Length)
                : product;
        }
    }
}
