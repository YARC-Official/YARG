using Minis;
using UnityEngine.InputSystem;
using YARG.Player;

namespace YARG.Helpers
{
    /// <summary>
    /// Decides how the devices Minis creates for one MIDI port (an "All Channels" device plus one per channel
    /// that has sent data) are offered to players. Channel devices are preferred: "All Channels" is hidden from the
    /// controller list only when the port has sent on exactly one channel, and only joins when a profile has it bound.
    /// A player never gets both "All Channels" and a channel device of the same port, since every note would arrive twice.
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

            if (IsAllChannels(midiDevice))
            {
                bool isWanted = PlayerContainer.GetProfileForDevice(midiDevice) != null;
                return isWanted && !IsAnyChannelTaken(midiDevice) ? midiDevice : null;
            }

            var allChannels = FindAllChannels(midiDevice);
            if (allChannels == null)
            {
                return midiDevice;
            }

            bool isAllChannelsInUse = PlayerContainer.IsControllerTaken(allChannels) ||
                PlayerContainer.GetProfileForDevice(allChannels) != null;
            return isAllChannelsInUse ? null : midiDevice;
        }

        public static bool IsRedundantAllChannels(InputDevice device)
        {
            return device is MidiDevice midiDevice && IsAllChannels(midiDevice) && CountChannels(midiDevice) == 1;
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

        private static int CountChannels(MidiDevice allChannels)
        {
            string portName = GetPortName(allChannels);
            int count = 0;
            foreach (var sibling in MidiDevice.all)
            {
                if (!IsAllChannels(sibling) && GetPortName(sibling) == portName)
                {
                    count++;
                }
            }

            return count;
        }

        private static bool IsAnyChannelTaken(MidiDevice allChannels)
        {
            string portName = GetPortName(allChannels);
            foreach (var sibling in MidiDevice.all)
            {
                if (!IsAllChannels(sibling) && GetPortName(sibling) == portName && PlayerContainer.IsControllerTaken(sibling))
                {
                    return true;
                }
            }

            return false;
        }

        private static MidiDevice FindAllChannels(MidiDevice channelDevice)
        {
            string portName = GetPortName(channelDevice);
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
