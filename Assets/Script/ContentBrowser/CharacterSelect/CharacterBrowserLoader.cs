using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UniVRM10;
using YARG.Core.Logging;
using YARG.Localization;
using YARG.Settings.Customization;
using YARG.Venue.Characters;
using CharacterInfo = YARG.ContentBrowser.CharacterSelect.CharacterDisplayManager.CharacterInfo;

namespace YARG.ContentBrowser.CharacterSelect
{
    /// <summary>
    /// Loads the browser's ordered character catalog and owns its Addressables handles.
    /// </summary>
    internal sealed class CharacterBrowserLoader : IDisposable
    {
        private sealed class CharacterSlot
        {
            public CharacterInfo Info { get; private set; }
            public bool IsLoaded => Info != null;

            public void MarkLoaded(CharacterInfo info) => Info = info;
        }

        private sealed class LoadProgress
        {
            private readonly LoadingContext _context;
            private readonly int _totalCount;
            private int _loadedCount;

            public LoadProgress(LoadingContext context, int totalCount)
            {
                _context = context;
                _totalCount = totalCount;
            }

            public void Report()
            {
                var current = Interlocked.Increment(ref _loadedCount);
                _context.SetSubText($"Loading characters ({current}/{_totalCount})");
            }
        }

        private readonly struct CharacterMetadata
        {
            public string Name { get; }
            public string Author { get; }

            public CharacterMetadata(string name, string author)
            {
                Name = name;
                Author = author;
            }
        }

        private readonly List<CharacterSlot> _slots = new();
        private bool _loadingOverlayDismissed;

        public bool IsFinished { get; private set; }

        public bool AreInitialSlotsReady()
        {
            if (IsFinished)
            {
                return true;
            }

            var count = _slots.Count;
            if (count < 5)
            {
                return false;
            }

            return _slots[0].IsLoaded
                && _slots[1].IsLoaded
                && _slots[2].IsLoaded
                && _slots[count - 2].IsLoaded
                && _slots[count - 1].IsLoaded;
        }

        public List<CharacterInfo> LoadedCharacters()
        {
            var characters = new List<CharacterInfo>();
            foreach (var slot in _slots)
            {
                if (slot.IsLoaded)
                {
                    characters.Add(slot.Info);
                }
            }

            return characters;
        }

        public void DismissProgress() => _loadingOverlayDismissed = true;

        public async UniTask LoadAsync(LoadingContext context, CancellationToken cancellationToken)
        {
            AsyncOperationHandle<IList<IResourceLocation>> locationsHandle = default;

            try
            {
                var files = GetLocalCharacterFiles();
                locationsHandle = Addressables.LoadResourceLocationsAsync("character");
                await locationsHandle.Task;
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                var locations = GetRemoteCharacterLocations(locationsHandle);
                var slots = CreateSlots(files.Length + locations.Count);
                _slots.Clear();
                _slots.AddRange(slots);
                var progress = new LoadProgress(
                    context: context,
                    totalCount: slots.Length);
                var tasks = CreateLoadTasks(
                    files: files,
                    locations: locations,
                    slots: slots,
                    progress: progress,
                    cancellationToken: cancellationToken);
                await UniTask.WhenAll(tasks);
            }
            catch (Exception exception)
            {
                YargLogger.LogError($"Error loading characters: {exception.Message}");
            }
            finally
            {
                IsFinished = true;

                if (locationsHandle.IsValid())
                {
                    Addressables.Release(locationsHandle);
                }
            }
        }

        private static string[] GetLocalCharacterFiles()
        {
            var folder = Path.Combine(CustomContentManager.CustomizationDirectory, "characters");
            var files = Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.yargchar")
                : Array.Empty<string>();
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            return files;
        }

        private static List<IResourceLocation> GetRemoteCharacterLocations(
            AsyncOperationHandle<IList<IResourceLocation>> handle)
        {
            var locations = new List<IResourceLocation>();
            if (handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null)
            {
                return locations;
            }

            locations.AddRange(handle.Result);
            locations.Sort(CompareLocations);
            return locations;
        }

