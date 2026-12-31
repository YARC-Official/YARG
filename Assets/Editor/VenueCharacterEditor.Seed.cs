using UnityEditor;
using UnityEngine;
using YARG.Venue.Characters;
using YARG.Venue.Characters.Rigging;
using YARG.Venue.Instruments;

namespace YARG.Editor
{
    public sealed partial class VenueCharacterEditor : UnityEditor.Editor
    {
        // ------------------------------------------------------------------
        // Seeding
        // ------------------------------------------------------------------

        private static void SeedAttachPoint(VenueCharacter character, InstrumentAttachSlot slot)
        {
            var animator = character.GetComponent<Animator>();

            if (TryGetEntry(character, slot, out var existing))
            {
                if (existing.Point != null)
                {
                    var parent = ResolveSeedParent(character, animator, slot);
                    if (parent != null && existing.Point.parent != parent)
                    {
                        Undo.SetTransformParent(existing.Point, parent, "Reparent Instrument Attach Point");
                    }

                    SeedLocalPose(existing.Point, animator, slot);
                    MarkTransformDirty(existing.Point);

                    // Re-enable the entry so "Create / Reset from Heuristic" always leaves a usable attach point.
                    SetEntryEnabled(character, slot);
                    return;
                }

                // The entry exists but has no Point assigned; create one and wire it up.
                var replacement = CreateSeedPoint(character, animator, slot);
                var serialized = new SerializedObject(character);
                var list = serialized.FindProperty("_instrumentAttachPoints");
                if (list == null)
                {
                    Debug.LogError("Could not find _instrumentAttachPoints on VenueCharacter.");
                    return;
                }

                for (int i = 0; i < list.arraySize; i++)
                {
                    var element = list.GetArrayElementAtIndex(i);
                    if (element.FindPropertyRelative("Slot").intValue != (int) slot)
                    {
                        continue;
                    }

                    element.FindPropertyRelative("Enabled").boolValue = true;
                    element.FindPropertyRelative("Point").objectReferenceValue = replacement.transform;
                    element.FindPropertyRelative("_initialized").boolValue = true;
                    serialized.ApplyModifiedProperties();
                    return;
                }

                return;
            }

            var go = CreateSeedPoint(character, animator, slot);

            var newSerialized = new SerializedObject(character);
            var newList = newSerialized.FindProperty("_instrumentAttachPoints");
            if (newList == null)
            {
                Debug.LogError("Could not find _instrumentAttachPoints on VenueCharacter.");
                return;
            }

            newList.arraySize++;
            var newElement = newList.GetArrayElementAtIndex(newList.arraySize - 1);
            newElement.FindPropertyRelative("Enabled").boolValue = true;
            newElement.FindPropertyRelative("Slot").intValue = (int) slot;
            newElement.FindPropertyRelative("Point").objectReferenceValue = go.transform;
            newElement.FindPropertyRelative("Scale").floatValue = 1f;
            newElement.FindPropertyRelative("_initialized").boolValue = true;
            newSerialized.ApplyModifiedProperties();
        }

        private static GameObject CreateSeedPoint(VenueCharacter character, Animator animator, InstrumentAttachSlot slot)
        {
            var seedParent = ResolveSeedParent(character, animator, slot);
            var go = new GameObject($"AttachPoint_{slot}");
            Undo.RegisterCreatedObjectUndo(go, "Create Instrument Attach Point");

            if (seedParent != null)
            {
                Undo.SetTransformParent(go.transform, seedParent, "Parent Instrument Attach Point");
            }

            SeedLocalPose(go.transform, animator, slot);
            MarkTransformDirty(go.transform);
            return go;
        }

        private static Transform ResolveSeedParent(VenueCharacter character, Animator animator, InstrumentAttachSlot slot)
        {
            if (animator != null && animator.isHuman)
            {
                var bone = slot switch
                {
                    InstrumentAttachSlot.Guitar or InstrumentAttachSlot.Bass =>
                        animator.GetBoneTransform(HumanBodyBones.UpperChest)
                        ?? animator.GetBoneTransform(HumanBodyBones.Chest)
                        ?? animator.GetBoneTransform(HumanBodyBones.Spine),
                    InstrumentAttachSlot.VocalsMic or InstrumentAttachSlot.DrumstickRight =>
                        animator.GetBoneTransform(HumanBodyBones.RightHand),
                    InstrumentAttachSlot.DrumstickLeft =>
                        animator.GetBoneTransform(HumanBodyBones.LeftHand),
                    InstrumentAttachSlot.DrumSeat =>
                        animator.GetBoneTransform(HumanBodyBones.Hips),
                    InstrumentAttachSlot.Keys =>
                        animator.GetBoneTransform(HumanBodyBones.UpperChest)
                        ?? animator.GetBoneTransform(HumanBodyBones.Chest),
                    _ => null,
                };

                if (bone != null)
                {
                    return bone;
                }
            }

            return character.transform;
        }

