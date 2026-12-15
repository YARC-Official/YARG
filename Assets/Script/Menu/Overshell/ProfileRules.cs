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
    /// What picking a profile does: the outcome, the profile the picker gives up, and — for a swap —
    /// the holder card that takes that profile over.
    /// </summary>
    internal readonly struct ProfilePick
    {
        public readonly ProfilePickOutcome Outcome;
        public readonly YargProfile PickerOldProfile;
        public readonly CardState HolderCard;
        public readonly YargProfile HolderNewProfile;

        public ProfilePick(ProfilePickOutcome outcome, YargProfile pickerOldProfile,
            CardState holderCard, YargProfile holderNewProfile)
        {
            Outcome = outcome;
            PickerOldProfile = pickerOldProfile;
            HolderCard = holderCard;
            HolderNewProfile = holderNewProfile;
        }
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

        public ProfilePick ProfilePickFor(CardInfo picker, IReadOnlyList<CardInfo> cards, YargProfile target)
        {
            var outcome = ProfilePickFor(
                picker: picker,
                target: target);
            CardState holderCard = null;
            foreach (var card in cards)
            {
                if (card.Card != picker.Card && card.Player.Profile == target)
                {
                    holderCard = card.Card;
                    break;
                }
            }

            var holderNewProfile =
                outcome == ProfilePickOutcome.Swap ? picker.Player.Profile : null;
            return new ProfilePick(
                outcome: outcome,
                pickerOldProfile: picker.Player.Profile,
                holderCard: holderCard,
                holderNewProfile: holderNewProfile);
        }
    }
}
