using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UI;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Menu.Settings;
using YARG.Settings.Preview;
using YARG.Venue.Characters;

namespace YARG.Settings.Metadata
{
    public class CharacterPreviewBuilder : IPreviewBuilder
    {
        private static Transform          _worldContainer;
        private static GameObject         _previewWorld;
        private static GameObject         _previewUI;
        private static GameObject         _characterPrefab;

        private static TextMeshProUGUI _nameText;
        private static TextMeshProUGUI _authorText;

        private static GameObject         _characterInstance;
        private static CharacterPreview   _previewScriptInstance;
        private static GameObject         _worldInstance;
        private static GameObject         _uiInstance;
        private static CharacterPreviewUI _uiScriptInstance;

        public static  string             CharacterFile;

        public CharacterPreviewBuilder()
        {
        }

        public UniTask BuildPreviewWorld(Transform worldContainer)
        {
            _worldContainer = worldContainer;

            // Instantiate the world first since we may need it if the user subsequently selects a character
            if (_previewWorld == null)
            {
                _previewWorld = Addressables
                    .LoadAssetAsync<GameObject>("SettingPreviews/CharacterPreview")
                    .WaitForCompletion();
            }

            if (_previewWorld == null)
            {
                YargLogger.LogError("Failed to load addressable character preview world prefab!");
                return UniTask.CompletedTask;
            }

            // Instantiate the preview prefab
            var go = Object.Instantiate(_previewWorld, worldContainer);
            _worldInstance = go;
            _previewScriptInstance = go.GetComponent<CharacterPreview>();

            if (string.IsNullOrEmpty(CharacterFile))
            {
                return UniTask.CompletedTask;
            }

            if (_characterPrefab != null)
            {
                Object.Destroy(_characterPrefab);
                _characterPrefab = null;
            }

            if (TryLoadCharacterPrefab(out var bundles))
            {
                _characterInstance = _previewScriptInstance.Initialize(_characterPrefab);
            }

            ReleaseBundles(bundles);

            return UniTask.CompletedTask;
        }

        public async UniTask BuildPreviewUI(Transform uiContainer)
        {
            if (_previewUI == null)
            {
                _previewUI = Addressables
                    .LoadAssetAsync<GameObject>("SettingPreviews/CharacterPreviewUI")
                    .WaitForCompletion();
            }

            var go = Object.Instantiate(_previewUI, uiContainer);
            _uiInstance = go;

            _uiScriptInstance = go.GetComponent<CharacterPreviewUI>();
            _uiScriptInstance.Initialize(_characterInstance);

            // Enable and wait for layouts to rebuild
            await UniTask.WaitForEndOfFrame(SettingsMenu.Instance);

            // Skip the game object was somehow destroyed
            if (go == null)
            {
                return;
            }

            // Show the raw image
            var previewTexture = go.GetComponentInChildren<RawImage>();
            previewTexture.color = Color.white;

            // Bind the preview texture and keep it sized as the panel layout and window change
            previewTexture.gameObject.AddComponent<PreviewTextureFitter>();
        }

        public static void ChangeCharacter(string path)
        {
            CharacterFile = path;

            // If the world instance doesn't exist, just skip
            if (_worldInstance == null)
            {
                return;
            }

            if (string.IsNullOrEmpty(CharacterFile))
            {
                // Despawn the character preview
                _previewScriptInstance.Disable();
                _uiScriptInstance.Disable();
                _uiInstance = null;
                _characterPrefab = null;
                return;
            }

            if (!TryLoadCharacterPrefab(out var bundles))
            {
                ReleaseBundles(bundles);
                return;
            }

            if (_previewWorld == null)
            {
                _previewWorld = Addressables
                    .LoadAssetAsync<GameObject>("SettingPreviews/CharacterPreview")
                    .WaitForCompletion();

                // Instantiate the preview prefab
                var go = Object.Instantiate(_previewWorld, _worldContainer);
                _previewScriptInstance = go.GetComponent<CharacterPreview>();
                _worldInstance = go;

                _characterInstance = _previewScriptInstance.Initialize(_characterPrefab);
            }
            else
            {
                _characterInstance = _previewScriptInstance.Reinitialize(_characterPrefab);
            }

            _uiScriptInstance.Initialize(_characterInstance);

            ReleaseBundles(bundles);
        }

        private static bool TryLoadCharacterPrefab(out List<AssetBundle> bundles)
        {
            _characterPrefab = null;
            bundles = null;

            if (string.IsNullOrEmpty(CharacterFile))
            {
                return false;
            }

            bundles = new List<AssetBundle>();
            var result = CharacterPrefabLoader.Load(CharacterFile, bundles);

            if (result.Error != null)
            {
                YargLogger.LogWarning(result.Error);
                return false;
            }

            _characterPrefab = result.Prefab;
            return true;
        }

        private static void ReleaseBundles(List<AssetBundle> bundles)
        {
            if (bundles == null)
            {
                return;
            }

            foreach (var bundle in bundles)
            {
                bundle?.Unload(false);
            }
        }
    }
}
