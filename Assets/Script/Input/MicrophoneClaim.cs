using System.Collections.Generic;
using System.Linq;
using YARG.Core.Audio;
using YARG.Core.Engine.Vocals;
using YARG.Core.Logging;
using YARG.Input.Bindings;
using YARG.Player;

namespace YARG.Input
{
    internal enum MicrophoneClaimResult
    {
        Claimed,
        AlreadyHeld,
        LimitReached,
        Failed,
    }

    /// <summary>
    /// Gives a connected microphone to a player, taking it from whoever holds it or has it saved.
    /// </summary>
    internal static class MicrophoneClaim
    {
        public static MicrophoneClaimResult TryClaim(YargPlayer player, InputDeviceInfo device, bool matchSavedBinding)
        {
            var claimant = PlayerContainer.GetMicrophoneUser(device, matchSavedBinding, out var claimedMic);
            if (claimant == player)
            {
                return MicrophoneClaimResult.AlreadyHeld;
            }

            if (IsAtLimit(player, device))
            {
                return MicrophoneClaimResult.LimitReached;
            }

            if (claimedMic != null)
            {
                return claimant.DeviceInfo.TransferMicrophoneTo(claimedMic, player.DeviceInfo, matchSavedBinding)
                    ? MicrophoneClaimResult.Claimed
                    : MicrophoneClaimResult.Failed;
            }

            var created = GlobalAudioHandler.CreateInputDevice(device);
            if (created is null)
            {
                YargLogger.LogFormatWarning("Failed to initialize microphone `{0}`.", device.DisplayName);
                return MicrophoneClaimResult.Failed;
            }

            if (claimant != null)
            {
                var savedBinding = claimant.DeviceInfo.UnresolvedMicrophones.First(saved => saved.Id == device.Id);
                claimant.DeviceInfo.RemoveMicrophone(savedBinding);
            }

            player.DeviceInfo.AddMicrophone(created, matchSavedBinding);
            return MicrophoneClaimResult.Claimed;
        }

        public static bool IsUniqueAmongConnected(MicId id, IEnumerable<InputDeviceInfo> connected)
        {
            return connected.Count(other => other.Id == id) == 1;
        }

        private static bool IsAtLimit(YargPlayer player, InputDeviceInfo device)
        {
            var deviceInfo = player.DeviceInfo;
            return PlayerDeviceInfo.UsesIndependentMicrophones(player.Profile) &&
                deviceInfo.MicrophoneCount >= VocalsEngineParameters.MAX_PARTY_MIC_COUNT &&
                !deviceInfo.HasSavedMicrophone(device.Id);
        }
    }
}
