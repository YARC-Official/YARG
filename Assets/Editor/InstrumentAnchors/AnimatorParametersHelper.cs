using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using YARG.Venue.Characters;

namespace YARG.Editor.InstrumentAnchors
{
    /// <summary>
    /// Diagnostics for the <see cref="RuntimeAnimatorController"/> that <c>VenueCharacter.Initialize</c> reads,
    /// including the <c>isHumanMotion</c> check and the humanoid AvatarMask bitfield trap on finger layers.
    /// </summary>
    public sealed class ControllerDiagnostics
    {
        public string ControllerPath;
        public string ClipName;
        public float  ClipLength;
        public float  FrameRate;
        public bool   IsHumanMotion;
        public int    TotalClipCount;
        public List<string> Warnings = new List<string>();
        public List<string> Errors = new List<string>();
    }

    /// <summary>
    /// One row of the tempo preview table, computed by <c>VenueCharacter.ComputeSpeedAdjustments</c>.
    /// </summary>
    public sealed class TempoPreviewRow
    {
        public float Bpm;
        public float RawSpeedAdjustment;
        public float ClampedSpeedAdjustment;
    }

    /// <summary>
    /// Editor-side helper for the animation-controller half of instrument anchor authoring: controller
    /// diagnostics, <c>ActionsPerAnimationCycle</c> suggestions, tempo preview, and safe
    /// <c>AnimatorParameters.json</c> read/write with forced reimport and round-trip verification.
    /// </summary>
    public static class AnimatorParametersHelper
    {
        public const string ParametersFileName = "AnimatorParameters.json";

        private const string ActionsPerAnimationCycleKey = "ActionsPerAnimationCycle";
        private const string FramesToFirstHitKey = "FramesToFirstHit";

        private static readonly float[] DefaultSampleBpms = { 90f, 120f, 150f, 180f };

        private static readonly AvatarMaskBodyPart[] NonFingerHumanoidBodyParts =
        {
            AvatarMaskBodyPart.Root,
            AvatarMaskBodyPart.Body,
            AvatarMaskBodyPart.Head,
            AvatarMaskBodyPart.LeftLeg,
            AvatarMaskBodyPart.RightLeg,
            AvatarMaskBodyPart.LeftArm,
            AvatarMaskBodyPart.RightArm,
            AvatarMaskBodyPart.LeftHandIK,
            AvatarMaskBodyPart.RightHandIK,
            AvatarMaskBodyPart.LeftFootIK,
            AvatarMaskBodyPart.RightFootIK
        };

        /// <summary>
        /// Inspects the first animation clip (the exact clip <c>VenueCharacter.Initialize</c> reads) and every
        /// finger layer's <see cref="AvatarMask"/>. Adds an error when the clip is generic (not humanoid) and a
        /// warning when a finger mask enables non-finger humanoid body parts.
        /// </summary>
        public static ControllerDiagnostics InspectController(RuntimeAnimatorController controller)
        {
            var diagnostics = new ControllerDiagnostics();
            if (controller == null)
            {
                diagnostics.Errors.Add("No RuntimeAnimatorController assigned.");
                return diagnostics;
            }

            diagnostics.ControllerPath = AssetDatabase.GetAssetPath(controller);

            var clips = controller.animationClips;
            diagnostics.TotalClipCount = clips != null ? clips.Length : 0;
            if (clips == null || clips.Length == 0)
            {
                diagnostics.Errors.Add("The controller has no animation clips; VenueCharacter.Initialize reads animationClips[0].");
                return diagnostics;
            }

            var clip = clips[0];
            if (clip == null)
            {
                diagnostics.Errors.Add("animationClips[0] is null.");
                return diagnostics;
            }

            diagnostics.ClipName = clip.name;
            diagnostics.ClipLength = clip.length;
            diagnostics.FrameRate = clip.frameRate;
            diagnostics.IsHumanMotion = clip.isHumanMotion;

            if (!clip.isHumanMotion)
            {
                diagnostics.Errors.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "animationClips[0] ('{0}') is not human motion; generic clips silently fail on VRM avatars.",
                    clip.name));
            }

