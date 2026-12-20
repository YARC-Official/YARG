using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using YARG.Helpers;
using YARG.Player;
using YARG.Settings;
using YARG.Venue.Characters;

namespace YARG.Venue.Instruments
{
    /// <summary>
    /// The prefab a custom instrument resolved to, plus what won so the caller can record it for replays.
    /// </summary>
    public readonly struct InstrumentResolution
    {
        public readonly GameObject           Prefab;
        public readonly CustomInstrumentInfo Info;

        public InstrumentResolution(GameObject prefab, CustomInstrumentInfo info)
        {
            Prefab = prefab;
            Info = info;
        }
    }

    /// <summary>
    /// Custom-only instrument resolution: replay record, then the slot player's profile preference, then the global
    /// setting. Bundles are handed to the caller-supplied collections and are never unloaded mid-flight.
    /// </summary>
    public sealed class CustomInstrumentResolver
    {
        private readonly ICollection<InstrumentBundle>                _instrumentBundles;
        private readonly ICollection<AssetBundle>                     _shaderBundles;
        private readonly ICollection<AsyncOperationHandle<GameObject>> _addressableHandles;

        // Keyed by resolved full path (or addressable key); a failed attempt is cached as null so the same bundle is
        // never loaded twice - Unity returns null for a path that is already loaded.
        private readonly Dictionary<string, GameObject> _prefabCache = new();

        // The reason a cached attempt failed, so repeat selections can show it instead of staying silent
        private readonly Dictionary<string, string> _failureReasons = new();

        private readonly HashSet<string> _warnedFailures = new();

        public CustomInstrumentResolver(ICollection<InstrumentBundle> instrumentBundles,
            ICollection<AssetBundle> shaderBundles,
            ICollection<AsyncOperationHandle<GameObject>> addressableHandles)
        {
            _instrumentBundles = instrumentBundles;
            _shaderBundles = shaderBundles;
            _addressableHandles = addressableHandles;
        }

        /// <summary>
        /// Returns the custom instrument that applies to <paramref name="role"/>, or null when nothing custom applies
        /// (the caller then falls back to the default instrument). Never throws.
        /// </summary>
        public async UniTask<InstrumentResolution?> ResolveAsync(VenueCharacter.CharacterType role,
            VenueCharacter characterPrefab)
        {
            // v1 has no runtime consumer for these roles, and no package can be exported for them
            if (role is VenueCharacter.CharacterType.Drums or VenueCharacter.CharacterType.Keys)
            {
                return null;
            }

            if (ResolvePreference(role) is not { } info ||
                info.Source == CustomInstrumentSource.None ||
                string.IsNullOrEmpty(info.Identifier))
            {
                return null;
            }

            // A custom mic needs an authored target on the character; the shipped mic keeps its legacy heuristic
            if (role == VenueCharacter.CharacterType.Vocals && !HasMicAttachPoint(characterPrefab))
            {
                return null;
            }

            var (prefab, _) = await LoadPrefabAsync(info, role);
            return prefab == null ? null : new InstrumentResolution(prefab, info);
        }

        /// <summary>
        /// Loads the prefab of one specific custom instrument, bypassing preference resolution. Bundles and addressable
        /// handles are handed to the owner; a failure is cached with its reason and returned instead of thrown.
        /// </summary>
        public async UniTask<(GameObject Prefab, string Error)> LoadPrefabAsync(CustomInstrumentInfo info,
            VenueCharacter.CharacterType role)
        {
            try
            {
                if (info.Source == CustomInstrumentSource.None || string.IsNullOrEmpty(info.Identifier))
                {
                    return (null, "the selected instrument has no source or identifier");
                }

                return info.Source == CustomInstrumentSource.Addressable
                    ? await GetAddressablePrefabAsync(info.Identifier, role)
                    : GetLocalPrefab(info, role);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Fail($"load:{info.Source}:{info.Identifier}|{role}",
                    $"the instrument could not be loaded ({ex.Message})");
            }
        }

        /// <summary>
        /// Whether the character has an enabled, authored <see cref="InstrumentAttachSlot.VocalsMic"/> point. A custom
        /// microphone can only mount through one, so callers gate on this.
        /// </summary>
        public bool HasMicAttachPoint(VenueCharacter characterPrefab, bool warnIfMissing = true)
        {
            if (characterPrefab != null &&
                characterPrefab.TryGetInstrumentAttachPoint(InstrumentAttachSlot.VocalsMic, out _,
                    allowFallback: false))
            {
                return true;
            }

            if (warnIfMissing)
            {
                string characterName = characterPrefab != null ? characterPrefab.name : "<none>";
                ContentDiscovery.WarnOnce(_warnedFailures, $"mic-attach:{characterName}",
                    $"Custom vocals mic ignored: character '{characterName}' has no enabled VocalsMic attach point");
            }

            return false;
        }