        private static int CompareLocations(IResourceLocation first, IResourceLocation second) =>
            StringComparer.OrdinalIgnoreCase.Compare(
                x: first.PrimaryKey,
                y: second.PrimaryKey);

        private static CharacterSlot[] CreateSlots(int count)
        {
            var slots = new CharacterSlot[count];
            for (var index = 0; index < count; index++)
            {
                slots[index] = new CharacterSlot();
            }

            return slots;
        }

        private List<UniTask> CreateLoadTasks(
            string[] files,
            IReadOnlyList<IResourceLocation> locations,
            CharacterSlot[] slots,
            LoadProgress progress,
            CancellationToken cancellationToken)
        {
            var tasks = new List<UniTask>(slots.Length);
            if (slots.Length > 0)
            {
                tasks.Add(LoadSlotAsync(
                    slot: slots[0],
                    index: 0,
                    files: files,
                    locations: locations,
                    progress: progress,
                    cancellationToken: cancellationToken));
            }

            for (var left = 1; left <= slots.Length - left; left++)
            {
                var right = slots.Length - left;
                tasks.Add(LoadSlotAsync(
                    slot: slots[left],
                    index: left,
                    files: files,
                    locations: locations,
                    progress: progress,
                    cancellationToken: cancellationToken));
                if (right != left)
                {
                    tasks.Add(LoadSlotAsync(
                        slot: slots[right],
                        index: right,
                        files: files,
                        locations: locations,
                        progress: progress,
                        cancellationToken: cancellationToken));
                }
            }

            return tasks;
        }

        private async UniTask LoadSlotAsync(
            CharacterSlot slot,
            int index,
            string[] files,
            IReadOnlyList<IResourceLocation> locations,
            LoadProgress progress,
            CancellationToken cancellationToken)
        {
            var info = await TryLoadCharacter(
                index: index,
                files: files,
                locations: locations,
                cancellationToken: cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                ReleaseCharacterInfo(info);
                return;
            }

            if (info == null)
            {
                _slots.Remove(slot);
            }
            else
            {
                slot.MarkLoaded(info);
            }

            if (!_loadingOverlayDismissed && !IsFinished)
            {
                progress.Report();
            }
        }

        private async UniTask<CharacterInfo> TryLoadCharacter(
            int index,
            string[] files,
            IReadOnlyList<IResourceLocation> locations,
            CancellationToken cancellationToken)
        {
            try
            {
                return index < files.Length
                    ? await LoadLocalCharacter(
                        file: files[index],
                        cancellationToken: cancellationToken)
                    : await LoadRemoteCharacter(
                        location: locations[index - files.Length],
                        cancellationToken: cancellationToken);
            }
            catch (Exception exception)
            {
                YargLogger.LogError($"Error loading character: {exception.Message}");
                return null;
            }
        }

