using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using YARG.Core.Logging;
using YARG.Venue.Instruments;

namespace YARG.Venue.Characters.Rigging
{
    /// <summary>
    /// Seats a custom character at the venue's drum kit. The kit belongs to the venue and does not move, so the
    /// character borrows the animations and limb targets of the venue's own drummer, and is sized to match that drummer.
    /// </summary>
    public class DrummerAssembler
    {
        private static readonly HumanBodyBones[] _limbs =
        {
            HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
        };

        private static readonly HumanBodyBones[] _fittedBones =
        {
            HumanBodyBones.Hips,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        };

        private static readonly (HumanBodyBones UpperLeg, HumanBodyBones Foot)[] _legs =
        {
            (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftFoot),
            (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightFoot),
        };

        // The seat of a venue's drum throne, when it is an object of its own that can move up and down
        private const string THRONE_SEAT_NAME = "DrumThrone";

        // How far a throne's seat can move from where the venue has it, in metres, before its post leaves the stand
        private const float LARGEST_SEAT_RAISE = 0.14f;
        private const float LARGEST_SEAT_DROP = 0.04f;

        // How far a shoulder is in front of the hips, in metres, for a character that has enough room for its arms between
        // itself and the cymbals, and for one that needs the most extra room
        private const float ROOMY_SHOULDER_LEAD = 0f;
        private const float CROWDED_SHOULDER_LEAD = 0.1f;

        // In metres. Further back than this, the character would sit behind the seat.
        private const float LARGEST_SEAT_DISTANCE_BACK = 0.12f;

        // In degrees. The venues' drummers sit turned to the hi-hat, which brings the right shoulder close to the cymbals.
        private const float LARGEST_TURN_TO_FRONT = 10f;

        // How far the venue drummer's scale can be from 1 before a character at that scale would look out of place
        private const float LARGEST_SCALE_DIFFERENCE = 0.1f;

        private static readonly HumanBodyBones[] _leftGripBones =
        {
            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
        };

        private static readonly HumanBodyBones[] _rightGripBones =
        {
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
        };

        private readonly VenueCharacter         _character;
        private readonly VenueCharacter         _venueDrummer;
        private readonly CharacterRigController _rig;
        private readonly Animator               _animator;
        private readonly Animator               _venueAnimator;

        private readonly Dictionary<HumanBodyBones, Transform> _limbTargets = new();

        private HandCalibration _venueLeftHand;
        private HandCalibration _venueRightHand;

        private DrummerAssembler(VenueCharacter character, VenueCharacter venueDrummer, CharacterRigController rig)
        {
            _character = character;
            _venueDrummer = venueDrummer;
            _rig = rig;
            _animator = character.GetComponent<Animator>();
            _venueAnimator = venueDrummer.GetComponent<Animator>();
        }

        public static bool CanReplace(VenueCharacter venueDrummer)
        {
            var animator = venueDrummer.GetComponent<Animator>();
            return HasFittedBones(animator) && animator.runtimeAnimatorController != null &&
                FindLimbTarget(animator, HumanBodyBones.LeftHand) != null &&
                FindLimbTarget(animator, HumanBodyBones.RightHand) != null;
        }

        /// <summary>
        /// The animations move the limb targets by path and relative to the root, so a character needs the scale of the
        /// venue's drummer and no objects of its own at those paths.
        /// </summary>
        public static bool CanShareAnimations(VenueCharacter character, VenueCharacter venueDrummer)
        {
            var venueScale = venueDrummer.transform.lossyScale;
            if ((venueScale - Vector3.one).magnitude > LARGEST_SCALE_DIFFERENCE)
            {
                YargLogger.LogWarning($"Keeping the venue's drummer instead of '{character.name}': its scale in the " +
                    $"venue is {venueScale} and has to be 1");
                return false;
            }

            var venueAnimator = venueDrummer.GetComponent<Animator>();
            var clashingName = _limbs
                .Select(limb => FindLimbTarget(venueAnimator, limb))
                .Where(target => target != null)
                .Select(target => DrumIKDriver.GetOutermostObject(venueAnimator, target).name)
                .FirstOrDefault(name => character.transform.Find(name) != null);
            if (clashingName != null)
            {
                YargLogger.LogWarning($"Keeping the venue's drummer instead of '{character.name}': both have an " +
                    $"object named '{clashingName}', which the venue's drum animations move");
                return false;
            }

            return true;
        }

        /// <summary>
        /// Even a humanoid has no bone transforms when its model was imported with "Optimize Game Objects".
        /// </summary>
        public static bool HasFittedBones(Animator animator) =>
            animator != null && animator.isHuman &&
            _fittedBones.All(bone => animator.GetBoneTransform(bone) != null);

