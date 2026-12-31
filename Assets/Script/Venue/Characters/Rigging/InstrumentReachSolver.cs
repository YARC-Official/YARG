using UnityEngine;
using YARG.Venue.Instruments;

namespace YARG.Venue.Characters.Rigging
{
    /// <summary>
    /// Solves how far a handheld instrument has to be scaled down so its lowest hand target stays inside the
    /// character's arm reach. Shared by <see cref="GuitarIKDriver"/> (which applies the result), the Editor anchor
    /// validator and the attach-point animated preview (which only report it), so the tooling and the runtime never
    /// disagree about the factor - or about the point being measured.
    /// </summary>
    public static class InstrumentReachSolver
    {
        /// <summary>
        /// Fraction of the total shoulder-to-wrist reach a hand target must stay within. Measured against the actual
        /// <em>wrist target</em> (see <see cref="ComputeWristTarget"/>), not the Fret1 anchor: the anchors pin the hand
        /// bone, and the palm correction moves that wrist away from the fret by up to <see cref="MAX_PALM_CORRECTION"/>,
        /// which is several percent of a short arm.
        /// <para>
        /// 0.98 leaves the elbow about 155-160 degrees, which reads as the arm at its natural limit. The cost curve is
        /// flat above this: a target still <em>beyond</em> full extension pins the elbow at 180 degrees whatever the
        /// instrument scale.
        /// </para>
        /// </summary>
        public const float REACH_LIMIT = 0.98f;

        /// <summary>
        /// Upper bound on the per-avatar palm-length correction. Guards a mis-measured or wildly outlying hand rig
        /// from dragging the hands off the instrument.
        /// </summary>
        public const float MAX_PALM_CORRECTION = 0.05f;

        /// <summary>Smallest meaningful offset length: below this the scale pivot cannot move the target at all.</summary>
        private const float MIN_SQR_MAGNITUDE = 1e-10f;

        /// <summary>
        /// Offset (in the instrument's local space, along canonical +Z = wrist -&gt; knuckle) that moves the wrist back
        /// so the <em>knuckle line</em>, not the wrist, lands where the authoring avatar's does. Anchor lines pin the
        /// hand bone, so an avatar whose palm is longer than <paramref name="referencePalmLength"/> would overshoot the
        /// board with its fingers, and a shorter one would fall short.
        /// </summary>
        public static Vector3 ComputePalmCorrection(
            in HandCalibration calibration,
            Quaternion canonicalLocalRot,
            float referencePalmLength)
        {
            if (calibration.PalmLength <= 0f)
            {
                return Vector3.zero;
            }

            float delta = Mathf.Clamp(
                calibration.PalmLength - referencePalmLength,
                -MAX_PALM_CORRECTION,
                MAX_PALM_CORRECTION);

            if (Mathf.Abs(delta) < 0.0005f)
            {
                return Vector3.zero;
            }

            return (canonicalLocalRot * Vector3.forward) * delta;
        }

        /// <summary>
        /// World position the left hand <em>bone</em> (the wrist) has to reach to put this avatar's knuckles on
        /// <paramref name="fretIndex"/>: the fret line position moved back along the palm by
        /// <see cref="ComputePalmCorrection"/>. This is the point the IK is actually driven to, and therefore the point
        /// the reach rule has to measure.
        /// </summary>
        public static Vector3 ComputeWristTarget(
            GuitarInstrumentAnchors anchors,
            in HandCalibration calibration,
            Transform spaceRoot,
            float fretIndex = 1f)
        {
            if (anchors == null)
            {
                return spaceRoot != null ? spaceRoot.position : Vector3.zero;
            }

            anchors.EvaluateFret(fretIndex, out var worldPos, out var worldRot);

            if (spaceRoot == null || calibration.PalmLength <= 0f)
            {
                return worldPos;
            }

            var localPos = spaceRoot.InverseTransformPoint(worldPos);
            var localRot = Quaternion.Inverse(spaceRoot.rotation) * worldRot;
            localPos -= ComputePalmCorrection(calibration, localRot, anchors.EffectiveReferencePalmLength);
            return spaceRoot.TransformPoint(localPos);
        }

        /// <summary>
        /// Solves the fraction of the <em>current</em> instrument scale that puts the shoulder-to-target distance at
        /// <paramref name="reachLimit"/> * <paramref name="reach"/>.
        /// <para>
        /// Uniformly scaling the instrument root about its mount point moves the target along
        /// <c>handTarget - mountPoint</c> while the mount point itself stays put, so
        /// <c>|shoulder - (mountPoint + k * offset)| = limit</c> is a quadratic in <paramref name="fraction"/>.
        /// </para>
        /// </summary>
        /// <param name="mountPoint">World position of the point the instrument is scaled about (its MountPoint).</param>
        /// <param name="handTarget">World position of the hand target at the current scale.</param>
        /// <param name="shoulder">World position of the shoulder joint driving that hand.</param>
        /// <param name="reach">Total upper arm + forearm length of that arm.</param>
        /// <param name="reachLimit">Fraction of <paramref name="reach"/> to solve for, e.g. <see cref="REACH_LIMIT"/>.</param>
        /// <param name="fraction">Scale multiplier, relative to the current scale, that satisfies the limit.</param>
        /// <returns>
        /// True only when a real shrink exists: <paramref name="fraction"/> is strictly between 0 and 1. False when the
        /// target is already inside the limit, the pivot cannot move the target, or the shoulder cannot reach it at all.
        /// </returns>
        public static bool TrySolveScaleFraction(
            Vector3 mountPoint,
            Vector3 handTarget,
            Vector3 shoulder,
            float reach,
            float reachLimit,
            out float fraction)
        {
            fraction = 1f;

            if (reach <= 0f)
            {
                return false;
            }

            float limit = reach * Mathf.Clamp01(reachLimit);

            Vector3 offset = handTarget - mountPoint;
            Vector3 mountToShoulder = mountPoint - shoulder;

            float a = offset.sqrMagnitude;
            if (a < MIN_SQR_MAGNITUDE)
            {
                // The target sits on the scale pivot, so no scale can move it.
                return false;
            }

            float b = 2f * Vector3.Dot(offset, mountToShoulder);
            float c = mountToShoulder.sqrMagnitude - limit * limit;

            float discriminant = b * b - 4f * a * c;
            if (discriminant < 0f)
            {
                // The shoulder cannot get within the limit of the pivot, so no shrink helps.
                return false;
            }

            // When the pivot is already inside the limit (c < 0) the roots have opposite signs, so the larger root is
            // the only positive one; it also stays the first crossing when the pivot itself is out of reach.
            float root = Mathf.Sqrt(discriminant);
            float solved = (-b + root) / (2f * a);

            if (solved <= 0f || solved >= 1f)
            {
                // No shrink needed (>= 1) or no shrink helps (<= 0).
                return false;
            }

            fraction = solved;
            return true;
        }
    }
}
