using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using YARG.Core.Game;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    internal enum ProfilePickOutcome
    {
        Free,
        Swap,
        HolderLeaves,
        SameProfile,
        Failed,
    }

    /// <summary>
    /// Which profiles a joining card may choose: every profile not held by another seated card's
    /// controller.
    /// </summary>
    internal sealed class ProfileRules
    {
        private readonly Seating _seats;

        public ProfileRules(Seating seats)
        {
            _seats = seats;
        }

        public List<YargProfile> ChoosableBots(CardInfo chooser) =>
            ChoosableProfiles(chooser).Where(profile => profile.IsBot).ToList();

        public List<YargProfile> ChoosableProfiles(CardInfo chooser)
        {
            var rules = this;
            return PlayerContainer.Profiles.Where(profile => rules.IsChoosable(chooser, profile)).ToList();
        }

        public bool IsChoosable(CardInfo chooser, YargProfile profile)
        {
            foreach (var seat in _seats)
            {
                if (seat == null || seat == chooser.Card)
                {
                    continue;
                }

                bool heldByController = !seat.IsJoining && seat.Player.Profile == profile &&
                    seat.Player.DeviceInfo.HasControllerAssigned;
                if (heldByController)
                {
                    return false;
                }
            }

            return true;
        }

        public YargProfile DeviceJoinProfile(InputDevice device)
        {
            return PlayerContainer.GetProfileForDevice(device) ?? PlayerContainer.Profiles
                .Where(profile => !profile.IsBot && !PlayerContainer.IsProfileTaken(profile))
                .OrderByDescending(profile => profile.LastUsed)
                .FirstOrDefault();
        }

        public YargProfile SeatJoinProfile()
        {
            return PlayerContainer.Profiles
                .Where(profile => !PlayerContainer.IsProfileTaken(profile))
                .OrderBy(profile => profile.IsBot)
                .ThenByDescending(profile => profile.LastUsed)
                .FirstOrDefault();
        }

        public ProfilePickOutcome ProfilePickFor(CardInfo picker, YargProfile target)
        {
            if (target == picker.Player.Profile)
            {
                return ProfilePickOutcome.SameProfile;
            }

            if (!IsChoosable(picker, target))
            {
                return ProfilePickOutcome.Failed;
            }

            var holder = _seats.Find(seat => seat != null && seat != picker.Card &&
                seat.Player.Profile == target);
            if (!PlayerJoiner.CanTakeProfile(target, holder?.Player))
            {
                return ProfilePickOutcome.Failed;
            }

            if (holder == null)
            {
                return ProfilePickOutcome.Free;
            }

            bool holderLeaves = holder.Player.Profile.IsBot || holder.Player.IsReplay;
            return holderLeaves ? ProfilePickOutcome.HolderLeaves : ProfilePickOutcome.Swap;
        }
    }
}