            if (clip.length <= 0.001f)
            {
                diagnostics.Warnings.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "animationClips[0] ('{0}') has zero length; ActionsPerAnimationCycle cannot be computed.",
                    clip.name));
            }

            if (clip.frameRate <= 0.001f)
            {
                diagnostics.Warnings.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "animationClips[0] ('{0}') has a zero frame rate; FramesToFirstHit cannot be converted to seconds.",
                    clip.name));
            }

            if (controller is AnimatorController animatorController)
            {
                InspectFingerLayerMasks(animatorController, diagnostics);
            }

            return diagnostics;
        }

        /// <summary>
        /// Suggests an integer <c>ActionsPerAnimationCycle</c> for a reference BPM:
        /// <c>Mathf.Max(1, Mathf.RoundToInt(clipLength / (60 / bpm)))</c>.
        /// </summary>
        public static int SuggestActionsPerCycle(float clipLengthSeconds, float referenceBpm)
        {
            float bpm = Mathf.Max(1f, referenceBpm);
            return Mathf.Max(1, Mathf.RoundToInt(clipLengthSeconds / (60f / bpm)));
        }

        /// <summary>
        /// Computes the BPM implied by a clip length and an action count:
        /// <c>60 / (clipLength / actionsPerCycle)</c>, or <c>0</c> when either input is invalid.
        /// </summary>
        public static float ComputeImpliedBpm(float clipLengthSeconds, int actionsPerCycle)
        {
            return actionsPerCycle > 0 && clipLengthSeconds > 0f
                ? 60f / (clipLengthSeconds / actionsPerCycle)
                : 0f;
        }

        /// <summary>
        /// Builds tempo preview rows for <paramref name="sampleBpms"/> (default <c>90, 120, 150, 180</c>) through the
        /// same <c>VenueCharacter.ComputeSpeedAdjustments</c> the runtime uses. Returns an empty list when the clip
        /// length or action count is invalid.
        /// </summary>
        public static List<TempoPreviewRow> BuildTempoPreview(
            float clipLengthSeconds,
            int actionsPerCycle,
            float[] sampleBpms = null)
        {
            var rows = new List<TempoPreviewRow>();
            if (clipLengthSeconds <= 0f || actionsPerCycle <= 0)
            {
                return rows;
            }

            float[] bpms = sampleBpms != null && sampleBpms.Length > 0 ? sampleBpms : DefaultSampleBpms;
            for (int i = 0; i < bpms.Length; i++)
            {
                float bpm = bpms[i];
                if (bpm <= 0f)
                {
                    continue;
                }

                var (rawSpeed, clampedSpeed) =
                    VenueCharacter.ComputeSpeedAdjustments(clipLengthSeconds, actionsPerCycle, 60f / bpm);

                rows.Add(new TempoPreviewRow
                {
                    Bpm = bpm,
                    RawSpeedAdjustment = rawSpeed,
                    ClampedSpeedAdjustment = clampedSpeed
                });
            }

            return rows;
        }

        /// <summary>
        /// Resolves the sibling <c>AnimatorParameters.json</c> path in the controller's directory, or
        /// <c>null</c> when the controller is not a project asset.
        /// </summary>
        public static string ResolveDefaultJsonPath(RuntimeAnimatorController controller)
        {
            if (controller == null)
            {
                return null;
            }

            string controllerPath = AssetDatabase.GetAssetPath(controller);
            if (string.IsNullOrEmpty(controllerPath))
            {
                return null;
            }

            string directory = Path.GetDirectoryName(controllerPath);
            if (string.IsNullOrEmpty(directory))
            {
                return null;
            }

            directory = directory.Replace('\\', '/');
            return directory + "/" + ParametersFileName;
        }

        /// <summary>
        /// Reads <c>ActionsPerAnimationCycle</c> and <c>FramesToFirstHit</c> from an
        /// <c>AnimatorParameters.json</c> file using the same <c>Dictionary&lt;string, int&gt;</c> schema as
        /// <c>BackgroundManager</c>. Missing keys are reported through <paramref name="error"/>.
        /// </summary>
        public static bool TryLoadParametersJson(
            string assetPath,
            out int actionsPerCycle,
            out int framesToFirstHit,
            out string error)
        {
            actionsPerCycle = 0;
            framesToFirstHit = 0;
            error = null;

            if (string.IsNullOrEmpty(assetPath))
            {
                error = "AnimatorParameters.json path is empty.";
                return false;
            }

            if (!File.Exists(assetPath))
            {
                error = "AnimatorParameters.json not found at '" + assetPath + "'.";
                return false;
            }

            string json;
            try
            {
                json = File.ReadAllText(assetPath);
            }
            catch (Exception exception)
            {
                error = "Failed to read '" + assetPath + "': " + exception.Message;
                return false;
            }

            Dictionary<string, int> values;
            try
            {
                values = JsonConvert.DeserializeObject<Dictionary<string, int>>(json);
            }
            catch (Exception exception)
            {
                error = "Failed to parse '" + assetPath + "': " + exception.Message;
                return false;
            }

            if (values == null)
            {
                error = "AnimatorParameters.json parsed to null.";
                return false;
            }

            bool hasActions = values.TryGetValue(ActionsPerAnimationCycleKey, out actionsPerCycle);
            bool hasFrames = values.TryGetValue(FramesToFirstHitKey, out framesToFirstHit);
            if (!hasActions && !hasFrames)
            {
                error = "AnimatorParameters.json contains neither '"
                        + ActionsPerAnimationCycleKey + "' nor '"
                        + FramesToFirstHitKey + "'.";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Writes <c>{"ActionsPerAnimationCycle":N,"FramesToFirstHit":M}</c> next to the controller, forces a
        /// reimport, and verifies the file deserializes back to the same values.
        /// </summary>
        public static bool WriteParametersJson(
            string assetPath,
            int actionsPerCycle,
            int framesToFirstHit,
            out string summary)
        {
            summary = null;

            if (string.IsNullOrEmpty(assetPath))
            {
                summary = "AnimatorParameters.json path is empty.";
                return false;
            }

            if (actionsPerCycle <= 0)
            {
                summary = "ActionsPerAnimationCycle must be greater than zero.";
                return false;
            }

            if (framesToFirstHit < 0)
            {
                summary = "FramesToFirstHit must be zero or greater.";
                return false;
            }

            var values = new Dictionary<string, int>
            {
                { ActionsPerAnimationCycleKey, actionsPerCycle },
                { FramesToFirstHitKey, framesToFirstHit }
            };

            string json = JsonConvert.SerializeObject(values, Formatting.Indented);
            string directory = Path.GetDirectoryName(assetPath);
            try
            {
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllText(assetPath, json);
            }
            catch (Exception exception)
            {
                summary = "Failed to write '" + assetPath + "': " + exception.Message;
                return false;
            }

            string normalizedPath = assetPath.Replace('\\', '/');
            AssetDatabase.ImportAsset(normalizedPath, ImportAssetOptions.ForceUpdate);

            if (!TryLoadParametersJson(assetPath, out int roundTripActions, out int roundTripFrames, out string error))
            {
                summary = "Wrote '" + assetPath + "' but round-trip verification failed: " + error;
                return false;
            }

            if (roundTripActions != actionsPerCycle || roundTripFrames != framesToFirstHit)
            {
                summary = string.Format(
                    CultureInfo.InvariantCulture,
                    "Wrote '{0}' but round-trip values differ (ActionsPerAnimationCycle {1} -> {2}, FramesToFirstHit {3} -> {4}).",
                    assetPath,
                    actionsPerCycle,
                    roundTripActions,
                    framesToFirstHit,
                    roundTripFrames);
                return false;
            }

            summary = string.Format(
                CultureInfo.InvariantCulture,
                "Wrote '{0}' with ActionsPerAnimationCycle = {1} and FramesToFirstHit = {2}.",
                assetPath,
                actionsPerCycle,
                framesToFirstHit);
            return true;
        }

        private static void InspectFingerLayerMasks(AnimatorController controller, ControllerDiagnostics diagnostics)
        {
            var layers = controller.layers;
            if (layers == null)
            {
                return;
            }

            for (int i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                string layerName = layer.name ?? string.Empty;
                if (layerName.IndexOf("Finger", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                var mask = layer.avatarMask;
                if (mask == null)
                {
                    diagnostics.Warnings.Add(string.Format(
                        CultureInfo.InvariantCulture,
                        "Finger layer '{0}' has no AvatarMask; it drives the whole humanoid rig.",
                        layerName));
                    continue;
                }

                for (int partIndex = 0; partIndex < NonFingerHumanoidBodyParts.Length; partIndex++)
                {
                    AvatarMaskBodyPart part = NonFingerHumanoidBodyParts[partIndex];
                    if (!mask.GetHumanoidBodyPartActive(part))
                    {
                        continue;
                    }

                    diagnostics.Warnings.Add(string.Format(
                        CultureInfo.InvariantCulture,
                        "Finger layer '{0}' mask enables non-finger humanoid part '{1}'; clear the humanoid bitfield so the layer only drives finger bones.",
                        layerName,
                        part));
                }
            }
        }
    }
}
