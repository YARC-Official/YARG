using System.Collections.Generic;
using UnityEngine;
using YARG.Core.IO;
using YARG.Core.Logging;
using YARG.Gameplay;
using YARG.Helpers.Extensions;
using YARG.Song;
using YARG.Venue.Characters.Rigging;
using YARG.Venue.Instruments;

namespace YARG.Venue.Characters
{
    /// <summary>
    /// The one linear assembly pipeline for a custom character in a venue band slot.
    /// </summary>
    public static class CharacterAssembler
    {
        // e.g. Instruments/Guitar/DefaultGuitar
        private const string INSTRUMENT_PREFAB_PATH = "Instruments/{0}/Default{0}";
        private const string MICROPHONE_PREFAB_PATH = "Animations/Vocals/Microphone";

        /// <summary>
        /// Floor on the settled-pose reach correction. Character size varies from giants to gnomes, so the correction
        /// itself cannot be dropped, but a badly authored instrument may not shrink the character's instrument below it.
        /// </summary>
        private const float MIN_REACH_SHRINK = 0.75f;

        private const string VENUE_LAYER_NAME = "Venue";

        /// <summary>The layer the menu camera leaves out, so only a preview camera draws a preview assembly.</summary>
        public const string PREVIEW_LAYER_NAME = "Settings Preview";

        /// <summary>
        /// Assembles a custom character prefab into a venue band slot: instantiate, role assignment,
        /// T-pose calibration, default controller, instrument mount, settled-pose reach scaling,
        /// and the single rig build. The venue slot stays in place for the caller to remove, but a drummer's animator is
        /// reset and posed, since the character is fitted to it.
        /// </summary>
        /// <param name="instrumentPrefabOverride">
        /// Replaces the role's shipped Resources instrument - the authoring tool mounts an in-progress prefab this way.
        /// </param>
        /// <returns>The live assembled instance, or null when the character is unusable for the slot.</returns>
        public static VenueCharacter Assemble(GameObject characterPrefab, VenueCharacter slot,
            GameObject instrumentPrefabOverride = null)
        {
            if (characterPrefab == null || slot == null)
            {
                return null;
            }

            var prefabCharacter = FindCharacter(characterPrefab);
            if (prefabCharacter == null)
            {
                YargLogger.LogError($"Custom character {characterPrefab.name} has no VenueCharacter component");
                return null;
            }

            // Read-only prefab check, so an unusable character is never instantiated: every role-agnostic character
            // runs on the YARG-owned default controller for its slot, or on the venue's own in the case of a drummer.
            if (!UsesCustomAnimations(prefabCharacter, slot.Type))
            {
                if (!HasAnimationsForSlot(slot))
                {
                    YargLogger.LogDebug(
                        $"No usable animation controller exists for {slot.Type}, keeping the venue's character");
                    return null;
                }

                if (slot.Type == VenueCharacter.CharacterType.Drums &&
                    !DrummerAssembler.CanShareAnimations(prefabCharacter, slot))
                {
                    return null;
                }
            }

            var instance = InstantiateIntoSlot(characterPrefab, slot);
            return AssembleInstance(instance, slot.Type, slot, instrumentPrefabOverride, forceDefaultAnimations: false,
                layerName: VENUE_LAYER_NAME);
        }

        /// <summary>
        /// Assembles a character for a menu preview: no venue slot, the character is parented as-is and always runs on
        /// the default controller so it can hold the instrument. The caller owns the returned instance.
        /// </summary>
        /// <returns>The live assembled instance, or null when the character is unusable.</returns>
        public static VenueCharacter AssembleForPreview(GameObject characterPrefab, Transform parent,
            VenueCharacter.CharacterType role, GameObject instrumentPrefabOverride = null)
        {
            if (characterPrefab == null || parent == null)
            {
                return null;
            }

            var prefabCharacter = FindCharacter(characterPrefab);
            if (prefabCharacter == null)
            {
                YargLogger.LogError($"Custom character {characterPrefab.name} has no VenueCharacter component");
                return null;
            }

            if (CharacterAnimationDefaults.LoadController(role, CharacterAnimationDefaults.GENRE, out _) == null)
            {
                YargLogger.LogDebug($"No default animation controller exists for {role}");
                return null;
            }

            var instance = Object.Instantiate(characterPrefab, parent);
            instance.SetActive(true);
            return AssembleInstance(instance, role, slot: null, instrumentPrefabOverride, forceDefaultAnimations: true,
                layerName: PREVIEW_LAYER_NAME);
        }

