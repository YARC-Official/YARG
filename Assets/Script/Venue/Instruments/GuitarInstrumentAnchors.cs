using UnityEngine;
using YARG.Venue.Characters;
using YARG.Venue.Characters.Rigging;

namespace YARG.Venue.Instruments
{
    public class GuitarInstrumentAnchors : InstrumentAnchors
    {
        [Header("Neck Fretboard Line (canonical left-hand space: +Z along fingers, -Y palm onto fretboard)")]
        public Transform Fret1;
        public Transform Fret20;

        [Tooltip("True = realistic logarithmic fret spacing; false = linear lerp.")]
        public bool UseLogarithmicFretSpacing = true;

        [Header("Picking / Strumming")]
        public Transform StrumTarget;
        public float     StrumArcAmplitude = 0.055f;

        [Header("Pole Hints (authored in instrument space so they move with the guitar)")]
        public Transform LeftElbowHint;
        public Transform RightElbowHint;

        [Header("Torso Scaling Reference")]
        [Tooltip("Hip-to-upper-chest height of the avatar these anchors were authored against, in meters. " +
                 "Leave at 0 to use the shipped reference height.")]
        public float ReferenceTorsoHeight;

        public const float DefaultReferenceTorsoHeight = 0.35f;

        /// <summary>
        /// <see cref="ReferenceTorsoHeight"/>, falling back to the shipped reference height when it is unset (0).
        /// </summary>
        public float EffectiveReferenceTorsoHeight =>
            ReferenceTorsoHeight > 0f ? ReferenceTorsoHeight : DefaultReferenceTorsoHeight;

        /// <summary>
        /// Wrist-to-middle-knuckle distance of the avatar the shipped anchors were authored against, in meters.
        /// Public so the authoring gizmos can draw their hand proxy at the same length the runtime corrects against.
        /// </summary>
        public const float DefaultReferencePalmLength = 0.085f;

        /// <summary>Bounds on <see cref="ComputeTorsoScaleRatio"/>.</summary>
        private const float MinTorsoScaleRatio = 0.65f;
        private const float MaxTorsoScaleRatio = 1.35f;

        public static readonly Vector3 DefaultChestToMountOffset = new Vector3(0.09f, -0.36f, 0.225f);

        [Header("Hand Palm Reference")]
        [Tooltip("Wrist-to-middle-knuckle distance the anchor markers were placed against, in meters. " +
                 "The fret/strum anchors pin the hand bone (the wrist), so an avatar with a longer or shorter palm gets " +
                 "its hand target shifted back along the palm until the knuckle line lands where this reference one does. " +
                 "This is the authoring proxy's slab length, NOT the avatar's palm: the knuckle line lands at the anchor " +
                 "plus this distance, so a value larger than the proxy pushes the fingers past the fretboard.")]
        public float ReferencePalmLength = DefaultReferencePalmLength;

        /// <summary>
        /// <see cref="ReferencePalmLength"/>, falling back to the shipped default when it is unset (0).
        /// </summary>
        public float EffectiveReferencePalmLength =>
            ReferencePalmLength > 0f ? ReferencePalmLength : DefaultReferencePalmLength;

        public void EvaluateFret(float fretIndex1To20, out Vector3 worldPos, out Quaternion canonicalWorldRot)
        {
            if (Fret1 == null || Fret20 == null)
            {
                var fallback = Fret1 != null ? Fret1 : Fret20;
                if (fallback != null)
                {
                    worldPos = fallback.position;
                    canonicalWorldRot = fallback.rotation;
                }
                else
                {
                    worldPos = transform.position;
                    canonicalWorldRot = transform.rotation;
                }

                return;
            }

            float t = ComputeFretT(fretIndex1To20);
            worldPos = Vector3.Lerp(Fret1.position, Fret20.position, t);
            canonicalWorldRot = Quaternion.Slerp(Fret1.rotation, Fret20.rotation, t);
        }

        public void EvaluateFretLocal(
            float fretIndex1To20,
            Transform spaceRoot,
            out Vector3 localPos,
            out Quaternion canonicalLocalRot)
        {
            EvaluateFret(fretIndex1To20, out var worldPos, out var worldRot);
            if (spaceRoot == null)
            {
                localPos = worldPos;
                canonicalLocalRot = worldRot;
                return;
            }

            localPos = spaceRoot.InverseTransformPoint(worldPos);
            canonicalLocalRot = Quaternion.Inverse(spaceRoot.rotation) * worldRot;
        }

        /// <summary>
        /// Computes the default torso mount bone and local offset used when a character has no enabled authored
        /// Guitar/Bass attach point. Shared between runtime mounting, the Editor authoring helper and the attach-point
        /// seed, so all three agree on where the instrument's back surface meets the torso.
        /// </summary>
        public static bool TryComputeDefaultMount(
            Animator animator,
            float referenceTorsoHeight,
            out HumanBodyBones mountBone,
            out Transform mountBoneTransform,
            out Vector3 localPosOffset,
            out Vector3 localEulerOffset)
        {
            mountBone = HumanBodyBones.UpperChest;
            mountBoneTransform = null;
            localPosOffset = Vector3.zero;
            localEulerOffset = Vector3.zero;

            if (animator == null || !animator.isHuman)
            {
                return false;
            }

            var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            var upperChest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
            var chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            var spine = animator.GetBoneTransform(HumanBodyBones.Spine);

            if (upperChest != null)
            {
                mountBone = HumanBodyBones.UpperChest;
                mountBoneTransform = upperChest;
            }
            else if (chest != null)
            {
                mountBone = HumanBodyBones.Chest;
                mountBoneTransform = chest;
            }
            else if (spine != null)
            {
                mountBone = HumanBodyBones.Spine;
                mountBoneTransform = spine;
            }
            else
            {
                return false;
            }

            float torsoScaleRatio = 1f;
            var chestRef = upperChest != null ? upperChest : chest;
            if (hips != null && chestRef != null)
            {
                torsoScaleRatio = ComputeTorsoScaleRatio(
                    Vector3.Distance(chestRef.position, hips.position), referenceTorsoHeight);
            }

            // Drop, lateral shift and forward clearance all scale with the torso, so a broad chest gets a guitar that
            // sits further out and a small avatar one that sits closer in, with the body against the torso either way.
            // The offset is authored in the character's frame: the chest bone's axes only match it on a rig whose
            // bones happen to be axis-aligned, and several VRM rigs lean the chest ~27 deg back, which turned the
            // 16 cm forward standoff into 23 cm.
            var characterOffset = animator.transform.rotation * (DefaultChestToMountOffset * torsoScaleRatio);
            localPosOffset = Quaternion.Inverse(mountBoneTransform.rotation) * characterOffset;
            return true;
        }

