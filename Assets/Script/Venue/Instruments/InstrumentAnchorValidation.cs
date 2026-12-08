using UnityEngine;
using YARG.Venue.Characters;

namespace YARG.Venue.Instruments
{
    /// <summary>
    /// The single role/marker gate for instrument prefabs. Custom packages, addressable custom instruments and remote
    /// defaults all pass through it before their prefab is handed to the character rig.
    /// </summary>
    public static class InstrumentAnchorValidation
    {
        public static bool TryValidate(GameObject prefab, VenueCharacter.CharacterType role, out string error)
        {
            if (prefab == null)
            {
                error = "the prefab is missing";
                return false;
            }

            var anchors = prefab.GetComponent<InstrumentAnchors>();
            if (anchors == null)
            {
                error = "the prefab root has no InstrumentAnchors component";
                return false;
            }

            if (anchors.Role != role)
            {
                error = $"the anchors declare role {anchors.Role}";
                return false;
            }

            switch (role)
            {
                case VenueCharacter.CharacterType.Guitar:
                case VenueCharacter.CharacterType.Bass:
                    if (anchors is not GuitarInstrumentAnchors guitar)
                    {
                        error = "the prefab needs GuitarInstrumentAnchors for this slot";
                        return false;
                    }

                    if (guitar.MountPoint == null)
                    {
                        error = "MountPoint is not assigned";
                        return false;
                    }

                    if (guitar.Fret1 == null)
                    {
                        error = "Fret1 is not assigned";
                        return false;
                    }

                    if (guitar.Fret20 == null)
                    {
                        error = "Fret20 is not assigned";
                        return false;
                    }

                    if (guitar.StrumTarget == null)
                    {
                        error = "StrumTarget is not assigned";
                        return false;
                    }

                    if (anchors.MountKind != InstrumentMountKind.HandheldTorso)
                    {
                        error = $"MountKind is {anchors.MountKind} instead of HandheldTorso";
                        return false;
                    }

                    break;
                case VenueCharacter.CharacterType.Vocals:
                    if (anchors.MountKind != InstrumentMountKind.HandheldHand)
                    {
                        error = $"MountKind is {anchors.MountKind} instead of HandheldHand";
                        return false;
                    }

                    if (anchors.MountPoint == null)
                    {
                        error = "MountPoint is not assigned";
                        return false;
                    }

                    break;
                default:
                    error = $"role {role} has no runtime consumer yet";
                    return false;
            }

            error = null;
            return true;
        }
    }
}
