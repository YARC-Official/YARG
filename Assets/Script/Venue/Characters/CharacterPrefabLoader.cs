using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using YARG.Helpers;

namespace YARG.Venue.Characters
{
    public readonly struct CharacterLoadResult
    {
        public readonly GameObject               Prefab;
        public readonly CharacterPackageMetadata Metadata;
        public readonly string                   Error;

        public CharacterLoadResult(GameObject prefab, CharacterPackageMetadata metadata, string error)
        {
            Prefab = prefab;
            Metadata = metadata;
            Error = error;
        }
    }

    /// <summary>
    /// Opens a <c>.yargchar</c> and reads its prefab.
    /// </summary>
    public static class CharacterPrefabLoader
    {
        // Character select asks for a load per carousel slot at once, and each one is a whole AssetBundle
        private const int MAX_CONCURRENT_LOADS = 4;

        private static readonly SemaphoreSlim LOAD_SLOTS = new(MAX_CONCURRENT_LOADS);

        public static async UniTask<CharacterLoadResult> LoadAsync(string path, CancellationToken cancellationToken,
            ICollection<AssetBundle> ownedBundles, Dictionary<string, GameObject> prefabCache = null)
        {
            if (!TryPrepare(path, prefabCache, out string fullPath, out var location, out var metadata,
                    out var cached, out string error))
            {
                return Failure(metadata, error);
            }

            if (cached != null)
            {
                return new CharacterLoadResult(cached, metadata, null);
            }

            var bundle = await LoadBundleAsync(location, cancellationToken);

            if (bundle == null)
            {
                CacheFailure(prefabCache, fullPath);
                return Failure(metadata, $"'{fullPath}' is not a character bundle.");
            }

            if (cancellationToken.IsCancellationRequested)
            {
                bundle.Unload(true);
                throw new OperationCanceledException(cancellationToken);
            }

            ownedBundles.Add(bundle);
            return ReadPrefab(bundle, fullPath, metadata, ownedBundles, prefabCache);
        }

        public static CharacterLoadResult Load(string path, ICollection<AssetBundle> ownedBundles,
            Dictionary<string, GameObject> prefabCache = null)
        {
            if (!TryPrepare(path, prefabCache, out string fullPath, out var location, out var metadata,
                    out var cached, out string error))
            {
                return Failure(metadata, error);
            }

            if (cached != null)
            {
                return new CharacterLoadResult(cached, metadata, null);
            }

            var bundle = ContentPackageReader.OpenBundle(location, out _);
            if (bundle == null)
            {
                CacheFailure(prefabCache, fullPath);
                return Failure(metadata, $"'{fullPath}' is not a character bundle.");
            }

            ownedBundles.Add(bundle);
            return ReadPrefab(bundle, fullPath, metadata, ownedBundles, prefabCache);
        }

        private static async UniTask<AssetBundle> LoadBundleAsync(ContentPackageLocation location,
            CancellationToken cancellationToken)
        {
            await LOAD_SLOTS.WaitAsync(cancellationToken).AsUniTask();
            try
            {
                return await AssetBundle.LoadFromFileAsync(location.FilePath, 0, location.BundleOffset).ToUniTask();
            }
            finally
            {
                LOAD_SLOTS.Release();
            }
        }

        private static bool TryPrepare(string path, Dictionary<string, GameObject> prefabCache, out string fullPath,
            out ContentPackageLocation location, out CharacterPackageMetadata metadata, out GameObject cached,
            out string error)
        {
            fullPath = null;
            location = default;
            metadata = default;
            cached = null;

            if (string.IsNullOrEmpty(path))
            {
                error = "No character file was given.";
                return false;
            }

            try
            {
                fullPath = Path.GetFullPath(path);
            }
            catch (Exception ex)
            {
                error = $"'{path}' is not a valid character path ({ex.Message}).";
                return false;
            }

            if (!CharacterPackage.TryOpen(fullPath, out location, out metadata, out error))
            {
                CacheFailure(prefabCache, fullPath);
                return false;
            }

            if (prefabCache == null || !prefabCache.TryGetValue(fullPath, out cached))
            {
                return true;
            }

            if (cached == null)
            {
                error = $"'{fullPath}' could not be loaded.";
                return false;
            }

            error = null;
            return true;
        }

        private static CharacterLoadResult ReadPrefab(AssetBundle bundle, string fullPath,
            CharacterPackageMetadata metadata, ICollection<AssetBundle> ownedBundles,
            Dictionary<string, GameObject> prefabCache)
        {
            // KEEP THIS PATH LOWERCASE
            var prefab = bundle.LoadAsset<GameObject>(BackgroundHelper.CHARACTER_PREFAB_PATH.ToLowerInvariant());
            if (prefab == null)
            {
                CacheFailure(prefabCache, fullPath);
                return Failure(metadata,
                    $"'{fullPath}' does not contain a {BackgroundHelper.CHARACTER_PREFAB_PATH} prefab.");
            }

            var shaderBundle =
                BackgroundHelper.LoadMetalShaders(bundle, prefab, BackgroundHelper.ExportType.Character);
            if (shaderBundle != null)
            {
                ownedBundles.Add(shaderBundle);
            }

            if (prefabCache != null)
            {
                prefabCache[fullPath] = prefab;
            }

            return new CharacterLoadResult(prefab, metadata, null);
        }

        private static void CacheFailure(Dictionary<string, GameObject> prefabCache, string fullPath)
        {
            if (prefabCache != null)
            {
                prefabCache[fullPath] = null;
            }
        }

        private static CharacterLoadResult Failure(CharacterPackageMetadata metadata, string error)
        {
            return new CharacterLoadResult(null, metadata, error);
        }
    }
}
