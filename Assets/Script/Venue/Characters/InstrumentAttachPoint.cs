using System;
using UnityEngine;
using YARG.Venue.Instruments;

namespace YARG.Venue.Characters
{
    /// <summary>
    /// Slot identifiers for optional per-instrument attach points authored on a <see cref="VenueCharacter"/>.
    /// Values are explicit so Unity YAML serialization stays stable when new slots are appended.
    /// </summary>
    public enum InstrumentAttachSlot
    {
        Guitar         = 0,
        Bass           = 1,
        VocalsMic      = 2,
        DrumSeat       = 3,
        DrumstickLeft  = 4,
        DrumstickRight = 5,
        Keys           = 6,
    }

    /// <summary>
    /// An optional authored attach point for one instrument slot. When enabled and valid, the instrument's
    /// <see cref="InstrumentAnchors.MountPoint"/> (the contact point on the instrument body, or the instrument root when
    /// the prefab has no mount point) snaps 1:1 to <see cref="Point"/>'s position and rotation.
    /// </summary>
    [Serializable]
    public struct InstrumentAttachPoint
    {
        public const float MIN_SCALE = 0.5f;
        public const float MAX_SCALE = 1.5f;

        [Tooltip("Uncheck to temporarily disable this attach point and fall back to YARG's default heuristic.")]
        public bool Enabled;

        public InstrumentAttachSlot Slot;

        [Tooltip("Child Transform inside this character prefab. The instrument's MountPoint - the contact point on " +
                 "the instrument body's back surface - (or the instrument root if no MountPoint exists) snaps 1:1 to " +
                 "this Transform's position and rotation.")]
        public Transform Point;

        [Tooltip("Optional uniform scale multiplier for handheld/torso-mounted instruments (1.0 = default). " +
                 "Ignored for StageFixed instruments.")]
        [Range(MIN_SCALE, MAX_SCALE)]
        public float Scale;

        // Tracks whether Unity's default-struct initialization (Enabled=false, Scale=0) has been normalized in OnValidate.
        [HideInInspector]
        [SerializeField]
        private bool _initialized;

        /// <summary>
        /// Returns a safe clamped scale multiplier. Treats an uninitialized 0 as 1.0.
        /// </summary>
        public readonly float ClampedScale => ClampScale(Scale);

        public static float ClampScale(float scale) => scale <= 0f ? 1f : Mathf.Clamp(scale, MIN_SCALE, MAX_SCALE);

        /// <summary>
        /// Resolves the effective scale for an instrument. <see cref="InstrumentAnchors.MountKind"/> is authoritative
        /// when present; falls back to the slot type only for legacy prefabs without <see cref="InstrumentAnchors"/>.
        /// </summary>
        public readonly float ResolveEffectiveScale(InstrumentAnchors anchors)
        {
            bool allowScale = anchors != null
                ? anchors.MountKind != InstrumentMountKind.StageFixed
                : IsHandheldFallbackSlot(Slot);

            return allowScale ? ClampedScale : 1f;
        }

        public static bool IsHandheldFallbackSlot(InstrumentAttachSlot slot) => slot switch
        {
            InstrumentAttachSlot.Guitar         => true,
            InstrumentAttachSlot.Bass           => true,
            InstrumentAttachSlot.VocalsMic      => true,
            InstrumentAttachSlot.DrumstickLeft  => true,
            InstrumentAttachSlot.DrumstickRight => true,
            _                                   => false,
        };

        /// <summary>
        /// Normalizes newly created Inspector entries (where Unity leaves bool=false and float=0) once.
        /// </summary>
        /// <returns>True when the entry was modified.</returns>
        public bool NormalizeIfUninitialized()
        {
            if (_initialized)
            {
                return false;
            }

            _initialized = true;
            Enabled = true;
            if (Scale <= 0f)
            {
                Scale = 1f;
            }

            return true;
        }

        public static InstrumentAttachPoint CreateDefault(InstrumentAttachSlot slot, Transform point, float scale = 1f)
        {
            return new InstrumentAttachPoint
            {
                Enabled = true,
                Slot = slot,
                Point = point,
                Scale = ClampScale(scale),
                _initialized = true,
            };
        }
    }
}