        private async UniTask<CharacterInfo> LoadLocalCharacter(
            string file,
            CancellationToken cancellationToken)
        {
            var bundles = new List<AssetBundle>();

            try
            {
                var result = await CharacterPrefabLoader.LoadAsync(
                    path: file,
                    cancellationToken: cancellationToken,
                    ownedBundles: bundles);
                if (result.Prefab == null)
                {
                    return null;
                }

                var metadata = GetCharacterMetadata(result);
                return new CharacterInfo
                {
                    Prefab = result.Prefab,
                    Identifier = file,
                    Name = metadata.Name,
                    Author = metadata.Author,
                    IsAddressable = false,
                };
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            finally
            {
                foreach (var bundle in bundles)
                {
                    bundle?.Unload(false);
                }
            }
        }

        private static CharacterMetadata GetCharacterMetadata(CharacterLoadResult result)
        {
            if (!result.Metadata.IsLegacy)
            {
                var author = string.IsNullOrEmpty(result.Metadata.Author)
                    ? Localize.Key("Menu.Content.CharacterSelect.UnspecifiedAuthor")
                    : result.Metadata.Author;
                return new CharacterMetadata(
                    name: result.Metadata.Name,
                    author: author);
            }

            var instance = UnityEngine.Object.Instantiate(result.Prefab);
            try
            {
                var vrmInstance = instance.GetComponent<Vrm10Instance>();
                var vrm = vrmInstance != null ? vrmInstance.Vrm : null;
                return GetVrmMetadata(
                    meta: vrm?.Meta,
                    fallbackName: result.Metadata.Name);
            }
            finally
            {
                UnityEngine.Object.Destroy(instance);
            }
        }

        private static CharacterMetadata GetVrmMetadata(VRM10ObjectMeta meta, string fallbackName)
        {
            var name = meta != null && !string.IsNullOrWhiteSpace(meta.Name)
                ? meta.Name
                : fallbackName;
            var authors = meta?.Authors;
            var author = authors != null && authors.Count > 0
                ? string.Join(", ", authors)
                : Localize.Key("Menu.Content.CharacterSelect.UnspecifiedAuthor");
            return new CharacterMetadata(
                name: name,
                author: author);
        }

        private async UniTask<CharacterInfo> LoadRemoteCharacter(
            IResourceLocation location,
            CancellationToken cancellationToken)
        {
            var key = location.PrimaryKey;
            var handle = Addressables.LoadAssetAsync<GameObject>(location);
            var prefab = await handle.Task;

            if (cancellationToken.IsCancellationRequested || handle.Status != AsyncOperationStatus.Succeeded)
            {
                ReleaseHandle(handle);
                return null;
            }

            GameObject instance = null;
            var handleTransferred = false;

            try
            {
                instance = await Addressables.InstantiateAsync(key);
                if (instance == null)
                {
                    YargLogger.LogError($"Error loading character: failed to instantiate '{key}'");
                    return null;
                }

                instance.SetActive(false);
                if (cancellationToken.IsCancellationRequested)
                {
                    return null;
                }

                var metadata = GetRemoteCharacterMetadata(instance, key);
                var info = new CharacterInfo
                {
                    Prefab = prefab,
                    Identifier = key,
                    Name = metadata.Name,
                    Author = metadata.Author,
                    IsAddressable = true,
                    Handle = handle,
                };
                handleTransferred = true;
                return info;
            }
            catch (Exception exception)
            {
                YargLogger.LogError($"Error loading character: {exception.Message}");
                return null;
            }
            finally
            {
                if (instance != null)
                {
                    Addressables.ReleaseInstance(instance);
                }

                if (!handleTransferred)
                {
                    ReleaseHandle(handle);
                }
            }
        }

        private static CharacterMetadata GetRemoteCharacterMetadata(GameObject instance, string key)
        {
            var vrmInstance = instance.GetComponent<Vrm10Instance>();
            var vrm = vrmInstance != null ? vrmInstance.Vrm : null;
            if (vrm?.Meta != null)
            {
                var authors = vrm.Meta.Authors;
                var author = authors.Count switch
                {
                    0 => string.Empty,
                    1 => authors[0],
                    _ => string.Join(", ", authors),
                };
                return new CharacterMetadata(
                    name: vrm.Meta.Name,
                    author: author);
            }

            var separatorIndex = key.LastIndexOf('/');
            return new CharacterMetadata(
                name: key[(separatorIndex + 1)..],
                author: string.Empty);
        }

        private static void ReleaseHandle(AsyncOperationHandle<GameObject> handle)
        {
            if (handle.IsValid())
            {
                Addressables.Release(handle);
            }
        }

        private static void ReleaseCharacterInfo(CharacterInfo info)
        {
            if (info == null)
            {
                return;
            }

            if (info.IsAddressable)
            {
                ReleaseHandle(info.Handle);
            }

            info.Prefab = null;
        }

        public void Dispose()
        {
            foreach (var slot in _slots)
            {
                ReleaseCharacterInfo(slot.Info);
            }

            _slots.Clear();
        }
    }
}
