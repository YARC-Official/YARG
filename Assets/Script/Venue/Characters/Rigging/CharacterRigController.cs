using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using YARG.Core.Logging;

namespace YARG.Venue.Characters.Rigging
{
    /// <summary>
    /// Owns the runtime <see cref="RigBuilder"/>, Rig layers and IK target transforms attached to a live character instance.
    /// </summary>
    public class CharacterRigController : MonoBehaviour
    {
        private struct LimbRigSlot
        {
            public TwoBoneIKConstraint Constraint;
            public Transform           Target;
            public Transform           Hint;
            public Transform           TipBone;

            public readonly bool IsValid => Constraint != null && Target != null && Hint != null;
        }

        private struct MountSpec
        {
            public Transform             InstrumentRoot;
            public Transform             MountPointOnInstrument;
            public Transform             TargetTransform;
            public Vector3               LocalPosOffset;
            public Vector3               LocalEulerOffset;
            public Vector3               BaseLocalScale;
            public float                 Scale;
            public MultiParentConstraint Constraint;
        }

        private Animator   _animator;
        private RigBuilder _rigBuilder;
        private Rig        _instrumentMountRig;
        private Rig        _limbIKRig;
        private Rig        _hipsOffsetRig;

        private readonly List<MountSpec> _mountSpecs = new();

        private LimbRigSlot _leftArm;
        private LimbRigSlot _rightArm;
        private LimbRigSlot _leftLeg;
        private LimbRigSlot _rightLeg;

        private Avatar _scaledAvatar;

        private bool _initialized;

        public HandCalibration LeftHandCalibration  { get; private set; }
        public HandCalibration RightHandCalibration { get; private set; }

        public ArmCalibration LeftArmCalibration  { get; private set; }
        public ArmCalibration RightArmCalibration { get; private set; }

        /// <summary>
        /// Captures canonical hand orientation offsets and arm reach while the character is still in T-pose.
        /// Call this before swapping controllers or evaluating any animation clips.
        /// </summary>
        public void CaptureCalibrationFromTPose(Animator animator)
        {
            _animator = animator;
            if (_animator == null)
            {
                _animator = GetComponent<Animator>();
            }

            LeftHandCalibration = HandAxisCalibration.Capture(_animator, isLeft: true);
            RightHandCalibration = HandAxisCalibration.Capture(_animator, isLeft: false);

            LeftArmCalibration = ArmCalibration.Capture(_animator, isLeft: true);
            RightArmCalibration = ArmCalibration.Capture(_animator, isLeft: false);

            EnsureRigHierarchy();
        }