        private static VenueCharacter AssembleInstance(GameObject instance, VenueCharacter.CharacterType type,
            VenueCharacter slot, GameObject instrumentPrefabOverride, bool forceDefaultAnimations, string layerName)
        {
            var character = FindCharacter(instance);
            if (character == null)
            {
                return DestroyInstance(instance);
            }

            // Wrapper prefabs (e.g. Tetofab) keep the actual character one level deep: promote it to the
            // slot parent and drop the empty wrapper before anything looks at the instance root.
            instance = UnpackWrapperInstance(instance, character);

            var vrmCharacter = character as VRMCharacter;
            if (vrmCharacter != null && vrmCharacter.UseCustomAnimations &&
                (forceDefaultAnimations || vrmCharacter.Type != type))
            {
                // Clear custom animations when using a non-native role, or when the preview must mount an instrument
                vrmCharacter.UseCustomAnimations = false;
                YargLogger.LogDebug(
                    $"Demoting custom-animated character '{character.name}' from {character.Type} to the {type} slot");
            }

            if (!forceDefaultAnimations && UsesCustomAnimations(character, type))
            {
                SetCustomGenreSpecificAnimator(vrmCharacter);
                SetLayer(character, layerName);
                return character;
            }

            character.Type = type;

            // T-pose calibration has to be captured before the controller swap starts playing anything
            var rig = AttachRigController(character);
            if (rig == null && !forceDefaultAnimations)
            {
                return DestroyInstance(instance);
            }

            if (rig != null && type == VenueCharacter.CharacterType.Drums && slot != null)
            {
                if (!DrummerAssembler.HasFittedBones(character.GetComponent<Animator>()))
                {
                    YargLogger.LogDebug(
                        $"'{character.name}' has no bones to fit to the drum kit, keeping the venue's character");
                    return DestroyInstance(instance);
                }

                DrummerAssembler.Assemble(character, slot, rig, InstrumentRegistry.GetShippedDefaultPrefab(type));
            }
            else if (rig != null)
            {
                CharacterAnimationDefaults.Load(instance, CharacterAnimationDefaults.GENRE);
            }

            var mountedAnchors = rig != null ? MountInstrument(character, rig, type, instrumentPrefabOverride) : null;

            // Animators evaluate after Update, so without posing here the first frame would show the bind pose
            PoseBody(character);

            if (mountedAnchors != null)
            {
                rig.RealignMountedInstruments();

                // Only the settled animated pose is authoritative for reach: measuring the bind pose over-shrinks
                ApplyReachScale(character, rig, mountedAnchors, type);

                rig.ReparentInstrumentToBone(mountedAnchors.transform, HumanBodyBones.Hips, rebuild: false);
            }

            // The one and only graph bind, now that every transform the rig records is in its final parent
            rig?.BuildRig();

            SetLayer(character, layerName);
            return character;
        }

        private static bool UsesCustomAnimations(VenueCharacter character, VenueCharacter.CharacterType slotType) =>
            character is VRMCharacter { UseCustomAnimations: true } && character.Type == slotType;

        private static bool HasAnimationsForSlot(VenueCharacter slot) =>
            slot.Type == VenueCharacter.CharacterType.Drums
                ? DrummerAssembler.CanReplace(slot)
                : CharacterAnimationDefaults.LoadController(slot.Type, CharacterAnimationDefaults.GENRE, out _) != null;

        /// <summary>
        /// Finds the character component on a prefab or live instance: on the root first, then on the shallowest
        /// child. Wrapper prefabs keep the actual character one level deep, and their root has no character.
        /// </summary>
        public static VenueCharacter FindCharacter(GameObject root)
        {
            var onRoot = root != null ? root.GetComponent<VenueCharacter>() : null;
            if (onRoot != null)
            {
                return onRoot;
            }

            if (root == null)
            {
                return null;
            }

            VenueCharacter best = null;
            int bestDepth = int.MaxValue;
            foreach (var candidate in root.GetComponentsInChildren<VenueCharacter>(true))
            {
                int depth = 0;
                for (var parent = candidate.transform.parent; parent != null; parent = parent.parent)
                {
                    depth++;
                }

                if (depth < bestDepth)
                {
                    bestDepth = depth;
                    best = candidate;
                }
            }

            return best;
        }