        /// <summary>
        /// Call <see cref="CharacterRigController.BuildRig"/> afterward.
        /// </summary>
        public static void Assemble(VenueCharacter character, VenueCharacter venueDrummer, CharacterRigController rig,
            GameObject drumsticksPrefab)
        {
            var drumsticks = drumsticksPrefab != null ? drumsticksPrefab.GetComponent<DrumstickAnchors>() : null;
            if (drumsticks == null)
            {
                YargLogger.LogDebug($"No drumsticks exist for '{character.name}'; assembling without them");
            }

            var assembler = new DrummerAssembler(character, venueDrummer, rig);
            assembler.BorrowAnimations();
            assembler.FitBody();
            assembler.AttachHand(isLeft: true, drumsticks != null ? drumsticks.LeftStick : null);
            assembler.AttachHand(isLeft: false, drumsticks != null ? drumsticks.RightStick : null);
            assembler.AttachFoot(HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes);
            assembler.AttachFoot(HumanBodyBones.RightFoot, HumanBodyBones.RightToes);
            assembler._animator.Rebind();
            assembler.KeepMeshesVisible();
        }

        private static Transform FindLimbTarget(Animator animator, HumanBodyBones limb)
        {
            var bone = animator.GetBoneTransform(limb);
            return animator.GetComponentsInChildren<TwoBoneIKConstraint>()
                .Where(constraint => bone != null && constraint.weight > 0f && constraint.data.tip == bone)
                .Select(constraint => constraint.data.target)
                .FirstOrDefault(target => target != null && target != animator.transform &&
                    target.IsChildOf(animator.transform));
        }

        private void BorrowAnimations()
        {
            // The animations move the limb targets relative to the root, so both roots have to be the same
            var seat = _venueDrummer.transform;
            _character.transform.SetLocalPositionAndRotation(seat.localPosition, seat.localRotation);
            _character.transform.localScale = seat.localScale;
            _character.CopyAnimationSetup(_venueDrummer);

            // Puts the limb targets in the rest pose that the animator's additive layers are added to
            _venueAnimator.Rebind();
            _venueLeftHand = HandAxisCalibration.Capture(_venueAnimator, isLeft: true);
            _venueRightHand = HandAxisCalibration.Capture(_venueAnimator, isLeft: false);
            foreach (var limb in _limbs)
            {
                var venueTarget = FindLimbTarget(_venueAnimator, limb);
                if (venueTarget != null)
                {
                    _limbTargets.Add(limb, CopyToCharacter(venueTarget));
                }
            }

            _animator.runtimeAnimatorController = _venueAnimator.runtimeAnimatorController;
            _animator.applyRootMotion = _venueAnimator.applyRootMotion;
            _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            _venueAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            _animator.Rebind();
        }

        /// <summary>
        /// The animations find the limb targets by path, so the objects between them and the root are copied too.
        /// </summary>
        private Transform CopyToCharacter(Transform venueObject)
        {
            if (venueObject == _venueAnimator.transform)
            {
                return _animator.transform;
            }

            var parent = CopyToCharacter(venueObject.parent);
            var copy = parent.Find(venueObject.name);
            if (copy == null)
            {
                copy = new GameObject(venueObject.name).transform;
                copy.SetParent(parent, false);
                copy.SetLocalPositionAndRotation(venueObject.localPosition, venueObject.localRotation);
                copy.localScale = venueObject.localScale;
            }

            return copy;
        }

        private void FitBody()
        {
            // Both bodies are compared while they play the same animation, without any rig
            _venueAnimator.Update(0f);
            _animator.Update(0f);

            // The character keeps its own size and sits where the venue's drummer sits. The hip joints are what
            // rests on the seat: the hips bone is at a different height above them in every rig.
            var seatOffset = GetHipJointsCentre(_venueAnimator) - GetHipJointsCentre(_animator);

            // A venue whose throne has a seat of its own gets it set to the height that suits the character's legs
            var throneSeat = FindThroneSeat();
            float seatRaise = throneSeat != null ? GetSeatRaiseForLegLength() : 0f;
            if (throneSeat != null)
            {
                throneSeat.position += _character.transform.up * seatRaise;
            }

            seatOffset += _character.transform.up * seatRaise;
            float crowding = GetCrowding();
            seatOffset -= _character.transform.forward * (crowding * LARGEST_SEAT_DISTANCE_BACK);
            _rig.OffsetHips(seatOffset);
            _rig.TurnSpine(crowding * LARGEST_TURN_TO_FRONT);
            YargLogger.LogDebug($"Seat of '{_character.name}' raised by {seatRaise:0.###} " +
                $"({(throneSeat != null ? "the venue's seat moves" : "the venue's seat is fixed")})");

            YargLogger.LogDebug(
                $"Seated '{_character.name}' at the drum kit at its own size: torso " +
                $"{GetTorsoLength(_animator):0.###} (venue {GetTorsoLength(_venueAnimator):0.###}), arms " +
                $"{GetArmLength(_animator):0.###} (venue {GetArmLength(_venueAnimator):0.###}), legs " +
                $"{GetLegLength(_animator):0.###} (venue {GetLegLength(_venueAnimator):0.###}), shoulders " +
                $"{GetShoulderHeightAboveSeat(_animator):0.###} above the seat (venue " +
                $"{GetShoulderHeightAboveSeat(_venueAnimator):0.###})");
        }