        /// <summary>
        /// Torso size relative to the instrument's <c>ReferenceTorsoHeight</c>, clamped so a mis-measured rig cannot drag
        /// the mount off the character. Shared with the Editor authoring proxy so the preview and runtime agree.
        /// </summary>
        public static float ComputeTorsoScaleRatio(float torsoHeight, float referenceTorsoHeight)
        {
            if (referenceTorsoHeight <= 0f || torsoHeight <= 0f)
            {
                return 1f;
            }

            return Mathf.Clamp(torsoHeight / referenceTorsoHeight, MinTorsoScaleRatio, MaxTorsoScaleRatio);
        }

        private float ComputeFretT(float fretIndex1To20)
        {
            float clamped = Mathf.Clamp(fretIndex1To20, 1f, 20f);
            if (!UseLogarithmicFretSpacing)
            {
                return (clamped - 1f) / 19f;
            }

            static float FretRatio(float n) => 1f - Mathf.Pow(2f, -n / 12f);

            float f1 = FretRatio(1f);
            float f20 = FretRatio(20f);
            return (FretRatio(clamped) - f1) / (f20 - f1);
        }

        /// <summary>
        /// Closeup camera look-at offset from the fretting point
        /// (+X across the knuckles toward the headstock, +Y back of the hand, +Z along the fingers). <br/>
        /// Not exposed to instrument authors because if it's bad, it probably just means the code needs to be smarter.
        /// </summary>
        private static readonly Vector3 CloseupLookAtFretOffset = new Vector3(0.3f, 0.05f, 0.05f);

        /// <summary>
        /// Gets the targets for the closeup camera based on the left hand IK target and character type.
        /// </summary>
        /// <param name="leftHandIKTarget">The left hand IK target. If null, the Look At target will be set to a point above the headstock, based on <see cref="Fret1"/></param>
        /// <param name="leftHandCalibration">
        /// The character's left hand calibration. The IK target is rotated into the avatar's raw hand bone axes and
        /// shifted for its palm length, so we need to undo both to keep the lookat point consistent.
        /// </param>
        /// <param name="characterType">The type of the character. Only does anything if set to <see cref="VenueCharacter.CharacterType.Bass">Bass</see>.</param>
        /// <returns>A tuple containing the Look At target and Follow target for the closeup camera.</returns>
        public (Transform lookAtTarget, Transform followTarget) GetCloseupCamTargets(Transform leftHandIKTarget,
            in HandCalibration leftHandCalibration, VenueCharacter.CharacterType characterType)
        {
            const float fretboardLengthScaleForCamera = 3f; // 3f was revealed to me in a dream
            var zChange = Fret20.localPosition.z - Fret1.localPosition.z;

            Transform closeupLookAt;

            if (leftHandIKTarget == null)
            {
                closeupLookAt = DuplicateWithoutRotation(Fret1);
                closeupLookAt.localPosition += new Vector3(0f, 0f, -0.4f);
                closeupLookAt.name = "Closeup Camera LookAt Target";
            }
            else
            {
                closeupLookAt = new GameObject("Closeup Camera LookAt Target").transform;
                closeupLookAt.SetParent(leftHandIKTarget, worldPositionStays: false);

                // Undo the left hand calibration's rotation and apply a palm correction to get the lookat point in instrument space
                // Still not perfect on every character, but it's not completely broken at least.
                var boneToCanonical = leftHandCalibration.IsValid
                    ? Quaternion.Inverse(leftHandCalibration.CanonicalToBoneOffset)
                    : Quaternion.identity;
                var palmCorrection = InstrumentReachSolver.ComputePalmCorrection(
                    leftHandCalibration, Quaternion.identity, EffectiveReferencePalmLength);
                closeupLookAt.SetLocalPositionAndRotation(
                    boneToCanonical * (CloseupLookAtFretOffset + palmCorrection), boneToCanonical);
            }

            var closeupFollow = DuplicateWithoutRotation(Fret20);
            closeupFollow.localPosition += new Vector3(0.1f, 0.5f, zChange * fretboardLengthScaleForCamera);
            closeupFollow.name = "Closeup Camera Follow Target";

            if (characterType is VenueCharacter.CharacterType.Bass)
            {
                // Bass needs the camera pushed down and out a bit more for reasons I do not understand
                closeupFollow.localPosition += new Vector3(-0.3f, -0.1f, -0.1f);
            }

            return (closeupLookAt, closeupFollow);
        }

        private static Transform DuplicateWithoutRotation(Transform original)
        {
            var duplicate = Instantiate(original, original.position, original.rotation, original.parent);
            duplicate.localRotation = Quaternion.identity;
            return duplicate;
        }
    }
}
