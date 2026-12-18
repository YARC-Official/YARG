using UnityEngine;

namespace YARG.Venue.Characters.Rigging
{
    /// <summary>
    /// The path a hand takes through one of the venue's drum hit animations, relative to the character.
    /// </summary>
    public class DrumStroke
    {
        private const float SAMPLES_PER_SECOND = 60f;

        // The official venues' hits land by 0.15 s. Some animations drift back towards rest after the rebound and
        // turn the wrist further than the hit did, from 0.25 s on.
        private const float LATEST_IMPACT_TIME = 0.2f;

        private readonly Pose[] _poses;

        /// <summary>
        /// How far into the animation the stick lands.
        /// </summary>
        public float ImpactTime { get; }

        private DrumStroke(Pose[] poses)
        {
            _poses = poses;
            ImpactTime = FindImpactTime(poses);
        }

        /// <summary>
        /// Records where a hit animation of <paramref name="animator"/> puts <paramref name="hand"/>.
        /// </summary>
        public static DrumStroke Record(Animator animator, int stateHash, int layer, Transform hand)
        {
            // Without this the additive hand layers would build on the pose of the previous recording
            animator.Rebind();
            animator.Play(stateHash, layer, 0f);
            animator.Update(0f);
            var firstPose = new Pose(hand.localPosition, hand.localRotation);

            var clips = animator.GetCurrentAnimatorClipInfo(layer);
            if (clips.Length < 1 || clips[0].clip.length <= 0f)
            {
                return null;
            }

            var clip = clips[0].clip;
            var poses = new Pose[Mathf.CeilToInt(clip.length * SAMPLES_PER_SECOND) + 1];
            for (int i = 0; i < poses.Length; i++)
            {
                clip.SampleAnimation(animator.gameObject, Mathf.Min(i / SAMPLES_PER_SECOND, clip.length));
                poses[i] = new Pose(hand.localPosition, hand.localRotation);
            }

            // The clip on its own lacks what the animator's layers add to it, which is the same for all of the clip
            var layerOffset = firstPose.position - poses[0].position;
            var layerRotation = firstPose.rotation * Quaternion.Inverse(poses[0].rotation);
            for (int i = 0; i < poses.Length; i++)
            {
                poses[i] = new Pose(poses[i].position + layerOffset, layerRotation * poses[i].rotation);
            }

            return new DrumStroke(poses);
        }

        /// <summary>
        /// The stick lands where the wrist has turned the furthest from its raised position.
        /// </summary>
        private static float FindImpactTime(Pose[] poses)
        {
            int impactIndex = 0;
            float largestAngle = 0f;
            int lastIndex = Mathf.Min(poses.Length - 1, Mathf.FloorToInt(LATEST_IMPACT_TIME * SAMPLES_PER_SECOND));
            for (int i = 1; i <= lastIndex; i++)
            {
                float angle = Quaternion.Angle(poses[0].rotation, poses[i].rotation);
                if (angle > largestAngle)
                {
                    largestAngle = angle;
                    impactIndex = i;
                }
            }

            return impactIndex / SAMPLES_PER_SECOND;
        }

        public Pose Evaluate(float time)
        {
            float position = Mathf.Clamp(time * SAMPLES_PER_SECOND, 0f, _poses.Length - 1);
            int index = Mathf.Min((int) position, _poses.Length - 2);
            float fraction = position - index;

            return new Pose(
                Vector3.Lerp(_poses[index].position, _poses[index + 1].position, fraction),
                Quaternion.Slerp(_poses[index].rotation, _poses[index + 1].rotation, fraction));
        }
    }
}
