using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using YARG.Core.Chart;
using YARG.Core.Logging;
using YARG.Venue.Instruments;
using AnimationEvent = YARG.Core.Chart.AnimationEvent;
using AnimationType = YARG.Core.Chart.AnimationEvent.AnimationType;

namespace YARG.Venue.Characters.Rigging
{
    /// <summary>
    /// Moves a drummer's hands between drums ahead of time, so they arrive as the note is hit. The positions come from
    /// the hit animations of the venue's own animator, which would only start moving just before the hit.
    /// </summary>
    public class DrumIKDriver : InstrumentIKDriverBase
    {
        // Hands stay at the last drum until this long before the next hit
        private const float LONGEST_TRAVEL_TIME = 0.5f;

        // Hands are over the next drum this long before the hit, so the end of the stroke comes straight down
        private const float SETTLE_TIME = 0.04f;
        private const float LARGEST_SETTLE_FRACTION = 0.15f;

        // How high hands rise on the way to another drum, as a fraction of the distance
        private const float TRAVEL_ARC_HEIGHT = 0.2f;

        // Flams and doubled notes are one stroke for the hand
        private const double SHORTEST_HIT_GAP = 0.02;

        // Where a drummer's elbow is, seen from the shoulder: low and behind it, a little out from the body. Only the
        // direction matters, as the arm bends to the side its hint is on.
        private const float ELBOW_HINT_OUTWARD = 0.7f;
        private const float ELBOW_HINT_DOWN = 1f;
        private const float ELBOW_HINT_BACK = 1.5f;

        private static readonly HashSet<AnimationType> _leftHandHits = new()
        {
            AnimationType.SnareLhHard, AnimationType.SnareLhSoft, AnimationType.HihatLeftHand,
            AnimationType.Crash1LhHard, AnimationType.Crash1LhSoft, AnimationType.Crash2LhHard,
            AnimationType.Crash2LhSoft, AnimationType.RideLh, AnimationType.Tom1LeftHand,
            AnimationType.Tom2LeftHand, AnimationType.FloorTomLeftHand,
        };

        private static readonly HashSet<AnimationType> _rightHandHits = new()
        {
            AnimationType.SnareRhHard, AnimationType.SnareRhSoft, AnimationType.HihatRightHand,
            AnimationType.Crash1RhHard, AnimationType.Crash1RhSoft, AnimationType.Crash2RhHard,
            AnimationType.Crash2RhSoft, AnimationType.RideRh, AnimationType.Tom1RightHand,
            AnimationType.Tom2RightHand, AnimationType.FloorTomRightHand,
        };

        private readonly struct Hit
        {
            public readonly double     Time;
            public readonly DrumStroke Stroke;

            public Hit(double time, DrumStroke stroke)
            {
                Time = time;
                Stroke = stroke;
            }
        }

        private class Hand
        {
            public TwoBoneIKConstraint Arm;
            public Transform           Shoulder;
            public Transform           OppositeShoulder;
            public bool                IsRightHand;
            public Transform           Target;
            public Transform           Guide;
            public Transform           ElbowHint;
            public Pose                RestPose;
            public Hit[]               Hits;
            public int                 NextHitIndex;
        }

        private readonly IReadOnlyList<AnimationEvent> _drumEvents;

        private Hand[] _hands = System.Array.Empty<Hand>();

        public DrumIKDriver(IReadOnlyList<AnimationEvent> drumEvents)
        {
            _drumEvents = drumEvents;
        }

        public override void Initialize(VenueCharacter character, CharacterRigController rig, InstrumentAnchors anchors)
        {
            base.Initialize(character, rig, anchors);

            var animator = character.GetComponent<Animator>();
            var rigBuilder = character.GetComponent<RigBuilder>();
            if (rigBuilder == null || !animator.isHuman)
            {
                YargLogger.LogDebug("Drummer has no hand IK, so its hands will not move ahead of the notes");
                return;
            }

            // Puts the hands in the rest pose that the animator's additive layers are added to
            animator.WriteDefaultValues();

            var leftHand = FindHand(animator, HumanBodyBones.LeftHand);
            var rightHand = FindHand(animator, HumanBodyBones.RightHand);
            if (leftHand == null || rightHand == null)
            {
                YargLogger.LogDebug("Drummer has no hand IK targets, so its hands will not move ahead of the notes");
                return;
            }

            leftHand.OppositeShoulder = rightHand.Shoulder;
            rightHand.OppositeShoulder = leftHand.Shoulder;
            rightHand.IsRightHand = true;

            RecordHits(animator, leftHand, rightHand);

            _hands = new[] { leftHand, rightHand }.Where(hand => hand.Hits.Length > 0).ToArray();
            AddHandConstraints(rigBuilder);
        }