        /// <summary>
        /// 0 for a character that has enough room for its arms, up to 1 for one whose shoulders are far in front of its
        /// hips, because they are wide or because it leans forward.
        /// </summary>
        private float GetCrowding()
        {
            var hips = GetHipJointsCentre(_animator);
            float shoulderLead = new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm }
                .Select(bone => _animator.GetBoneTransform(bone).position - hips)
                .Max(hipsToShoulder => Vector3.Dot(hipsToShoulder, _character.transform.forward));
            float crowding = Mathf.InverseLerp(ROOMY_SHOULDER_LEAD, CROWDED_SHOULDER_LEAD, shoulderLead);
            YargLogger.LogDebug($"Shoulder of '{_character.name}' is {shoulderLead:0.###} in front of its hips, so it " +
                $"gets {crowding:0.##} of the extra room for its arms");
            return crowding;
        }

        private Transform FindThroneSeat() =>
            _venueDrummer.transform.root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(venueObject => venueObject.name == THRONE_SEAT_NAME);

        /// <summary>
        /// How far the seat has to rise for the knees to bend as much as the venue drummer's do.
        /// </summary>
        private float GetSeatRaiseForLegLength()
        {
            float legScale = GetLegLength(_animator) / GetLegLength(_venueAnimator);
            var up = _character.transform.up;
            float seatRaise = 0f;
            foreach (var (upperLeg, foot) in _legs)
            {
                var ankleToHip = _venueAnimator.GetBoneTransform(upperLeg).position -
                    _venueAnimator.GetBoneTransform(foot).position;
                float hipHeight = Vector3.Dot(ankleToHip, up);
                float distanceAlongFloorSquared = ankleToHip.sqrMagnitude - hipHeight * hipHeight;
                float raisedHipHeight = Mathf.Sqrt(Mathf.Max(0f,
                    legScale * legScale * ankleToHip.sqrMagnitude - distanceAlongFloorSquared));
                seatRaise += (raisedHipHeight - hipHeight) / _legs.Length;
            }

            return Mathf.Clamp(seatRaise, -LARGEST_SEAT_DROP, LARGEST_SEAT_RAISE);
        }

        private static Vector3 GetHipJointsCentre(Animator animator) =>
            Vector3.Lerp(
                animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position,
                animator.GetBoneTransform(HumanBodyBones.RightUpperLeg).position, 0.5f);

        private static float GetShoulderHeightAboveSeat(Animator animator)
        {
            var shoulders = Vector3.Lerp(
                animator.GetBoneTransform(HumanBodyBones.LeftUpperArm).position,
                animator.GetBoneTransform(HumanBodyBones.RightUpperArm).position, 0.5f);
            return Vector3.Dot(shoulders - GetHipJointsCentre(animator), animator.transform.up);
        }

        private static float GetTorsoLength(Animator animator)
        {
            var shoulders = Vector3.Lerp(
                animator.GetBoneTransform(HumanBodyBones.LeftUpperArm).position,
                animator.GetBoneTransform(HumanBodyBones.RightUpperArm).position, 0.5f);
            return Vector3.Distance(animator.GetBoneTransform(HumanBodyBones.Hips).position, shoulders);
        }

        // The arm has to bring the palm to the stick, so the palm counts as a part of it
        private static float GetArmLength(Animator animator) =>
            ArmCalibration.Capture(animator, isLeft: true).Reach +
            HandAxisCalibration.Capture(animator, isLeft: true).PalmLength;

