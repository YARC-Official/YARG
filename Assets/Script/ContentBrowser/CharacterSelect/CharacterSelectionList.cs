using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Menu.ListMenu;
using YARG.Menu.Overshell;
using YARG.Player;
using YARG.Settings;
using YARG.Venue.Characters;
using CharacterInfo = YARG.ContentBrowser.CharacterSelect.CharacterDisplayManager.CharacterInfo;

namespace YARG.ContentBrowser.CharacterSelect
{
    /// <summary>
    /// Owns the selection and pooled rows for the character browser.
    /// </summary>
    public sealed class CharacterSelectionList : ListMenu<CharacterRow, CharacterRowView>
    {
        [SerializeField]
        private OvershellStrip _overshell;
        [SerializeField]
        private Sprite _defaultAvatar;
        [SerializeField]
        private Sprite _guitarIcon;
        [SerializeField]
        private Sprite _bassIcon;
        [SerializeField]
        private Sprite _drumsIcon;
        [SerializeField]
        private Sprite _vocalsIcon;
        [SerializeField]
        private Sprite _keysIcon;

        private IReadOnlyList<CharacterInfo> _characters = Array.Empty<CharacterInfo>();

        public event Action SelectionChanged;

        protected override int ExtraListViewPadding => 10;
        public CharacterInfo SelectedCharacter => CurrentSelection?.Character;

        public void ShowCharacters(IReadOnlyList<CharacterInfo> characters)
        {
            var previous = SelectedCharacter;
            _characters = characters;
            RequestViewListUpdate();
            if (previous == null || !SetIndexTo(row => row.Character == previous))
            {
                SelectedIndex = 0;
            }
        }

        public CharacterInfo GetNeighbor(int offset)
        {
            var count = ViewList.Count;
            if (offset == 0 || offset < -(count / 2) || offset > (count - 1) / 2)
            {
                return null;
            }

            return ViewList[(SelectedIndex + offset + count) % count].Character;
        }

        public void MoveSelection(int offset, bool allowWrap)
        {
            SetWrapAroundState(allowWrap);
            SelectedIndex += offset;
        }

        public void RefreshAssignments() => RequestViewListUpdate();

        protected override void OnEnable()
        {
            base.OnEnable();
            _overshell.CardsChanged += RefreshAssignments;
        }

        protected override void OnDisable()
        {
            _overshell.CardsChanged -= RefreshAssignments;
            base.OnDisable();
        }

        protected override List<CharacterRow> CreateViewList()
        {
            if (_characters.Count == 0)
            {
                return new List<CharacterRow>();
            }

            var assignments = BuildAssignments();
            return _characters
                .OrderBy(character => character.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(character => new CharacterRow(
                    character: character,
                    badges: assignments.TryGetValue(character.AssignmentKey, out var badges)
                        ? badges
                        : Array.Empty<CharacterAssignmentBadge>(),
                    select: SelectCharacter))
                .ToList();
        }

        private Dictionary<CustomCharacterInfo, List<CharacterAssignmentBadge>> BuildAssignments()
        {
            var assignments = new Dictionary<CustomCharacterInfo, List<CharacterAssignmentBadge>>();
            foreach (var player in PlayerContainer.Players)
            {
                var character = ProfileCustomization.GetCharacter(player.Profile);
                if (!character.HasValue)
                {
                    continue;
                }

                var avatar = _overshell.GetProfileAvatar(player.Profile);
                var badge = avatar != null
                    ? CharacterAssignmentBadge.ProfilePicture(avatar)
                    : CharacterAssignmentBadge.ProfileIcon(_defaultAvatar);
                AddBadge(
                    assignments: assignments,
                    character: character.Value,
                    badge: badge);
            }

            foreach (var slot in SettingsManager.Settings.CustomCharacters.OrderBy(assignment => assignment.Key))
            {
                var icon = GetSlotIcon(slot.Key);
                if (icon != null)
                {
                    AddBadge(
                        assignments: assignments,
                        character: slot.Value,
                        badge: CharacterAssignmentBadge.Instrument(icon));
                }
            }

            return assignments;
        }

        private Sprite GetSlotIcon(VenueCharacter.CharacterType slot) => slot switch
        {
            VenueCharacter.CharacterType.Guitar => _guitarIcon,
            VenueCharacter.CharacterType.Bass => _bassIcon,
            VenueCharacter.CharacterType.Drums => _drumsIcon,
            VenueCharacter.CharacterType.Vocals => _vocalsIcon,
            VenueCharacter.CharacterType.Keys => _keysIcon,
            _ => null,
        };

        private static void AddBadge(
            Dictionary<CustomCharacterInfo, List<CharacterAssignmentBadge>> assignments,
            CustomCharacterInfo character,
            CharacterAssignmentBadge badge)
        {
            if (!assignments.TryGetValue(character, out var badges))
            {
                badges = new List<CharacterAssignmentBadge>();
                assignments.Add(character, badges);
            }

            badges.Add(badge);
        }

        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();
            SelectionChanged?.Invoke();
        }

        private void SelectCharacter(CharacterInfo character) => SetIndexTo(row => row.Character == character);
    }
}