        private static Hand FindHand(Animator animator, HumanBodyBones bone)
        {
            var handBone = animator.GetBoneTransform(bone);
            var arm = animator.GetComponentsInChildren<TwoBoneIKConstraint>()
                // A custom character can have constraints of its own, which come before those of its rig controller
                .LastOrDefault(constraint => constraint.data.tip == handBone);
            var target = arm == null ? null : arm.data.target;

            if (target == null || !target.IsChildOf(animator.transform))
            {
                return null;
            }

            // The animations move the outermost object, which can also hold the drumstick
            while (target.parent != animator.transform)
            {
                target = target.parent;
            }

            return new Hand
            {
                Arm = arm,
                Shoulder = arm.data.root,
                Target = target,
                RestPose = new Pose(target.localPosition, target.localRotation),
            };
        }

        /// <summary>
        /// Plays the hit animations on a stand-in that has nothing but the two hand targets.
        /// </summary>
        private void RecordHits(Animator animator, Hand leftHand, Hand rightHand)
        {
            var standIn = new GameObject("Drum Stroke Recorder");
            var standInLeftHand = AddStandInHand(standIn, leftHand);
            var standInRightHand = AddStandInHand(standIn, rightHand);

            var standInAnimator = standIn.AddComponent<Animator>();
            standInAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            standInAnimator.fireEvents = false;
            standInAnimator.runtimeAnimatorController = animator.runtimeAnimatorController;

            leftHand.Hits = GetHits(standInAnimator, standInLeftHand, _leftHandHits);
            rightHand.Hits = GetHits(standInAnimator, standInRightHand, _rightHandHits);

            standIn.SetActive(false);
            Object.Destroy(standIn);
        }

        private static Transform AddStandInHand(GameObject standIn, Hand hand)
        {
            var standInHand = new GameObject(hand.Target.name).transform;
            standInHand.SetParent(standIn.transform, false);
            standInHand.SetLocalPositionAndRotation(hand.RestPose.position, hand.RestPose.rotation);
            return standInHand;
        }

        private Hit[] GetHits(Animator animator, Transform hand, HashSet<AnimationType> handHits)
        {
            var strokes = new Dictionary<AnimationType, DrumStroke>();
            var hits = new List<Hit>();
            foreach (var drumEvent in _drumEvents)
            {
                if (!handHits.Contains(drumEvent.Type) ||
                    (hits.Count > 0 && drumEvent.Time - hits[^1].Time < SHORTEST_HIT_GAP))
                {
                    continue;
                }

                if (!strokes.TryGetValue(drumEvent.Type, out var stroke))
                {
                    stroke = Character.TryGetAnimatorState(drumEvent.Type, out int stateHash, out int layer)
                        ? DrumStroke.Record(animator, stateHash, layer, hand)
                        : null;
                    strokes.Add(drumEvent.Type, stroke);
                }

                if (stroke != null)
                {
                    hits.Add(new Hit(drumEvent.Time, stroke));
                }
            }

            return hits.ToArray();
        }

        private void AddHandConstraints(RigBuilder rigBuilder)
        {
            var rigObject = new GameObject("Drum Hand Rig");
            rigObject.transform.SetParent(rigBuilder.transform, false);
            var handRig = rigObject.AddComponent<Rig>();

            foreach (var hand in _hands)
            {
                // The animator resets everything below it on every frame, so the guide has to be outside of it
                hand.Guide = new GameObject($"{hand.Target.name} Guide").transform;
                hand.Guide.SetParent(rigBuilder.transform.parent, false);

                var constraintObject = new GameObject($"{hand.Target.name} Constraint");
                constraintObject.transform.SetParent(rigObject.transform, false);

                var constraint = constraintObject.AddComponent<MultiParentConstraint>();
                constraint.data = new MultiParentConstraintData
                {
                    constrainedObject = hand.Target,
                    sourceObjects = new WeightedTransformArray { new WeightedTransform(hand.Guide, 1f) },
                    constrainedPositionXAxis = true,
                    constrainedPositionYAxis = true,
                    constrainedPositionZAxis = true,
                    constrainedRotationXAxis = true,
                    constrainedRotationYAxis = true,
                    constrainedRotationZAxis = true,
                };

                AddElbowHint(hand, rigBuilder);
            }

            // The targets have to be in place before the venue's own rig moves the arms to them
            rigBuilder.Clear();
            rigBuilder.layers.Insert(0, new RigLayer(handRig));
            rigBuilder.Build();
        }

