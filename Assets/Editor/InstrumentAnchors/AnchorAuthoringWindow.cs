using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using YARG.Venue.Characters;
using YARG.Venue.Characters.Rigging;
using YARG.Venue.Instruments;
using InstrumentAnchorsComponent = YARG.Venue.Instruments.InstrumentAnchors;
using Object = UnityEngine.Object;

namespace YARG.Editor.InstrumentAnchors
{
    /// <summary>
    /// Instrument anchor authoring panel. In Play Mode it assembles the character through the real
    /// <see cref="CharacterAssembler"/> pipeline with the prefab being authored mounted on it, so the markers the
    /// author drags are the exact transforms the rig is solving against and every measurement is read off the posed
    /// rig instead of predicted. Nothing here re-implements a runtime solver.
    /// </summary>
    public sealed class AnchorAuthoringWindow : EditorWindow
    {
        private const string PREVIEW_ROOT_NAME = "[AnchorAuthoring] Preview";
        private const string PREVIEW_SLOT_NAME = "[AnchorAuthoring] Slot";
        private const string GHOST_NAME         = "[AnchorAuthoring] Instrument Ghost";
        private const string ANCHORS_NODE_NAME  = "Anchors";

        private const float FRET_MIN     = 1f;
        private const float FRET_MAX     = 20f;
        private const float DEFAULT_FRET = 5f;

        /// <summary>Warn threshold for the fret-1 target, mirrored for the readout: the runtime scales to this ratio.</summary>
        private const float REACH_RATIO_WARN = InstrumentReachSolver.REACH_LIMIT;

        /// <summary>Mirror of <c>CharacterAssembler.MIN_REACH_SHRINK</c> (private) so the readout can flag the floor.</summary>
        private const float REACH_SHRINK_FLOOR = 0.75f;

        private const float RIGHT_ARM_RATIO_WARN = 0.9f;

        /// <summary>|fingers . neck axis| beyond this reads as "fingers not square to the neck".</summary>
        private const float FRAME_TOLERANCE = 0.25f;

        private static readonly string[] PROTECTED_PREFABS =
        {
            "Assets/Resources/Instruments/Guitar/DefaultGuitar.prefab",
            "Assets/Resources/Instruments/Bass/DefaultBass.prefab",
            "Assets/Authoring/Instruments/JohnnysAxe/JohnnysAxe.prefab",
        };

        // Only the roles CharacterAssembler has a runtime instrument consumer for
        private static readonly VenueCharacter.CharacterType[] ROLES =
        {
            VenueCharacter.CharacterType.Guitar,
            VenueCharacter.CharacterType.Bass,
            VenueCharacter.CharacterType.Vocals,
        };

        private static readonly string[] ROLE_LABELS = { "Guitar", "Bass", "Vocals" };

        // Neutral starting guesses a human then drags into place: the tool classifies no mesh, so nothing here
        // pretends to know where this particular instrument's board is (Plan 06 §2.3).
        private static readonly Vector3 MOUNT_POINT_POSITION  = new Vector3(0f, 0f, 0.20f);
        private static readonly Vector3 FRET_ONE_POSITION     = new Vector3(0f, 0f, -0.15f);
        private static readonly Vector3 FRET_TWENTY_POSITION  = new Vector3(0f, 0f, 0.35f);
        private static readonly Vector3 STRUM_TARGET_POSITION = new Vector3(0f, 0.05f, 0.55f);
        private static readonly Vector3 LEFT_ELBOW_POSITION   = new Vector3(-0.10f, -0.10f, -0.10f);
        private static readonly Vector3 RIGHT_ELBOW_POSITION  = new Vector3(0.10f, -0.10f, 0.55f);
        private static readonly Vector3 MIC_MOUNT_POSITION    = new Vector3(0f, 0f, -0.02f);

        private GameObject _instrumentPrefab;
        private GameObject _characterPrefab;
        private string     _characterError;
        private float      _fret = DEFAULT_FRET;
        private Vector2    _scroll;
        private VenueCharacter.CharacterType _role = VenueCharacter.CharacterType.Guitar;

        // The preview is tracked by reference: FindObjectsByType skips HideFlags.DontSave objects
        private GameObject                  _previewRoot;
        private VenueCharacter              _previewCharacter;
        private InstrumentAnchorsComponent  _previewAnchors;
        private GuitarInstrumentAnchors     _previewGuitar;
        private string                      _previewError;

        // What the preview was last built (or refused) for, so a target change while playing rebuilds exactly once
        private string _previewStateKey;
        private bool   _previewHideFlagsPending;

        // Edit Mode scratch instance of the instrument prefab: the mesh to place markers against. The gizmo overlay
        // (AnchorAuthoringGizmos) draws on it, the markers are dragged with Unity's own tools, and bake writes the
        // poses back to the prefab. Tracked by the prefab it was spawned from so a prefab change rebuilds it.
        private GameObject                 _editGhost;
        private GameObject                 _editGhostPrefab;
        private string                     _editGhostName;
        private InstrumentAnchorsComponent _editGhostAnchors;
        private bool                       _showGhost = true;

        // The reference body the ghost hangs on, so markers are placed against an actual hang position instead
        // of a floating mesh. Stringed instruments end up riding the Hips at runtime, and the body labels say so.
        private GameObject _ghostBody;
        private Transform  _ghostMountAnchor;
        private Transform  _ghostWristAnchor;
        private Vector3    _ghostBaseScale = Vector3.one;
        private bool       _showBody = true;

