using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Player;
using YARG.Settings;
using YARG.Venue.Instruments;

namespace YARG.Venue.Characters
{
    /// <summary>
    /// The character a preview should use, or why there is none.
    /// </summary>
    public readonly struct PreviewCharacterResult
    {
        public readonly GameObject Prefab;
        public readonly string     Error;

        public PreviewCharacterResult(GameObject prefab, string error)
        {
            Prefab = prefab;
            Error = error;
        }
    }

    /// <summary>
    /// The live character of an instrument preview, and what happened while assembling it.
    /// </summary>
    public readonly struct PreviewAssemblyResult
    {
        public readonly GameObject Character;
        public readonly bool       MountedInstrument;
        public readonly string     Error;

        public PreviewAssemblyResult(GameObject character, bool mountedInstrument, string error)
        {
            Character = character;
            MountedInstrument = mountedInstrument;
            Error = error;
        }
    }

    /// <summary>
    /// Menu-side build and teardown of one character holding an instrument. The assembly itself is
    /// <see cref="CharacterAssembler.AssembleForPreview"/>; this owns the character prefabs and the bundles behind
    /// them for one menu visit.
    /// </summary>
    public sealed class PreviewCharacterAssembly : IDisposable
    {
        // The remote character the preview falls back to when the role has no custom character
        public const string FALLBACK_CHARACTER_ADDRESS = "Character/AmySinger";

        private readonly Transform                                    _container;
        private readonly ICollection<AsyncOperationHandle<GameObject>> _handles;

        private readonly Dictionary<string, GameObject> _prefabCache = new();
        private readonly List<AssetBundle>              _bundles     = new();

        private GameObject _instance;

        public PreviewCharacterAssembly(Transform container,
            ICollection<AsyncOperationHandle<GameObject>> handles)
        {
            _container = container;
            _handles = handles;
        }

        public GameObject Instance => _instance;

        /// <summary>
        /// Resolves the character for <paramref name="role"/>: the slot player's character, else the global custom
        /// character for that role, else the remote fallback character. A null prefab means the instrument should be
        /// previewed on its own; an error only says why a configured character is missing.
        /// </summary>
        public async UniTask<PreviewCharacterResult> ResolveCharacterAsync(VenueCharacter.CharacterType role,
            CancellationToken cancellationToken)
        {
            if (ResolveConfigured(role) is { } info)
            {
                var (prefab, error) = await LoadAsync(info, cancellationToken);
                if (prefab != null)
                {
                    return new PreviewCharacterResult(prefab, null);
                }

                // A configured character that fails is reported; the fallback is not worth complaining about
                var fallback = await LoadFallbackAsync(cancellationToken);
                return new PreviewCharacterResult(fallback, error);
            }

            return new PreviewCharacterResult(await LoadFallbackAsync(cancellationToken), null);
        }

        private static CustomCharacterInfo? ResolveConfigured(VenueCharacter.CharacterType role)
        {
            if (ProfileCustomization.GetCharacterForSlot(role) is { } profile &&
                profile.Source != CustomCharacterSource.None && !string.IsNullOrEmpty(profile.Identifier))
            {
                return profile;
            }

            var global = SettingsManager.Settings.CustomCharacters;
            return global != null && global.TryGetValue(role, out var info) &&
                info.Source != CustomCharacterSource.None && !string.IsNullOrEmpty(info.Identifier)
                    ? info
                    : null;
        }

        /// <summary>
        /// Builds the character and, when it can hold one, mounts <paramref name="instrumentPrefab"/>. The caller must
        /// destroy the previous assembly first; this always tears down what it replaces.
        /// </summary>
        public PreviewAssemblyResult Build(VenueCharacter.CharacterType role, GameObject characterPrefab,
            GameObject instrumentPrefab)
        {
            Teardown();

            if (characterPrefab == null)
            {
                return new PreviewAssemblyResult(null, false, null);
            }

            var character = CharacterAssembler.AssembleForPreview(characterPrefab, _container, role,
                instrumentPrefab);
            if (character == null)
            {
                return new PreviewAssemblyResult(null, false,
                    "This character could not be posed for the preview.");
            }

            // Updating the mesh when offscreen forces the bounding box calculation we do later to be correct
            foreach (var mesh in character.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                mesh.updateWhenOffscreen = true;
            }

            // Initialize caches the controller and its animation maps, so it has to run after the swap
            var animator = character.GetComponent<Animator>();
            if (animator != null)
            {
                character.Initialize(null, isCustom: true);
                character.SetPreviewIdle();
            }

            bool mounted = character.GetComponentsInChildren<InstrumentAnchors>(true).Length > 0;
            _instance = character.gameObject;

            string error = animator is { isHuman: false }
                ? "This character has no humanoid rig, so it cannot be posed or hold the instrument."
                : null;
            return new PreviewAssemblyResult(_instance, mounted, error);
        }

        public void Teardown()
        {
            if (_instance != null)
            {
                UnityEngine.Object.Destroy(_instance);
                _instance = null;
            }
        }

        public void Dispose()
        {
            Teardown();

            // Only now that the instances and the prefab cache are gone can the bundles go
            _prefabCache.Clear();

            foreach (var bundle in _bundles)
            {
                if (bundle != null)
                {
                    bundle.Unload(true);
                }
            }

            _bundles.Clear();
        }

        private async UniTask<GameObject> LoadFallbackAsync(CancellationToken cancellationToken)
        {
            if (!ContentDiscovery.CanUseRemoteContent())
            {
                return null;
            }

            await ContentDiscovery.WaitForCatalogAsync().AttachExternalCancellation(cancellationToken)
                .SuppressCancellationThrow();
            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            var (prefab, _) = await LoadAddressableAsync(FALLBACK_CHARACTER_ADDRESS, cancellationToken);
            return prefab;
        }

        private async UniTask<(GameObject Prefab, string Error)> LoadAsync(CustomCharacterInfo info,
            CancellationToken cancellationToken)
        {
            switch (info.Source)
            {
                case CustomCharacterSource.File:
                    var result = await CharacterPrefabLoader.LoadAsync(info.Identifier, cancellationToken, _bundles,
                        _prefabCache);
                    return (result.Prefab, result.Error);
                case CustomCharacterSource.Addressable:
                    return await LoadAddressableAsync(info.Identifier, cancellationToken);
                default:
                    return (null, null);
            }
        }

        private async UniTask<(GameObject Prefab, string Error)> LoadAddressableAsync(string key,
            CancellationToken cancellationToken)
        {
            string cacheKey = $"addressable:{key}";
            if (_prefabCache.TryGetValue(cacheKey, out var cached))
            {
                return (cached, cached == null ? $"'{key}' could not be loaded." : null);
            }

            var (prefab, error) =
                await ContentDiscovery.TryLoadAddressableAsync<GameObject>(key, _handles, cancellationToken);

            _prefabCache[cacheKey] = prefab;

            if (prefab == null)
            {
                YargLogger.LogWarning($"Failed to load the preview character {key}: {error}");
                return (null, $"'{key}' could not be loaded.");
            }

            return (prefab, null);
        }
    }
}
