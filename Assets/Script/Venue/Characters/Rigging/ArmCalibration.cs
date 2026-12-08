using UnityEngine;

namespace YARG.Venue.Characters.Rigging
{
    /// <summary>
    /// Per-avatar shoulder-to-arm-reach measurements, captured from T-pose alongside <see cref="HandCalibration"/>.
    /// Bone lengths do not change with the pose, so this is a one-time capture; the shoulder <em>position</em> does move
    /// with the torso, so callers query it live (see <see cref="CharacterRigController.TryGetShoulderPosition"/>).
    /// </summary>
    public struct ArmCalibration
    {
        public bool IsValid;

        /// <summary>Shoulder (<see cref="HumanBodyBones.LeftUpperArm"/>/Right) to elbow.</summary>
        public float UpperArmLength;

        /// <summary>Elbow to wrist (<see cref="HumanBodyBones.LeftHand"/>/RightHand bone).</summary>
        public float ForearmLength;

        /// <summary>
        /// Total distance the wrist bone can be driven from the shoulder. Instrument anchors pin the wrist, so this is
        /// the budget a hand target (fret 1, strum target) has to fit inside.
        /// </summary>
        public readonly float Reach => UpperArmLength + ForearmLength;

        /// <summary>
        /// Measures the arm segments of a humanoid avatar. Must be called in T-pose together with
        /// <see cref="HandAxisCalibration.Capture"/>, before any gameplay animation plays.
        /// </summary>
        public static ArmCalibration Capture(Animator animator, bool isLeft)
        {
            if (animator == null || !animator.isHuman)
            {
                return default;
            }

            var upperArm = animator.GetBoneTransform(
                isLeft ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            var lowerArm = animator.GetBoneTransform(
                isLeft ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            var hand = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);

            if (upperArm == null || lowerArm == null || hand == null)
            {
                return default;
            }

            var calibration = new ArmCalibration
            {
                UpperArmLength = Vector3.Distance(upperArm.position, lowerArm.position),
                ForearmLength = Vector3.Distance(lowerArm.position, hand.position),
            };

            calibration.IsValid = calibration.UpperArmLength > 0f && calibration.ForearmLength > 0f;
            return calibration;
        }
    }
}