        /// <summary>
        /// Promotes a nested character out of its wrapper instance: the character moves up to the wrapper's parent
        /// with its world pose (the wrapper's lossyScale bakes into its localScale), and the empty wrapper is
        /// dropped. A root-level character is returned unchanged.
        /// </summary>
        private static GameObject UnpackWrapperInstance(GameObject instance, VenueCharacter character)
        {
            if (character.gameObject == instance)
            {
                return instance;
            }

            character.transform.SetParent(instance.transform.parent, worldPositionStays: true);
            Object.Destroy(instance);
            return character.gameObject;
        }

        private static GameObject InstantiateIntoSlot(GameObject characterPrefab, VenueCharacter slot)
        {
            var slotTransform = slot.transform;
            var instance = Object.Instantiate(characterPrefab, slotTransform.parent);

            // Venue authors sometimes bake the stock character's scale into the band slot (e.g. Festival's
            // guitarpos is authored at 0.5). Custom characters and their instruments are authored at human scale,
            // so cancel the inherited slot scale instead of shrinking into it - otherwise the instrument mount
            // offsets (which are instrument-local meters) no longer line up with the body.
            var slotParent = instance.transform.parent;
            if (slotParent != null)
            {
                var inheritedScale = slotParent.lossyScale;
                if (inheritedScale.x > 0f && inheritedScale.y > 0f && inheritedScale.z > 0f &&
                    inheritedScale != Vector3.one)
                {
                    var authoredScale = characterPrefab.transform.localScale;
                    instance.transform.localScale = new Vector3(
                        authoredScale.x / inheritedScale.x,
                        authoredScale.y / inheritedScale.y,
                        authoredScale.z / inheritedScale.z);

                    YargLogger.LogDebug(
                        $"Cancelling inherited slot scale {inheritedScale} for the {slot.Type} custom character");
                }
            }

            // Deliberate behaviour change from the venue's own characters: a custom character takes the slot's pose
            if (slotTransform.localPosition != Vector3.zero || slotTransform.localRotation != Quaternion.identity)
            {
                YargLogger.LogDebug($"Copying non-identity slot transform for {slot.Type}: " +
                                    $"{slotTransform.localPosition} {slotTransform.localRotation.eulerAngles}");
                instance.transform.SetLocalPositionAndRotation(slotTransform.localPosition,
                    slotTransform.localRotation);
            }

            return instance;
        }

        private static CharacterRigController AttachRigController(VenueCharacter character)
        {
            var animator = character.GetComponent<Animator>();
            if (animator == null || !animator.isHuman)
            {
                YargLogger.LogError($"Custom character '{character.name}' has no humanoid Animator; cannot build its rig");
                return null;
            }

            var rig = character.GetComponent<CharacterRigController>();
            if (rig == null)
            {
                rig = character.gameObject.AddComponent<CharacterRigController>();
            }

            rig.CaptureCalibrationFromTPose(animator);
            character.RigController = rig;
            return rig;
        }

        /// <summary>
        /// Mounts the role's instrument and creates its IK driver.
        /// </summary>
        /// <returns>The anchors of the mounted instrument, or null when this role has no instrument attached.</returns>
        private static GuitarInstrumentAnchors MountInstrument(VenueCharacter character, CharacterRigController rig,
            VenueCharacter.CharacterType slotType, GameObject instrumentPrefabOverride)
        {
            switch (slotType)
            {
                case VenueCharacter.CharacterType.Guitar:
                case VenueCharacter.CharacterType.Bass:
                    return MountGuitar(character, rig, slotType, instrumentPrefabOverride);
                case VenueCharacter.CharacterType.Vocals:
                    MountMicrophone(character, rig, instrumentPrefabOverride);
                    return null;
                case VenueCharacter.CharacterType.Drums:
                    // The kit belongs to the venue, and the sticks are already in the hands
                    return null;
                default:
                    // No runtime consumer for this role yet, so the character still assembles - just without an
                    // instrument. Adding a role later has to extend this switch.
                    YargLogger.LogDebug($"No runtime instrument exists for {slotType}; assembling without one");
                    return null;
            }
        }