        private static void SeedLocalPose(Transform point, Animator animator, InstrumentAttachSlot slot)
        {
            Vector3 localPosition = Vector3.zero;
            Quaternion localRotation = Quaternion.identity;

            switch (slot)
            {
                case InstrumentAttachSlot.Guitar:
                case InstrumentAttachSlot.Bass:
                {
                    float referenceTorsoHeight = GuitarInstrumentAnchors.DefaultReferenceTorsoHeight;
                    if (AttachPointPreviewSession.TryResolvePreviewPrefab(slot, out var prefab))
                    {
                        var guitarAnchors = prefab.GetComponent<GuitarInstrumentAnchors>();
                        if (guitarAnchors != null)
                        {
                            referenceTorsoHeight = guitarAnchors.EffectiveReferenceTorsoHeight;
                        }
                    }

                    if (GuitarInstrumentAnchors.TryComputeDefaultMount(
                            animator, referenceTorsoHeight, out _, out var mountBoneTransform, out var posOffset, out _))
                    {
                        // posOffset is in the mount bone's frame, in world meters, and the runtime applies it on top of
                        // the bone's world rotation. localPosition is in the parent's units instead: a VRM 0.x armature
                        // scales its bones down (0.01), which would otherwise shrink the whole offset into the bone.
                        var parent = point.parent;
                        localPosition = parent != null && mountBoneTransform != null
                            ? parent.InverseTransformVector(mountBoneTransform.rotation * posOffset)
                            : posOffset;
                    }

                    localRotation = Quaternion.identity;
                    break;
                }
                case InstrumentAttachSlot.VocalsMic:
                case InstrumentAttachSlot.DrumstickRight:
                case InstrumentAttachSlot.DrumstickLeft:
                {
                    bool isLeft = slot == InstrumentAttachSlot.DrumstickLeft;
                    if (animator != null && animator.isHuman && point.parent != null)
                    {
                        var calibration = HandAxisCalibration.Capture(animator, isLeft);
                        if (calibration.IsValid)
                        {
                            var canonicalWorld = calibration.ToCanonicalRotation(point.parent.rotation);
                            localRotation = Quaternion.Inverse(point.parent.rotation) * canonicalWorld;
                        }
                    }

                    break;
                }
                case InstrumentAttachSlot.DrumSeat:
                    localPosition = new Vector3(0f, -0.05f, 0f);
                    break;
                case InstrumentAttachSlot.Keys:
                default:
                    break;
            }

            // Recorded so "Create / Reset from Heuristic" on an existing attach point is undoable.
            Undo.RecordObject(point, "Reset Instrument Attach Point Pose");
            point.localPosition = localPosition;
            point.localRotation = localRotation;
        }

        private static void SetEntryEnabled(VenueCharacter character, InstrumentAttachSlot slot)
        {
            var serialized = new SerializedObject(character);
            var list = serialized.FindProperty("_instrumentAttachPoints");
            if (list == null)
            {
                return;
            }

            for (int i = 0; i < list.arraySize; i++)
            {
                var element = list.GetArrayElementAtIndex(i);
                if (element.FindPropertyRelative("Slot").intValue != (int) slot)
                {
                    continue;
                }

                element.FindPropertyRelative("Enabled").boolValue = true;
                element.FindPropertyRelative("_initialized").boolValue = true;
                serialized.ApplyModifiedProperties();
                return;
            }
        }

        private static void MarkTransformDirty(Transform point)
        {
            EditorUtility.SetDirty(point);

            // Scene instances need the modification recorded on the prefab instance; Prefab Mode edits the asset directly.
            if (PrefabUtility.IsPartOfPrefabInstance(point))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(point);
            }
        }

        internal static bool TryGetEntry(VenueCharacter character, InstrumentAttachSlot slot, out InstrumentAttachPoint entry)
        {
            var points = character.InstrumentAttachPoints;
            if (points != null)
            {
                for (int i = 0; i < points.Count; i++)
                {
                    if (points[i].Slot == slot)
                    {
                        entry = points[i];
                        return true;
                    }
                }
            }

            entry = default;
            return false;
        }
    }
}
