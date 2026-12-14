using System.Collections.Generic;
using UnityEngine;
using YARG.Audio.BASS;
using YARG.Core.Audio;
using YARG.Input;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Decides whether a tapped microphone may be claimed: loud enough above the bleed from the loudest mic, and
    /// not just a quieter channel of a mic already held or tapped louder. Channels of one device within 15 dB of
    /// each other, or with no signal yet, count as the same mic.
    /// </summary>
    internal static class MicClaimRules
    {
        private const float SAME_MIC_DB = 15f;
        private const float BLEED_BELOW_LOUDEST_DB = 15f;

        public static bool IsSameDevice(MicId first, MicId second) =>
            (first.EndpointId ?? first.BaseName) == (second.EndpointId ?? second.BaseName);

        public static bool IsLoudEnough(MicLevel level, float loudest)
        {
            return level.LastTap != MicTap.None && level.Decibels >= loudest - BLEED_BELOW_LOUDEST_DB;
        }

        public static bool HasSiblingOnSameDevice(IReadOnlyList<MicLevel> levels, MicLevel target)
        {
            foreach (var other in levels)
            {
                if (other != target && IsSameDevice(other.Device.Id, target.Device.Id))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsSuppressedBySibling(IReadOnlyList<MicLevel> levels, MicLevel tapped, YargPlayer listener)
        {
            foreach (var otherMic in levels)
            {
                bool listenerHoldsOtherMic = IsHeldBy(listener, otherMic.Device);
                bool otherMicOutranksTapped = Outranks(otherMic, tapped, listenerHoldsOtherMic);
                if (otherMic != tapped && otherMicOutranksTapped && AreSameMic(tapped, otherMic))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool AreSameMic(MicLevel firstMic, MicLevel secondMic)
        {
            if (!IsSameDevice(firstMic.Device.Id, secondMic.Device.Id))
            {
                return false;
            }

            bool eitherMicSilent = firstMic.Decibels <= MicLevel.SILENT_DB ||
                secondMic.Decibels <= MicLevel.SILENT_DB;
            bool peaksWithinSameMicRange =
                Mathf.Abs(firstMic.RecentPeak - secondMic.RecentPeak) <= SAME_MIC_DB;
            return eitherMicSilent || peaksWithinSameMicRange;
        }

        private static bool Outranks(MicLevel otherMic, MicLevel candidateMic, bool listenerHoldsOtherMic)
        {
            bool otherMicIsLoudLowerChannel =
                otherMic.IsLoud && otherMic.Device.Id.Channel < candidateMic.Device.Id.Channel;
            if (otherMic.IsFree)
            {
                return otherMicIsLoudLowerChannel;
            }

            return candidateMic.IsFree || listenerHoldsOtherMic || otherMicIsLoudLowerChannel;
        }

        internal static bool IsHeldBy(YargPlayer player, MicDevice device)
        {
            foreach (var heldMic in player.DeviceInfo.Microphones)
            {
                if (heldMic == device)
                {
                    return true;
                }

                if (heldMic is BassMicDevice heldBass && device is BassMicDevice tappedBass &&
                    heldBass.IsSameChannel(tappedBass))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