        /// <summary>
        /// Live world position of the upper-arm (shoulder) joint, which moves with the torso as the body animates -
        /// unlike the arm lengths in <see cref="LeftArmCalibration"/>, which are captured once in T-pose.
        /// </summary>
        public bool TryGetShoulderPosition(bool isLeft, out Vector3 worldPosition)
        {
            worldPosition = Vector3.zero;
            if (_animator == null || !_animator.isHuman)
            {
                return false;
            }

            var shoulder = _animator.GetBoneTransform(
                isLeft ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            if (shoulder == null)
            {
                return false;
            }

            worldPosition = shoulder.position;
            return true;
        }

        public void SetLeftHandTarget(Vector3 worldPos, Quaternion canonicalWorldRot, float posWeight, float rotWeight)
        {
            var boneRot = LeftHandCalibration.ToBoneRotation(canonicalWorldRot);
            SetLimbTarget(_leftArm, worldPos, boneRot, posWeight, rotWeight);
        }

        public void SetLeftHandLocalTarget(
            Vector3 localPos,
            Quaternion canonicalLocalRot,
            float posWeight,
            float rotWeight)
        {
            var boneLocalRot = LeftHandCalibration.ToBoneRotation(canonicalLocalRot);
            SetLimbLocalTarget(_leftArm, localPos, boneLocalRot, posWeight, rotWeight);
        }

        public void SetLeftElbowHint(Vector3 worldPos, float weight)
        {
            SetLimbHint(_leftArm, worldPos, weight);
        }

        public void SetLeftElbowLocalHint(Vector3 localPos, float weight)
        {
            SetLimbLocalHint(_leftArm, localPos, weight);
        }

        public void SetRightHandTarget(Vector3 worldPos, Quaternion canonicalWorldRot, float posWeight, float rotWeight)
        {
            var boneRot = RightHandCalibration.ToBoneRotation(canonicalWorldRot);
            SetLimbTarget(_rightArm, worldPos, boneRot, posWeight, rotWeight);
        }

        public void SetRightHandLocalTarget(
            Vector3 localPos,
            Quaternion canonicalLocalRot,
            float posWeight,
            float rotWeight)
        {
            var boneLocalRot = RightHandCalibration.ToBoneRotation(canonicalLocalRot);
            SetLimbLocalTarget(_rightArm, localPos, boneLocalRot, posWeight, rotWeight);
        }

        public void SetRightElbowHint(Vector3 worldPos, float weight)
        {
            SetLimbHint(_rightArm, worldPos, weight);
        }

        public void SetRightElbowLocalHint(Vector3 localPos, float weight)
        {
            SetLimbLocalHint(_rightArm, localPos, weight);
        }

        public void SetLeftFootTarget(Vector3 worldPos, Quaternion worldRot, float posWeight, float rotWeight)
        {
            SetLimbTarget(_leftLeg, worldPos, worldRot, posWeight, rotWeight);
        }

        public void SetLeftKneeHint(Vector3 worldPos, float weight)
        {
            SetLimbHint(_leftLeg, worldPos, weight);
        }

        public void SetRightFootTarget(Vector3 worldPos, Quaternion worldRot, float posWeight, float rotWeight)
        {
            SetLimbTarget(_rightLeg, worldPos, worldRot, posWeight, rotWeight);
        }

        public void SetRightKneeHint(Vector3 worldPos, float weight)
        {
            SetLimbHint(_rightLeg, worldPos, weight);
        }

        /// <summary>
        /// Re-parents selected limb Target and Hint transforms under <paramref name="instrumentRoot"/> so they
        /// inherit Rig Layer 0 (<see cref="MultiParentConstraint"/>) stream motion before Rig Layer 1 solves IK,
        /// eliminating 1-frame hand-instrument lag during fast body sway. Call before <see cref="BuildRig"/>.
        /// </summary>
        public void AttachLimbTargetsToInstrument(
            Transform instrumentRoot,
            bool leftArm = true,
            bool rightArm = true,
            bool leftLeg = false,
            bool rightLeg = false)
        {
            EnsureRigHierarchy();
            var targetParent = instrumentRoot != null ? instrumentRoot : _limbIKRig != null ? _limbIKRig.transform : null;
            if (targetParent == null)
            {
                return;
            }

            if (leftArm)
            {
                AttachSlotTargetsToParent(_leftArm, targetParent);
            }

            if (rightArm)
            {
                AttachSlotTargetsToParent(_rightArm, targetParent);
            }

            if (leftLeg)
            {
                AttachSlotTargetsToParent(_leftLeg, targetParent);
            }

            if (rightLeg)
            {
                AttachSlotTargetsToParent(_rightLeg, targetParent);
            }
        }

        /// <summary>
        /// Scales the body without scaling this transform. Animations and rigs ignore the scale of humanoid bones and
        /// only know the one in the avatar, so this gives the character an avatar of its own.
        /// Must be called in T-pose, before <see cref="BuildRig"/>.
        /// </summary>
        public void ScaleBody(float bodyScale, float armScale, float legScale)
        {
            var boneScales = new Dictionary<Transform, float>
            {
                { _animator.GetBoneTransform(HumanBodyBones.Hips), bodyScale },
                { _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm), armScale / bodyScale },
                { _animator.GetBoneTransform(HumanBodyBones.RightUpperArm), armScale / bodyScale },
                { _animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg), legScale / bodyScale },
                { _animator.GetBoneTransform(HumanBodyBones.RightUpperLeg), legScale / bodyScale },
            };

            _scaledAvatar = BuildScaledAvatar(boneScales);
            foreach (var (bone, scale) in boneScales)
            {
                bone.localScale *= scale;
            }

            if (_scaledAvatar != null)
            {
                _animator.avatar = _scaledAvatar;
            }

