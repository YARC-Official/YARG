using UnityEditor;
using UnityEngine;
using YARG.Helpers;
using YARG.Venue.Characters;

namespace YARG.Editor
{
    /// <summary>
    /// Metadata entry point for a .yargchar export. Resolves the character through
    /// <see cref="BackgroundHelper.TryResolveCharacterRoot"/> and forwards the export to
    /// <see cref="BackgroundHelper.ExportCharacter"/>.
    /// </summary>
    public sealed class CharacterExportWindow : ContentExportWindow
    {
        private const string PREF_PREFIX = "character_export_";

        private bool _legacyRawBundle;

        /// <summary>
        /// Opens the window for a saved prefab asset. Called from the <c>VenueCharacter</c> context menu, which cannot
        /// reference this editor assembly directly.
        /// </summary>
        public static void ShowWindowForPrefab(string prefabAssetPath)
        {
            var window = GetWindow<CharacterExportWindow>("Export Character");
            window.ShowForPrefab(prefabAssetPath);
        }

        [MenuItem("YARG/Tools/Export Character")]
        private static void ExportSelectedCharacter()
        {
            var selected = Selection.activeGameObject;
            if (selected == null)
            {
                Debug.LogError("Export Character: select a character prefab or an instance of one first.");
                return;
            }

            ShowWindowForPrefab(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(selected));
        }

        protected override string Title => "Export Character";
        protected override string Kind => "Character Package";

        protected override string HelpText =>
            "Exports the character as a .yargchar package. A wrapper prefab is accepted when it contains exactly one " +
            "character. Export always uses the saved prefab asset.";

        protected override string CandidateLabel => "Character Prefab";
        protected override string PrefPrefix => PREF_PREFIX;
        protected override string Extension => "yargchar";
        protected override string DefaultFileName => "character";

        protected override bool TryResolve(GameObject candidate, out GameObject root, out string error)
        {
            return BackgroundHelper.TryResolveCharacterRoot(candidate, out root, out error);
        }

        protected override void DrawDetails()
        {
            var character = Root.GetComponent<VenueCharacter>();
            if (character == null)
            {
                return;
            }

            // Only a custom-animated character is tied to a slot, so only it declares a type in the package
            var type = character is VRMCharacter { UseCustomAnimations: true }
                ? character.Type.ToString()
                : "any slot";

            EditorGUILayout.LabelField("Type", type);
            EditorGUILayout.LabelField("Gender", character.CharacterGender.ToString());
        }

        protected override void DrawFormatOptions()
        {
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "Use this for compatibility with older YARG versions.", MessageType.None);

            _legacyRawBundle = EditorGUILayout.Toggle("Legacy raw bundle", _legacyRawBundle);
        }

        protected override void Write(string path, bool currentPlatformOnly)
        {
            BackgroundHelper.ExportCharacter(Root, path, ContentName, ContentAuthor, ContentDescription,
                _legacyRawBundle, currentPlatformOnly);
        }
    }
}
