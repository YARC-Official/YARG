using System;
using System.Collections.Generic;
using YARG.Menu.ListMenu;
using CharacterInfo = YARG.ContentBrowser.CharacterSelect.CharacterDisplayManager.CharacterInfo;

namespace YARG.ContentBrowser.CharacterSelect
{
    public sealed class CharacterRow : BaseViewType
    {
        private readonly Action<CharacterInfo> _select;

        public CharacterInfo Character { get; }
        public IReadOnlyList<CharacterAssignmentBadge> Badges { get; }
        public override BackgroundType Background => BackgroundType.Normal;

        public CharacterRow(
            CharacterInfo character,
            IReadOnlyList<CharacterAssignmentBadge> badges,
            Action<CharacterInfo> select)
        {
            Character = character;
            Badges = badges;
            _select = select;
        }

        public override string GetPrimaryText(bool selected) => FormatAs(Character.Name, TextType.Bright, selected);
        public override string GetSecondaryText(bool selected) => string.Empty;
        public void Select() => _select(Character);
    }
}