            _animator.Rebind();
        }

        private Avatar BuildScaledAvatar(Dictionary<Transform, float> boneScales)
        {
            var description = _animator.avatar.humanDescription;
            var skeleton = description.skeleton;
            foreach (var (bone, scale) in boneScales)
            {
                int index = Array.FindIndex(skeleton, skeletonBone => skeletonBone.name == bone.name);
                if (index < 0)
                {
                    YargLogger.LogWarning(
                        $"The avatar of '{name}' does not describe {bone.name}; its limbs will miss their targets");
                    return null;
                }

                skeleton[index].scale *= scale;
            }

            description.skeleton = skeleton;
            var avatar = AvatarBuilder.BuildHumanAvatar(gameObject, description);
            if (!avatar.isValid)
            {
                YargLogger.LogWarning(
                    $"No scaled avatar could be built for '{name}'; its limbs will miss their targets");
                Destroy(avatar);
                return null;
            }

            return avatar;
        }

        /// <summary>
        /// Moves the hips away from where the animation puts them, and the whole body with them, before the limbs reach
        /// for their targets. Call <see cref="BuildRig"/> afterward.
        /// </summary>
        public void OffsetHips(Vector3 worldOffset)
        {
            _hipsOffsetRig = CreateChildRig("HipsOffsetRig");

            var hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
            var constraint = _hipsOffsetRig.gameObject.AddComponent<MultiPositionConstraint>();
            var data = constraint.data;
            data.constrainedObject = hips;
            // The hips are their own source, so that they keep the movement of the animation
            data.sourceObjects = new WeightedTransformArray { new WeightedTransform(hips, 1f) };
            data.offset = Quaternion.Inverse(hips.parent.rotation) * worldOffset;
            data.constrainedXAxis = true;
            data.constrainedYAxis = true;
            data.constrainedZAxis = true;
            constraint.data = data;
        }

        /// <summary>
        /// Aligns <paramref name="mountPointOnInstrument"/> with <paramref name="bone"/> (+ offsets) and binds
        /// <paramref name="instrumentRoot"/> via a <see cref="MultiParentConstraint"/> on Rig Layer 0.
        /// Call <see cref="BuildRig"/> afterward.
        /// </summary>
        public MultiParentConstraint MountInstrumentToBone(
            Transform instrumentRoot,
            Transform mountPointOnInstrument,
            HumanBodyBones bone,
            Vector3 localPosOffset,
            Vector3 localEulerOffset,
            float scale = 1f)
        {
            if (instrumentRoot == null)
            {
                return null;
            }

            EnsureRigHierarchy();
            if (_animator == null || !_animator.isHuman)
            {
                YargLogger.LogWarning("CharacterRigController has no humanoid Animator; cannot mount instrument");
                return null;
            }

            var boneTransform = _animator.GetBoneTransform(bone);
            if (boneTransform == null)
            {
                YargLogger.LogWarning(
                    $"CharacterRigController could not find bone {bone} to mount {instrumentRoot.name}");
                return null;
            }

            return MountInstrumentToTransform(
                instrumentRoot,
                mountPointOnInstrument,
                boneTransform,
                localPosOffset,
                localEulerOffset,
                scale);
        }

