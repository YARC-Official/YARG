using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using YARG.Core.Logging;
using YARG.Settings;

namespace YARG.Helpers
{
    public static class ContentDiscovery
    {
        // Windows and macOS default to case-insensitive filesystems, Linux does not
        private static readonly StringComparison PathComparison =
            RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
                ? StringComparison.Ordinal
                : StringComparison.OrdinalIgnoreCase;

        public static bool CanUseRemoteContent()
        {
            return !GlobalVariables.OfflineMode && SettingsManager.Settings.AllowRemoteContent.Value;
        }

        public static async UniTask WaitForCatalogAsync()
        {
            var loader = RemoteCatalogLoader.Instance;
            if (loader != null)
            {
                await loader.WaitForCatalogAsync();
            }
        }

        public static UniTask<List<IResourceLocation>> LoadLocationsAsync(object key)
        {
            return AwaitLocationsAsync(key, () => Addressables.LoadResourceLocationsAsync(key));
        }

        public static UniTask<List<IResourceLocation>> LoadLocationsAsync(object[] keys, Addressables.MergeMode mode)
        {
            return AwaitLocationsAsync(string.Join(", ", keys),
                () => Addressables.LoadResourceLocationsAsync(keys, mode));
        }

        /// <summary>
        /// Logs <paramref name="message"/> the first time <paramref name="key"/> is seen, so a repeated selection does
        /// not repeat the warning.
        /// </summary>
        public static void WarnOnce(ISet<string> warned, string key, string message)
        {
            if (warned.Add(key))
            {
                YargLogger.LogWarning(message);
            }
        }

        /// <summary>
        /// Loads an addressable and moves its handle into <paramref name="ownedHandles"/>. The handle is released
        /// instead when the load fails, is cancelled, or <paramref name="validate"/> rejects the asset.
        /// </summary>
        /// <returns>The asset and a <c>null</c> error, or a <c>null</c> asset and the reason it was rejected.</returns>
        public static async UniTask<(T Asset, string Error)> TryLoadAddressableAsync<T>(string key,
            ICollection<AsyncOperationHandle<T>> ownedHandles, CancellationToken cancellationToken = default,
            Func<T, string> validate = null)
            where T : UnityEngine.Object
        {
            AsyncOperationHandle<T> handle = default;
            var transferred = false;

            try
            {
                handle = Addressables.LoadAssetAsync<T>(key);
                await handle.Task;

                if (cancellationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException(cancellationToken);
                }

                if (handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null)
                {
                    return (null, $"'{key}' failed to load");
                }

                string rejection = validate?.Invoke(handle.Result);
                if (rejection != null)
                {
                    return (null, rejection);
                }

                ownedHandles.Add(handle);
                transferred = true;
                return (handle.Result, null);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return (null, $"'{key}' failed to load: {ex.Message}");
            }
            finally
            {
                // Ownership only moves to the caller's collection once the asset is usable
                if (!transferred && handle.IsValid())
                {
                    Addressables.Release(handle);
                }
            }
        }

        public static string ResolveLocalFilePath(string root, string identifier)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(identifier))
            {
                return null;
            }

            string fullPath;
            string fullRoot;
            try
            {
                fullPath = Path.GetFullPath(Path.Combine(root, identifier));
                fullRoot = Path.GetFullPath(root);
            }
            catch (Exception)
            {
                return null;
            }

            var rootPrefix = fullRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? fullRoot
                : fullRoot + Path.DirectorySeparatorChar;

            if (!fullPath.StartsWith(rootPrefix, PathComparison))
            {
                return null;
            }

            return File.Exists(fullPath) ? fullPath : null;
        }

        // Identifiers are relative to their root so the settings survive the content folder being moved
        public static string MakeRelativeIdentifier(string root, string filePath)
        {
            return Path.GetRelativePath(root, filePath).Replace('\\', '/');
        }

        public static string StripAddressPrefix(string key, string prefix)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return key.Substring(prefix.Length);
            }

            return key;
        }

        public static List<string> EnumerateLocalFiles(string root, string pattern)
        {
            var files = new List<string>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                return files;
            }

            try
            {
                files.AddRange(Directory.EnumerateFiles(root, pattern, PathHelper.SafeSearchOptions));
            }
            catch (Exception ex)
            {
                YargLogger.LogWarning($"Failed to enumerate {pattern} files in {root}: {ex.Message}");
                return files;
            }

            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }

        private static async UniTask<List<IResourceLocation>> AwaitLocationsAsync(object source,
            Func<AsyncOperationHandle<IList<IResourceLocation>>> load)
        {
            AsyncOperationHandle<IList<IResourceLocation>> handle = default;
            try
            {
                handle = load();
                await handle.Task;

                if (handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null)
                {
                    return null;
                }

                return new List<IResourceLocation>(handle.Result);
            }
            catch (Exception ex)
            {
                YargLogger.LogWarning($"Failed to load resource locations for {source}: {ex.Message}");
                return null;
            }
            finally
            {
                if (handle.IsValid())
                {
                    Addressables.Release(handle);
                }
            }
        }
    }
}
