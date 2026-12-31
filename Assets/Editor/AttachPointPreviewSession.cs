using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using YARG.Venue.Characters;
using YARG.Venue.Characters.Rigging;
using YARG.Venue.Instruments;
using Object = UnityEngine.Object;
using InstrumentAnchorsComponent = YARG.Venue.Instruments.InstrumentAnchors;

namespace YARG.Editor
{
    /// <summary>
    /// Editor-only preview session shared by every <see cref="VenueCharacterEditor"/> so the ghost instrument and gizmos
    /// survive while a child attach point transform is selected.
    /// </summary>
    internal static class AttachPointPreviewSession
    {
        private const string PREVIEW_OBJECT_PREFIX = "[AttachPointPreview]";

        private static VenueCharacter _sessionCharacter;
        private static InstrumentAttachSlot _sessionSlot;
        private static bool _previewEnabled;
        private static bool _previewHeuristicFallback;
        private static GameObject _previewInstance;
        private static Vector3 _previewBaseScale = Vector3.one;
        private static InstrumentAttachSlot _previewLoadedSlot = (InstrumentAttachSlot) (-1);
        private static GameObject _previewLoadedPrefab;
        private static GameObject _previewPrefabOverride;
        private static bool _hooksInstalled;

        private static GUIStyle _disabledLabelStyle;

        public static VenueCharacter SessionCharacter => _sessionCharacter;
        public static InstrumentAttachSlot SessionSlot => _sessionSlot;
        public static bool PreviewEnabled => _previewEnabled;
        public static bool PreviewHeuristicFallback => _previewHeuristicFallback;

        /// <summary>Instrument prefab the author dragged in; null means the shipped default for the slot.</summary>
        public static GameObject PreviewPrefabOverride => _previewPrefabOverride;

        [InitializeOnLoadMethod]
        private static void InstallHooks()
        {
            if (_hooksInstalled)
            {
                return;
            }

            _hooksInstalled = true;
            Selection.selectionChanged += OnSelectionChanged;
            SceneView.duringSceneGui += OnSceneGui;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            PrefabStage.prefabStageClosing += OnPrefabStageClosing;
            PrefabStage.prefabSaving += OnPrefabSaving;
        }

        public static void Bind(VenueCharacter character)
        {
            if (_sessionCharacter == character)
            {
                return;
            }

            // Called from GUI callbacks; defer destruction to the next editor update.
            DestroyPreview(immediate: false);
            _sessionCharacter = character;
            _sessionSlot = character != null
                ? VenueCharacter.DefaultAttachSlotForCharacterType(character.Type)
                : InstrumentAttachSlot.Guitar;
            _previewEnabled = false;
            _previewHeuristicFallback = false;
        }

        public static void SetSlot(InstrumentAttachSlot slot)
        {
            if (_sessionSlot == slot)
            {
                return;
            }

            _sessionSlot = slot;
            DestroyPreview(immediate: false);
            SceneView.RepaintAll();
        }

        /// <summary>
        /// Sets (or clears, with null) the preview instrument override. A prefab that is not an authored instrument for
        /// <paramref name="slot"/> is refused and the previous preview is kept.
        /// </summary>
        public static bool TrySetPreviewPrefabOverride(
            GameObject prefab,
            InstrumentAttachSlot slot,
            out string reason)
        {
            reason = null;
            if (prefab != null && !TryValidateInstrumentPrefab(prefab, slot, out reason))
            {
                return false;
            }

            _previewPrefabOverride = prefab;
            DestroyPreview(immediate: false);
            return true;
        }

        /// <summary>
        /// Binds the prefab behind the current selection (Project-window asset or scene instance) as the preview
        /// instrument, through the same validation as a drop.
        /// </summary>
        public static bool TryBindPreviewPrefabToSelection(InstrumentAttachSlot slot, out string reason)
        {
            reason = null;

            GameObject selected = Selection.activeGameObject;
            if (selected == null)
            {
                reason = "select an instrument prefab in the Project window, or an instrument instance in the scene, first.";
                return false;
            }

            GameObject prefab;
            if (EditorUtility.IsPersistent(selected))
            {
                string path = AssetDatabase.GetAssetPath(selected);
                prefab = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }
            else
            {
                GameObject instanceRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(selected) ?? selected;
                prefab = PrefabUtility.GetCorrespondingObjectFromSource(instanceRoot);
            }

            if (prefab == null)
            {
                reason = "'" + selected.name + "' is not part of a prefab asset; save it as a prefab first.";
                return false;
            }

            return TrySetPreviewPrefabOverride(prefab, slot, out reason);
        }

