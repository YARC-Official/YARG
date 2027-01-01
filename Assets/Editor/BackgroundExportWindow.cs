using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Venue.Characters;
using YARG.Venue.Characters.Rigging;

namespace YARG.Editor
{
    public sealed class BackgroundExportWindow : ContentExportWindow
    {
        private const string PREF_PREFIX = "background_export_";

        private static readonly string[] PREVIEW_EXTENSIONS =
        {
            ".png", ".jpg", ".jpeg",
        };

        private string _previewPath = string.Empty;
        private bool   _legacyRawBundle;

        /// <summary>
        /// Opens the window for a venue root, which is usually a scene object rather than a prefab asset. Called from
        /// the <c>BundleBackgroundManager</c> context menu, which cannot reference this editor assembly directly.
        /// </summary>
        public static void ShowWindowForSceneObject(GameObject candidate)
        {
            var window = GetWindow<BackgroundExportWindow>("Export Background");
            window.ShowForObject(candidate);
        }

        [MenuItem("YARG/Tools/Export Background")]
        private static void ExportSelectedBackground()
        {
            var selected = Selection.activeGameObject;
            if (selected == null)
            {
                Debug.LogError("Export Background: select the venue's BundleBackgroundManager first.");
                return;
            }

            ShowWindowForSceneObject(selected);
        }

        protected override string Title => "Export Background";
        protected override string Kind => "Venue Package";

        protected override string HelpText =>
            "Exports the venue as a .yarground package. The object carrying BundleBackgroundManager is packaged; a " +
            "wrapper above it is accepted when it contains exactly one. The preview image is optional.";

        protected override string CandidateLabel => "Venue Root";
        protected override bool AllowSceneObjects => true;
        protected override string PrefPrefix => PREF_PREFIX;
        protected override string Extension => "yarground";
        protected override string DefaultFileName => "venue";

        protected override bool TryResolve(GameObject candidate, out GameObject root, out string error)
        {
            return BackgroundHelper.TryResolveBackgroundRoot(candidate, out root, out error);
        }

        protected override void DrawDetails()
        {
            if (HasDrummerWithSharedHandTarget(Root))
            {
                EditorGUILayout.HelpBox(
                    "Both of the drummer's hand IK targets are inside the same object, so YARG cannot move the hands " +
                    "between the drums and the drummer will only play your animations. To fix this, put each target " +
                    "in an object of its own directly under the drummer's Animator, and update the paths in the " +
                    "animations.",
                    MessageType.Warning);
            }
        }

        public static bool HasDrummerWithSharedHandTarget(GameObject venueRoot) =>
            venueRoot.GetComponentsInChildren<VenueCharacter>(true)
                .Where(character => character.Type == VenueCharacter.CharacterType.Drums &&
                    character.SmoothDrumAnimations)
                .Any(drummer => DrumIKDriver.HasSharedHandTarget(drummer.GetComponent<Animator>()));

        protected override void DrawFormatOptions()
        {
            EditorGUILayout.Space();
            _previewPath = EditorGUILayout.TextField("Preview Image", _previewPath);
            if (GUILayout.Button("Browse for Preview Image..."))
            {
                var picked = EditorUtility.OpenFilePanel("Preview Image", string.Empty, "png,jpg,jpeg");
                if (!string.IsNullOrEmpty(picked))
                {
                    _previewPath = picked;
                }
            }

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "Use this for compatibility with older YARG versions; the metadata and the preview are dropped.",
                MessageType.None);

            _legacyRawBundle = EditorGUILayout.Toggle("Legacy raw bundle", _legacyRawBundle);
        }

        protected override void Write(string path, bool currentPlatformOnly)
        {
            BackgroundHelper.ExportBackground(Root, path, ContentName, ContentAuthor, ContentDescription,
                ReadPreviewBytes(), _legacyRawBundle, currentPlatformOnly);
        }

        protected override void OnTargetChanged()
        {
            _previewPath = string.Empty;
        }

        private byte[] ReadPreviewBytes()
        {
            if (string.IsNullOrWhiteSpace(_previewPath))
            {
                return null;
            }

            if (Array.IndexOf(PREVIEW_EXTENSIONS, Path.GetExtension(_previewPath).ToLowerInvariant()) < 0)
            {
                YargLogger.LogFormatWarning(
                    "Export Background: '{0}' is not a .png or .jpg; exporting without a preview.", _previewPath);
                return null;
            }

            try
            {
                var bytes = File.ReadAllBytes(_previewPath);
                if (bytes.Length > 0)
                {
                    return bytes;
                }

                YargLogger.LogFormatWarning("Export Background: '{0}' is empty; exporting without a preview.",
                    _previewPath);
                return null;
            }
            catch (Exception e)
            {
                YargLogger.LogWarning(
                    $"Export Background: could not read '{_previewPath}' ({e.Message}); exporting without a preview.");
                return null;
            }
        }
    }
}
