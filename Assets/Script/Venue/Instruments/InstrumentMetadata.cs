using System;
using UnityEngine;
using YARG.Venue.Characters;

namespace YARG.Venue.Instruments
{
    /// <summary>
    /// Remote metadata for one instrument prefab, mirroring <see cref="YARG.Venue.VenueMetadata"/>.
    /// </summary>
    public class InstrumentMetadata : ScriptableObject
    {
        public string InstrumentAddress;
        public string DisplayName;
        public string Author;

        [TextArea(2, 5)]
        public string Description;

        public VenueCharacter.CharacterType Role;
        public Sprite PreviewSprite;
    }

    public static class InstrumentAddressablesConstants
    {
        // Every instrument label is prefixed with "instrument" so it can never collide with another content type's
        // labels: the project already defines the Addressables built-in "default", and characters use bare role
        // labels (guitar, bass, ...).
        public const string InstrumentLabel         = "instrument";
        public const string InstrumentMetadataLabel = "instrument-meta";
        public const string DefaultLabel            = "instrument-default";

        // Dashes, not slashes: a label can end up inside a bundle file name when a group packs by label.
        public static string RoleLabel(VenueCharacter.CharacterType role)
        {
            return role switch
            {
                VenueCharacter.CharacterType.Guitar => "instrument-guitar",
                VenueCharacter.CharacterType.Bass   => "instrument-bass",
                VenueCharacter.CharacterType.Drums  => "instrument-drums",
                VenueCharacter.CharacterType.Vocals => "instrument-vocals",
                VenueCharacter.CharacterType.Keys   => "instrument-keys",
                _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
            };
        }
    }
}