        /// <summary>
        /// Scales <paramref name="instrumentRoot"/> uniformly by <paramref name="scale"/> (relative to its original
        /// authored localScale), aligns <paramref name="mountPointOnInstrument"/> (or <paramref name="instrumentRoot"/>
        /// if no mount point is provided) with <paramref name="targetTransform"/> (+ local offsets), and binds
        /// <paramref name="instrumentRoot"/> via a <see cref="MultiParentConstraint"/> on Rig Layer 0.
        /// Call <see cref="BuildRig"/> afterward.
        /// </summary>
        public MultiParentConstraint MountInstrumentToTransform(
            Transform instrumentRoot,
            Transform mountPointOnInstrument,
            Transform targetTransform,
            Vector3 localPosOffset,
            Vector3 localEulerOffset,
            float scale = 1f)
        {
            if (instrumentRoot == null || targetTransform == null)
            {
                return null;
            }

            EnsureRigHierarchy();
            if (_instrumentMountRig == null)
            {
                YargLogger.LogWarning(
                    $"CharacterRigController has no instrument mount rig; cannot mount {instrumentRoot.name}");
                return null;
            }

            // Ensure the constrained instrument lives inside the Animator/RigBuilder hierarchy
            if (!instrumentRoot.IsChildOf(transform))
            {
                instrumentRoot.SetParent(transform, worldPositionStays: true);
            }

            float clampedScale = InstrumentAttachPoint.ClampScale(scale);

            var existingIndex = _mountSpecs.FindIndex(s => s.InstrumentRoot == instrumentRoot);
            if (existingIndex >= 0)
            {
                var existing = _mountSpecs[existingIndex];
                existing.MountPointOnInstrument = mountPointOnInstrument;
                existing.TargetTransform = targetTransform;
                existing.LocalPosOffset = localPosOffset;
                existing.LocalEulerOffset = localEulerOffset;
                // Keep the originally captured BaseLocalScale: localScale has already been scaled by a previous mount.
                existing.Scale = clampedScale;
                _mountSpecs[existingIndex] = existing;

                AlignInstrumentToTarget(existing);

                if (existing.Constraint != null)
                {
                    var existingData = existing.Constraint.data;
                    var existingSources = new WeightedTransformArray(1);
                    existingSources[0] = new WeightedTransform(targetTransform, 1f);
                    existingData.sourceObjects = existingSources;
                    existing.Constraint.data = existingData;
                    existing.Constraint.weight = 1f;
                }

                return existing.Constraint;
            }

            var constraintGo = new GameObject($"Mount_{instrumentRoot.name}");
            constraintGo.transform.SetParent(_instrumentMountRig.transform, false);

            var constraint = constraintGo.AddComponent<MultiParentConstraint>();
            var data = constraint.data;
            data.constrainedObject = instrumentRoot;
            var sources = new WeightedTransformArray(1);
            sources[0] = new WeightedTransform(targetTransform, 1f);
            data.sourceObjects = sources;
            data.maintainPositionOffset = true;
            data.maintainRotationOffset = true;
            data.constrainedPositionXAxis = true;
            data.constrainedPositionYAxis = true;
            data.constrainedPositionZAxis = true;
            data.constrainedRotationXAxis = true;
            data.constrainedRotationYAxis = true;
            data.constrainedRotationZAxis = true;
            constraint.data = data;
            constraint.weight = 1f;

            var spec = new MountSpec
            {
                InstrumentRoot = instrumentRoot,
                MountPointOnInstrument = mountPointOnInstrument,
                TargetTransform = targetTransform,
                LocalPosOffset = localPosOffset,
                LocalEulerOffset = localEulerOffset,
                BaseLocalScale = instrumentRoot.localScale,
                Scale = clampedScale,
                Constraint = constraint
            };

            AlignInstrumentToTarget(spec);
            _mountSpecs.Add(spec);
            return constraint;
        }

        private static void AlignInstrumentToTarget(in MountSpec spec)
        {
            AlignInstrumentToTarget(
                spec.InstrumentRoot,
                spec.MountPointOnInstrument,
                spec.TargetTransform,
                spec.LocalPosOffset,
                spec.LocalEulerOffset,
                spec.BaseLocalScale,
                spec.Scale);
        }

