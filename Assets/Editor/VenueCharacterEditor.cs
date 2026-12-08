using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using YARG.Venue.Characters;

namespace YARG.Editor
{
    /// <summary>
    /// Inspector half of the attach-point authoring tools: entry validation, the heuristic seed button, the preview
    /// instrument picker and the Scene View move/rotate handles. The ghost instrument itself lives in
    /// <see cref="AttachPointPreviewSession"/> so it survives while a child attach point transform is selected.
    /// </summary>
    // editorForChildClasses: VRMCharacter derives from VenueCharacter and has no editor of its own, and VRM
    // prefabs are the primary authoring target - without this the attach-point tooling never shows up on them.
    [CustomEditor(typeof(VenueCharacter), editorForChildClasses: true)]
    public sealed partial class VenueCharacterEditor : UnityEditor.Editor
    {
        private bool _foldout = true;

        private void OnEnable()
        {
            _foldout = true;
        }

        public override void OnInspectorGUI()
        {
            EditorGUI.BeginChangeCheck();
            DrawDefaultInspector();
            if (EditorGUI.EndChangeCheck())
            {
                // Scale / Enabled edits in the default inspector must refresh the ghost preview immediately.
                SceneView.RepaintAll();
            }

            var character = target as VenueCharacter;
            if (character == null)
            {
                return;
            }

            EditorGUILayout.Space();
            _foldout = EditorGUILayout.Foldout(_foldout, "Instrument Attach Points (Optional)", true);
            if (!_foldout)
            {
                return;
            }

            DrawValidation(character);

            if (EditorUtility.IsPersistent(character))
            {
                EditorGUILayout.HelpBox(
                    "Open this prefab in Prefab Mode (or select a scene instance) to seed attach points, " +
                    "preview a default instrument, and edit the attach point with Scene View handles.",
                    MessageType.Info);
                return;
            }

            DrawAuthoringControls(character);
        }

        private static void DrawValidation(VenueCharacter character)
        {
            var points = character.InstrumentAttachPoints;
            if (points == null || points.Count == 0)
            {
                return;
            }

            if (character is VRMCharacter { UseCustomAnimations: true })
            {
                EditorGUILayout.HelpBox(
                    "UseCustomAnimations is enabled on this character. Attach points are ignored at runtime " +
                    "because custom-animated characters skip CharacterRigController and default instrument mounting.",
                    MessageType.Info);
            }

            var seen = new HashSet<InstrumentAttachSlot>();
            for (int i = 0; i < points.Count; i++)
            {
                var entry = points[i];
                if (entry.Point == null)
                {
                    EditorGUILayout.HelpBox(
                        $"Attach point [{i}] ({entry.Slot}) has no Point assigned and will be ignored.",
                        MessageType.Warning);
                    continue;
                }

                if (!entry.Point.IsChildOf(character.transform))
                {
                    EditorGUILayout.HelpBox(
                        $"Attach point [{i}] ({entry.Slot}) '{entry.Point.name}' is not a child of this character " +
                        "and will be ignored at runtime.",
                        MessageType.Warning);
                }

                if (entry.Enabled && !seen.Add(entry.Slot))
                {
                    EditorGUILayout.HelpBox(
                        $"Attach point [{i}] ({entry.Slot}) duplicates an earlier enabled entry for the same slot. " +
                        "The first enabled entry wins at runtime.",
                        MessageType.Warning);
                }

                if (!InstrumentAttachPoint.IsHandheldFallbackSlot(entry.Slot) && entry.ClampedScale != 1f)
                {
                    EditorGUILayout.HelpBox(
                        $"Attach point [{i}] ({entry.Slot}) is a stage-fixed slot; Scale is ignored for " +
                        "StageFixed instruments.",
                        MessageType.Warning);
                }
            }
        }

