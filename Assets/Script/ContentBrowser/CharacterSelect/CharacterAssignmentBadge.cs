using UnityEngine;

namespace YARG.ContentBrowser.CharacterSelect
{
    public readonly struct CharacterAssignmentBadge
    {
        private enum BadgeKind
        {
            Instrument,
            ProfileIcon,
            ProfilePicture,
        }

        private readonly BadgeKind _kind;

        public Sprite Icon { get; }
        public bool IsProfile => _kind != BadgeKind.Instrument;
        public bool FlipVertically => _kind == BadgeKind.ProfilePicture;

        private CharacterAssignmentBadge(Sprite icon, BadgeKind kind)
        {
            Icon = icon;
            _kind = kind;
        }

        public static CharacterAssignmentBadge Instrument(Sprite icon) => new(icon: icon, kind: BadgeKind.Instrument);
        public static CharacterAssignmentBadge ProfileIcon(Sprite icon) => new(icon: icon, kind: BadgeKind.ProfileIcon);
        public static CharacterAssignmentBadge ProfilePicture(Sprite icon) => new(icon: icon, kind: BadgeKind.ProfilePicture);
    }
}
