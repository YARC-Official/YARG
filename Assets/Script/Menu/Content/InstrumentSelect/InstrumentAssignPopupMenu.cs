using System;
using YARG.Menu.Common;
using YARG.Player;
using YARG.Venue.Instruments;

namespace YARG.Menu.Content.InstrumentSelect
{
    /// <summary>
    /// Target picker for the instrument select menu. Assigning offers the global preference or, while per-profile
    /// content is enabled, one of the connected players; unsetting offers whichever of those holds the instrument.
    /// </summary>
    public class InstrumentAssignPopupMenu : AssignToTargetPopupMenu
    {
        protected override string ItemKeyRoot => "Menu.Content.InstrumentSelect.Popup.Item";
        protected override string HeaderKeyRoot => "Menu.Content.InstrumentSelect.Popup.Header";

        public event Action Changed;
        public event Action Closed;

        private InstrumentDescriptor _descriptor;

        public void OpenAssign(InstrumentDescriptor descriptor)
        {
            _descriptor = descriptor;
            _mode = Mode.Assign;
            Open();
        }

        public void OpenUnset(InstrumentDescriptor descriptor)
        {
            _descriptor = descriptor;
            _mode = Mode.Unset;
            Open();
        }

        protected override void OnOpened()
        {
            if (_descriptor == null)
            {
                Close();
                return;
            }

            if (_mode == Mode.Unset)
            {
                BuildUnsetTargets();
            }
            else
            {
                BuildAssignTargets();
            }
        }

        protected override void OnClosed()
        {
            _descriptor = null;
            Closed?.Invoke();
        }

        protected override void OnCompleted()
        {
            Changed?.Invoke();
        }

        protected override void CreateAssignTargetItems()
        {
            var info = _descriptor.Info;
            var role = _descriptor.Role;

            CreateItem("Global", () => Complete(() => InstrumentRegistry.AssignGlobal(role, info)),
                InstrumentRegistry.IsHeldByGlobal(info, role));

            if (!ProfileCustomization.EnablePerProfileContent)
            {
                return;
            }

            foreach (var player in ProfileCustomization.GetAssignablePlayers())
            {
                var capturedPlayer = player;
                bool inUse = ProfileCustomization.GetInstrument(capturedPlayer.Profile, role) == info;

                CreateItemUnlocalized(capturedPlayer.Profile.Name,
                    () => Complete(() => InstrumentRegistry.AssignToPlayer(capturedPlayer, role, info)), inUse);
            }
        }

        protected override void CreateUnsetTargetItems()
        {
            var info = _descriptor.Info;
            var role = _descriptor.Role;

            if (InstrumentRegistry.IsHeldByGlobal(info, role))
            {
                CreateItem("Global", () => Complete(() => InstrumentRegistry.UnsetGlobal(role)));
            }

            if (ProfileCustomization.EnablePerProfileContent &&
                InstrumentRegistry.GetPlayersHolding(info, role).Count > 0)
            {
                CreateItem("PlayerPreference", BuildUnsetPlayerItems);
            }
        }

        protected override void CreateUnsetPlayerItems()
        {
            var role = _descriptor.Role;

            foreach (var player in InstrumentRegistry.GetPlayersHolding(_descriptor.Info, role))
            {
                var capturedPlayer = player;

                CreateItemUnlocalized(capturedPlayer.Profile.Name,
                    () => Complete(() => InstrumentRegistry.UnsetFromPlayer(capturedPlayer, role)));
            }
        }
    }
}