        /// <summary>
        /// Refusal test for the preview instrument. Guitar/bass slots need a complete guitar anchor set: the ghost is
        /// mounted through those markers, so a half-wired prefab would preview a lie.
        /// </summary>
        internal static bool TryValidateInstrumentPrefab(
            GameObject prefab,
            InstrumentAttachSlot slot,
            out string reason)
        {
            reason = null;

            string path = AssetDatabase.GetAssetPath(prefab);
            if (string.IsNullOrEmpty(path) ||
                !path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                reason = "it is not a .prefab asset";
                return false;
            }

            var anchors = prefab.GetComponent<InstrumentAnchorsComponent>();
            if (anchors == null)
            {
                reason = "it has no InstrumentAnchors component on its root";
                return false;
            }

            VenueCharacter.CharacterType role;
            switch (slot)
            {
                case InstrumentAttachSlot.Guitar:
                    role = VenueCharacter.CharacterType.Guitar;
                    break;
                case InstrumentAttachSlot.Bass:
                    role = VenueCharacter.CharacterType.Bass;
                    break;
                case InstrumentAttachSlot.VocalsMic:
                    role = VenueCharacter.CharacterType.Vocals;
                    break;
                default:
                    // Nothing mounts an instrument on this slot yet, so any prefab can be previewed
                    return true;
            }

            // The runtime gate requires HandheldHand plus a MountPoint on a mic; the preview is looser so a future
            // microphone subclass with extra markers is still accepted
            if (slot == InstrumentAttachSlot.VocalsMic)
            {
                bool handHeld = anchors is SingleMountInstrumentAnchors ||
                                (anchors is not GuitarInstrumentAnchors &&
                                 anchors.MountKind == InstrumentMountKind.HandheldHand);

                if (!handHeld)
                {
                    reason = "it has no SingleMountInstrumentAnchors component (the " + slot +
                             " slot needs a hand-held instrument with a MountPoint)";
                    return false;
                }

                return true;
            }

            return InstrumentAnchorValidation.TryValidate(prefab, role, out reason);
        }

        public static void SetPreviewEnabled(bool enabled)
        {
            _previewEnabled = enabled;
            if (!enabled)
            {
                DestroyPreview(immediate: false);
            }
        }

        public static void SetPreviewHeuristicFallback(bool heuristic)
        {
            _previewHeuristicFallback = heuristic;
        }

        public static bool HasPreviewPrefab(InstrumentAttachSlot slot)
        {
            return TryResolvePreviewPrefab(slot, out _);
        }

        internal static bool TryResolvePreviewPrefab(InstrumentAttachSlot slot, out GameObject prefab)
        {
            // An override that no longer validates for this slot (the author switched slots) falls back to the shipped
            // default instead of mounting a guitar onto a microphone slot.
            if (_previewPrefabOverride != null && TryValidateInstrumentPrefab(_previewPrefabOverride, slot, out _))
            {
                prefab = _previewPrefabOverride;
                return true;
            }

            string resourcePath = slot switch
            {
                InstrumentAttachSlot.Guitar => "Instruments/Guitar/DefaultGuitar",
                InstrumentAttachSlot.Bass => "Instruments/Bass/DefaultBass",
                InstrumentAttachSlot.VocalsMic => "Animations/Vocals/Microphone",
                _ => null,
            };

            prefab = resourcePath != null ? Resources.Load<GameObject>(resourcePath) : null;
            return prefab != null;
        }

        private static void OnSelectionChanged()
        {
            if (_sessionCharacter == null)
            {
                return;
            }

            var active = Selection.activeTransform;

            // Keep the ghost alive when nothing is selected (clicking empty Scene View space) or when the
            // selection is still anywhere inside the character's prefab root, so the author can look at the
            // preview without losing it.
            bool stillInside = active == null ||
                               active == _sessionCharacter.transform ||
                               active.IsChildOf(_sessionCharacter.transform.root);

            if (!stillInside)
            {
                DestroyPreview(immediate: false);
                _sessionCharacter = null;
                _previewEnabled = false;
                _previewHeuristicFallback = false;
            }
        }