        /// <summary>
        /// Scales <paramref name="instrumentRoot"/> uniformly by <paramref name="scale"/> (relative to
        /// <paramref name="baseLocalScale"/>) and aligns <paramref name="mountPointOnInstrument"/> (or the root itself
        /// when no mount point is supplied) with <paramref name="targetTransform"/> (+ local offsets).
        /// Shared by runtime mounting and the Editor ghost preview so preview always matches runtime.
        /// </summary>
        public static void AlignInstrumentToTarget(
            Transform instrumentRoot,
            Transform mountPointOnInstrument,
            Transform targetTransform,
            Vector3 localPosOffset,
            Vector3 localEulerOffset,
            Vector3 baseLocalScale,
            float scale)
        {
            if (instrumentRoot == null || targetTransform == null)
            {
                return;
            }

            // Apply scale FIRST (defensively clamped so an uninitialized Scale == 0 never hides the instrument)
            // so mountPointOnInstrument.position reflects the scaled offset before snapping.
            instrumentRoot.localScale = baseLocalScale * InstrumentAttachPoint.ClampScale(scale);

            var targetWorldPos = targetTransform.position + targetTransform.rotation * localPosOffset;
            var targetWorldRot = targetTransform.rotation * Quaternion.Euler(localEulerOffset);

            if (mountPointOnInstrument != null &&
                mountPointOnInstrument != instrumentRoot &&
                mountPointOnInstrument.IsChildOf(instrumentRoot))
            {
                var mountLocalRot = Quaternion.Inverse(instrumentRoot.rotation) * mountPointOnInstrument.rotation;
                instrumentRoot.rotation = targetWorldRot * Quaternion.Inverse(mountLocalRot);
                instrumentRoot.position += targetWorldPos - mountPointOnInstrument.position;
            }
            else
            {
                instrumentRoot.SetPositionAndRotation(targetWorldPos, targetWorldRot);
            }
        }

        /// <summary>
        /// Re-parents an already-mounted instrument from its mount source onto a humanoid bone, preserving the current
        /// world pose, and drops its mount constraint so the instrument rides that bone rigidly afterwards. Venue-authored
        /// characters keep their instrument under <see cref="HumanBodyBones.Hips"/>; doing the same for a runtime-mounted
        /// instrument makes it track the pelvis instead of the chest. Call it once the instrument is in its final pose -
        /// the mount constraint would otherwise keep driving the world pose and undo the re-parent every frame.
        /// </summary>
        /// <param name="rebuild">
        /// Whether to rebuild the rig graph. Pass false to move the instrument as part of a larger change and call
        /// <see cref="BuildRig"/> once at the end: binding the graph in an intermediate hierarchy leaves every affected
        /// transform handle stale, and Unity re-resolves them by their recorded paths on the next build.
        /// </param>
        /// <returns>False (with the mount left intact) when the character has no such bone.</returns>
        public bool ReparentInstrumentToBone(Transform instrumentRoot, HumanBodyBones bone, bool rebuild = true)
        {
            if (instrumentRoot == null)
            {
                return false;
            }

            EnsureRigHierarchy();
            if (_animator == null || !_animator.isHuman)
            {
                return false;
            }

            return ReparentInstrumentToTransform(instrumentRoot, _animator.GetBoneTransform(bone), rebuild);
        }

        /// <summary>
        /// Re-parents an already-mounted instrument onto an arbitrary transform (a hand-held instrument onto the hand
        /// bone, say), preserving the current world pose, and drops its mount constraint so it rides that transform
        /// rigidly instead of being driven by Rig Layer 0.
        /// </summary>
        /// <param name="rebuild">Whether to rebuild the rig graph; see <see cref="ReparentInstrumentToBone"/>.</param>
        /// <returns>False when <paramref name="newParent"/> is unusable (missing, or inside the instrument).</returns>
        public bool ReparentInstrumentToTransform(Transform instrumentRoot, Transform newParent, bool rebuild = true)
        {
            if (instrumentRoot == null)
            {
                return false;
            }

            if (newParent == null || newParent == instrumentRoot || newParent.IsChildOf(instrumentRoot))
            {
                return false;
            }

            for (int i = _mountSpecs.Count - 1; i >= 0; i--)
            {
                if (_mountSpecs[i].InstrumentRoot != instrumentRoot)
                {
                    continue;
                }

                var constraint = _mountSpecs[i].Constraint;
                _mountSpecs.RemoveAt(i);
                if (constraint != null)
                {
                    // Zero the weight first so it stops writing the pose even before the graph is rebuilt.
                    constraint.weight = 0f;
                    Destroy(constraint.gameObject);
                }
            }

            instrumentRoot.SetParent(newParent, worldPositionStays: true);

            if (rebuild)
            {
                BuildRig();
            }

            return true;
        }

        /// <summary>
        /// Re-aligns every mounted instrument to its mount source without binding anything. The mount constraint only
        /// keeps writing the pose it captured when it was bound, so an instrument that was placed before the body was
        /// posed has to be re-aligned once the pose is known - which now needs no graph at all.
        /// </summary>
        public void RealignMountedInstruments()
        {
            for (int i = 0; i < _mountSpecs.Count; i++)
            {
                AlignInstrumentToTarget(_mountSpecs[i]);
            }
        }