        /// <summary>
        /// Snapshot of the live rig readouts; every value comes from the posed Play Mode preview. See
        /// <see cref="TryMeasure"/> for how each one is derived.
        /// </summary>
        public struct Measurements
        {
            public bool  HasLeftArm;
            public float FretOneDistance;
            public float FretOneReach;
            public float FretOneRatio;

            public float AuthoredScale;
            public float AppliedScale;
            public float NeckUpAngle;
            public float StrumRightY;

            public bool  HasRightArm;
            public float RightArmExtension;
            public float RightArmRatio;

            public bool  HasWristBend;
            public float LeftWristBend;

            public float FretOneFingersDotNeck;
            public float FretOnePalmDotFace;
            public float FretTwentyFingersDotNeck;
            public float FretTwentyPalmDotFace;
            public float StrumFingersDotNeck;
            public float StrumPalmDotFace;

            public float ReferenceTorsoHeight;
            public float MountToFretOneDistance;
        }

        public static AnchorAuthoringWindow ShowWindow() => GetWindow<AnchorAuthoringWindow>("Instrument Anchors");

        /// <summary>
        /// Sets everything the tool authors from. The preview rebuilds itself on the next editor tick while playing.
        /// </summary>
        public void SetTargets(GameObject characterPrefab, GameObject instrumentPrefab,
            VenueCharacter.CharacterType role)
        {
            _characterPrefab = null;
            _characterError = null;
            TrySetCharacterPrefab(characterPrefab);

            _instrumentPrefab = instrumentPrefab;
            _role = role;
            Repaint();
        }

        private void OnEnable()
        {
            EditorApplication.update += OnEditorUpdate;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            AssemblyReloadEvents.beforeAssemblyReload += DestroyAll;
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= DestroyAll;
            DestroyAll();
        }

        private void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            // Nothing of ours may survive a mode change - both roots are generated dirt
            DestroyAll();
            Repaint();
        }

        private void OnEditorUpdate()
        {
            if (!EditorApplication.isPlaying)
            {
                // Idempotent re-hang: dragging MountPoint slides the instrument around the body live
                HangGhostIfPossible();
                return;
            }

            if (NeedsPreviewRebuild())
            {
                RebuildPreview();
            }

            // RigBuilder generates graph object children on its first evaluation, which is after the build returns
            if (_previewHideFlagsPending)
            {
                _previewHideFlagsPending = false;
                if (_previewRoot != null)
                {
                    SetDontSaveRecursive(_previewRoot);
                }
            }

            Repaint();
        }

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            EditorGUILayout.LabelField("Authoring Target", EditorStyles.boldLabel);
            DrawTargetFields();
            EditorGUILayout.Space();
            DrawPreviewSection();
            EditorGUILayout.Space();
            DrawPrefabActions();
            EditorGUILayout.Space();
            DrawMeasurements();

