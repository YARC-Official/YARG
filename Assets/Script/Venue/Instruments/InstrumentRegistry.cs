using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Player;
using YARG.Settings;
using YARG.Settings.Customization;
using YARG.Venue.Characters;

namespace YARG.Venue.Instruments
{
    public sealed class InstrumentDescriptor
    {
        public CustomInstrumentInfo Info;
        public string               DisplayName;
        public string               Author;
        public string               Description;
        // Local packages only
        public string FilePath;
        // The slot this instrument mounts on: the package's metadata role for local files, and the metadata or
        // role label for remote content
        public VenueCharacter.CharacterType Role;
        public bool HasMetadata;
    }

    /// <summary>
    /// Discovery for custom instruments
    /// </summary>
    public static class InstrumentRegistry
    {
        private const string INSTRUMENT_FOLDER = "instruments";
        private const string PACKAGE_EXTENSION = "*.yarginst";
        private const string ADDRESS_PREFIX = "Instrument/";

        private static readonly VenueCharacter.CharacterType[] ROLE_ORDER =
        {
            VenueCharacter.CharacterType.Guitar,
            VenueCharacter.CharacterType.Bass,
            VenueCharacter.CharacterType.Drums,
            VenueCharacter.CharacterType.Vocals,
            VenueCharacter.CharacterType.Keys,
        };

        /// <summary>
        /// The roles a custom instrument can be mounted for, in the order the pickers list them.
        /// </summary>
        public static readonly VenueCharacter.CharacterType[] SELECTABLE_ROLES =
        {
            VenueCharacter.CharacterType.Guitar,
            VenueCharacter.CharacterType.Bass,
            VenueCharacter.CharacterType.Vocals,
        };

        public static string InstrumentFolder
        {
            get
            {
                var folder = Path.Combine(CustomContentManager.CustomizationDirectory, INSTRUMENT_FOLDER);

                try
                {
                    Directory.CreateDirectory(folder);
                }
                catch (Exception ex)
                {
                    YargLogger.LogWarning($"Failed to create the custom instrument folder {folder}: {ex.Message}");
                }

                return folder;
            }
        }

        public static bool CanUseRemoteInstruments()
        {
            return ContentDiscovery.CanUseRemoteContent();
        }

        public static List<InstrumentDescriptor> GetLocalInstruments()
        {
            var instruments = new List<InstrumentDescriptor>();

            CollectLocalInstruments(InstrumentFolder, CustomInstrumentSource.LocalFile, instruments);

            var launcherPath = PathHelper.InstrumentPath;
            if (!string.IsNullOrEmpty(launcherPath) && Directory.Exists(launcherPath))
            {
                CollectLocalInstruments(launcherPath, CustomInstrumentSource.LauncherFile, instruments);
            }

            return instruments;
        }

        public static string ResolveLocalFilePath(CustomInstrumentInfo info)
        {
            string root = info.Source switch
            {
                CustomInstrumentSource.LocalFile    => InstrumentFolder,
                CustomInstrumentSource.LauncherFile => PathHelper.InstrumentPath,
                _                                   => null,
            };

            return ContentDiscovery.ResolveLocalFilePath(root, info.Identifier);
        }

        public static async UniTask<List<InstrumentDescriptor>> GetAddressableInstrumentsAsync()
        {
            var instruments = new List<InstrumentDescriptor>();
            if (!CanUseRemoteInstruments())
            {
                return instruments;
            }

            await ContentDiscovery.WaitForCatalogAsync();

            var metadataByAddress = await LoadMetadataAsync();

            // The role comes from the content's role label: an addressable location does not expose its labels, so
            // each role is asked for as an intersection instead
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var role in ROLE_ORDER)
            {
                var locations = await LoadLocationsAsync(role);
                if (locations == null)
                {
                    continue;
                }

                foreach (var location in locations)
                {
                    if (location == null || string.IsNullOrEmpty(location.PrimaryKey))
                    {
                        continue;
                    }

                    string key = location.PrimaryKey;
                    if (!seen.Add($"{role}:{key}"))
                    {
                        continue;
                    }

                    var descriptor = new InstrumentDescriptor
                    {
                        Info = new CustomInstrumentInfo
                        {
                            Source = CustomInstrumentSource.Addressable,
                            Identifier = key,
                        },
                        DisplayName = GetRemoteDisplayName(key),
                        Role = role,
                    };

                    if (metadataByAddress.TryGetValue(key, out var metadata))
                    {
                        if (!string.IsNullOrWhiteSpace(metadata.DisplayName))
                        {
                            descriptor.DisplayName = metadata.DisplayName.Trim();
                        }

                        descriptor.Author = metadata.Author;
                        descriptor.Description = metadata.Description;
                        descriptor.HasMetadata = true;
                    }

                    instruments.Add(descriptor);
                }
            }

            instruments.Sort((a, b) =>
            {
                int roleComparison = a.Role.CompareTo(b.Role);
                return roleComparison != 0
                    ? roleComparison
                    : StringComparer.OrdinalIgnoreCase.Compare(a.Info.Identifier, b.Info.Identifier);
            });