        /// <summary>
        /// Populates <see cref="RigBuilder.layers"/> in order [HipsOffsetRig, InstrumentMountRig, LimbIKRig] and builds the PlayableGraph.
        /// Must be called AFTER <see cref="Animator.Rebind"/> because Rebind invalidates existing RigBuilder PlayableGraphs.
        /// </summary>
        public void BuildRig()
        {
            EnsureRigHierarchy();
            if (_rigBuilder == null)
            {
                return;
            }

            _rigBuilder.Clear();
            var layers = _rigBuilder.layers;
            layers.Clear();

            RealignMountedInstruments();

            if (_hipsOffsetRig != null)
            {
                layers.Add(new RigLayer(_hipsOffsetRig, true));
            }

            if (_mountSpecs.Count > 0 && _instrumentMountRig != null)
            {
                layers.Add(new RigLayer(_instrumentMountRig, true));
            }

            if (_limbIKRig != null)
            {
                layers.Add(new RigLayer(_limbIKRig, true));
            }

            _rigBuilder.Build();
        }

        private void EnsureRigHierarchy()
        {
            if (_initialized)
            {
                return;
            }

            if (_animator == null)
            {
                _animator = GetComponent<Animator>();
            }

            if (_animator == null)
            {
                return;
            }

            _rigBuilder = GetComponent<RigBuilder>();
            if (_rigBuilder == null)
            {
                _rigBuilder = gameObject.AddComponent<RigBuilder>();
            }

            _instrumentMountRig = CreateChildRig("InstrumentMountRig");
            _limbIKRig = CreateChildRig("LimbIKRig");

            _leftArm = CreateLimbIKSlot("LeftArmIK", "LeftHandTarget", "LeftElbowHint",
                HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
            _rightArm = CreateLimbIKSlot("RightArmIK", "RightHandTarget", "RightElbowHint",
                HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);
            _leftLeg = CreateLimbIKSlot("LeftLegIK", "LeftFootTarget", "LeftKneeHint",
                HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot);
            _rightLeg = CreateLimbIKSlot("RightLegIK", "RightFootTarget", "RightKneeHint",
                HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);

            _initialized = true;
        }

        private Rig CreateChildRig(string rigName)
        {
            var go = new GameObject(rigName);
            go.transform.SetParent(transform, false);
            return go.AddComponent<Rig>();
        }

        private LimbRigSlot CreateLimbIKSlot(
            string constraintName,
            string targetName,
            string hintName,
            HumanBodyBones rootBone,
            HumanBodyBones midBone,
            HumanBodyBones tipBone)
        {
            if (_animator == null || !_animator.isHuman)
            {
                return default;
            }

            var root = _animator.GetBoneTransform(rootBone);
            var mid = _animator.GetBoneTransform(midBone);
            var tip = _animator.GetBoneTransform(tipBone);

            if (root == null || mid == null || tip == null || !tip.IsChildOf(mid) || !mid.IsChildOf(root))
            {
                return default;
            }

            var targetGo = new GameObject(targetName);
            targetGo.transform.SetParent(_limbIKRig.transform, false);
            targetGo.transform.SetPositionAndRotation(tip.position, tip.rotation);

            var hintGo = new GameObject(hintName);
            hintGo.transform.SetParent(_limbIKRig.transform, false);
            hintGo.transform.position = mid.position;

            var constraintGo = new GameObject(constraintName);
            constraintGo.transform.SetParent(_limbIKRig.transform, false);

            var constraint = constraintGo.AddComponent<TwoBoneIKConstraint>();
            var data = constraint.data;
            data.root = root;
            data.mid = mid;
            data.tip = tip;
            data.target = targetGo.transform;
            data.hint = hintGo.transform;
            data.targetPositionWeight = 0f;
            data.targetRotationWeight = 0f;
            data.hintWeight = 0f;
            data.maintainTargetPositionOffset = false;
            data.maintainTargetRotationOffset = false;
            constraint.data = data;
            constraint.weight = 0f;

            return new LimbRigSlot
            {
                Constraint = constraint,
                Target = targetGo.transform,
                Hint = hintGo.transform,
                TipBone = tip
            };
        }

        private static void AttachSlotTargetsToParent(in LimbRigSlot slot, Transform parent)
        {
            if (!slot.IsValid || parent == null)
            {
                return;
            }

            if (slot.Target.parent != parent)
            {
                slot.Target.SetParent(parent, worldPositionStays: false);
                slot.Target.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            }

            if (slot.Hint.parent != parent)
            {
                slot.Hint.SetParent(parent, worldPositionStays: false);
                slot.Hint.localPosition = Vector3.zero;
            }
        }

        private static void SetLimbTarget(
            in LimbRigSlot slot,
            Vector3 worldPos,
            Quaternion worldRot,
            float posWeight,
            float rotWeight)
        {
            if (!slot.IsValid)
            {
                return;
            }

            slot.Target.SetPositionAndRotation(worldPos, worldRot);
            ApplyLimbTargetWeights(slot, posWeight, rotWeight);
        }

        private static void SetLimbLocalTarget(
            in LimbRigSlot slot,
            Vector3 localPos,
            Quaternion localRot,
            float posWeight,
            float rotWeight)
        {
            if (!slot.IsValid)
            {
                return;
            }

            slot.Target.SetLocalPositionAndRotation(localPos, localRot);
            ApplyLimbTargetWeights(slot, posWeight, rotWeight);
        }

        private static void ApplyLimbTargetWeights(in LimbRigSlot slot, float posWeight, float rotWeight)
        {
            var data = slot.Constraint.data;
            data.targetPositionWeight = Mathf.Clamp01(posWeight);
            data.targetRotationWeight = Mathf.Clamp01(rotWeight);
            slot.Constraint.data = data;
            RefreshConstraintWeight(slot);
        }

        private static void SetLimbHint(in LimbRigSlot slot, Vector3 worldPos, float weight)
        {
            if (!slot.IsValid)
            {
                return;
            }

            slot.Hint.position = worldPos;
            ApplyLimbHintWeight(slot, weight);
        }

        private static void SetLimbLocalHint(in LimbRigSlot slot, Vector3 localPos, float weight)
        {
            if (!slot.IsValid)
            {
                return;
            }

            slot.Hint.localPosition = localPos;
            ApplyLimbHintWeight(slot, weight);
        }

        private static void ApplyLimbHintWeight(in LimbRigSlot slot, float weight)
        {
            var data = slot.Constraint.data;
            data.hintWeight = Mathf.Clamp01(weight);
            slot.Constraint.data = data;
            RefreshConstraintWeight(slot);
        }

        // A constraint with no active influence still costs a solve pass
        private static void RefreshConstraintWeight(in LimbRigSlot slot)
        {
            var data = slot.Constraint.data;
            slot.Constraint.weight =
                (data.targetPositionWeight > 0f || data.targetRotationWeight > 0f || data.hintWeight > 0f) ? 1f : 0f;
        }

        private void OnDestroy()
        {
            if (_scaledAvatar != null)
            {
                Destroy(_scaledAvatar);
            }
        }

        private void OnDrawGizmosSelected()
        {
            DrawCalibratedHandGizmo(_leftArm.TipBone, LeftHandCalibration);
            DrawCalibratedHandGizmo(_rightArm.TipBone, RightHandCalibration);
        }

        private static void DrawCalibratedHandGizmo(Transform handBone, in HandCalibration calibration)
        {
            if (handBone == null || !calibration.IsValid)
            {
                return;
            }

            const float axisLength = 0.12f;
            var origin = handBone.position;
            var canonicalRot = calibration.ToCanonicalRotation(handBone.rotation);

            Gizmos.color = Color.red;
            Gizmos.DrawLine(origin, origin + canonicalRot * Vector3.right * axisLength);

            Gizmos.color = Color.green;
            Gizmos.DrawLine(origin, origin + canonicalRot * Vector3.up * axisLength);

            Gizmos.color = Color.blue;
            Gizmos.DrawLine(origin, origin + canonicalRot * Vector3.forward * axisLength);
        }
    }
}
