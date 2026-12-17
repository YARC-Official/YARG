using UnityEngine;
using YARG.Localization;
using YARG.Menu.Common;
using YARG.Player;
using YARG.Venue.Characters;

namespace YARG.ContentBrowser.CharacterSelect
{
    /// <summary>
    /// Target picker for the character select screen. Assigning offers the global preference or one
    /// of the connected players; unsetting offers whichever of those currently has a character.
    /// </summary>
    public class CharacterSelectPopupMenu : AssignToTargetPopupMenu
    {
        // Only the slots the character select screen currently exposes. No keys for now,
        // as we do not yet have necessary animations or instruments for them.
        private static readonly VenueCharacter.CharacterType[] Slots =
        {
            VenueCharacter.CharacterType.Guitar,
            VenueCharacter.CharacterType.Vocals,
            VenueCharacter.CharacterType.Bass,
            VenueCharacter.CharacterType.Drums,
        };

        [SerializeField]
        private CharacterDisplayManager _displayManager;

        protected override string ItemKeyRoot => "Menu.Content.CharacterSelect.Popup.Item";
        protected override string HeaderKeyRoot => "Menu.Content.CharacterSelect.Popup.Header";

        public void OpenAssign()
        {
            _mode = Mode.Assign;
            Open();
        }

        public void OpenUnset()
        {
            _mode = Mode.Unset;
            Open();
        }

        protected override void OnOpened()
        {
            if (_mode == Mode.Unset)
            {
                if (ProfileCustomization.EnablePerProfileContent)
                {
                    BuildUnsetTargets();
                }
                else
                {
                    // No player rows can follow the global one, so the slot list is the
                    // whole popup; Back should leave rather than show a bare target list
                    BuildUnsetSlotItems();
                    _stage = Stage.Target;
                }

                return;
            }

            // With nobody connected (or the per-profile rows hidden) there is nothing to
            // pick between, so keep the plain slot flow
            if (!ProfileCustomization.EnablePerProfileContent ||
                ProfileCustomization.GetAssignablePlayers().Count == 0)
            {
                BuildSlotItems();

                // Same as above: the target phase was skipped on entry, so Back leaves
                _stage = Stage.Target;
                return;
            }

            BuildAssignTargets();
        }

        protected override void OnClosed()
        {
            _displayManager?.RefreshNavigationSchemeAfterPopup();
        }

        protected override void CreateAssignTargetItems()
        {
            CreateItem("Global", BuildSlotItems);

            if (!ProfileCustomization.EnablePerProfileContent)
            {
                return;
            }

            foreach (var player in ProfileCustomization.GetAssignablePlayers())
            {
                var capturedPlayer = player;
                bool inUse = ProfileCustomization.GetCharacter(capturedPlayer.Profile) != null;

                CreateItemUnlocalized(capturedPlayer.Profile.Name, () =>
                {
                    Complete(() => _displayManager?.AssignToPlayer(capturedPlayer));
                }, inUse);
            }
        }

        private void BuildSlotItems()
        {
            _stage = Stage.Slot;
            BeforeItems();
            SetLocalizedHeader("AssignToSlot");

            foreach (var slot in Slots)
            {
                var capturedSlot = slot;
                bool inUse = CharacterDisplayManager.IsSlotOccupied(slot);

                CreateItemUnlocalized(capturedSlot.ToLocalizedName(), () =>
                {
                    Complete(() => _displayManager?.AssignToSlot(capturedSlot));
                }, inUse);
            }

            AfterItems();
        }

        protected override void CreateUnsetTargetItems()
        {
            var character = _displayManager != null ? _displayManager.PrimaryCharacter : null;

            if (CharacterDisplayManager.IsAssignedToAnySlot(character))
            {
                CreateItem("Global", BuildUnsetSlotItems);
            }

            if (ProfileCustomization.EnablePerProfileContent &&
                CharacterDisplayManager.GetPlayersWithCharacter(character).Count > 0)
            {
                CreateItem("PlayerPreference", BuildUnsetPlayerItems);
            }
        }

        private void BuildUnsetSlotItems()
        {
            var character = _displayManager != null ? _displayManager.PrimaryCharacter : null;

            _stage = Stage.Slot;
            BeforeItems();
            SetLocalizedHeader("UnsetFromSlot");

            foreach (var slot in Slots)
            {
                if (!CharacterDisplayManager.IsAssignedToSlot(character, slot))
                {
                    continue;
                }

                var capturedSlot = slot;
                CreateItemUnlocalized(capturedSlot.ToLocalizedName(), () =>
                {
                    Complete(() => _displayManager?.UnsetGlobal(capturedSlot));
                });
            }

            AfterItems();
        }

        protected override void CreateUnsetPlayerItems()
        {
            var character = _displayManager != null ? _displayManager.PrimaryCharacter : null;

            foreach (var player in CharacterDisplayManager.GetPlayersWithCharacter(character))
            {
                var capturedPlayer = player;

                CreateItemUnlocalized(capturedPlayer.Profile.Name, () =>
                {
                    Complete(() => _displayManager?.UnsetPlayer(capturedPlayer));
                });
            }
        }
    }
}