        private static void OnSceneGui(SceneView sceneView)
        {
            if (_sessionCharacter == null)
            {
                return;
            }

            if (EditorUtility.IsPersistent(_sessionCharacter))
            {
                DestroyPreview(immediate: false);
                _sessionCharacter = null;
                return;
            }

            DrawAttachPointGizmos(_sessionCharacter);

            if (_previewEnabled)
            {
                UpdatePreview(_sessionCharacter);
            }
        }

        private static void DrawAttachPointGizmos(VenueCharacter character)
        {
            var points = character.InstrumentAttachPoints;
            if (points == null)
            {
                return;
            }

            for (int i = 0; i < points.Count; i++)
            {
                var entry = points[i];
                if (entry.Point == null)
                {
                    continue;
                }

                var position = entry.Point.position;
                var rotation = entry.Point.rotation;
                const float axisLength = 0.1f;

                var previousColor = Handles.color;
                Handles.color = Color.red;
                Handles.DrawLine(position, position + rotation * (Vector3.right * axisLength));
                Handles.color = Color.green;
                Handles.DrawLine(position, position + rotation * (Vector3.up * axisLength));
                Handles.color = Color.blue;
                Handles.DrawLine(position, position + rotation * (Vector3.forward * axisLength));
                Handles.color = previousColor;

                string label = $"{entry.Slot} ({entry.ClampedScale:0.00}x){(entry.Enabled ? string.Empty : " [disabled]")}";
                var style = entry.Enabled ? GUI.skin.label : DisabledLabelStyle;
                Handles.Label(position + rotation * (Vector3.up * 0.03f), label, style);
            }
        }

        private static GUIStyle DisabledLabelStyle
        {
            get
            {
                if (_disabledLabelStyle == null)
                {
                    _disabledLabelStyle = new GUIStyle(GUI.skin.label)
                    {
                        normal = { textColor = Color.gray },
                    };
                }

                return _disabledLabelStyle;
            }
        }

        private static void UpdatePreview(VenueCharacter character)
        {
            if (!TryResolvePreviewPrefab(_sessionSlot, out var prefab))
            {
                DestroyPreview(immediate: false);
                return;
            }

            if (_previewInstance == null || _previewLoadedSlot != _sessionSlot || _previewLoadedPrefab != prefab)
            {
                DestroyPreview(immediate: false);
                _previewInstance = CreatePreviewInstance(prefab, character);
                _previewLoadedSlot = _sessionSlot;
                _previewLoadedPrefab = prefab;
            }

            if (_previewInstance == null)
            {
                return;
            }

            var anchors = _previewInstance.GetComponent<InstrumentAnchorsComponent>();
            var mountPoint = anchors != null ? anchors.MountPoint : null;

            InstrumentAttachPoint entry = default;
            bool hasAuthoredEntry = !_previewHeuristicFallback &&
                                    character.TryGetInstrumentAttachPoint(_sessionSlot, out entry) &&
                                    entry.Point != null;

            bool mounted = true;
            if (hasAuthoredEntry)
            {
                float effectiveScale = entry.ResolveEffectiveScale(anchors);
                CharacterRigController.AlignInstrumentToTarget(
                    _previewInstance.transform,
                    mountPoint,
                    entry.Point,
                    Vector3.zero,
                    Vector3.zero,
                    _previewBaseScale,
                    effectiveScale);
            }
            else if (TryComputeHeuristicTarget(character, _sessionSlot, out var target, out var posOffset, out var eulerOffset))
            {
                CharacterRigController.AlignInstrumentToTarget(
                    _previewInstance.transform,
                    mountPoint,
                    target,
                    posOffset,
                    eulerOffset,
                    _previewBaseScale,
                    1f);
            }
            else
            {
                mounted = false;
            }

            _previewInstance.SetActive(mounted);
        }