        private static GuitarInstrumentAnchors MountGuitar(VenueCharacter character, CharacterRigController rig,
            VenueCharacter.CharacterType slotType, GameObject instrumentPrefabOverride)
        {
            var prefab = instrumentPrefabOverride != null
                ? instrumentPrefabOverride
                : Resources.Load<GameObject>(string.Format(INSTRUMENT_PREFAB_PATH, slotType));
            if (prefab == null)
            {
                YargLogger.LogDebug($"No default instrument prefab exists for {slotType}; skipping IK setup");
                return null;
            }

            var instrument = Object.Instantiate(prefab, character.transform);

            // Revalidating on the instance is the last chance to notice a broken mount
            if (!InstrumentAnchorValidation.TryValidate(instrument, slotType, out string error))
            {
                YargLogger.LogWarning($"Instrument prefab {prefab.name} cannot be mounted on {slotType}: {error}");
                Object.Destroy(instrument);
                return null;
            }

            var anchors = instrument.GetComponent<InstrumentAnchors>() as GuitarInstrumentAnchors;
            var attachSlot = GuitarAttachSlot(slotType);

            MountGuitarAt(character, rig, anchors, attachSlot, ResolveAuthoredScale(character, anchors, attachSlot));

            var driver = new GuitarIKDriver();
            driver.Initialize(character, rig, anchors);
            character.IKDriver = driver;

            // The limb targets ride the mounted instrument so the IK never lags a frame behind the body
            rig.AttachLimbTargetsToInstrument(anchors.transform, leftArm: true, rightArm: true);
            return anchors;
        }

        private static void MountGuitarAt(VenueCharacter character, CharacterRigController rig,
            GuitarInstrumentAnchors anchors, InstrumentAttachSlot attachSlot, float scale)
        {
            if (character.TryGetInstrumentAttachPoint(attachSlot, out var attachPoint))
            {
                YargLogger.LogDebug(
                    $"Using authored {attachPoint.Slot} attach point '{attachPoint.Point.name}' on '{character.name}' (scale {scale:0.##})");

                rig.MountInstrumentToTransform(anchors.transform, anchors.MountPoint, attachPoint.Point,
                    Vector3.zero, Vector3.zero, scale);
                return;
            }

            var animator = character.GetComponent<Animator>();
            if (GuitarInstrumentAnchors.TryComputeDefaultMount(animator, anchors.EffectiveReferenceTorsoHeight,
                    out var mountBone, out _, out var localPosOffset, out var localEulerOffset))
            {
                rig.MountInstrumentToBone(anchors.transform, anchors.MountPoint, mountBone, localPosOffset,
                    localEulerOffset, scale);
                return;
            }

            // MountPoint sits on the instrument's back surface, so even the bone-less fallback needs the torso offset
            rig.MountInstrumentToBone(anchors.transform, anchors.MountPoint, HumanBodyBones.UpperChest,
                GuitarInstrumentAnchors.DefaultChestToMountOffset, Vector3.zero, scale);
        }

        private static InstrumentAttachSlot GuitarAttachSlot(VenueCharacter.CharacterType slotType) =>
            slotType == VenueCharacter.CharacterType.Bass ? InstrumentAttachSlot.Bass : InstrumentAttachSlot.Guitar;

        private static float ResolveAuthoredScale(VenueCharacter character, GuitarInstrumentAnchors anchors,
            InstrumentAttachSlot attachSlot)
        {
            return character.TryGetInstrumentAttachPoint(attachSlot, out var attachPoint)
                ? attachPoint.ResolveEffectiveScale(anchors)
                : 1f;
        }