            EditorGUILayout.EndScrollView();
        }

        /// <summary>
        /// Assembles a fresh preview of the current prefab/role/character. Play Mode only: <c>RigBuilder</c> evaluates
        /// in the player loop, so posing a body in Edit Mode is not possible.
        /// </summary>
        public void RebuildPreview()
        {
            if (!EditorApplication.isPlaying)
            {
                return;
            }

            DestroyPreview();
            _previewError = null;

            if (_instrumentPrefab == null || _characterPrefab == null)
            {
                return;
            }

            _previewStateKey = PreviewStateKey();

            // The synthetic slot is a real VenueCharacter carrying only the role: CharacterAssembler instantiates the
            // character into the slot's parent, which is why the slot hangs off our own root instead of the scene.
            _previewRoot = new GameObject(PREVIEW_ROOT_NAME) { hideFlags = HideFlags.DontSave };

            var slotObject = new GameObject(PREVIEW_SLOT_NAME) { hideFlags = HideFlags.DontSave };
            slotObject.transform.SetParent(_previewRoot.transform, false);
            var slot = slotObject.AddComponent<VenueCharacter>();
            slot.Type = _role;

            _previewCharacter = CharacterAssembler.Assemble(_characterPrefab, slot, _instrumentPrefab);
            if (_previewCharacter == null)
            {
                DestroyPreview();
                _previewError = $"CharacterAssembler refused '{_characterPrefab.name}' for the {_role} slot. Check the " +
                    "console: the role needs a default animation controller and a humanoid rig.";
                return;
            }

            SetDontSaveRecursive(_previewCharacter.gameObject);
            _previewHideFlagsPending = true;

            _previewAnchors = _previewCharacter.GetComponentInChildren<InstrumentAnchorsComponent>(true);
            _previewGuitar = _previewAnchors as GuitarInstrumentAnchors;

            ApplyFret();
        }

        public void DestroyPreview()
        {
            if (_previewRoot != null)
            {
                if (Application.isPlaying)
                {
                    Object.Destroy(_previewRoot);
                }
                else
                {
                    Object.DestroyImmediate(_previewRoot);
                }
            }

            _previewRoot = null;
            _previewCharacter = null;
            _previewAnchors = null;
            _previewGuitar = null;
            _previewStateKey = null;
            _previewHideFlagsPending = false;
        }

        /// <summary>
        /// Adds the anchor marker set to the instrument prefab asset when it has none yet. Works in Edit Mode and Play
        /// Mode, because it edits the asset through <see cref="PrefabUtility.LoadPrefabContents(string)"/>.
        /// </summary>
        public void ScaffoldAnchors()
        {
            string path = ResolvePrefabPath(_instrumentPrefab, "scaffold");
            if (path == null)
            {
                return;
            }

            if (IsProtectedPrefab(path))
            {
                Debug.LogError($"Anchor Authoring: '{path}' holds owner-approved reference anchors; refusing to scaffold it.");
                return;
            }

            var contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                if (contents.GetComponent<InstrumentAnchorsComponent>() != null)
                {
                    Debug.LogError($"Anchor Authoring: '{path}' already has an InstrumentAnchors component; nothing added.");
                    return;
                }

                var anchorsNode = new GameObject(ANCHORS_NODE_NAME);
                anchorsNode.transform.SetParent(contents.transform, false);
                anchorsNode.transform.localScale = Vector3.one;

                if (_role == VenueCharacter.CharacterType.Vocals)
                {
                    var micAnchors = contents.AddComponent<SingleMountInstrumentAnchors>();
                    micAnchors.Role = _role;
                    micAnchors.MountKind = InstrumentMountKind.HandheldHand;
                    micAnchors.MountPoint = CreateMarker(anchorsNode.transform, "MountPoint", MIC_MOUNT_POSITION);
                }
                else
                {
                    // Positions are neutral guesses; rotations come from the approved reference prefab, whose
                    // marker frames are the canonical hand poses (see TryGetReferenceMarkerRotations)
                    TryGetReferenceMarkerRotations(out var mountRot, out var fretRot, out var strumRot);

                    var guitarAnchors = contents.AddComponent<GuitarInstrumentAnchors>();
                    guitarAnchors.Role = _role;
                    guitarAnchors.MountKind = InstrumentMountKind.HandheldTorso;
                    guitarAnchors.MountPoint =
                        CreateMarker(anchorsNode.transform, "MountPoint", MOUNT_POINT_POSITION, mountRot);
                    guitarAnchors.Fret1 = CreateMarker(anchorsNode.transform, "Fret1", FRET_ONE_POSITION, fretRot);
                    guitarAnchors.Fret20 =
                        CreateMarker(anchorsNode.transform, "Fret20", FRET_TWENTY_POSITION, fretRot);
                    guitarAnchors.StrumTarget =
                        CreateMarker(anchorsNode.transform, "StrumTarget", STRUM_TARGET_POSITION, strumRot);
                    guitarAnchors.LeftElbowHint = CreateMarker(anchorsNode.transform, "LeftElbowHint", LEFT_ELBOW_POSITION);
                    guitarAnchors.RightElbowHint =
                        CreateMarker(anchorsNode.transform, "RightElbowHint", RIGHT_ELBOW_POSITION);
                }

                PrefabUtility.SaveAsPrefabAsset(contents, path);
                Debug.Log($"Anchor Authoring: scaffolded a neutral marker set into '{path}' for the {_role} slot. The " +
                          "poses are starting guesses - drag them into place on the live preview and bake.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>
        /// Writes the marker poses back to the instrument prefab, from the live Play Mode preview when there is one
        /// and otherwise from the Edit Mode ghost. The console gets a before/after table of what changed.
        /// </summary>
        public void BakeToPrefab()
        {
            var sourceAnchors = EditorApplication.isPlaying ? _previewAnchors : _editGhostAnchors;

            if (sourceAnchors == null)
            {
                Debug.LogWarning(EditorApplication.isPlaying
                    ? "Anchor Authoring: no preview instrument is mounted; rebuild the preview before baking."
                    : "Anchor Authoring: no Edit Mode ghost is in the scene; show it before baking.");
                return;
            }

            string path = ResolvePrefabPath(_instrumentPrefab, "bake");
            if (path == null)
            {
                return;
            }

            if (IsProtectedPrefab(path) && !EditorUtility.DisplayDialog("Reference prefab",
                    $"'{path}' holds owner-approved reference anchors.\n\nBaking overwrites them with the current " +
                    "preview poses.", "Bake anyway", "Cancel"))
            {
                return;
            }

            var previewMarkers = new List<AnchorMarker>();
            CollectMarkers(sourceAnchors, previewMarkers);

            var contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var prefabAnchors = contents.GetComponent<InstrumentAnchorsComponent>();
                if (prefabAnchors == null)
                {
                    Debug.LogError($"Anchor Authoring: '{path}' has no InstrumentAnchors component; nothing to bake into.");
                    return;
                }

                var prefabMarkers = new List<AnchorMarker>();
                CollectMarkers(prefabAnchors, prefabMarkers);

                var table = new StringBuilder();
                table.AppendLine($"Anchor Authoring: marker poses baked into '{path}'");

                int written = 0;
                foreach (var previewMarker in previewMarkers)
                {
                    var source = previewMarker.Transform;
                    if (source == null)
                    {
                        continue;
                    }

                    var target = FindMarker(prefabMarkers, previewMarker.Name);
                    if (target == null)
                    {
                        Debug.LogWarning($"Anchor Authoring: '{previewMarker.Name}' is not assigned on '{path}'; skipped.");
                        continue;
                    }

                    table.AppendLine(DescribeChange(previewMarker.Name, target, source));
                    target.localPosition = source.localPosition;
                    target.localRotation = source.localRotation;
                    written++;
                }

                if (written == 0)
                {
                    Debug.LogWarning($"Anchor Authoring: nothing on '{path}' matched the preview markers; prefab untouched.");
                    return;
                }

                // ReferencePalmLength is deliberately NOT recorded here. It describes the hand proxy the markers were
                // dragged against (AnchorAuthoringGizmos.PROXY_PALM_LENGTH), not the avatar: the knuckle line lands at
                // Fret1 + ReferencePalmLength, so writing this avatar's palm into it would move the knuckles forward by
                // (palm - proxy) and the correction would cancel itself out.

                PrefabUtility.SaveAsPrefabAsset(contents, path);
                Debug.Log(table.ToString());
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>
        /// Reads the live posed rig. Returns false when there is no mounted guitar preview to read - these are
        /// gameplay's own numbers, so they cannot be produced without the pipeline.
        /// </summary>
        public bool TryMeasure(out Measurements measurements)
        {
            measurements = default;

            if (!EditorApplication.isPlaying || _previewCharacter == null || _previewGuitar == null)
            {
                return false;
            }

            var guitar = _previewGuitar;
            var rig = _previewCharacter.RigController;
            if (guitar.Fret1 == null || guitar.Fret20 == null || guitar.StrumTarget == null || rig == null)
            {
                return false;
            }

            var spaceRoot = guitar.transform;

            // Exactly the quantity CharacterAssembler.ApplyReachScale measures: shoulder to the wrist target the IK is
            // driven to (the palm correction separates it from the Fret1 anchor), against the T-pose arm length.
            if (rig.TryGetShoulderPosition(isLeft: true, out var leftShoulder))
            {
                var wristTarget = InstrumentReachSolver.ComputeWristTarget(
                    guitar, rig.LeftHandCalibration, spaceRoot, fretIndex: 1f);

                measurements.HasLeftArm = true;
                measurements.FretOneDistance = Vector3.Distance(leftShoulder, wristTarget);
                measurements.FretOneReach = rig.LeftArmCalibration.Reach;
                measurements.FretOneRatio = measurements.FretOneReach > 0f
                    ? measurements.FretOneDistance / measurements.FretOneReach
                    : 0f;
            }

            measurements.AuthoredScale = _instrumentPrefab != null ? _instrumentPrefab.transform.localScale.x : 0f;
            measurements.AppliedScale = measurements.AuthoredScale > 0f
                ? spaceRoot.localScale.x / measurements.AuthoredScale
                : 1f;

            var neckDirection = (guitar.Fret1.position - guitar.Fret20.position).normalized;
            measurements.NeckUpAngle = Mathf.Asin(Mathf.Clamp(neckDirection.y, -1f, 1f)) * Mathf.Rad2Deg;

            // +X is the down-strum direction (GuitarIKDriver sweeps along StrumTarget.right), so it has to point down
            measurements.StrumRightY = guitar.StrumTarget.right.y;

            if (rig.TryGetShoulderPosition(isLeft: false, out var rightShoulder))
            {
                var strumLocalRot = Quaternion.Inverse(spaceRoot.rotation) * guitar.StrumTarget.rotation;
                var palmCorrection = InstrumentReachSolver.ComputePalmCorrection(
                    rig.RightHandCalibration, strumLocalRot, guitar.EffectiveReferencePalmLength);
                var strumWristTarget = guitar.StrumTarget.position - spaceRoot.rotation * palmCorrection;

                measurements.HasRightArm = true;
                measurements.RightArmExtension = Vector3.Distance(rightShoulder, strumWristTarget);
                measurements.RightArmRatio = rig.RightArmCalibration.Reach > 0f
                    ? measurements.RightArmExtension / rig.RightArmCalibration.Reach
                    : 0f;
            }

            var animator = _previewCharacter.GetComponent<Animator>();
            if (animator != null && animator.isHuman)
            {
                var lowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                var hand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                if (lowerArm != null && hand != null)
                {
                    var canonicalHandRot = rig.LeftHandCalibration.ToCanonicalRotation(hand.rotation);
                    measurements.HasWristBend = true;
                    measurements.LeftWristBend =
                        Vector3.Angle(hand.position - lowerArm.position, canonicalHandRot * Vector3.forward);
                }
            }

            // The guitar is flat, so both hands' fingers run across the neck (+Z . neck axis ~ 0) and their palms lie
            // along the board (-Y . face ~ +-1). The instrument root's own +Y is the face normal (prefab +Y = out of
            // the strings), so these are the instrument's axes, not a guessed world frame.
            var faceNormal = spaceRoot.up;
            measurements.FretOneFingersDotNeck = Vector3.Dot(guitar.Fret1.forward, neckDirection);
            measurements.FretOnePalmDotFace = Vector3.Dot(-guitar.Fret1.up, faceNormal);
            measurements.FretTwentyFingersDotNeck = Vector3.Dot(guitar.Fret20.forward, neckDirection);
            measurements.FretTwentyPalmDotFace = Vector3.Dot(-guitar.Fret20.up, faceNormal);
            measurements.StrumFingersDotNeck = Vector3.Dot(guitar.StrumTarget.forward, neckDirection);
            measurements.StrumPalmDotFace = Vector3.Dot(-guitar.StrumTarget.up, faceNormal);

            // Plan 06 step 4 decision data: these two numbers are what a canonical value would be picked from
            measurements.ReferenceTorsoHeight = guitar.EffectiveReferenceTorsoHeight;
            measurements.MountToFretOneDistance = guitar.MountPoint != null
                ? Vector3.Distance(guitar.MountPoint.position, guitar.Fret1.position)
                : 0f;

            return true;
        }

        private void DrawTargetFields()
        {
            _instrumentPrefab = (GameObject) EditorGUILayout.ObjectField(
                "Instrument Prefab", _instrumentPrefab, typeof(GameObject), false);
            if (_instrumentPrefab == null)
            {
                EditorGUILayout.HelpBox("Assign the instrument prefab being authored. Scaffold adds its markers; the " +
                    "Play Mode preview mounts it on the character below.", MessageType.Info);
            }

            var character = (GameObject) EditorGUILayout.ObjectField(
                "Character Prefab", _characterPrefab, typeof(GameObject), false);
            if (character != _characterPrefab)
            {
                TrySetCharacterPrefab(character);
            }

            if (_characterError != null)
            {
                EditorGUILayout.HelpBox($"Character prefab refused: {_characterError}", MessageType.Error);
            }

            int roleIndex = EditorGUILayout.Popup("Role", Mathf.Max(0, Array.IndexOf(ROLES, _role)), ROLE_LABELS);
            _role = ROLES[roleIndex];
        }

        private void DrawPreviewSection()
        {
            EditorGUILayout.LabelField("Live Preview", EditorStyles.boldLabel);

            if (!EditorApplication.isPlaying)
            {
                DrawEditGhostSection();
                return;
            }

            if (_previewError != null)
            {
                EditorGUILayout.HelpBox(_previewError, MessageType.Error);
            }

            using (new EditorGUI.DisabledScope(_characterPrefab == null || _instrumentPrefab == null))
            {
                if (GUILayout.Button("Rebuild Preview", GUILayout.Height(24f)))
                {
                    RebuildPreview();
                }
            }

            using (new EditorGUI.DisabledScope(_previewCharacter == null || _previewCharacter.IKDriver == null))
            {
                EditorGUI.BeginChangeCheck();
                float fret = EditorGUILayout.Slider("Fret", _fret, FRET_MIN, FRET_MAX);
                if (EditorGUI.EndChangeCheck())
                {
                    _fret = fret;
                    ApplyFret();
                }

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Strum Down"))
                {
                    Strum(isStrumUp: false);
                }

                if (GUILayout.Button("Strum Up"))
                {
                    Strum(isStrumUp: true);
                }

                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.HelpBox("Drag the markers under the preview instrument with Unity's own tools; the panel " +
                "re-measures every repaint. Pose states are not switched here: VenueCharacter.SetTrigger is protected " +
                "and its animation map is only built by Initialize(), which the assembler-driven preview never calls.",
                MessageType.None);
        }

        /// <summary>
        /// Edit Mode half of the preview: the instrument mesh at the origin with the gizmo overlay and no body. The
        /// author drags the marker transforms with Unity's own tools and bakes; the numbers that need a posed rig
        /// (reach, wrist bend) stay Play Mode-only.
        /// </summary>
        private void DrawEditGhostSection()
        {
            EditorGUI.BeginChangeCheck();
            _showGhost = EditorGUILayout.Toggle("Show in Scene", _showGhost);
            if (EditorGUI.EndChangeCheck())
            {
                if (_showGhost)
                {
                    EnsureGhost();
                }
                else
                {
                    DestroyGhost();
                }
            }

            if (!_showGhost)
            {
                EditorGUILayout.HelpBox("Enter Play Mode for the live rig preview: RigBuilder only solves in the " +
                    "player loop, so the body cannot be posed in Edit Mode. Scaffold and bake stay available.",
                    MessageType.Info);
                return;
            }

            EditorGUI.BeginChangeCheck();
            _showBody = EditorGUILayout.Toggle("Show Ghost Body", _showBody);
            if (EditorGUI.EndChangeCheck())
            {
                EnsureBody();
                HangGhostIfPossible();
                SceneView.RepaintAll();
            }

            EnsureGhost();

            if (_editGhost == null)
            {
                EditorGUILayout.HelpBox(_instrumentPrefab == null
                    ? "Assign the instrument prefab to show it here with its markers."
                    : "'" + _instrumentPrefab.name + "' has no InstrumentAnchors component yet - scaffold one first.",
                    MessageType.Info);
                return;
            }

            // Cached at spawn: the prefab asset can be deleted mid-session, and asking a dead object for its name
            // throws while the ghost instance itself lives one more frame
            EditorGUILayout.HelpBox("Ghost of '" + _editGhostName + "' hung on the reference body " +
                (_showBody ? "at its default mount (stringed instruments ride the Hips at runtime)" :
                    "at the origin") + ": drag the Anchors markers with Unity's move/rotate tools. The hand proxies " +
                "(palm slab + fingers) and the fret ladder show what each rotation means; moving MountPoint slides " +
                "the instrument around the body. Bake writes the poses back to the prefab. Reach, wrist bend and " +
                "scale need the Play Mode preview.",
                MessageType.None);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Focus Ghost"))
            {
                Selection.activeObject = _editGhost;
                SceneView.RepaintAll();
            }

            if (GUILayout.Button("Focus Body") && _ghostBody != null)
            {
                Selection.activeObject = _ghostBody;
                SceneView.RepaintAll();
            }

            if (GUILayout.Button("Reset Ghost from Prefab"))
            {
                _editGhostPrefab = null;
                EnsureGhost();
            }
            EditorGUILayout.EndHorizontal();
        }

        /// <summary>
        /// Keeps a scratch scene instance of the current instrument prefab alive while the window shows it. Plain
        /// <see cref="Object.Instantiate"/> on purpose: marker drags must not record prefab-asset overrides, because
        /// bake is the single write path to the asset.
        /// </summary>
        private void EnsureGhost()
        {
            if (_editGhostPrefab == _instrumentPrefab && _editGhost != null)
            {
                EnsureBody();
                return;
            }

            DestroyGhost();

            if (_instrumentPrefab == null || _instrumentPrefab.GetComponent<InstrumentAnchorsComponent>() == null)
            {
                _editGhostAnchors = null;
                return;
            }

            GameObject ghost;
            try
            {
                // The prefab can be deleted or moved between GUI frames; a stale reference throws here
                ghost = Object.Instantiate(_instrumentPrefab);
            }
            catch (MissingReferenceException)
            {
                _instrumentPrefab = null;
                return;
            }

            if (ghost == null)
            {
                return;
            }

            _editGhost = ghost;
            _editGhost.name = GHOST_NAME;
            _editGhostPrefab = _instrumentPrefab;
            _editGhostName = _instrumentPrefab.name;
            _editGhostAnchors = ghost.GetComponent<InstrumentAnchorsComponent>();
            _ghostBaseScale = ghost.transform.localScale;
            SetDontSaveRecursive(ghost);

            EnsureBody();
            HangGhostIfPossible();
        }

        /// <summary>Keeps the ghost body in step with its toggle, and points its labels at the current instrument.</summary>
        private void EnsureBody()
        {
            if (!_showBody && _ghostBody == null)
            {
                return;
            }

            if (_showBody && _ghostBody == null)
            {
                _ghostBody = AnchorAuthoringBody.Spawn(out _ghostMountAnchor, out _ghostWristAnchor);
            }

            if (_ghostBody != null)
            {
                _ghostBody.GetComponent<AnchorAuthoringBodyLabels>().InstrumentRoot =
                    _editGhost != null ? _editGhost.transform : null;
            }

            if (!_showBody && _ghostBody != null)
            {
                DestroyGenerated(ref _ghostBody, immediate: false);
                _ghostMountAnchor = null;
                _ghostWristAnchor = null;
            }
        }

        /// <summary>
        /// Snaps the ghost instrument's MountPoint onto the body's mount anchor - the same static alignment the
        /// runtime mount and the attach-point preview use - so the author places markers against a real hang. A
        /// microphone hangs at the right hand instead, which is where the runtime grip heuristic puts it.
        /// </summary>
        private void HangGhostIfPossible()
        {
            if (_editGhost == null || _editGhostAnchors == null || _ghostBody == null)
            {
                return;
            }

            var anchor = _role == VenueCharacter.CharacterType.Vocals ? _ghostWristAnchor : _ghostMountAnchor;
            if (anchor == null)
            {
                return;
            }

            CharacterRigController.AlignInstrumentToTarget(
                _editGhost.transform,
                _editGhostAnchors.MountPoint,
                anchor,
                Vector3.zero,
                Vector3.zero,
                _ghostBaseScale,
                1f);
        }

        private static void DestroyGenerated(ref GameObject obj, bool immediate)
        {
            var go = obj;
            obj = null;
            if (go == null)
            {
                return;
            }

            if (immediate)
            {
                Object.DestroyImmediate(go);
                return;
            }

            // GUI callbacks cannot DestroyImmediate; defer like AttachPointPreviewSession does
            EditorApplication.delayCall += () =>
            {
                if (go != null)
                {
                    Object.DestroyImmediate(go);
                }
            };
        }

        private void DestroyGhost(bool immediate = false)
        {
            _editGhostAnchors = null;
            _editGhostPrefab = null;

            DestroyGenerated(ref _editGhost, immediate);
            _ghostMountAnchor = null;
            _ghostWristAnchor = null;
            DestroyGenerated(ref _ghostBody, immediate);
        }

        /// <summary>Both generated roots at once, for mode changes and teardown hooks.</summary>
        private void DestroyAll()
        {
            DestroyPreview();
            DestroyGhost(immediate: true);
        }

        private void DrawPrefabActions()
        {
            EditorGUILayout.LabelField("Prefab", EditorStyles.boldLabel);

            using (new EditorGUI.DisabledScope(_instrumentPrefab == null))
            {
                if (GUILayout.Button("Scaffold Anchors", GUILayout.Height(24f)))
                {
                    ScaffoldAnchors();
                    // The prefab just gained markers, so the ghost can now show them
                    if (!EditorApplication.isPlaying && _showGhost)
                    {
                        _editGhostPrefab = null;
                        EnsureGhost();
                    }
                }
            }

            bool canBake = EditorApplication.isPlaying ? _previewAnchors != null : _editGhostAnchors != null;
            using (new EditorGUI.DisabledScope(!canBake))
            {
                if (GUILayout.Button("Bake to Prefab", GUILayout.Height(24f)))
                {
                    BakeToPrefab();
                }
            }

            if (!canBake)
            {
                EditorGUILayout.HelpBox(EditorApplication.isPlaying
                    ? "Nothing is mounted yet: rebuild the preview before baking marker poses."
                    : "Show the ghost in the scene before baking marker poses.",
                    MessageType.Info);
            }
        }

        private void DrawMeasurements()
        {
            EditorGUILayout.LabelField("Measurements (live rig)", EditorStyles.boldLabel);

            if (!EditorApplication.isPlaying)
            {
                EditorGUILayout.HelpBox("Measurements are read off the posed rig, so they only exist in Play Mode.",
                    MessageType.None);
                return;
            }

            if (!TryMeasure(out var measurements))
            {
                EditorGUILayout.HelpBox("No posed guitar rig to measure yet: the preview needs a mounted " +
                    "GuitarInstrumentAnchors with Fret1, Fret20 and StrumTarget assigned.", MessageType.None);
                return;
            }

            DrawRow("Fret-1 reach", measurements.HasLeftArm
                    ? $"{measurements.FretOneDistance:0.###} m of {measurements.FretOneReach:0.###} m " +
                      $"({measurements.FretOneRatio:P0}, limit {REACH_RATIO_WARN:P0})"
                    : "left shoulder bone unavailable",
                measurements.HasLeftArm
                    ? RatioType(measurements.FretOneRatio, REACH_RATIO_WARN)
                    : MessageType.Warning);

            string scaleNote = measurements.AppliedScale < 0.999f ? " (shrunk for reach)" : " (authored scale)";
            DrawRow("Instrument scale", $"{measurements.AppliedScale:0.###}x of {measurements.AuthoredScale:0.###}" +
                scaleNote, measurements.AppliedScale <= REACH_SHRINK_FLOOR + 0.0005f ? MessageType.Error : MessageType.None);

            DrawRow("Neck-up angle", $"{measurements.NeckUpAngle:0.0} deg (approved set is 19.8 deg)",
                Mathf.Abs(measurements.NeckUpAngle) < 2f ? MessageType.Error : MessageType.None);

            DrawRow("Down-strum direction", $"StrumTarget.right world Y {measurements.StrumRightY:0.###} " +
                (measurements.StrumRightY < 0f ? "(points down)" : "(points up - +X must sweep down)"),
                measurements.StrumRightY < 0f ? MessageType.None : MessageType.Error);

            DrawRow("Right-arm extension", measurements.HasRightArm
                    ? $"{measurements.RightArmExtension:0.###} m ({measurements.RightArmRatio:P0} of reach)"
                    : "right shoulder bone unavailable",
                measurements.HasRightArm
                    ? RatioType(measurements.RightArmRatio, RIGHT_ARM_RATIO_WARN)
                    : MessageType.Warning);

            bool wristBand = measurements.LeftWristBend >= 15f && measurements.LeftWristBend <= 45f;
            DrawRow("Left wrist bend", measurements.HasWristBend
                    ? $"{measurements.LeftWristBend:0.0} deg (0 = folded back along the forearm)"
                    : "left hand bones unavailable",
                measurements.HasWristBend && wristBand ? MessageType.None : MessageType.Warning);

            DrawFrameRow("Fret1 frame", measurements.FretOneFingersDotNeck, measurements.FretOnePalmDotFace);
            DrawFrameRow("Fret20 frame", measurements.FretTwentyFingersDotNeck, measurements.FretTwentyPalmDotFace);
            DrawFrameRow("Strum frame", measurements.StrumFingersDotNeck, measurements.StrumPalmDotFace);

            DrawRow("Normalisation data", $"ReferenceTorsoHeight {measurements.ReferenceTorsoHeight:0.###} m, " +
                $"|MountPoint - Fret1| {measurements.MountToFretOneDistance:0.###} m", MessageType.None);
        }

        private static void DrawRow(string label, string value, MessageType type) =>
            EditorGUILayout.HelpBox($"{label}: {value}", type);

        private static void DrawFrameRow(string label, float fingersDotNeck, float palmDotFace)
        {
            bool square = Mathf.Abs(fingersDotNeck) <= FRAME_TOLERANCE;
            bool flat = Mathf.Abs(palmDotFace) >= 1f - FRAME_TOLERANCE;

            DrawRow(label, $"fingers.neck {fingersDotNeck:0.00}, palm.face {palmDotFace:0.00} " +
                $"({(square && flat ? "ok" : "off")})", square && flat ? MessageType.None : MessageType.Warning);
        }

        private static MessageType RatioType(float ratio, float warnAbove)
        {
            if (ratio > 1f)
            {
                return MessageType.Error;
            }

            return ratio > warnAbove ? MessageType.Warning : MessageType.None;
        }

        private void TrySetCharacterPrefab(GameObject candidate)
        {
            if (candidate == null)
            {
                _characterPrefab = null;
                _characterError = null;
                return;
            }

            // Wrapper prefabs (e.g. Tetofab) keep the character one level deep, so search the whole prefab
            var character = CharacterAssembler.FindCharacter(candidate);
            if (character == null)
            {
                RefuseCharacter(candidate, "it has no VenueCharacter component");
                return;
            }

            // The includeInactive walk matters on prefab assets, where the plain overload finds nothing
            var animator = character.GetComponentInParent<Animator>(true);
            if (animator == null || !animator.isHuman)
            {
                RefuseCharacter(candidate, "it has no humanoid Animator");
                return;
            }

            _characterPrefab = candidate;
            _characterError = null;
        }

        private void RefuseCharacter(GameObject candidate, string reason)
        {
            _characterError = $"'{candidate.name}': {reason}";
            Debug.LogError($"Anchor Authoring: keeping the previous character prefab - '{candidate.name}' {reason}.");
        }

        private bool NeedsPreviewRebuild()
        {
            if (_instrumentPrefab == null || _characterPrefab == null)
            {
                return _previewRoot != null;
            }

            // Also covers a refused assembly: the failed target combination is only retried when it changes
            return _previewStateKey != PreviewStateKey();
        }

        private string PreviewStateKey() =>
            $"{_characterPrefab.GetInstanceID()}:{_instrumentPrefab.GetInstanceID()}:{(int) _role}";

        private void ApplyFret()
        {
            if (_previewCharacter == null)
            {
                return;
            }

            _previewCharacter.IKDriver?.OnLeftHandPositionChanged(Mathf.RoundToInt(_fret));
        }

        private void Strum(bool isStrumUp)
        {
            // A null note is the driver's designed unmapped-chart path: strum impulse only
            _previewCharacter?.IKDriver?.OnGuitarNote(null, isStrumUp);
        }

        private static string ResolvePrefabPath(GameObject prefab, string action)
        {
            if (prefab == null)
            {
                Debug.LogError($"Anchor Authoring: cannot {action} without an instrument prefab.");
                return null;
            }

            if (!PrefabUtility.IsPartOfPrefabAsset(prefab))
            {
                Debug.LogError($"Anchor Authoring: assign the prefab asset itself to {action} it, not a scene instance.");
                return null;
            }

            if (PrefabUtility.GetPrefabAssetType(prefab) == PrefabAssetType.Model)
            {
                Debug.LogError($"Anchor Authoring: '{prefab.name}' is an imported model; author a prefab variant instead.");
                return null;
            }

            string path = AssetDatabase.GetAssetPath(prefab);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError($"Anchor Authoring: '{prefab.name}' is not a saved .prefab asset.");
                return null;
            }

            return path;
        }

        private static bool IsProtectedPrefab(string path)
        {
            foreach (string protectedPath in PROTECTED_PREFABS)
            {
                if (string.Equals(path, protectedPath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static Transform CreateMarker(Transform parent, string name, Vector3 localPosition,
            Quaternion localRotation = default)
        {
            var marker = new GameObject(name);
            marker.transform.SetParent(parent, false);
            marker.transform.localPosition = localPosition;
            marker.transform.localRotation = localRotation == default ? Quaternion.identity : localRotation;
            marker.transform.localScale = Vector3.one;
            return marker.transform;
        }

        /// <summary>
        /// The marker rotations to seed a new scaffold with. Marker rotations are canonical hand frames, so the
        /// owner-approved reference prefab's baked rotations transfer to any instrument laid out like it
        /// (+Z neck, +Y string face); anything else gets rotated by eye against the hand-proxy gizmos.
        /// Positions deliberately do NOT transfer - those are per-model and dragged into place.
        /// </summary>
        private bool TryGetReferenceMarkerRotations(out Quaternion mount, out Quaternion fret,
            out Quaternion strum)
        {
            mount = Quaternion.identity;
            fret = Quaternion.identity;
            strum = Quaternion.identity;

            var referencePath = _role == VenueCharacter.CharacterType.Bass
                ? "Assets/Resources/Instruments/Bass/DefaultBass.prefab"
                : "Assets/Resources/Instruments/Guitar/DefaultGuitar.prefab";

            var reference = AssetDatabase.LoadAssetAtPath<GameObject>(referencePath);
            var anchors = reference != null ? reference.GetComponent<GuitarInstrumentAnchors>() : null;
            if (anchors == null || anchors.MountPoint == null || anchors.Fret1 == null || anchors.StrumTarget == null)
            {
                return false;
            }

            mount = anchors.MountPoint.localRotation;
            fret = anchors.Fret1.localRotation;
            strum = anchors.StrumTarget.localRotation;
            return true;
        }

        private static void SetDontSaveRecursive(GameObject root)
        {
            root.hideFlags |= HideFlags.DontSave;
            foreach (var child in root.GetComponentsInChildren<Transform>(true))
            {
                child.gameObject.hideFlags |= HideFlags.DontSave;
            }
        }

        private static void CollectMarkers(InstrumentAnchorsComponent anchors, List<AnchorMarker> markers)
        {
            markers.Clear();
            if (anchors == null)
            {
                return;
            }

            markers.Add(new AnchorMarker(nameof(anchors.MountPoint), anchors.MountPoint));

            if (anchors is GuitarInstrumentAnchors guitar)
            {
                markers.Add(new AnchorMarker(nameof(guitar.Fret1), guitar.Fret1));
                markers.Add(new AnchorMarker(nameof(guitar.Fret20), guitar.Fret20));
                markers.Add(new AnchorMarker(nameof(guitar.StrumTarget), guitar.StrumTarget));
                markers.Add(new AnchorMarker(nameof(guitar.LeftElbowHint), guitar.LeftElbowHint));
                markers.Add(new AnchorMarker(nameof(guitar.RightElbowHint), guitar.RightElbowHint));
            }
        }

        private static Transform FindMarker(List<AnchorMarker> markers, string name)
        {
            foreach (var marker in markers)
            {
                if (marker.Name == name)
                {
                    return marker.Transform;
                }
            }

            return null;
        }

        private static string DescribeChange(string name, Transform before, Transform after)
        {
            bool moved = Vector3.Distance(before.localPosition, after.localPosition) > 1e-5f;
            bool rotated = Quaternion.Angle(before.localRotation, after.localRotation) > 0.01f;

            return $"{(moved || rotated ? "*" : " ")} {name,-16} pos {before.localPosition.ToString("0.####")} -> " +
                $"{after.localPosition.ToString("0.####")}  euler {before.localRotation.eulerAngles.ToString("0.#")} -> " +
                $"{after.localRotation.eulerAngles.ToString("0.#")}";
        }

        private readonly struct AnchorMarker
        {
            public readonly string    Name;
            public readonly Transform Transform;

            public AnchorMarker(string name, Transform transform)
            {
                Name = name;
                Transform = transform;
            }
        }
    }
}