        // Without a hint the arm bends the way the animation does at that moment, which was made for the hand being
        // at another drum, and the venues' animations hold the elbows out to the sides.
        private static void AddElbowHint(Hand hand, RigBuilder rigBuilder)
        {
            hand.ElbowHint = new GameObject($"{hand.Target.name} Elbow Hint").transform;
            hand.ElbowHint.SetParent(rigBuilder.transform.parent, false);

            var armData = hand.Arm.data;
            armData.hint = hand.ElbowHint;
            armData.hintWeight = 1f;
            hand.Arm.data = armData;
        }

        public override void Reset()
        {
            foreach (var hand in _hands)
            {
                hand.NextHitIndex = 0;
            }
        }

        public override void Dispose()
        {
            foreach (var hand in _hands)
            {
                if (hand.Guide != null)
                {
                    Object.Destroy(hand.Guide.gameObject);
                }

                if (hand.ElbowHint != null)
                {
                    Object.Destroy(hand.ElbowHint.gameObject);
                }
            }
        }

        public override void Tick(float deltaTime, double songTime)
        {
            foreach (var hand in _hands)
            {
                while (hand.NextHitIndex < hand.Hits.Length && hand.Hits[hand.NextHitIndex].Time <= songTime)
                {
                    hand.NextHitIndex++;
                }

                var pose = GetHandPose(hand, songTime);
                var character = Character.transform;
                hand.Guide.SetPositionAndRotation(
                    character.TransformPoint(pose.position),
                    character.rotation * pose.rotation);
                hand.ElbowHint.position = GetElbowHintPosition(hand, character);
            }
        }

        private static Vector3 GetElbowHintPosition(Hand hand, Transform character)
        {
            var up = character.up;
            var shoulderPosition = hand.Shoulder.position;
            var outward = Vector3.ProjectOnPlane(shoulderPosition - hand.OppositeShoulder.position, up).normalized;
            var forward = Vector3.Cross(outward, up) * (hand.IsRightHand ? 1f : -1f);

            return shoulderPosition + outward * ELBOW_HINT_OUTWARD - up * ELBOW_HINT_DOWN -
                forward * ELBOW_HINT_BACK;
        }

        private static Pose GetHandPose(Hand hand, double songTime)
        {
            var pose = hand.RestPose;
            float timeBetweenHits = float.MaxValue;

            bool hasPreviousHit = hand.NextHitIndex > 0;
            bool hasNextHit = hand.NextHitIndex < hand.Hits.Length;

            if (hasPreviousHit)
            {
                var previousHit = hand.Hits[hand.NextHitIndex - 1];
                float timeSinceHit = (float) (songTime - previousHit.Time);
                pose = previousHit.Stroke.Evaluate(previousHit.Stroke.ImpactTime + timeSinceHit);

                if (hasNextHit)
                {
                    timeBetweenHits = (float) (hand.Hits[hand.NextHitIndex].Time - previousHit.Time);
                }
            }

            return hasNextHit
                ? MoveTowardsHit(pose, hand.Hits[hand.NextHitIndex], songTime, timeBetweenHits)
                : pose;
        }

        private static Pose MoveTowardsHit(Pose from, Hit hit, double songTime, float timeBetweenHits)
        {
            float timeToHit = (float) (hit.Time - songTime);
            float travelTime = Mathf.Min(timeBetweenHits, LONGEST_TRAVEL_TIME);
            float settleTime = Mathf.Min(SETTLE_TIME, travelTime * LARGEST_SETTLE_FRACTION);

            float progress = Mathf.SmoothStep(0f, 1f, (travelTime - timeToHit) / (travelTime - settleTime));
            if (progress <= 0f)
            {
                return from;
            }

            var to = hit.Stroke.Evaluate(hit.Stroke.ImpactTime - timeToHit);

            float arcHeight = Vector3.Distance(from.position, to.position) * TRAVEL_ARC_HEIGHT;
            var arc = Vector3.up * (arcHeight * 4f * progress * (1f - progress));

            return new Pose(
                Vector3.Lerp(from.position, to.position, progress) + arc,
                Quaternion.Slerp(from.rotation, to.rotation, progress));
        }
    }
}