        private static float GetLegLength(Animator animator)
        {
            var knee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg).position;
            return Vector3.Distance(animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position, knee) +
                Vector3.Distance(knee, animator.GetBoneTransform(HumanBodyBones.LeftFoot).position);
        }

        private void AttachHand(bool isLeft, Transform drumstickPrefab)
        {
            var bone = isLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
            var gripBones = isLeft ? _leftGripBones : _rightGripBones;
            var venueHand = isLeft ? _venueLeftHand : _venueRightHand;
            var hand = isLeft ? _rig.LeftHandCalibration : _rig.RightHandCalibration;
            var target = _limbTargets[bone];

            // Hands of any size have to close around the same point, so that the stick goes through it
            var handRotation = venueHand.ToCanonicalRotation(target.rotation);
            var wristPosition = target.position;
            if (TryGetGripPosition(_venueAnimator, bone, gripBones, venueHand, out var venueGripPosition) &&
                TryGetGripPosition(_animator, bone, gripBones, hand, out var gripPosition))
            {
                wristPosition += handRotation * (venueGripPosition - gripPosition);
            }

            _rig.AttachLimbTargetsToInstrument(target, leftArm: isLeft, rightArm: !isLeft);
            if (isLeft)
            {
                _rig.SetLeftHandTarget(wristPosition, handRotation, posWeight: 1f, rotWeight: 1f);
            }
            else
            {
                _rig.SetRightHandTarget(wristPosition, handRotation, posWeight: 1f, rotWeight: 1f);
            }

            if (drumstickPrefab != null)
            {
                var handBone = _animator.GetBoneTransform(bone);
                handBone.SetPositionAndRotation(wristPosition, hand.ToBoneRotation(handRotation));
                MountDrumstick(drumstickPrefab, handBone, new Pose(target.position, handRotation));
            }
        }

        /// <summary>
        /// Finds the middle of the closed hand relative to the wrist, in the canonical hand space of
        /// <see cref="HandCalibration"/>.
        /// </summary>
        private static bool TryGetGripPosition(Animator animator, HumanBodyBones handBone, HumanBodyBones[] gripBones,
            HandCalibration hand, out Vector3 gripPosition)
        {
            gripPosition = Vector3.zero;
            foreach (var gripBone in gripBones)
            {
                var joint = animator.GetBoneTransform(gripBone);
                if (joint == null)
                {
                    return false;
                }

                gripPosition += joint.position / gripBones.Length;
            }

            var wrist = animator.GetBoneTransform(handBone);
            gripPosition = Quaternion.Inverse(hand.ToCanonicalRotation(wrist.rotation)) * (gripPosition - wrist.position);
            return true;
        }

        private void MountDrumstick(Transform drumstickPrefab, Transform handBone, Pose venueHand)
        {
            var drumstick = Object.Instantiate(drumstickPrefab, _character.transform);
            var positionFromWrist = Vector3.Scale(drumstickPrefab.localPosition, _character.transform.lossyScale);
            drumstick.SetPositionAndRotation(
                venueHand.position + venueHand.rotation * positionFromWrist,
                venueHand.rotation * drumstickPrefab.localRotation);
            drumstick.SetParent(handBone, worldPositionStays: true);
        }

        private void AttachFoot(HumanBodyBones foot, HumanBodyBones toes)
        {
            if (!_limbTargets.TryGetValue(foot, out var target))
            {
                return;
            }

            // The ball of the foot is what rests on the pedal, so that has to be in the same place
            var venueFootRotation = _venueAnimator.GetBoneTransform(foot).rotation;
            var footRotation = _animator.GetBoneTransform(foot).rotation;
            var position = target.position;
            if (TryGetToesFromAnkle(_venueAnimator, foot, toes, out var venueToesFromAnkle) &&
                TryGetToesFromAnkle(_animator, foot, toes, out var toesFromAnkle))
            {
                position += target.rotation * Quaternion.Inverse(venueFootRotation) *
                    (venueToesFromAnkle - toesFromAnkle);
            }

            var rotation = target.rotation * Quaternion.Inverse(venueFootRotation) * footRotation;

            bool isLeft = foot == HumanBodyBones.LeftFoot;
            _rig.AttachLimbTargetsToInstrument(target, leftArm: false, rightArm: false, leftLeg: isLeft,
                rightLeg: !isLeft);
            if (isLeft)
            {
                _rig.SetLeftFootTarget(position, rotation, posWeight: 1f, rotWeight: 1f);
            }
            else
            {
                _rig.SetRightFootTarget(position, rotation, posWeight: 1f, rotWeight: 1f);
            }
        }

        private void KeepMeshesVisible()
        {
            // Separate face and hair meshes can have bounds that stay at standing height, where a close-up culls them
            foreach (var mesh in _character.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                mesh.updateWhenOffscreen = true;
            }
        }

        private static bool TryGetToesFromAnkle(Animator animator, HumanBodyBones foot, HumanBodyBones toes,
            out Vector3 toesFromAnkle)
        {
            toesFromAnkle = Vector3.zero;

            // Humanoids can do without these bones
            var toesBone = animator.GetBoneTransform(toes);
            if (toesBone == null)
            {
                return false;
            }

            toesFromAnkle = toesBone.position - animator.GetBoneTransform(foot).position;
            return true;
        }
    }
}