        private static CustomInstrumentInfo? ResolvePreference(VenueCharacter.CharacterType role)
        {
            // GameManager.YargPlayers is PlayerContainer.Players, which the no-argument overload reads
            var player = ProfileCustomization.GetPlayerForSlot(role);

            if (player is { IsReplay: true } &&
                ProfileCustomization.GetUsedInstrument(player.Profile) is
                    { Source: not CustomInstrumentSource.None } used)
            {
                return used;
            }

            if (player != null &&
                ProfileCustomization.GetInstrument(player.Profile, role) is
                    { Source: not CustomInstrumentSource.None } preference)
            {
                return preference;
            }

            var global = SettingsManager.Settings.CustomInstruments;
            if (global != null && global.TryGetValue(role, out var setting) &&
                setting.Source != CustomInstrumentSource.None)
            {
                return setting;
            }

            return null;
        }

        private (GameObject Prefab, string Error) GetLocalPrefab(CustomInstrumentInfo info,
            VenueCharacter.CharacterType role)
        {
            string path = InstrumentRegistry.ResolveLocalFilePath(info);
            if (path == null)
            {
                return Fail($"missing:{info.Source}:{info.Identifier}|{role}",
                    $"'{info.Identifier}' ({info.Source}) was not found");
            }

            // The role comes from the container's JSON entry, so a wrong-role assignment never opens a bundle
            if (!InstrumentPackage.TryReadMetadata(path, out var header, out string metadataError))
            {
                return Fail($"metadata:{path}|{role}", $"'{path}' is unreadable ({metadataError})");
            }

            if (header.Role != role)
            {
                return Fail($"role:{path}|{role}",
                    $"'{path}' declares role {header.Role} and cannot mount on the {role} slot");
            }

            if (TryGetCached(path, out var cached, out string cachedError))
            {
                return (cached, cachedError);
            }

            if (!InstrumentPackage.TryOpen(path, out var location, out _, out string openError))
            {
                return CacheFailure(path,
                    Fail($"open:{path}", $"'{path}' is not a loadable package ({openError})"));
            }

            var bundle = ContentPackageReader.OpenBundle(location, out var section);
            if (bundle == null)
            {
                section?.Dispose();
                return CacheFailure(path, Fail($"bundle:{path}", $"the bundle inside '{path}' failed to load"));
            }

            // The owner keeps the bundle from here on, even if the prefab fails validation
            _instrumentBundles.Add(new InstrumentBundle(bundle, section));

            // KEEP THIS PATH LOWERCASE
            var prefab = bundle.LoadAsset<GameObject>(BackgroundHelper.INSTRUMENT_PREFAB_PATH.ToLowerInvariant());
            if (prefab == null)
            {
                return CacheFailure(path, Fail($"prefab:{path}|{role}",
                    $"'{path}' does not contain a {BackgroundHelper.INSTRUMENT_PREFAB_PATH} prefab"));
            }

            var shaderBundle = BackgroundHelper.LoadMetalShaders(bundle, prefab, BackgroundHelper.ExportType.Instrument);
            if (shaderBundle != null)
            {
                _shaderBundles.Add(shaderBundle);
            }

            if (!InstrumentAnchorValidation.TryValidate(prefab, role, out string validationError))
            {
                return CacheFailure(path, Fail($"anchors:{path}|{role}",
                    $"'{path}' was rejected for {role}: {validationError}"));
            }

            _prefabCache[path] = prefab;
            return (prefab, null);
        }

        private async UniTask<(GameObject Prefab, string Error)> GetAddressablePrefabAsync(string key,
            VenueCharacter.CharacterType role)
        {
            string cacheKey = $"addressable:{role}:{key}";
            if (TryGetCached(cacheKey, out var cached, out string cachedError))
            {
                return (cached, cachedError);
            }

            if (!InstrumentRegistry.CanUseRemoteInstruments())
            {
                // Remote content can come back when the user enables it, so this is not cached
                return Fail($"remote-off:{key}|{role}", $"'{key}' is remote content, which is disabled");
            }

            // Rejection has to happen before the handle is owned, so a refused default is never kept alive
            var (prefab, error) = await ContentDiscovery.TryLoadAddressableAsync<GameObject>(key,
                _addressableHandles,
                validate: candidate => InstrumentAnchorValidation.TryValidate(candidate, role, out string reason)
                    ? null
                    : $"'{key}' was rejected for {role}: {reason}");

            if (prefab == null)
            {
                return CacheFailure(cacheKey, Fail($"addressable:{key}|{role}", error));
            }

            _prefabCache[cacheKey] = prefab;
            return (prefab, null);
        }

        private bool TryGetCached(string cacheKey, out GameObject prefab, out string error)
        {
            if (!_prefabCache.TryGetValue(cacheKey, out prefab))
            {
                error = null;
                return false;
            }

            error = prefab == null && _failureReasons.TryGetValue(cacheKey, out string reason)
                ? reason
                : null;
            return true;
        }

        private (GameObject Prefab, string Error) CacheFailure(string cacheKey,
            (GameObject Prefab, string Error) failure)
        {
            _prefabCache[cacheKey] = null;
            _failureReasons[cacheKey] = failure.Error;
            return failure;
        }

        private (GameObject Prefab, string Error) Fail(string key, string message)
        {
            ContentDiscovery.WarnOnce(_warnedFailures, key, message + "; using the default instrument");
            return (null, message);
        }
    }
}
