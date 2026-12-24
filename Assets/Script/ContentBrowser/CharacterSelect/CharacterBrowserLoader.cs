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
        private enum SlotState
        {
            Pending,
            Loaded,
            Failed,
        }

        // A position in the carousel. Slots are created up front in a deterministic order so
        // that the order of finished loads can never reorder the carousel.
        private sealed class CharacterSlot
        {
            public SlotState State = SlotState.Pending;
            public CharacterInfo Info;
        }

        private readonly List<CharacterSlot> _slots = new();

        public bool IsFinished { get; private set; }
        private bool _loadingOverlayDismissed = false;
        public bool AreInitialSlotsReady()
        {
            if (IsFinished)
            {
                return true;
            }

            int count = _slots.Count;
            if (count < 5)
            {
                return false;
            }

            // The front podium and its direct neighbours, plus the first hidden candidates
            return _slots[0].State == SlotState.Loaded
                && _slots[1].State == SlotState.Loaded
                && _slots[2].State == SlotState.Loaded
                && _slots[count - 2].State == SlotState.Loaded
                && _slots[count - 1].State == SlotState.Loaded;
        }

        public List<CharacterInfo> LoadedCharacters()
        {
            var characters = new List<CharacterInfo>();
            foreach (var slot in _slots)
            {
                if (slot.State == SlotState.Loaded)
                {
                    characters.Add(slot.Info);
                }
            }

            return characters;
        }

        public void DismissProgress() => _loadingOverlayDismissed = true;

        public async UniTask LoadAsync(LoadingContext context, CancellationToken ct)
        {
            AsyncOperationHandle<IList<IResourceLocation>> locationsHandle = default;

            try
            {
                // Enumerate local files
                var folder = Path.Combine(CustomContentManager.CustomizationDirectory, "characters");
                string[] files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.yargchar") : Array.Empty<string>();
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                // Ask addressables if there are any remote characters
                locationsHandle = Addressables.LoadResourceLocationsAsync("character");
                await locationsHandle.Task;
                if (ct.IsCancellationRequested) return;

                var locations = new List<IResourceLocation>();
                if (locationsHandle.Status == AsyncOperationStatus.Succeeded && locationsHandle.Result != null)
                {
                    locations.AddRange(locationsHandle.Result);
                    locations.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.PrimaryKey, b.PrimaryKey));
                }

                var totalCount = files.Length + locations.Count;

                var slots = new CharacterSlot[totalCount];
                _slots.Clear();
                for (int i = 0; i < totalCount; i++)
                {
                    slots[i] = new CharacterSlot();
                    _slots.Add(slots[i]);
                }

                var loadedCount = 0;

                async UniTask LoadSlotAsync(CharacterSlot slot, int index)
                {
                    var loadTask = index < files.Length
                        ? LoadLocalCharacter(files[index], ct)
                        : LoadRemoteCharacter(locations[index - files.Length], ct);

                    CharacterInfo info;
                    try
                    {
                        info = await loadTask;
                    }
                    catch (Exception e)
                    {
                        YargLogger.LogError($"Error loading character: {e.Message}");
                        info = null;
                    }

                    if (ct.IsCancellationRequested)
                    {
                        ReleaseCharacterInfo(info);
                        return;
                    }

                    if (info == null)
                    {
                        slot.State = SlotState.Failed;

                        _slots.Remove(slot);
                    }
                    else
                    {
                        slot.Info = info;
                        slot.State = SlotState.Loaded;
                    }

                    int current = Interlocked.Increment(ref loadedCount);
                    if (!_loadingOverlayDismissed && !IsFinished)
                    {
                        context.SetSubText($"Loading characters ({current}/{totalCount})");
                    }
                }

                var tasks = new List<UniTask>(totalCount);

                if (totalCount > 0)
                {
                    tasks.Add(LoadSlotAsync(slots[0], 0));
                }

                // This ensures that async calls are dispatched in an order that doesn't cause unnecessary waiting for
                // the initially visible set of characters
                for (int left = 1, right = totalCount - 1; left <= right; left++, right--)
                {
                    tasks.Add(LoadSlotAsync(slots[left], left));
                    if (right != left)
                    {
                        tasks.Add(LoadSlotAsync(slots[right], right));
                    }
                }

                await UniTask.WhenAll(tasks);
            }
            catch (Exception e)
            {
                YargLogger.LogError($"Error loading characters: {e.Message}");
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

        private async UniTask<CharacterInfo> LoadLocalCharacter(string file, CancellationToken ct)
        {
            var bundles = new List<AssetBundle>();

            try
            {
                var result = await CharacterPrefabLoader.LoadAsync(file, ct, bundles);
                if (result.Prefab == null)
                {
                    return null;
                }

                string name = result.Metadata.Name;
                string author = string.IsNullOrEmpty(result.Metadata.Author) ? Localize.Key("Menu.Content.CharacterSelect.UnspecifiedAuthor") : result.Metadata.Author;

                // A bare bundle from before .yargchar carried metadata only has the model's own credit
                if (result.Metadata.IsLegacy)
                {
                    var instance = UnityEngine.Object.Instantiate(result.Prefab);
                    try
                    {
                        var vrmInstance = instance.GetComponent<Vrm10Instance>();
                        var meta = vrmInstance != null && vrmInstance.Vrm != null ? vrmInstance.Vrm.Meta : null;

                        if (meta != null && !string.IsNullOrWhiteSpace(meta.Name))
                        {
                            name = meta.Name;
                        }

                        var authors = meta?.Authors;
                        author = authors is { Count: > 0 }
                            ? string.Join(", ", authors)
                            : Localize.Key("Menu.Content.CharacterSelect.UnspecifiedAuthor");
                    }
                    finally
                    {
                        UnityEngine.Object.Destroy(instance);
                    }
                }

                return new CharacterInfo
                {
                    Prefab = result.Prefab,
                    Identifier = file,
                    Name = name,
                    Author = author,
                    IsAddressable = false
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

        private async UniTask<CharacterInfo> LoadRemoteCharacter(IResourceLocation result, CancellationToken ct)
        {
            var key = result.PrimaryKey;
            var handle = Addressables.LoadAssetAsync<GameObject>(result);
            var prefab = await handle.Task;

            if (ct.IsCancellationRequested || handle.Status != AsyncOperationStatus.Succeeded)
            {
                if (handle.IsValid())
                {
                    Addressables.Release(handle);
                }

                return null;
            }

            GameObject instance = null;

            // The handle only transfers ownership to the returned CharacterInfo on success
            var handleTransferred = false;

            try
            {
                instance = await Addressables.InstantiateAsync(key);
                if (instance == null)
                {
                    YargLogger.LogError($"Error loading character: failed to instantiate '{key}'");
                    return null;
                }

                instance.gameObject.SetActive(false);

                string name;
                string author;

                var vrmInstance = instance.GetComponent<Vrm10Instance>();
                if (vrmInstance != null && vrmInstance.Vrm != null && vrmInstance.Vrm.Meta != null)
                {
                    name = vrmInstance.Vrm.Meta.Name;
                    var authors = vrmInstance.Vrm.Meta.Authors;

                    author = authors.Count switch
                    {
                        0 => "",
                        1 => authors[0],
                        _ => string.Join(", ", authors)
                    };
                }
                else
                {
                    // Name fallback is the last component
                    var index = key.LastIndexOf('/');
                    name = key[(index + 1)..];
                    author = string.Empty;
                }

                if (ct.IsCancellationRequested)
                {
                    return null;
                }

                var info = new CharacterInfo {
                    Prefab = prefab,
                    Identifier = key,
                    Name = name,
                    Author = author,
                    IsAddressable = true,
                    Handle = handle
                };

                handleTransferred = true;
                return info;
            }
            catch (Exception e)
            {
                YargLogger.LogError($"Error loading character: {e.Message}");
                return null;
            }
            finally
            {
                if (instance != null)
                {
                    Addressables.ReleaseInstance(instance);
                }

                if (!handleTransferred && handle.IsValid())
                {
                    Addressables.Release(handle);
                }
            }
        }

        private static void ReleaseCharacterInfo(CharacterInfo info)
        {
            if (info == null)
            {
                return;
            }

            if (info.IsAddressable && info.Handle.IsValid())
            {
                Addressables.Release(info.Handle);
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