        /// <summary>
        /// Shrinks the mounted instrument when this character's left arm cannot reach the fret-1 hand target without the
        /// IK straightening, then leaves the result to be bound by the single <see cref="CharacterRigController.BuildRig"/>.
        /// The instrument hangs where the <em>reference</em> body wants it, so a short-armed avatar simply cannot reach
        /// fret 1; this measures the live shoulder-to-<em>wrist-target</em> distance (see
        /// <see cref="InstrumentReachSolver.ComputeWristTarget"/>) against the arm reach captured in T-pose and re-mounts
        /// only when it exceeds <see cref="InstrumentReachSolver.REACH_LIMIT"/> of it.
        /// </summary>
        private static void ApplyReachScale(VenueCharacter character, CharacterRigController rig,
            GuitarInstrumentAnchors anchors, VenueCharacter.CharacterType slotType)
        {
            if (anchors.MountKind == InstrumentMountKind.StageFixed || anchors.Fret1 == null)
            {
                return;
            }

            var armCalibration = rig.LeftArmCalibration;
            float reach = armCalibration.Reach;
            if (!armCalibration.IsValid || reach <= 0f)
            {
                return;
            }

            if (!rig.TryGetShoulderPosition(isLeft: true, out var shoulder))
            {
                return;
            }

            var mountPoint = anchors.MountPoint != null ? anchors.MountPoint : anchors.transform;

            // The wrist target the IK is actually driven to, not the Fret1 anchor the fret line is authored against:
            // the palm correction separates the two by up to MAX_PALM_CORRECTION, several percent of a short arm.
            var handTarget = InstrumentReachSolver.ComputeWristTarget(anchors, rig.LeftHandCalibration,
                anchors.transform, fretIndex: 1f);

            float distance = Vector3.Distance(shoulder, handTarget);
            float limit = reach * InstrumentReachSolver.REACH_LIMIT;

            if (distance <= limit)
            {
                YargLogger.LogDebug(
                    $"Fret-1 hand target is in reach on '{character.name}': shoulder to wrist target {distance:0.###} m within {limit:0.###} m");
                return;
            }

            if (!InstrumentReachSolver.TrySolveScaleFraction(mountPoint.position, handTarget, shoulder, reach,
                    InstrumentReachSolver.REACH_LIMIT, out float fraction))
            {
                // The shoulder cannot even get within the limit of the pivot, so no shrink helps
                return;
            }

            float shrink = Mathf.Clamp(fraction, MIN_REACH_SHRINK, 1f);
            if (shrink > fraction)
            {
                YargLogger.LogWarning(
                    $"Instrument '{anchors.transform.name}' would need {fraction:0.###} of its scale to bring the fret-1 hand target within reach on '{character.name}'; clamped to {MIN_REACH_SHRINK:0.##}");
            }

            var attachSlot = GuitarAttachSlot(slotType);
            float authoredScale = ResolveAuthoredScale(character, anchors, attachSlot);
            float correctedScale = InstrumentAttachPoint.ClampScale(authoredScale * shrink);

            if (correctedScale >= authoredScale - 0.0005f)
            {
                // Never scales up, and a no-op shrink is not worth a re-mount
                return;
            }

            MountGuitarAt(character, rig, anchors, attachSlot, correctedScale);

            YargLogger.LogDebug(
                $"Shrinking instrument '{anchors.transform.name}' to {correctedScale:0.###} of its authored {authoredScale:0.###} scale for '{character.name}': shoulder to fret-1 wrist target was {distance:0.###} m, limit {limit:0.###} m");
        }

