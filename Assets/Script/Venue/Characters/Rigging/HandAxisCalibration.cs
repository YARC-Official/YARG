using UnityEngine;

namespace YARG.Venue.Characters.Rigging
{
    public struct HandCalibration
    {
        public bool IsValid;

        /// <summary>
        /// Converts a desired world-space canonical hand orientation (+Z along fingers, +Y dorsal up, -Y palm)
        /// into the raw <see cref="HumanBodyBones.LeftHand"/> / <see cref="HumanBodyBones.RightHand"/> world orientation:
        /// <c>rawBoneTargetWorldRot = desiredCanonicalWorldRot * CanonicalToBoneOffset</c>.
        /// </summary>
        public Quaternion CanonicalToBoneOffset;

        /// <summary>
        /// Distance from the raw hand bone (the wrist) to the middle-finger knuckle, i.e. how far the palm extends along
        /// canonical +Z. Instrument IK targets pin the hand bone, while anchor lines are authored for one specific palm
        /// length, so this lets the fret/strum targets be offset for avatars whose hand is proportioned differently.
        /// Zero when it could not be measured, in which case no palm-length correction is applied.
        /// </summary>
        public float PalmLength;

        public readonly Quaternion ToBoneRotation(Quaternion canonicalWorldRot)
        {
            return IsValid ? canonicalWorldRot * CanonicalToBoneOffset : canonicalWorldRot;
        }

        public readonly Quaternion ToCanonicalRotation(Quaternion boneWorldRot)
        {
            return IsValid ? boneWorldRot * Quaternion.Inverse(CanonicalToBoneOffset) : boneWorldRot;
        }
    }

    /// <summary>
    /// Computes per-avatar canonical palm orientation offsets from T-pose so <see cref="UnityEngine.Animations.Rigging.TwoBoneIKConstraint"/>
    /// targets behave consistently regardless of how a VRM/FBX author oriented the raw hand bones.
    /// </summary>
    public static class HandAxisCalibration
    {
        private const float MIN_VECTOR_SQR_MAGNITUDE = 1e-8f;

        /// <summary>
        /// Captures the canonical-to-bone rotation offset for the left or right hand.
        /// Must be called while the character is in T-pose, before any gameplay animation plays.
        /// </summary>
        public static HandCalibration Capture(Animator animator, bool isLeft)
        {
            var invalid = new HandCalibration
            {
                IsValid = false,
                CanonicalToBoneOffset = Quaternion.identity
            };

            if (animator == null || !animator.isHuman)
            {
                return invalid;
            }

            var hand = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            if (hand == null)
            {
                return invalid;
            }

            var lowerArm = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            var mid = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            var idx = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
            var lit = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);

            // Canonical +Z is the wrist -> knuckle axis, so the palm length is only measurable when the middle knuckle
            // actually resolves to a real offset from the hand bone.
            bool hasMiddleKnuckle = mid != null &&
                (mid.position - hand.position).sqrMagnitude > MIN_VECTOR_SQR_MAGNITUDE;

            Vector3 forward;
            if (hasMiddleKnuckle)
            {
                forward = (mid.position - hand.position).normalized;
            }
            else if (lowerArm != null && (hand.position - lowerArm.position).sqrMagnitude > MIN_VECTOR_SQR_MAGNITUDE)
            {
                forward = (hand.position - lowerArm.position).normalized;
            }
            else
            {
                return invalid;
            }

            Vector3 dorsalUp = Vector3.zero;
            bool hasDorsalUp = false;

            if (idx != null && lit != null)
            {
                // In Unity's left-handed coordinate system (character facing +Z, palms facing -Y in T-pose):
                // Left hand:  forward ~ (-1,0,0), across (index - little) ~ (0,0,+1) => Cross(forward, across) ~ (0,+1,0)
                // Right hand: forward ~ (+1,0,0), across (little - index) ~ (0,0,-1) => Cross(forward, across) ~ (0,+1,0)
                var acrossRaw = isLeft ? idx.position - lit.position : lit.position - idx.position;
                if (acrossRaw.sqrMagnitude > MIN_VECTOR_SQR_MAGNITUDE)
                {
                    var cross = Vector3.Cross(forward, acrossRaw.normalized);
                    if (cross.sqrMagnitude > MIN_VECTOR_SQR_MAGNITUDE)
                    {
                        dorsalUp = cross.normalized;
                        hasDorsalUp = true;
                    }
                }
            }

            if (!hasDorsalUp)
            {
                var projectedUp = Vector3.ProjectOnPlane(animator.transform.up, forward);
                if (projectedUp.sqrMagnitude <= MIN_VECTOR_SQR_MAGNITUDE)
                {
                    projectedUp = Vector3.ProjectOnPlane(animator.transform.forward, forward);
                }

                if (projectedUp.sqrMagnitude <= MIN_VECTOR_SQR_MAGNITUDE)
                {
                    return invalid;
                }

                dorsalUp = projectedUp.normalized;
            }

            var canonicalWorldRot = Quaternion.LookRotation(forward, dorsalUp);
            return new HandCalibration
            {
                IsValid = true,
                CanonicalToBoneOffset = Quaternion.Inverse(canonicalWorldRot) * hand.rotation,
                PalmLength = hasMiddleKnuckle ? (mid.position - hand.position).magnitude : 0f,
            };
        }
    }
}