            return instruments;
        }

        public static CustomInstrumentInfo? GetGlobalInstrument(VenueCharacter.CharacterType role)
        {
            var global = SettingsManager.Settings?.CustomInstruments;
            if (global == null || !global.TryGetValue(role, out var info) ||
                info.Source == CustomInstrumentSource.None)
            {
                return null;
            }

            return info;
        }

        public static void AssignGlobal(VenueCharacter.CharacterType role, CustomInstrumentInfo info)
        {
            SettingsManager.Settings.CustomInstruments[role] = info;
            SettingsManager.SaveSettings();
        }

        public static void UnsetGlobal(VenueCharacter.CharacterType role)
        {
            if (SettingsManager.Settings.CustomInstruments.Remove(role))
            {
                SettingsManager.SaveSettings();
            }
        }

        public static bool IsHeldByGlobal(CustomInstrumentInfo info, VenueCharacter.CharacterType role)
        {
            return GetGlobalInstrument(role) == info;
        }

        public static bool IsInEffectForRole(CustomInstrumentInfo info, VenueCharacter.CharacterType role)
        {
            return IsHeldByGlobal(info, role) || GetPlayersHolding(info, role).Count > 0;
        }

        public static bool CanUnset(CustomInstrumentInfo info, VenueCharacter.CharacterType role)
        {
            return IsHeldByGlobal(info, role) ||
                (ProfileCustomization.EnablePerProfileContent && GetPlayersHolding(info, role).Count > 0);
        }

        public static List<YargPlayer> GetPlayersHolding(CustomInstrumentInfo info, VenueCharacter.CharacterType role)
        {
            var holders = new List<YargPlayer>();
            foreach (var player in ProfileCustomization.GetAssignablePlayers())
            {
                if (ProfileCustomization.GetInstrument(player.Profile, role) == info)
                {
                    holders.Add(player);
                }
            }

            return holders;
        }

        public static void AssignToPlayer(YargPlayer player, VenueCharacter.CharacterType role,
            CustomInstrumentInfo info)
        {
            ProfileCustomization.SetInstrument(player.Profile, role, info);
            PlayerContainer.SaveProfiles();
        }

        public static void UnsetFromPlayer(YargPlayer player, VenueCharacter.CharacterType role)
        {
            ProfileCustomization.SetInstrument(player.Profile, role, null);
            PlayerContainer.SaveProfiles();
        }

        /// <summary>
        /// The shipped fallback instrument for a role, loaded from
        /// <c>Resources/Instruments/{role}/Default{role}</c>.
        /// </summary>
        public static GameObject GetShippedDefaultPrefab(VenueCharacter.CharacterType role)
        {
            const string vocalsLegacyMicPath = "Animations/Vocals/Microphone";

            var prefab = Resources.Load<GameObject>($"Instruments/{role}/Default{role}");

            if (prefab == null && role == VenueCharacter.CharacterType.Vocals)
            {
                prefab = Resources.Load<GameObject>(vocalsLegacyMicPath);
            }

            return prefab;
        }

        /// <summary>
        /// If found, used in place of the shipped default
        /// </summary>
        public static async UniTask<GameObject> GetRemoteDefaultPrefabAsync(VenueCharacter.CharacterType role,
            ICollection<AsyncOperationHandle<GameObject>> ownedHandles)
        {
            if (!CanUseRemoteInstruments())
            {
                return null;
            }

            var key = await FindDefaultKeyAsync(role);
            return key == null ? null : await LoadDefaultPrefabAsync(key, role, ownedHandles);
        }

        private static async UniTask<string> FindDefaultKeyAsync(VenueCharacter.CharacterType role)
        {
            await ContentDiscovery.WaitForCatalogAsync();

            var keys = new object[]
            {
                InstrumentAddressablesConstants.InstrumentLabel,
                InstrumentAddressablesConstants.DefaultLabel,
                InstrumentAddressablesConstants.RoleLabel(role),
            };

            var locations = await ContentDiscovery.LoadLocationsAsync(keys, Addressables.MergeMode.Intersection);
            if (locations == null)
            {
                return null;
            }

            var primaryKeys = new List<string>();
            foreach (var location in locations)
            {
                if (location == null || string.IsNullOrEmpty(location.PrimaryKey) ||
                    primaryKeys.Contains(location.PrimaryKey))
                {
                    continue;
                }

                primaryKeys.Add(location.PrimaryKey);
            }

            if (primaryKeys.Count == 0)
            {
                return null;
            }

            // More than one default for a role is a content mistake, not a crash: pick deterministically
            primaryKeys.Sort(StringComparer.Ordinal);

            if (primaryKeys.Count > 1)
            {
                YargLogger.LogDebug($"Multiple remote defaults for {role}; using {primaryKeys[0]}");
            }

            return primaryKeys[0];
        }