        private static void MountMicrophone(VenueCharacter character, CharacterRigController rig,
            GameObject instrumentPrefabOverride)
        {
            var micPrefab = instrumentPrefabOverride != null
                ? instrumentPrefabOverride
                : Resources.Load<GameObject>(MICROPHONE_PREFAB_PATH);
            if (micPrefab == null)
            {
                YargLogger.LogDebug($"No microphone prefab exists for '{character.name}'; skipping the microphone");
                return;
            }

            var animator = character.GetComponent<Animator>();
            if (animator == null)
            {
                return;
            }

            if (character.TryGetInstrumentAttachPoint(InstrumentAttachSlot.VocalsMic, out var attachPoint))
            {
                var micInstance = Object.Instantiate(micPrefab, character.transform);
                var anchors = micInstance.GetComponent<InstrumentAnchors>();
                var mountPoint = anchors != null ? anchors.MountPoint : null;
                float effectiveScale = attachPoint.ResolveEffectiveScale(anchors);

                YargLogger.LogDebug(
                    $"Using authored {attachPoint.Slot} attach point '{attachPoint.Point.name}' on '{character.name}' (scale {effectiveScale:0.##})");

                rig.MountInstrumentToTransform(micInstance.transform, mountPoint, attachPoint.Point, Vector3.zero,
                    Vector3.zero, effectiveScale);

                // The microphone rides the authored socket rigidly; the graph is bound once at the end of the pipeline
                rig.ReparentInstrumentToTransform(micInstance.transform, attachPoint.Point, rebuild: false);
                return;
            }

            // TODO: Come up with a better means of doing this, because this is both cursed and barely adequate

            // Make sure the animator has taken the character out of t-pose
            animator.Update(0f);

            Transform rightHand;
            Transform rightThumbDistal;
            Transform rightLittleDistal;
            Transform rightIndexIntermediate;
            Transform rightIndexProximal;
            Transform rightLittleProximal;

            try
            {
                rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);

                // Needed to calculate position and rotation
                rightLittleDistal = animator.GetBoneTransform(HumanBodyBones.RightLittleDistal);
                rightLittleProximal = animator.GetBoneTransform(HumanBodyBones.RightLittleProximal);
                rightIndexIntermediate = animator.GetBoneTransform(HumanBodyBones.RightIndexIntermediate);
                rightIndexProximal = animator.GetBoneTransform(HumanBodyBones.RightIndexProximal);
                rightThumbDistal = animator.GetBoneTransform(HumanBodyBones.RightThumbDistal);
            }
            catch (System.NullReferenceException)
            {
                // We're missing bones we need, so never mind
                YargLogger.LogError("Custom character is missing one or more required hand bones!");
                return;
            }

            // Parent microphone to right hand
            var mic = Object.Instantiate(micPrefab, rightHand);

            // A character missing any of these would otherwise mount the microphone in the wrong place
            if (rightThumbDistal == null || rightIndexProximal == null || rightIndexIntermediate == null ||
                rightLittleDistal == null || rightLittleProximal == null)
            {
                Object.Destroy(mic);
                YargLogger.LogError("Custom character is missing one or more required hand bones!");
                return;
            }

            mic.transform.position = Vector3.Lerp(rightThumbDistal.position, rightIndexProximal.position, 0.25f);
        }

        private static void PoseBody(VenueCharacter character)
        {
            var animator = character.GetComponent<Animator>();
            if (animator != null)
            {
                animator.Update(0f);
            }
        }

        /// <summary>
        /// Checks the supplied <see cref="VRMCharacter"/> for genre-specific animator overrides.
        /// </summary>
        /// <returns>True when a genre-specific animator replaced the character's own.</returns>
        private static bool SetCustomGenreSpecificAnimator(VRMCharacter character)
        {
            if (character == null)
            {
                return false;
            }

            var animator = character.GetComponent<Animator>();
            if (animator == null)
            {
                return false;
            }

            var anims = character.GetGenreSpecificAnimations();
            if (anims == null || anims.Keys.Count <= 0)
            {
                return false;
            }

            // The genre choice needs the live chart, which only the gameplay scene's GameManager holds
            var gameManager = Object.FindAnyObjectByType<GameManager>();
            if (gameManager == null || gameManager.Chart == null || gameManager.Song == null)
            {
                return false;
            }

            var animationGenres = new List<Genrelizer.BaseGenre>();

            if (gameManager.Chart.AnimationGenre is not MiloAnimation.MiloAnimationGenre.None)
            {
                animationGenres.AddRange(Genrelizer.GetAnimationGenres(gameManager.Chart.AnimationGenre));
            }

            // Add the song's actual base genre at the end of the list, if we can't find any from the animation genre
            animationGenres.Add(Genrelizer.GetBaseGenre(gameManager.Song.Genre));

            Genrelizer.BaseGenre? genre = null;
            foreach (var animationGenre in animationGenres)
            {
                if (anims.ContainsKey(animationGenre))
                {
                    genre = animationGenre;
                    break;
                }
            }

            if (genre is null)
            {
                return false;
            }

            animator.runtimeAnimatorController = anims[genre.Value];
            animator.Rebind();
            return true;
        }

        private static void SetLayer(VenueCharacter character, string layerName)
        {
            int layer = LayerMask.NameToLayer(layerName);
            if (layer < 0)
            {
                return;
            }

            character.transform.SetLayerRecursive(layer);
        }

        private static VenueCharacter DestroyInstance(GameObject instance)
        {
            Object.Destroy(instance);
            return null;
        }
    }
}