        private static GameObject CreatePreviewInstance(GameObject prefab, VenueCharacter character)
        {
            var instance = Object.Instantiate(prefab);
            instance.name = $"{PREVIEW_OBJECT_PREFIX} {prefab.name}";
            instance.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild | HideFlags.NotEditable;

            // The ghost lives at the scene root while the runtime instrument is a child of the character, so fold the
            // character's scale in here: the ghost's lossy scale must equal the runtime instrument's
            // (character.lossyScale * authored local scale), or a scaled character previews a differently sized rig.
            _previewBaseScale = character != null
                ? Vector3.Scale(instance.transform.localScale, character.transform.lossyScale)
                : instance.transform.localScale;

            // Object.Instantiate drops the ghost into the active scene. While authoring in Prefab Mode the active
            // scene is not the Prefab Stage scene, so the ghost would be invisible in the Scene View. Move it into
            // the character's scene so it renders wherever the character is being authored.
            var characterScene = character != null ? character.gameObject.scene : default;
            if (instance.scene != characterScene)
            {
                SceneManager.MoveGameObjectToScene(instance, characterScene);
            }

            foreach (var transform in instance.GetComponentsInChildren<Transform>(true))
            {
                transform.gameObject.hideFlags = instance.hideFlags;
            }

            foreach (var behaviour in instance.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour is InstrumentAnchorsComponent)
                {
                    continue;
                }

                behaviour.enabled = false;
            }

            foreach (var collider in instance.GetComponentsInChildren<Collider>(true))
            {
                collider.enabled = false;
            }

            return instance;
        }

        private static bool TryComputeHeuristicTarget(
            VenueCharacter character,
            InstrumentAttachSlot slot,
            out Transform target,
            out Vector3 posOffset,
            out Vector3 eulerOffset)
        {
            target = null;
            posOffset = Vector3.zero;
            eulerOffset = Vector3.zero;

            var animator = character.GetComponent<Animator>();

            switch (slot)
            {
                case InstrumentAttachSlot.Guitar:
                case InstrumentAttachSlot.Bass:
                {
                    float referenceTorsoHeight = GuitarInstrumentAnchors.DefaultReferenceTorsoHeight;
                    if (TryResolvePreviewPrefab(slot, out var prefab))
                    {
                        var guitarAnchors = prefab.GetComponent<GuitarInstrumentAnchors>();
                        if (guitarAnchors != null)
                        {
                            referenceTorsoHeight = guitarAnchors.EffectiveReferenceTorsoHeight;
                        }
                    }

                    return GuitarInstrumentAnchors.TryComputeDefaultMount(
                        animator, referenceTorsoHeight, out _, out target, out posOffset, out eulerOffset);
                }
                case InstrumentAttachSlot.VocalsMic:
                case InstrumentAttachSlot.DrumstickRight:
                case InstrumentAttachSlot.DrumstickLeft:
                {
                    if (animator != null && animator.isHuman)
                    {
                        bool isLeft = slot == InstrumentAttachSlot.DrumstickLeft;
                        target = animator.GetBoneTransform(isLeft
                            ? HumanBodyBones.LeftHand
                            : HumanBodyBones.RightHand);
                        return target != null;
                    }

                    return false;
                }
                default:
                    return false;
            }
        }

        private static void DestroyPreview(bool immediate)
        {
            var instance = _previewInstance;
            _previewInstance = null;
            _previewLoadedSlot = (InstrumentAttachSlot) (-1);
            _previewLoadedPrefab = null;

            if (instance == null)
            {
                return;
            }

            if (immediate)
            {
                Object.DestroyImmediate(instance);
                return;
            }

            // DestroyImmediate is not permitted inside GUI callbacks; defer to the next editor update.
            EditorApplication.delayCall += () =>
            {
                if (instance != null)
                {
                    Object.DestroyImmediate(instance);
                }
            };
        }

        private static void OnBeforeAssemblyReload()
        {
            DestroyPreview(immediate: true);
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                DestroyPreview(immediate: true);
            }
        }

        private static void OnPrefabSaving(GameObject prefabRoot)
        {
            // The ghost is only a view of the asset, never part of it: drop it so a save cannot carry any editor-only
            // object over the asset. UpdatePreview rebuilds it on the next repaint.
            DestroyPreview(immediate: true);
        }

        private static void OnPrefabStageClosing(PrefabStage stage)
        {
            // The VenueCharacter is not necessarily the prefab root (it is usually a child), so match the subtree.
            if (_sessionCharacter != null && stage != null && stage.prefabContentsRoot != null &&
                (_sessionCharacter.gameObject == stage.prefabContentsRoot ||
                 _sessionCharacter.transform.IsChildOf(stage.prefabContentsRoot.transform)))
            {
                DestroyPreview(immediate: true);
                _sessionCharacter = null;
                _previewEnabled = false;
                _previewHeuristicFallback = false;
            }
        }
    }
}