        private static async UniTask<GameObject> LoadDefaultPrefabAsync(string key,
            VenueCharacter.CharacterType role, ICollection<AsyncOperationHandle<GameObject>> ownedHandles)
        {
            AsyncOperationHandle<GameObject> handle = default;
            var transferred = false;

            try
            {
                handle = Addressables.LoadAssetAsync<GameObject>(key);
                await handle.Task;

                if (handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null)
                {
                    YargLogger.LogWarning($"Remote default instrument {key} failed to load for {role}");
                    return null;
                }

                var prefab = handle.Result;
                if (!InstrumentAnchorValidation.TryValidate(prefab, role, out string error))
                {
                    YargLogger.LogWarning(
                        $"Remote default instrument {key} rejected for {role}: {error}; using the shipped prefab");
                    return null;
                }

                ownedHandles.Add(handle);
                transferred = true;
                return prefab;
            }
            catch (Exception ex)
            {
                YargLogger.LogWarning($"Remote default instrument {key} failed to load for {role}: {ex.Message}");
                return null;
            }
            finally
            {
                // Ownership only moves to the caller's collection once the prefab is usable
                if (!transferred && handle.IsValid())
                {
                    Addressables.Release(handle);
                }
            }
        }

        private static void CollectLocalInstruments(string root, CustomInstrumentSource source,
            List<InstrumentDescriptor> instruments)
        {
            foreach (var filePath in ContentDiscovery.EnumerateLocalFiles(root, PACKAGE_EXTENSION))
            {
                if (!InstrumentPackage.TryReadMetadata(filePath, out var metadata, out string error))
                {
                    YargLogger.LogWarning($"Skipping custom instrument '{filePath}': {error}");
                    continue;
                }

                instruments.Add(new InstrumentDescriptor
                {
                    Info = new CustomInstrumentInfo
                    {
                        Source = source,
                        Identifier = ContentDiscovery.MakeRelativeIdentifier(root, filePath),
                    },
                    DisplayName = string.IsNullOrWhiteSpace(metadata.Name)
                        ? Path.GetFileNameWithoutExtension(filePath)
                        : metadata.Name.Trim(),
                    Author = metadata.Author,
                    Description = metadata.Description,
                    FilePath = filePath,
                    Role = metadata.Role,
                    HasMetadata = true,
                });
            }
        }

        private static async UniTask<List<IResourceLocation>> LoadLocationsAsync(
            VenueCharacter.CharacterType role)
        {
            var keys = new object[]
            {
                InstrumentAddressablesConstants.InstrumentLabel,
                InstrumentAddressablesConstants.RoleLabel(role),
            };

            return await ContentDiscovery.LoadLocationsAsync(keys, Addressables.MergeMode.Intersection);
        }

        // The metadata assets die with the handle they were loaded through, so their fields are copied out before the
        // handle is released
        private readonly struct RemoteInstrumentMetadata
        {
            public readonly string DisplayName;
            public readonly string Author;
            public readonly string Description;

            public RemoteInstrumentMetadata(InstrumentMetadata metadata)
            {
                DisplayName = metadata.DisplayName;
                Author = metadata.Author;
                Description = metadata.Description;
            }
        }

        private static async UniTask<Dictionary<string, RemoteInstrumentMetadata>> LoadMetadataAsync()
        {
            var metadataByAddress = new Dictionary<string, RemoteInstrumentMetadata>(StringComparer.OrdinalIgnoreCase);

            AsyncOperationHandle<IList<IResourceLocation>> locationHandle = default;
            AsyncOperationHandle<IList<InstrumentMetadata>> metadataHandle = default;

            try
            {
                locationHandle = Addressables.LoadResourceLocationsAsync(
                    InstrumentAddressablesConstants.InstrumentMetadataLabel, typeof(InstrumentMetadata));

                await locationHandle.Task;

                if (locationHandle.Status != AsyncOperationStatus.Succeeded ||
                    locationHandle.Result == null ||
                    locationHandle.Result.Count == 0)
                {
                    return metadataByAddress;
                }

                metadataHandle = Addressables.LoadAssetsAsync<InstrumentMetadata>(
                    InstrumentAddressablesConstants.InstrumentMetadataLabel);
                await metadataHandle.Task;

                if (metadataHandle.Status != AsyncOperationStatus.Succeeded || metadataHandle.Result == null)
                {
                    return metadataByAddress;
                }

                foreach (var metadata in metadataHandle.Result)
                {
                    if (metadata == null || string.IsNullOrEmpty(metadata.InstrumentAddress))
                    {
                        continue;
                    }

                    metadataByAddress[metadata.InstrumentAddress] = new RemoteInstrumentMetadata(metadata);
                }
            }
            catch (Exception ex)
            {
                YargLogger.LogWarning($"Failed to load instrument metadata: {ex.Message}");
            }
            finally
            {
                if (locationHandle.IsValid())
                {
                    Addressables.Release(locationHandle);
                }

                if (metadataHandle.IsValid())
                {
                    Addressables.Release(metadataHandle);
                }
            }

            return metadataByAddress;
        }

        private static string GetRemoteDisplayName(string key)
        {
            return ContentDiscovery.StripAddressPrefix(key, ADDRESS_PREFIX);
        }
    }
}