        private void DrawAuthoringControls(VenueCharacter character)
        {
            AttachPointPreviewSession.Bind(character);

            var slot = AttachPointPreviewSession.SessionSlot;

            EditorGUI.BeginChangeCheck();
            var newSlot = (InstrumentAttachSlot) EditorGUILayout.EnumPopup("Target Slot", slot);
            if (EditorGUI.EndChangeCheck())
            {
                AttachPointPreviewSession.SetSlot(newSlot);
                slot = newSlot;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Create / Reset from Heuristic"))
                {
                    SeedAttachPoint(character, slot);
                }

                bool hasEntry = TryGetEntry(character, slot, out var existingEntry);
                using (new EditorGUI.DisabledScope(!hasEntry || existingEntry.Point == null))
                {
                    if (GUILayout.Button("Select Attach Point") && existingEntry.Point != null)
                    {
                        Selection.activeObject = existingEntry.Point;
                        EditorGUIUtility.PingObject(existingEntry.Point);
                    }
                }
            }

            EditorGUILayout.Space();

            bool previewEnabled = AttachPointPreviewSession.PreviewEnabled;
            EditorGUI.BeginChangeCheck();
            previewEnabled = EditorGUILayout.Toggle("Preview Default Instrument", previewEnabled);
            if (EditorGUI.EndChangeCheck())
            {
                AttachPointPreviewSession.SetPreviewEnabled(previewEnabled);
                SceneView.RepaintAll();
            }

            if (previewEnabled)
            {
                DrawPreviewInstrumentField(slot);

                bool heuristic = AttachPointPreviewSession.PreviewHeuristicFallback;
                EditorGUI.BeginChangeCheck();
                heuristic = EditorGUILayout.Toggle("Show Heuristic Fallback", heuristic);
                if (EditorGUI.EndChangeCheck())
                {
                    AttachPointPreviewSession.SetPreviewHeuristicFallback(heuristic);
                    SceneView.RepaintAll();
                }

                if (!AttachPointPreviewSession.HasPreviewPrefab(slot))
                {
                    EditorGUILayout.HelpBox(
                        $"No default instrument prefab is registered for the {slot} slot yet, so nothing is previewed.",
                        MessageType.Info);
                }
            }
        }

        private void DrawPreviewInstrumentField(InstrumentAttachSlot slot)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Preview Instrument", EditorStyles.miniBoldLabel);

            EditorGUI.BeginChangeCheck();
            var prefab = (GameObject) EditorGUILayout.ObjectField(
                "Instrument Prefab (override)", AttachPointPreviewSession.PreviewPrefabOverride,
                typeof(GameObject), false);
            if (EditorGUI.EndChangeCheck())
            {
                if (AttachPointPreviewSession.TrySetPreviewPrefabOverride(prefab, slot, out string reason))
                {
                    SceneView.RepaintAll();
                }
                else
                {
                    EditorRefusalDialog.Show(
                        "Instrument Refused",
                        $"Cannot preview '{prefab.name}' for the {slot} slot: {reason}.\n\n" +
                        "The previously previewed instrument is unchanged.");
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Bind Preview Instrument to Selected"))
                {
                    if (AttachPointPreviewSession.TryBindPreviewPrefabToSelection(slot, out string reason))
                    {
                        SceneView.RepaintAll();
                    }
                    else
                    {
                        EditorRefusalDialog.Show(
                            "Instrument Refused",
                            $"Cannot bind the selected object as the preview instrument: {reason}");
                    }
                }

                using (new EditorGUI.DisabledScope(AttachPointPreviewSession.PreviewPrefabOverride == null))
                {
                    if (GUILayout.Button("Use Shipped Default", GUILayout.Width(140f)))
                    {
                        AttachPointPreviewSession.TrySetPreviewPrefabOverride(null, slot, out _);
                        SceneView.RepaintAll();
                    }
                }
            }

            var active = AttachPointPreviewSession.PreviewPrefabOverride;
            EditorGUILayout.LabelField(
                active != null
                    ? active.name + " (override)"
                    : "Shipped default for the " + slot + " slot",
                EditorStyles.wordWrappedMiniLabel);
        }

        private void OnSceneGUI()
        {
            var character = target as VenueCharacter;
            if (character == null || EditorUtility.IsPersistent(character))
            {
                return;
            }

            AttachPointPreviewSession.Bind(character);
            if (AttachPointPreviewSession.SessionCharacter != character)
            {
                return;
            }

            var slot = AttachPointPreviewSession.SessionSlot;
            if (!TryGetEntry(character, slot, out var entry) || entry.Point == null || !entry.Enabled)
            {
                return;
            }

            var point = entry.Point;

            if (Tools.current == Tool.Move)
            {
                EditorGUI.BeginChangeCheck();
                var newPosition = Handles.PositionHandle(point.position, point.rotation);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(point, "Move Instrument Attach Point");
                    point.position = newPosition;
                    EditorUtility.SetDirty(point);
                }
            }
            else if (Tools.current == Tool.Rotate)
            {
                EditorGUI.BeginChangeCheck();
                var newRotation = Handles.RotationHandle(point.rotation, point.position);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(point, "Rotate Instrument Attach Point");
                    point.rotation = newRotation;
                    EditorUtility.SetDirty(point);
                }
            }
        }
    }
}
