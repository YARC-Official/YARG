using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using YARG.Core.Chart;
using YARG.Core.Chart.Events;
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

        // When a hand reaches across the body, its elbow swings out until the middle of the forearm is this far from the
        // middle of the torso, as a fraction of the distance between the shoulder joints
        private const float TORSO_CLEARANCE_FRACTION = 0.6f;
        private const float ELBOW_SWING_OUT_SMOOTH_TIME = 0.015f;
        private const float ELBOW_SWING_BACK_SMOOTH_TIME = 0.1f;
        private const int ELBOW_SWING_STEPS = 8;

        // How far inside its own shoulder a hand counts as reaching across, as a fraction of the same distance
        private const float REACH_ACROSS_FRACTION = 0.3f;

        // How far a wrist can bend, in degrees
        private const float LARGEST_STROKE_WRIST_ANGLE = 25f;
        private const float LARGEST_RESTING_WRIST_ANGLE = 15f;

        // Seconds from a hit at which the hand stops counting as striking, and at which it counts as resting
        private const float STROKE_WRIST_TIME = 0.12f;
        private const float RESTING_WRIST_TIME = 0.45f;

        // A raised stick bends the wrist more than is comfortable at rest. This far towards resting, all of that is gone.
        private const float STRAIGHT_WRIST_RESTING_FRACTION = 0.25f;

        // With a stick raised beside the body, straightening the wrist would fold the arm until its elbow has nowhere to
        // go. It stops between these distances from shoulder to wrist, as fractions of the length of the arm.
        private const float SHORTEST_STRAIGHT_WRIST_REACH = 0.4f;
        private const float SHORTEST_COMFORTABLE_REACH = 0.55f;

        // The tip of YARG's drumsticks, seen from the wrist in the canonical hand space of HandCalibration. The venues'
        // sticks are held the same way. X is towards the thumb, which is the other way for the right hand.
        private static readonly Vector3 _stickTipInHand = new(0.32f, -0.01f, 0.26f);

        // A wrist that bends too far is straightened by turning the hand around the stick's tip, which stays on the drum
        // while the forearm drops. At rest the point is this far from the tip to the wrist, so the hand drops less.
        private const float RESTING_PIVOT_FRACTION = 0.5f;

        // From the middle of the thigh to the knuckles of a hand that just clears it, in metres
        private const float THIGH_CLEARANCE = 0.14f;

        // The venues' animations lift the stick with the whole arm. Drummers mostly turn the wrist, so this much of the
        // hand's movement is kept, and the arm only adds what is left when the wrist has turned as far as it can.
        private const float STROKE_ARM_FRACTION = 0.2f;
        private const float LARGEST_STROKE_WRIST_TURN = 50f;

        // A hand that is pulled back towards the shoulder before a hit looks like it throws a punch. This much of that
        // movement is kept, and the rest raises the hand instead, so that the stroke comes down on the drum.
        private const float STROKE_PULL_FRACTION = 0.2f;

        // Further back than this, the stick would end up behind the shoulder
        private const float LARGEST_SWING_TURN = 75f;

        // How far the stick swings in the intense sections of a song, compared to the venue's animation
        private const float INTENSE_SWING_SIZE = 1.25f;
        private const float INTENSE_WIDE_SWING_SIZE = 1.7f;

        // Keeps a movement that is almost all lengthwise from turning the wrist in a random direction
        private const float LARGEST_LENGTHWISE_GAIN = 2f;

        // Moving the wrist also turns the forearm, so the bend is taken out in steps, small enough not to overshoot
        private const int WRIST_STEPS = 24;
        private const float WRIST_STEP_FRACTION = 0.15f;

        // Drummers look at a drum this long before they hit it
        private const float LOOK_AHEAD_TIME = 0.4f;
        private const float LOOK_SMOOTH_TIME = 0.2f;

        // Without a hit for this long, the head goes back to what the venue's animation does
        private const float LONGEST_LOOK_TIME = 2f;

        // The eyes do the rest of looking down
        private const float HEAD_PITCH_FRACTION = 0.6f;
        private const float LARGEST_HEAD_YAW = 50f;

        // The head keeps some of the movement of the animation
        private const float HEAD_LOOK_WEIGHT = 0.85f;
        private const float NECK_LOOK_WEIGHT = 0.4f;

        // The torso turns along with the head. The hips stay as they are, as they are on the throne.
        private const float TORSO_TWIST_FRACTION = 0.4f;

        // As a fraction of the arm's length. The torso leans forward for a hand that has to go further than this.
        private const float LARGEST_REACH_WITHOUT_LEAN = 0.97f;
        private const float LARGEST_LEAN = 15f;
        private const float LEAN_SMOOTH_TIME = 0.08f;

        // The collarbone follows an elbow that is behind the shoulders, so that a sleeve does not fold at the shoulder
        private const float COLLARBONE_TURN_FRACTION = 0.5f;
        private const float COLLARBONE_SMOOTH_TIME = 0.06f;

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

        private static readonly HashSet<AnimationType> _wideSwingHits = new()
        {
            AnimationType.Tom1LeftHand, AnimationType.Tom1RightHand, AnimationType.Tom2LeftHand,
            AnimationType.Tom2RightHand, AnimationType.FloorTomLeftHand, AnimationType.FloorTomRightHand,
            AnimationType.Crash1LhHard, AnimationType.Crash1LhSoft, AnimationType.Crash1RhHard,
            AnimationType.Crash1RhSoft, AnimationType.Crash2LhHard, AnimationType.Crash2LhSoft,
            AnimationType.Crash2RhHard, AnimationType.Crash2RhSoft, AnimationType.RideLh, AnimationType.RideRh,
        };

        private readonly struct Hit
        {
            public readonly double     Time;
            public readonly DrumStroke Stroke;
            public readonly float      SwingSize;

            public Hit(double time, DrumStroke stroke, float swingSize)
            {
                Time = time;
                Stroke = stroke;
                SwingSize = swingSize;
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
            public float               ElbowSwing;
            public float               ElbowSwingVelocity;
            public TorsoBone           Collarbone;
            public float               CollarboneTurn;
            public float               CollarboneTurnVelocity;
            public Pose                RestPose;
            public Pose                WristInTarget;
            public HandCalibration     Calibration;
            public Hit[]               Hits;
            public int                 NextHitIndex;
        }

        private class LookBone
        {
            public Transform  Guide;
            public Transform  AnimatedRotation;
            public Quaternion RotationFacingForward;
        }

        private class TorsoBone
        {
            public Transform  Guide;
            public Quaternion UntwistedRotation;
            public Vector3    UpAxis;
            public Vector3    RightAxis;
        }

        private readonly IReadOnlyList<AnimationEvent> _drumEvents;
        private readonly DrumSwingIntensity            _swingIntensity;

        private Hand[] _hands = System.Array.Empty<Hand>();

        private Transform  _head;
        private LookBone[] _lookBones = System.Array.Empty<LookBone>();
        private Vector2    _lookAngles;
        private Vector2    _lookAnglesVelocity;
        private float      _lookWeight;
        private float      _lookWeightVelocity;

        private TorsoBone[] _torsoBones = System.Array.Empty<TorsoBone>();
        private float       _lean;
        private float       _leanVelocity;

        private (Transform Hip, Transform Knee)[] _thighs = System.Array.Empty<(Transform, Transform)>();

        public DrumIKDriver(IReadOnlyList<AnimationEvent> drumEvents, IReadOnlyList<CharacterState> characterStates)
        {
            _drumEvents = drumEvents;
            _swingIntensity = new DrumSwingIntensity(characterStates);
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

            if (leftHand.Target == rightHand.Target)
            {
                YargLogger.LogWarning($"The hand IK targets of drummer '{character.name}' are both inside " +
                    $"'{leftHand.Target.name}', so its hands only play the venue's own animations. They need to be " +
                    "in separate objects directly under the drummer's Animator");
                return;
            }

            leftHand.OppositeShoulder = rightHand.Shoulder;
            rightHand.OppositeShoulder = leftHand.Shoulder;
            rightHand.IsRightHand = true;

            _thighs = new[]
            {
                (animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg),
                    animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg)),
                (animator.GetBoneTransform(HumanBodyBones.RightUpperLeg),
                    animator.GetBoneTransform(HumanBodyBones.RightLowerLeg)),
            };

            RecordHits(animator, leftHand, rightHand);

            _hands = new[] { leftHand, rightHand }.Where(hand => hand.Hits.Length > 0).ToArray();
            if (_hands.Length > 0)
            {
                AddConstraints(rigBuilder, animator);
            }
        }

        /// <summary>
        /// Each hand is moved by the outermost object that its IK target is in, so one object cannot hold both.
        /// </summary>
        public static bool HasSharedHandTarget(Animator animator)
        {
            if (animator == null || !animator.isHuman)
            {
                return false;
            }

            var leftArm = FindArm(animator, HumanBodyBones.LeftHand);
            var rightArm = FindArm(animator, HumanBodyBones.RightHand);
            return leftArm != null && rightArm != null &&
                GetOutermostObject(animator, leftArm.data.target) == GetOutermostObject(animator, rightArm.data.target);
        }

        private static TwoBoneIKConstraint FindArm(Animator animator, HumanBodyBones bone)
        {
            var handBone = animator.GetBoneTransform(bone);
            var arm = animator.GetComponentsInChildren<TwoBoneIKConstraint>()
                // A custom character can have constraints of its own, which come before those of its rig controller
                .LastOrDefault(constraint => handBone != null && constraint.data.tip == handBone);
            var target = arm == null ? null : arm.data.target;
            return target != null && target != animator.transform && target.IsChildOf(animator.transform) ? arm : null;
        }

        /// <summary>
        /// The object directly below the animator that holds a limb's IK target, and can also hold the drumstick.
        /// </summary>
        public static Transform GetOutermostObject(Animator animator, Transform limbTarget)
        {
            var outermostObject = limbTarget;
            while (outermostObject.parent != animator.transform)
            {
                outermostObject = outermostObject.parent;
            }

            return outermostObject;
        }

        private static Hand FindHand(Animator animator, HumanBodyBones bone)
        {
            var arm = FindArm(animator, bone);
            if (arm == null)
            {
                return null;
            }

            var wristTarget = arm.data.target;
            var target = GetOutermostObject(animator, wristTarget);

            return new Hand
            {
                Arm = arm,
                Shoulder = arm.data.root,
                Target = target,
                RestPose = new Pose(target.localPosition, target.localRotation),
                WristInTarget = new Pose(
                    Quaternion.Inverse(target.rotation) * (wristTarget.position - target.position),
                    Quaternion.Inverse(target.rotation) * wristTarget.rotation),
                Calibration = HandAxisCalibration.Capture(animator, bone == HumanBodyBones.LeftHand),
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
                    hits.Add(new Hit(drumEvent.Time, stroke, GetSwingSize(drumEvent)));
                }
            }

            return hits.ToArray();
        }

        private float GetSwingSize(AnimationEvent drumEvent) =>
            _swingIntensity.GetSwingSize(drumEvent.Time,
                _wideSwingHits.Contains(drumEvent.Type) ? INTENSE_WIDE_SWING_SIZE : INTENSE_SWING_SIZE);

        // The animator of some venues resets the weights and other properties of constraints on every frame, so only the
        // transforms that the constraints follow can change during a song
        private void AddConstraints(RigBuilder rigBuilder, Animator animator)
        {
            var rigObject = new GameObject("Drum Rig");
            rigObject.transform.SetParent(rigBuilder.transform, false);
            var drumRig = rigObject.AddComponent<Rig>();

            AddHandConstraints(rigBuilder, rigObject.transform);
            AddTorsoConstraints(rigBuilder, rigObject.transform, animator);
            AddCollarboneConstraints(rigBuilder, rigObject.transform, animator);
            AddLookConstraints(rigBuilder, rigObject.transform, animator);

            // The targets have to be in place before the venue's own rig moves the arms to them
            rigBuilder.Clear();
            rigBuilder.layers.Insert(0, new RigLayer(drumRig));
            rigBuilder.Build();
        }

        private void AddHandConstraints(RigBuilder rigBuilder, Transform rig)
        {
            foreach (var hand in _hands)
            {
                // The animator resets everything below it on every frame, so the guide has to be outside of it
                hand.Guide = new GameObject($"{hand.Target.name} Guide").transform;
                hand.Guide.SetParent(rigBuilder.transform.parent, false);

                var constraint = AddConstraint<MultiParentConstraint>(rig, hand.Target);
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
        }

        private void AddTorsoConstraints(RigBuilder rigBuilder, Transform rig, Animator animator)
        {
            _torsoBones = new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest }
                .Select(animator.GetBoneTransform)
                .Where(bone => bone != null)
                .Select(bone => AddTorsoConstraint(rigBuilder, rig, animator, bone))
                .ToArray();
        }

        private void AddCollarboneConstraints(RigBuilder rigBuilder, Transform rig, Animator animator)
        {
            foreach (var hand in _hands)
            {
                var collarbone = animator.GetBoneTransform(
                    hand.IsRightHand ? HumanBodyBones.RightShoulder : HumanBodyBones.LeftShoulder);
                if (collarbone != null)
                {
                    hand.Collarbone = AddTorsoConstraint(rigBuilder, rig, animator, collarbone);
                }
            }
        }

        private static TorsoBone AddTorsoConstraint(RigBuilder rigBuilder, Transform rig, Animator animator,
            Transform bone)
        {
            // The constraint turns the bone by as much as its guide turns from here, around the same axes
            var guide = AddGuide(rigBuilder, bone);
            var constraint = AddConstraint<OverrideTransform>(rig, bone);
            constraint.data = new OverrideTransformData
            {
                constrainedObject = bone,
                sourceObject = guide,
                space = OverrideTransformData.Space.Pivot,
                rotationWeight = 1f,
            };

            return new TorsoBone
            {
                Guide = guide,
                UntwistedRotation = guide.localRotation,
                UpAxis = Quaternion.Inverse(GetTPoseRotation(animator, bone)) * Vector3.up,
                RightAxis = Quaternion.Inverse(GetTPoseRotation(animator, bone)) * Vector3.right,
            };
        }

        private void AddLookConstraints(RigBuilder rigBuilder, Transform rig, Animator animator)
        {
            _head = animator.GetBoneTransform(HumanBodyBones.Head);

            // The neck comes first, as it moves the head
            _lookBones = new[] { (Bone: HumanBodyBones.Neck, Weight: NECK_LOOK_WEIGHT),
                    (Bone: HumanBodyBones.Head, Weight: HEAD_LOOK_WEIGHT) }
                .Select(look => (Transform: animator.GetBoneTransform(look.Bone), look.Weight))
                .Where(look => look.Transform != null)
                .Select(look => AddLookConstraint(rigBuilder, rig, animator, look.Transform, look.Weight))
                .ToArray();
        }

        private static LookBone AddLookConstraint(RigBuilder rigBuilder, Transform rig, Animator animator,
            Transform bone, float weight)
        {
            var animatedRotation = new GameObject($"{bone.name} Animated Rotation").transform;
            animatedRotation.SetParent(rig, false);
            animatedRotation.rotation = bone.rotation;
            AddRotationConstraint(rig, animatedRotation, bone, 1f);

            var guide = AddGuide(rigBuilder, bone);
            AddRotationConstraint(rig, bone, guide, weight);

            return new LookBone
            {
                Guide = guide,
                AnimatedRotation = animatedRotation,
                RotationFacingForward = GetTPoseRotation(animator, bone),
            };
        }

        private static Transform AddGuide(RigBuilder rigBuilder, Transform bone)
        {
            var guide = new GameObject($"{bone.name} Guide").transform;
            guide.SetParent(rigBuilder.transform.parent, false);
            guide.rotation = bone.rotation;
            return guide;
        }

        private static void AddRotationConstraint(Transform rig, Transform constrainedObject, Transform source,
            float weight)
        {
            var constraint = AddConstraint<MultiRotationConstraint>(rig, constrainedObject);
            constraint.weight = weight;
            constraint.data = new MultiRotationConstraintData
            {
                constrainedObject = constrainedObject,
                sourceObjects = new WeightedTransformArray { new WeightedTransform(source, 1f) },
                constrainedXAxis = true,
                constrainedYAxis = true,
                constrainedZAxis = true,
            };
        }

        private static T AddConstraint<T>(Transform rig, Transform constrainedObject) where T : Component
        {
            var constraintObject = new GameObject($"{constrainedObject.name} Constraint");
            constraintObject.transform.SetParent(rig, false);
            return constraintObject.AddComponent<T>();
        }

        /// <summary>
        /// The rotation of a bone in the T-pose of the avatar, relative to the character. The face points forward in it,
        /// whichever way the axes of the bone are.
        /// </summary>
        private static Quaternion GetTPoseRotation(Animator animator, Transform bone)
        {
            var skeleton = animator.avatar.humanDescription.skeleton;
            var rotation = Quaternion.identity;
            for (var current = bone; current != animator.transform; current = current.parent)
            {
                int index = System.Array.FindIndex(skeleton, skeletonBone => skeletonBone.name == current.name);
                rotation = (index < 0 ? current.localRotation : skeleton[index].rotation) * rotation;
            }

            return rotation;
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

            foreach (var guide in _torsoBones.Select(bone => bone.Guide).Concat(_lookBones.Select(bone => bone.Guide)))
            {
                if (guide != null)
                {
                    Object.Destroy(guide.gameObject);
                }
            }
        }

        public override void Tick(float deltaTime, double songTime)
        {
            foreach (var hand in _hands)
            {
                FindNextHit(hand, songTime);

                var pose = GetHandPose(hand, songTime);
                float restingFraction = GetRestingFraction(hand, songTime);
                if (restingFraction > 0f)
                {
                    pose = RelaxHand(hand, pose, restingFraction);
                }

                hand.Guide.SetPositionAndRotation(pose.position, pose.rotation);

                var wristPosition = GetWristPosition(hand, pose);
                MoveElbow(hand, wristPosition, deltaTime);
                MoveCollarbone(hand, wristPosition, deltaTime);
            }

            if (_hands.Length == 0)
            {
                return;
            }

            // No time passes while the game is paused
            if (deltaTime > 0f)
            {
                MoveLook(deltaTime, songTime);
                MoveLean(deltaTime, songTime);
            }

            TurnTorso();
            TurnHead();
        }

        private Pose RelaxHand(Hand hand, Pose pose, float restingFraction)
        {
            var comfortablePose = GetComfortablePose(hand, pose, restingFraction);
            float reach = Vector3.Distance(hand.Shoulder.position, GetWristPosition(hand, comfortablePose)) /
                (GetUpperArmLength(hand) + GetForearmLength(hand));
            return LerpPose(pose, comfortablePose,
                Mathf.Clamp01(restingFraction / STRAIGHT_WRIST_RESTING_FRACTION) *
                Mathf.InverseLerp(SHORTEST_STRAIGHT_WRIST_REACH, SHORTEST_COMFORTABLE_REACH, reach));
        }

        private void MoveElbow(Hand hand, Vector3 wristPosition, float deltaTime)
        {
            if (deltaTime > 0f)
            {
                float elbowSwing = GetElbowSwingAroundTorso(hand, wristPosition) *
                    GetReachAcrossFraction(hand, wristPosition);
                float smoothTime = elbowSwing > hand.ElbowSwing
                    ? ELBOW_SWING_OUT_SMOOTH_TIME
                    : ELBOW_SWING_BACK_SMOOTH_TIME;
                hand.ElbowSwing = Mathf.SmoothDamp(hand.ElbowSwing, elbowSwing, ref hand.ElbowSwingVelocity,
                    smoothTime, Mathf.Infinity, deltaTime);
            }

            hand.ElbowHint.position = hand.Shoulder.position +
                GetElbowDirection(hand, wristPosition, hand.ElbowSwing);
        }

        private void MoveCollarbone(Hand hand, Vector3 wristPosition, float deltaTime)
        {
            if (hand.Collarbone == null || deltaTime <= 0f)
            {
                return;
            }

            var elbowPosition = GetElbowPosition(hand, wristPosition,
                GetElbowDirection(hand, wristPosition, hand.ElbowSwing));
            var up = Character.transform.up;
            var outward = Vector3.ProjectOnPlane(hand.Shoulder.position - hand.OppositeShoulder.position, up)
                .normalized;
            var back = Vector3.Cross(up, outward) * (hand.IsRightHand ? 1f : -1f);
            float angleBack = Mathf.Asin(Mathf.Clamp(
                Vector3.Dot((elbowPosition - hand.Shoulder.position).normalized, back), -1f, 1f)) * Mathf.Rad2Deg;

            hand.CollarboneTurn = Mathf.SmoothDamp(hand.CollarboneTurn,
                Mathf.Max(0f, angleBack) * COLLARBONE_TURN_FRACTION, ref hand.CollarboneTurnVelocity,
                COLLARBONE_SMOOTH_TIME, Mathf.Infinity, deltaTime);
            hand.Collarbone.Guide.localRotation = hand.Collarbone.UntwistedRotation *
                Quaternion.AngleAxis(hand.IsRightHand ? hand.CollarboneTurn : -hand.CollarboneTurn,
                    hand.Collarbone.UpAxis);
        }

        private void MoveLook(float deltaTime, double songTime)
        {
            // The middle of the two directions, not of the two drums, which can be right below the head
            var lookAngles = Vector2.zero;
            bool isPlaying = false;
            foreach (var hand in _hands)
            {
                lookAngles += GetLookAngles(GetDrumPosition(hand, songTime)) / _hands.Length;
                isPlaying |= GetTimeFromHit(hand, songTime) < LONGEST_LOOK_TIME;
            }

            _lookAngles = Vector2.SmoothDamp(_lookAngles, lookAngles, ref _lookAnglesVelocity,
                LOOK_SMOOTH_TIME, Mathf.Infinity, deltaTime);
            _lookWeight = Mathf.SmoothDamp(_lookWeight, isPlaying ? 1f : 0f, ref _lookWeightVelocity,
                LOOK_SMOOTH_TIME, Mathf.Infinity, deltaTime);
        }

        private void MoveLean(float deltaTime, double songTime)
        {
            float missingReach = float.MinValue;
            foreach (var hand in _hands)
            {
                missingReach = Mathf.Max(missingReach,
                    GetMissingReach(hand, new Pose(hand.Guide.position, hand.Guide.rotation)));
                if (IsNextHitSoon(hand, songTime))
                {
                    var stroke = hand.Hits[hand.NextHitIndex].Stroke;
                    missingReach = Mathf.Max(missingReach,
                        GetMissingReach(hand, ToWorld(stroke.Evaluate(stroke.ImpactTime))));
                }
            }

            // The shoulders are where the current lean has them, so this is how much further they have to go
            float shoulderHeight = Vector3.Distance(_thighs[0].Hip.position, _hands[0].Shoulder.position);
            float lean = Mathf.Clamp(_lean + missingReach / shoulderHeight * Mathf.Rad2Deg, 0f, LARGEST_LEAN);
            _lean = Mathf.SmoothDamp(_lean, lean, ref _leanVelocity, LEAN_SMOOTH_TIME, Mathf.Infinity, deltaTime);
        }

        private static float GetMissingReach(Hand hand, Pose pose) =>
            Vector3.Distance(hand.Shoulder.position, GetWristPosition(hand, pose)) -
            LARGEST_REACH_WITHOUT_LEAN * (GetUpperArmLength(hand) + GetForearmLength(hand));

        private void TurnTorso()
        {
            float twist = _lookAngles.y * _lookWeight * TORSO_TWIST_FRACTION / _torsoBones.Length;
            foreach (var torsoBone in _torsoBones)
            {
                torsoBone.Guide.localRotation = torsoBone.UntwistedRotation *
                    Quaternion.AngleAxis(twist, torsoBone.UpAxis) *
                    Quaternion.AngleAxis(_lean / _torsoBones.Length, torsoBone.RightAxis);
            }
        }

        private void TurnHead()
        {
            var lookRotation = Character.transform.rotation * Quaternion.Euler(_lookAngles);
            foreach (var lookBone in _lookBones)
            {
                lookBone.Guide.rotation = Quaternion.Slerp(lookBone.AnimatedRotation.rotation,
                    lookRotation * lookBone.RotationFacingForward, _lookWeight);
            }
        }

        /// <summary>
        /// Where the stick hits the drum that the hand is at, or is about to move to.
        /// </summary>
        private Vector3 GetDrumPosition(Hand hand, double songTime)
        {
            int hitIndex = IsNextHitSoon(hand, songTime) ? hand.NextHitIndex : hand.NextHitIndex - 1;
            if (hitIndex < 0)
            {
                return GetStickTipPosition(hand, ToWorld(hand.RestPose));
            }

            var stroke = hand.Hits[hitIndex].Stroke;
            return GetStickTipPosition(hand, ToWorld(stroke.Evaluate(stroke.ImpactTime)));
        }

        private static bool IsNextHitSoon(Hand hand, double songTime) =>
            hand.NextHitIndex < hand.Hits.Length &&
            hand.Hits[hand.NextHitIndex].Time - songTime < LOOK_AHEAD_TIME;

        // Pitch and yaw, as in Quaternion.Euler
        private Vector2 GetLookAngles(Vector3 lookTarget)
        {
            var direction = Quaternion.Inverse(Character.transform.rotation) * (lookTarget - _head.position);
            float distanceAlongFloor = new Vector2(direction.x, direction.z).magnitude;
            float pitch = Mathf.Atan2(-direction.y, distanceAlongFloor) * Mathf.Rad2Deg;
            float yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
            return new Vector2(
                pitch * HEAD_PITCH_FRACTION,
                Mathf.Clamp(yaw, -LARGEST_HEAD_YAW, LARGEST_HEAD_YAW));
        }

        // Goes both ways, as the song rewinds when it is resumed after a pause, which does not reset the venue
        private static void FindNextHit(Hand hand, double songTime)
        {
            while (hand.NextHitIndex > 0 && hand.Hits[hand.NextHitIndex - 1].Time > songTime)
            {
                hand.NextHitIndex--;
            }

            while (hand.NextHitIndex < hand.Hits.Length && hand.Hits[hand.NextHitIndex].Time <= songTime)
            {
                hand.NextHitIndex++;
            }
        }

        /// <param name="elbowSwing">0 for an elbow that hangs low behind the shoulder, 1 for one that is held out in
        /// front, away from the torso</param>
        private Vector3 GetElbowDirection(Hand hand, Vector3 wristPosition, float elbowSwing)
        {
            var up = Character.transform.up;
            var shoulderPosition = hand.Shoulder.position;
            var outward = Vector3.ProjectOnPlane(shoulderPosition - hand.OppositeShoulder.position, up).normalized;
            var forward = Vector3.Cross(outward, up) * (hand.IsRightHand ? 1f : -1f);

            var hanging = outward * ELBOW_HINT_OUTWARD - up * ELBOW_HINT_DOWN - forward * ELBOW_HINT_BACK;
            var shoulderToWrist = wristPosition - shoulderPosition;
            return Vector3.Slerp(
                Vector3.ProjectOnPlane(hanging, shoulderToWrist).normalized,
                Vector3.ProjectOnPlane(outward + forward, shoulderToWrist).normalized, elbowSwing);
        }

        /// <summary>
        /// The smallest swing of the elbow that keeps the forearm out of the torso.
        /// </summary>
        private float GetElbowSwingAroundTorso(Hand hand, Vector3 wristPosition)
        {
            float clearance = TORSO_CLEARANCE_FRACTION *
                Vector3.Distance(hand.Shoulder.position, hand.OppositeShoulder.position);

            float previousDistance = 0f;
            for (int step = 0; step <= ELBOW_SWING_STEPS; step++)
            {
                var elbowDirection = GetElbowDirection(hand, wristPosition, (float) step / ELBOW_SWING_STEPS);
                var elbowPosition = GetElbowPosition(hand, wristPosition, elbowDirection);
                float distance = Mathf.Min(GetDistanceFromTorso(hand, elbowPosition),
                    GetDistanceFromTorso(hand, Vector3.Lerp(elbowPosition, wristPosition, 0.5f)));
                if (distance >= clearance)
                {
                    return step == 0
                        ? 0f
                        : (step - 1 + Mathf.InverseLerp(previousDistance, distance, clearance)) / ELBOW_SWING_STEPS;
                }

                previousDistance = distance;
            }

            return 1f;
        }

        private static float GetReachAcrossFraction(Hand hand, Vector3 wristPosition)
        {
            var acrossBody = hand.OppositeShoulder.position - hand.Shoulder.position;
            float distanceAcross = Vector3.Dot(wristPosition - hand.Shoulder.position, acrossBody) /
                acrossBody.sqrMagnitude;
            return Mathf.Clamp01(distanceAcross / REACH_ACROSS_FRACTION);
        }

        private float GetDistanceFromTorso(Hand hand, Vector3 position)
        {
            var hips = Vector3.Lerp(_thighs[0].Hip.position, _thighs[1].Hip.position, 0.5f);
            var shoulders = Vector3.Lerp(hand.Shoulder.position, hand.OppositeShoulder.position, 0.5f);
            var torso = shoulders - hips;
            float alongTorso = Mathf.Clamp01(Vector3.Dot(position - hips, torso) / torso.sqrMagnitude);
            return Vector3.Distance(position, hips + torso * alongTorso);
        }

        /// <summary>
        /// 0 while the hand strikes a drum, up to 1 when it has no hit close by.
        /// </summary>
        private static float GetRestingFraction(Hand hand, double songTime) =>
            Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(STROKE_WRIST_TIME, RESTING_WRIST_TIME, (float) GetTimeFromHit(hand, songTime)));

        private static double GetTimeFromHit(Hand hand, double songTime)
        {
            double timeFromHit = double.MaxValue;
            if (hand.NextHitIndex > 0)
            {
                timeFromHit = songTime - hand.Hits[hand.NextHitIndex - 1].Time;
            }

            if (hand.NextHitIndex < hand.Hits.Length)
            {
                timeFromHit = System.Math.Min(timeFromHit, hand.Hits[hand.NextHitIndex].Time - songTime);
            }

            return timeFromHit;
        }

        private Pose GetComfortablePose(Hand hand, Pose targetPose, float restingFraction) =>
            HasHandDirection(hand)
                ? KeepAboveThighs(hand, LimitWristBend(hand, targetPose, restingFraction))
                : targetPose;

        private Pose LimitWristBend(Hand hand, Pose targetPose, float restingFraction)
        {
            float largestAngle =
                Mathf.Lerp(LARGEST_STROKE_WRIST_ANGLE, LARGEST_RESTING_WRIST_ANGLE, restingFraction);
            for (int i = 0; i < WRIST_STEPS; i++)
            {
                var wristPosition = GetWristPosition(hand, targetPose);
                var palmDirection = GetHandRotation(hand, targetPose) * Vector3.forward;
                var forearmDirection = wristPosition - GetElbowPosition(hand, wristPosition,
                    GetElbowDirection(hand, wristPosition, hand.ElbowSwing));

                float excessAngle = Vector3.Angle(palmDirection, forearmDirection) - largestAngle;
                if (excessAngle <= 0f)
                {
                    break;
                }

                var pivot = Vector3.Lerp(GetStickTipPosition(hand, targetPose), wristPosition,
                    restingFraction * RESTING_PIVOT_FRACTION);
                var turn = Quaternion.AngleAxis(excessAngle * WRIST_STEP_FRACTION,
                    Vector3.Cross(palmDirection, forearmDirection));
                targetPose = TurnAround(pivot, turn, targetPose);
            }

            return targetPose;
        }

        // Without a palm length the hand has no finger bones to tell its direction by
        private static bool HasHandDirection(Hand hand) =>
            hand.Calibration.IsValid && hand.Calibration.PalmLength > 0f;

        /// <summary>
        /// Straightening the wrist lowers the hand, which can put it inside a leg. This raises it again around the tip of
        /// the stick.
        /// </summary>
        private Pose KeepAboveThighs(Hand hand, Pose targetPose)
        {
            var up = Character.transform.up;
            foreach (var (hip, knee) in _thighs)
            {
                var knuckles = GetWristPosition(hand, targetPose) +
                    GetHandRotation(hand, targetPose) * Vector3.forward * hand.Calibration.PalmLength;

                var thigh = knee.position - hip.position;
                float alongThigh = Mathf.Clamp01(Vector3.Dot(knuckles - hip.position, thigh) / thigh.sqrMagnitude);
                var fromThigh = knuckles - (hip.position + thigh * alongThigh);

                float height = Vector3.Dot(fromThigh, up);
                float sidewaysDistanceSquared = fromThigh.sqrMagnitude - height * height;
                float clearHeight =
                    Mathf.Sqrt(Mathf.Max(0f, THIGH_CLEARANCE * THIGH_CLEARANCE - sidewaysDistanceSquared));
                if (sidewaysDistanceSquared >= THIGH_CLEARANCE * THIGH_CLEARANCE || height >= clearHeight)
                {
                    continue;
                }

                var stickTip = GetStickTipPosition(hand, targetPose);
                var turn = Quaternion.FromToRotation(
                    knuckles - stickTip, knuckles + up * (clearHeight - height) - stickTip);
                targetPose = TurnAround(stickTip, turn, targetPose);
            }

            return targetPose;
        }

        private static Pose TurnAround(Vector3 pivot, Quaternion turn, Pose pose) =>
            new(pivot + turn * (pose.position - pivot), turn * pose.rotation);

        private static Vector3 GetWristPosition(Hand hand, Pose targetPose) =>
            targetPose.position + targetPose.rotation * hand.WristInTarget.position;

        private static Quaternion GetHandRotation(Hand hand, Pose targetPose) =>
            hand.Calibration.ToCanonicalRotation(targetPose.rotation * hand.WristInTarget.rotation);

        private static Vector3 GetStickTipPosition(Hand hand, Pose targetPose)
        {
            var stickTip = _stickTipInHand;
            stickTip.x *= hand.IsRightHand ? -1f : 1f;
            return targetPose.position + GetHandRotation(hand, targetPose) * stickTip;
        }

        /// <summary>
        /// Where the arm's IK is going to put the elbow for a wrist position.
        /// </summary>
        private static Vector3 GetElbowPosition(Hand hand, Vector3 wristPosition, Vector3 elbowDirection)
        {
            var shoulderPosition = hand.Shoulder.position;
            float upperArmLength = GetUpperArmLength(hand);
            float forearmLength = GetForearmLength(hand);

            var shoulderToWrist = wristPosition - shoulderPosition;
            float reach = Mathf.Clamp(shoulderToWrist.magnitude,
                Mathf.Abs(upperArmLength - forearmLength) + 0.001f, upperArmLength + forearmLength);
            float elbowAlongReach = (upperArmLength * upperArmLength - forearmLength * forearmLength + reach * reach) /
                (2f * reach);
            float elbowFromReach =
                Mathf.Sqrt(Mathf.Max(0f, upperArmLength * upperArmLength - elbowAlongReach * elbowAlongReach));

            var elbowSide = Vector3.ProjectOnPlane(elbowDirection, shoulderToWrist);
            return shoulderPosition + shoulderToWrist.normalized * elbowAlongReach +
                elbowSide.normalized * elbowFromReach;
        }

        private static float GetUpperArmLength(Hand hand) =>
            Vector3.Distance(hand.Shoulder.position, hand.Arm.data.mid.position);

        private static float GetForearmLength(Hand hand) =>
            Vector3.Distance(hand.Arm.data.mid.position, hand.Arm.data.tip.position);

        private Pose GetHandPose(Hand hand, double songTime)
        {
            var pose = ToWorld(hand.RestPose);
            float timeBetweenHits = float.MaxValue;

            bool hasPreviousHit = hand.NextHitIndex > 0;
            bool hasNextHit = hand.NextHitIndex < hand.Hits.Length;

            if (hasPreviousHit)
            {
                var previousHit = hand.Hits[hand.NextHitIndex - 1];
                float timeSinceHit = (float) (songTime - previousHit.Time);
                pose = GetStrokePose(hand, previousHit, timeSinceHit);

                if (hasNextHit)
                {
                    timeBetweenHits = (float) (hand.Hits[hand.NextHitIndex].Time - previousHit.Time);
                }
            }

            return hasNextHit
                ? MoveTowardsHit(hand, pose, hand.Hits[hand.NextHitIndex], songTime, timeBetweenHits)
                : pose;
        }

        /// <summary>
        /// Moves the tip of the stick as the venue's animation does, but by turning the wrist instead of the arm.
        /// </summary>
        private Pose GetStrokePose(Hand hand, Hit hit, float timeFromImpact)
        {
            var stroke = hit.Stroke;
            var animatedPose = ToWorld(stroke.Evaluate(stroke.ImpactTime + timeFromImpact));
            if (!HasHandDirection(hand))
            {
                return animatedPose;
            }

            var animatedImpact = ToWorld(stroke.Evaluate(stroke.ImpactTime));
            var impact = GetComfortablePose(hand, animatedImpact, restingFraction: 0f);

            // Away from the hit, the hand is where it would be for any hit
            float swingSize = Mathf.Lerp(hit.SwingSize, 1f,
                Mathf.InverseLerp(STROKE_WRIST_TIME, RESTING_WRIST_TIME, Mathf.Abs(timeFromImpact)));
            var stickTip = GetStickTipPosition(hand, impact) + swingSize *
                (GetStickTipPosition(hand, animatedPose) - GetStickTipPosition(hand, animatedImpact));
            var handMovement = swingSize *
                (GetWristPosition(hand, animatedPose) - GetWristPosition(hand, animatedImpact));

            var armMovement = RaiseInsteadOfPull(handMovement * (STROKE_ARM_FRACTION * swingSize));
            var pose = new Pose(impact.position + armMovement, impact.rotation);
            var wristPosition = GetWristPosition(hand, pose);
            var stick = GetStickTipPosition(hand, pose) - wristPosition;
            var wristTurn = Quaternion.RotateTowards(Quaternion.identity,
                GetWristTurn(stick, stickTip - GetStickTipPosition(hand, pose)), LARGEST_SWING_TURN);
            var reachableTurn = Quaternion.RotateTowards(Quaternion.identity, wristTurn, LARGEST_STROKE_WRIST_TURN);

            pose = TurnAround(wristPosition, reachableTurn, pose);
            pose.position += RaiseInsteadOfPull(wristTurn * stick - reachableTurn * stick);
            return pose;
        }

        private Vector3 RaiseInsteadOfPull(Vector3 handMovement)
        {
            var up = Character.transform.up;
            var pull = Vector3.ProjectOnPlane(handMovement, up) * STROKE_PULL_FRACTION;
            return pull + up * Mathf.Sqrt(handMovement.sqrMagnitude - pull.sqrMagnitude);
        }

        /// <summary>
        /// The turn that moves the tip of the stick as far as <paramref name="tipMovement"/>. A wrist cannot move the
        /// stick lengthwise, so that part of the movement makes the turn larger instead.
        /// </summary>
        private static Quaternion GetWristTurn(Vector3 stick, Vector3 tipMovement)
        {
            var sidewaysMovement = Vector3.ProjectOnPlane(tipMovement, stick);
            if (sidewaysMovement.sqrMagnitude < 1e-8f)
            {
                return Quaternion.identity;
            }

            float distance = Mathf.Min(tipMovement.magnitude,
                sidewaysMovement.magnitude * LARGEST_LENGTHWISE_GAIN);
            return Quaternion.AngleAxis(distance / stick.magnitude * Mathf.Rad2Deg,
                Vector3.Cross(stick, sidewaysMovement));
        }

        private Pose ToWorld(Pose pose)
        {
            var character = Character.transform;
            return new Pose(character.TransformPoint(pose.position), character.rotation * pose.rotation);
        }

        private Pose MoveTowardsHit(Hand hand, Pose from, Hit hit, double songTime, float timeBetweenHits)
        {
            float timeToHit = (float) (hit.Time - songTime);
            float travelTime = Mathf.Min(timeBetweenHits, LONGEST_TRAVEL_TIME);
            float settleTime = Mathf.Min(SETTLE_TIME, travelTime * LARGEST_SETTLE_FRACTION);

            float progress = Mathf.SmoothStep(0f, 1f, (travelTime - timeToHit) / (travelTime - settleTime));
            if (progress <= 0f)
            {
                return from;
            }

            var to = GetStrokePose(hand, hit, -timeToHit);

            float arcHeight = Vector3.Distance(from.position, to.position) * TRAVEL_ARC_HEIGHT;
            var arc = Character.transform.up * (arcHeight * 4f * progress * (1f - progress));

            var pose = LerpPose(from, to, progress);
            pose.position += arc;
            return pose;
        }

        private static Pose LerpPose(Pose from, Pose to, float progress) =>
            new(Vector3.Lerp(from.position, to.position, progress),
                Quaternion.Slerp(from.rotation, to.rotation, progress));
    }
}
