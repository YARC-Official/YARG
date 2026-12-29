using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Game;
using YARG.Core.IO;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Input;
using YARG.Input.Bindings;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Filters;
using YARG.Menu.Persistent;
using YARG.Settings;
using YARG.Song;

namespace YARG.Player
{
    /// <summary>
    /// A class that manages all of the <see cref="YargProfile"/>s and <see cref="YargPlayer"/>s.
    /// <br/><br/>
    /// <see cref="YargProfile"/>s are used to store and serialize profile settings, names, etc.
    /// Once a profile is "taken," it turns into a <see cref="YargPlayer"/>.
    /// </summary>
    public static class PlayerContainer
    {
        public  static string ProfilesDirectory => Path.Combine(PathHelper.PersistentDataPath, "profiles");
        private static string ProfilesPath      => Path.Combine(ProfilesDirectory, "profiles.json");
        private static string ProfilesBackupPath => Path.Combine(ProfilesDirectory, "profiles.json.bak");
        private static string UnloadedProfilesPath => Path.Combine(ProfilesDirectory, "profiles.json.unloaded");

        private static readonly List<YargProfile> _profiles = new();
        private static readonly List<YargPlayer>  _players  = new();
        private static readonly List<YargPlayer>  _placeholderPlayers = new();
        private static readonly List<UnloadedProfile> _unloadedProfiles = new();

        private static readonly Dictionary<Guid, YargProfile>       _profilesById     = new();
        private static readonly Dictionary<YargProfile, YargPlayer> _playersByProfile = new();
        private static readonly HashSet<YargProfile>                _guestProfiles    = new();

        public delegate void OnPlayerAdded(YargPlayer player);
        public delegate void OnPlayerRemoved(YargPlayer player);

        public static event OnPlayerAdded PlayerAdded;
        public static event OnPlayerRemoved PlayerRemoved;
        public static event Action PlayerOrderChanged;

        /// <summary>
        /// A list of all of the profiles (taken or not).
        /// </summary>
        public static IReadOnlyList<YargProfile> Profiles => _profiles;

        /// <summary>
        /// A list of profile records this version of the game could not load.
        /// </summary>
        public static IReadOnlyList<UnloadedProfile> UnloadedProfiles => _unloadedProfiles;

        /// <summary>
        /// Permanently removes a set-aside profile record. The only automatic
        /// removal is a successful retry on load.
        /// </summary>
        public static bool DeleteUnloadedProfile(UnloadedProfile record)
        {
            if (!_unloadedProfiles.Remove(record))
            {
                return false;
            }

            SaveUnloadedProfiles();
            return true;
        }

        /// <summary>
        /// A list of all of the active players.
        /// </summary>
        public static IReadOnlyList<YargPlayer> Players => _players;

        /// <summary>
        /// An enumerator over the list of all of the active players.
        /// </summary>
        public static List<YargPlayer>.Enumerator PlayerEnumerator => _players.GetEnumerator();

        public static PartyVocalsChartPreference GetPartyVocalsChartPreference()
        {
            return _players.FirstOrDefault(player => !player.SittingOut &&
                !player.IsReplay && PlayerDeviceInfo.UsesIndependentMicrophones(player.Profile))?.Profile.PartyVocalsChartPreference
                ?? PartyVocalsChartPreference.Harmony;
        }

        private static bool _isInitialized;

        static PlayerContainer()
        {
            // Make sure the folder exists to prevent errors
            Directory.CreateDirectory(ProfilesDirectory);

            InputManager.DeviceAdded += OnDeviceAdded;
            InputManager.DeviceRemoved += OnDeviceRemoved;
            MicrophoneWatcher.MicrophoneAdded += OnMicrophoneAdded;
            MicrophoneWatcher.MicrophoneRemoved += OnMicrophoneRemoved;
        }

        public static bool AddProfile(YargProfile profile)
        {
            if (_profiles.Contains(profile))
            {
                return false;
            }

            _profiles.Add(profile);
            _profilesById.Add(profile.Id, profile);
            ActiveProfilesChanged();
            return true;
        }

        public static bool RemoveProfile(YargProfile profile)
        {
            if (!_profiles.Contains(profile))
            {
                return false;
            }

            // A profile that is taken can't be removed
            if (_playersByProfile.ContainsKey(profile))
            {
                return false;
            }

            _profiles.Remove(profile);
            _profilesById.Remove(profile.Id);
            BindingsContainer.ForgetDeviceInfoForProfile(profile);
            RemoveAvatar(profile);
            ActiveProfilesChanged();
            return true;
        }

        public static YargProfile GetProfileById(Guid id)
        {
            return _profilesById.GetValueOrDefault(id);
        }

        /// <summary>
        /// Returns <paramref name="profileName"/>, or that name with the lowest free number appended if a profile
        /// already uses it.
        /// </summary>
        public static string GetUniqueProfileName(string profileName)
        {
            var existingNames = Profiles.Select(p => p.Name);

            if (!existingNames.Contains(profileName))
            {
                return profileName;
            }

            int count = 1;
            string newName;
            do
            {
                newName = $"{profileName} {count}";
                count++;
            } while (existingNames.Contains(newName));

            return newName;
        }

        public static bool IsProfileTaken(YargProfile profile)
        {
            return _playersByProfile.ContainsKey(profile);
        }

        public static bool IsGuestProfile(YargProfile profile) =>
            profile != null && _guestProfiles.Contains(profile);

        public static bool IsUnassignedProfile(YargProfile profile) =>
            profile != null && _placeholderPlayers.Exists(player => player.Profile == profile);

        public static YargPlayer CreatePlayerFromProfile(YargProfile profile, bool resolveDevices,
            bool claimProfile = true)
        {
            if (!_profiles.Contains(profile))
            {
                return null;
            }

            if (IsProfileTaken(profile))
            {
                return null;
            }

            var deviceInfo = BindingsContainer.GetDeviceInfoForProfile(profile);
            if (resolveDevices)
            {
                deviceInfo.ResolveDevices();
            }

            SurrenderClaimedDevices(deviceInfo);

            var player = new YargPlayer(profile, deviceInfo);
            player.RefreshPresets();
            player.EnableInputs();
            TrackPlayer(player);
            if (claimProfile)
            {
                profile.ClaimProfile();
            }

            PlayerAdded?.Invoke(player);
            return player;
        }

        public static YargPlayer CreateGuestPlayer(YargProfile profile)
        {
            if (IsProfileTaken(profile))
            {
                return null;
            }

            var player = new YargPlayer(profile, new PlayerDeviceInfo(profile));
            player.RefreshPresets();
            player.EnableInputs();
            _guestProfiles.Add(profile);
            TrackPlayer(player);
            PlayerAdded?.Invoke(player);
            return player;
        }

        public static YargPlayer CreatePlaceholderPlayer(YargProfile profile)
        {
            var player = new YargPlayer(profile, new PlayerDeviceInfo(profile));
            player.RefreshPresets();
            _placeholderPlayers.Add(player);
            return player;
        }

        public static void UntrackPlaceholderPlayer(YargPlayer player) =>
            _placeholderPlayers.Remove(player);

        private static void TrackPlayer(YargPlayer player)
        {
            _players.Add(player);
            _playersByProfile.Add(player.Profile, player);
            ActiveProfilesChanged();
        }

        public static bool DisposePlayer(YargPlayer player)
        {
            if (!_players.Contains(player))
            {
                return false;
            }

            _players.Remove(player);
            _playersByProfile.Remove(player.Profile);
            _guestProfiles.Remove(player.Profile);

            PlayerRemoved?.Invoke(player);
            player.Dispose();
            ActiveProfilesChanged();
            return true;
        }

        public static bool SwapPlayerToProfile(YargPlayer player, YargProfile newProfile)
        {
            if (!_players.Contains(player))
            {
                return false;
            }

            if (IsProfileTaken(newProfile))
            {
                return false;
            }

            _playersByProfile.Remove(player.Profile);
            _guestProfiles.Remove(player.Profile);
            _playersByProfile.Add(newProfile, player);

            var deviceInfo = BindingsContainer.GetDeviceInfoForProfile(newProfile);
            SurrenderClaimedDevices(deviceInfo, excludePlayer: player);

            player.SwapToProfile(newProfile, deviceInfo, resolveDevices: true);
            ActiveProfilesChanged();
            return true;
        }

        private static void SurrenderClaimedDevices(PlayerDeviceInfo deviceInfo, YargPlayer excludePlayer = null)
        {
            List<InputDeviceInfo> inputs = null;
            foreach (var player in _players)
            {
                if (player == excludePlayer)
                {
                    continue;
                }

                foreach (var claimedController in player.DeviceInfo.Controllers)
                {
                    deviceInfo.RemoveController(claimedController);
                }

                foreach (var claimedMic in player.DeviceInfo.Microphones)
                {
                    var id = claimedMic.Id;
                    if (!deviceInfo.UnresolvedMicrophones.Any(saved => saved.Id == id)) continue;
                    if (id.EndpointId == null)
                    {
                        inputs ??= GlobalAudioHandler.GetAllInputDevices();
                        if (inputs.Count(input => input.Id == id) != 1) continue;
                    }
                    deviceInfo.RemoveMicrophone(id);
                }
            }
        }

        private static void ActiveProfilesChanged()
        {
            if (SettingsManager.Settings.OnlyShowPlayableSongs.Value ||
                SettingsManager.Settings.ShowRecommendedSongs.Value ||
                SettingsManager.Settings.LibrarySort == SortAttribute.Playcount)
            {
                if (SettingsManager.Settings.OnlyShowPlayableSongs.Value)
                    FiltersMenu.RefreshActiveFilterPredicate();

                MusicLibraryMenu.SetReload(MusicLibraryReloadState.Full);
            }

            MusicLibraryMenu.NeedsReload();

            StatsManager.Instance?.UpdateActivePlayers();
        }

        public static void NotifyProfileChanged(YargProfile profile)
        {
            if (IsProfileTaken(profile))
                ActiveProfilesChanged();
        }

        public static YargPlayer GetPlayerFromProfile(YargProfile profile)
        {
            if (!_playersByProfile.TryGetValue(profile, out var player))
            {
                return null;
            }

            return player;
        }

#nullable enable
        public static YargProfile? GetProfileForDevice(InputDevice device)
#nullable disable
        {
            var candidateProfiles = new List<YargProfile>();

            foreach (var profile in _profiles)
            {
                if (IsProfileTaken(profile))
                {
                    continue;
                }

                var deviceInfo = BindingsContainer.GetDeviceInfoForProfile(profile);
                if (deviceInfo.MatchesController(device))
                {
                    candidateProfiles.Add(profile);
                }
            }

            // Return the profile that has the most recent LastUsed time
            return candidateProfiles.OrderByDescending(e => e.LastUsed).FirstOrDefault();
        }

        private static IEnumerable<YargPlayer> PlayersIncludingPlaceholders => _placeholderPlayers.Concat(_players);

        public static bool IsControllerTaken(InputDevice device) => GetControllerUser(device) != null;

#nullable enable
        public static YargPlayer? GetControllerUser(InputDevice controller)
        {
            foreach (var player in PlayersIncludingPlaceholders)
            {
                if (player.DeviceInfo.ContainsController(controller))
                {
                    return player;
                }
            }

            return null;
        }

        public static YargPlayer? GetMicrophoneUser(InputDeviceInfo input, bool matchSavedBinding, out MicDevice? microphone)
        {
            foreach (var player in _players)
            {
                if (player.IsReplay) continue;
                microphone = player.DeviceInfo.Microphones.Find(device => device.MatchesInputDevice(input));
                if (microphone != null)
                {
                    return player;
                }
            }

            // Without an endpoint ID, a saved name and channel can refer to several inputs.
            microphone = null;
            return matchSavedBinding ? _players.Find(player => !player.IsReplay &&
                player.DeviceInfo.UnresolvedMicrophones.Any(saved => saved.Id == input.Id)) : null;
        }
#nullable disable

        private static void OnDeviceAdded(InputDevice device)
        {
            var playersMissingControllersFirst =
                PlayersIncludingPlaceholders.OrderByDescending(player => player.IsMissingController);
            foreach (var player in playersMissingControllersFirst)
            {
                if (IsControllerTaken(device))
                {
                    break;
                }

                player.DeviceInfo.OnControllerAdded(device);
            }
        }

        private static void OnDeviceRemoved(InputDevice device)
        {
            foreach (var player in PlayersIncludingPlaceholders)
            {
                player.DeviceInfo.OnControllerRemoved(device);
            }
        }

        private static void OnMicrophoneAdded(MicId id)
        {
            foreach (var player in _players)
            {
                player.DeviceInfo.OnMicrophoneAdded(id);
            }
        }

        private static void OnMicrophoneRemoved(MicId id)
        {
            foreach (var player in _players)
            {
                player.DeviceInfo.OnMicrophoneRemoved(id);
            }
        }

        public static bool TryConnectProfile(InputDevice device)
        {
            if (IgnoredDevices.IsIgnored(device))
            {
                return false;
            }

            if (IsControllerTaken(device))
            {
                return false;
            }

            var profile = GetProfileForDevice(device);
            if (profile is null)
            {
                return false;
            }

            CreatePlayerFromProfile(profile, true);
            return true;
        }

        /// <summary>
        /// A profile record the current version of the game could not load.
        /// Kept in a sidecar file, retried whenever the game version changes,
        /// and never deleted automatically.
        /// </summary>
        public sealed class UnloadedProfile
        {
            /// <summary>Display-only copy of the record's name; never trusted data.</summary>
            public string Name;

            /// <summary>The game version that last attempted (and failed) to load this record.</summary>
            public string LastTriedVersion;

            /// <summary>The error from the last failed attempt.</summary>
            public string LastError;

            /// <summary>The original profile record, preserved verbatim.</summary>
            public JToken Record;
        }

        /// <summary>
        /// Outcome of reading and parsing a single profiles file.
        /// </summary>
        private sealed class ProfileFileResult
        {
            public static readonly ProfileFileResult Missing = new();

            /// <summary>Raw JSON tokens of each element in the profile array.</summary>
            public List<JToken> Tokens { get; } = new();

            /// <summary>Whether the file was read and parsed as a JSON array (even an empty one).</summary>
            public bool StructurallyReadable;
        }

        public static int LoadProfiles()
        {
            _profiles.Clear();
            _profilesById.Clear();
            _unloadedProfiles.Clear();

            // Players must be disposed
            _players.ForEach(i => i.Dispose());
            _players.Clear();
            _guestProfiles.Clear();
            _placeholderPlayers.Clear();

            var main = LoadProfileFile(ProfilesPath, "profiles.json");
            bool usedBackup = false;
            ProfileFileResult source = main.StructurallyReadable ? main : null;
            if (source is null)
            {
                var backup = LoadProfileFile(ProfilesBackupPath, "profiles.json.bak");
                if (backup.StructurallyReadable)
                {
                    source = backup;
                    usedBackup = true;
                }
            }

            // Register profiles one at a time so a single bad record can't abort the
            // rest; records this version can't load are set aside, never deleted
            int rejectedByThisVersion = 0;
            bool normalizedVocals = false;

            if (source is not null)
            {
                string sourceName = usedBackup ? "profiles.json.bak" : "profiles.json";
                foreach (var token in source.Tokens)
                {
                    if (TryRegisterProfileToken(token, out _, out string error, out bool setAside, out bool normalized))
                    {
                        normalizedVocals |= normalized;
                        continue;
                    }

                    YargLogger.LogFormatWarning("Skipped invalid profile record in {0}", sourceName + ": " + error);
                    rejectedByThisVersion++;

                    if (setAside)
                    {
                        AddUnloadedProfile(token, error);
                    }
                }
            }

            // Retry records that last failed under a different version of the game;
            // records that still fail get their attempt stamp moved forward
            LoadUnloadedProfiles();
            RetryUnloadedProfiles(out int promotedCount, out int retriedFailedCount);
            rejectedByThisVersion += retriedFailedCount;

            // Bindings loading handles orphaned records itself, so it is safe (and intended)
            // even when the valid profile count is zero
            BindingsContainer.LoadBindings();

            // Initialization must hold after every non-throwing recovery path, or no
            // profile could ever be saved again
            _isInitialized = true;

            if (usedBackup)
            {
                // Preserve the unreadable source before the sanitized rewrite replaces it
                CopyAsideFailedSource(ProfilesPath, ProfilesPath + ".invalid");
            }

            if (usedBackup || rejectedByThisVersion > 0 || promotedCount > 0 || normalizedVocals)
            {
                // Rewrite the active files from the sanitized set; set-aside records
                // live on in the sidecar, so nothing is lost
                SaveProfiles();
            }
            else if (source is not null)
            {
                // Loading was good, so refresh the backup as usual
                SaveBackupProfiles();
            }

            if (rejectedByThisVersion > 0 || promotedCount > 0 || retriedFailedCount > 0)
            {
                SaveUnloadedProfiles();
            }

            if (rejectedByThisVersion > 0)
            {
                // Deferred text: the toast is queued during startup, before
                // localization has loaded, so resolve the key when shown
                ToastManager.ToastWarning(() =>
                    Localize.KeyFormat("Menu.Toast.ProfileLoadWarning", rejectedByThisVersion));
            }

            return _profiles.Count;
        }

        /// <summary>
        /// Converts and registers a single profile record. Any record-local failure
        /// (deserialization, validation, migration) returns false with an error
        /// message instead of throwing. Duplicate IDs also return false, but with
        /// <paramref name="setAside"/> cleared since retrying them cannot help.
        /// </summary>
        private static bool TryRegisterProfileToken(JToken token, out YargProfile profile, out string error, out bool setAside, out bool normalizedVocals)
        {
            normalizedVocals = false;
            profile = null;
            error = string.Empty;
            setAside = true;

            try
            {
                // This includes OnDeserialized validation failures, malformed
                // individual records, and null elements
                profile = token.ToObject<YargProfile>();
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }

            if (profile is null)
            {
                error = "Profile record is null.";
                return false;
            }

            try
            {
                profile.GrandfatherIn();
                normalizedVocals = VocalProfileMigration.NormalizeLive(profile);
            }
            catch (Exception ex)
            {
                error = "Migration failed: " + ex.Message;
                profile = null;
                return false;
            }

            profile.EnsureValidInstrument();

            if (_profilesById.ContainsKey(profile.Id))
            {
                error = $"Duplicate profile ID {profile.Id}.";
                profile = null;
                setAside = false;
                return false;
            }

            _profiles.Add(profile);
            _profilesById.Add(profile.Id, profile);
            LoadAvatar(profile);
            return true;
        }

        /// <summary>
        /// Reattempts sidecar records whose last failure was under a different
        /// game version. Promotions become normal profiles; records that still
        /// fail get their attempt stamp moved to the current version.
        /// </summary>
        private static void RetryUnloadedProfiles(out int promotedCount, out int retriedFailedCount)
        {
            promotedCount = 0;
            retriedFailedCount = 0;

            if (_unloadedProfiles.Count == 0)
            {
                return;
            }
            string currentVersion = GlobalVariables.Instance.CurrentVersion;

            for (int i = _unloadedProfiles.Count - 1; i >= 0; i--)
            {
                var record = _unloadedProfiles[i];

                if (record.Record is null)
                {
                    // Malformed sidecar entry; leave it alone rather than delete user data
                    continue;
                }

                // Only reattempt records that failed under a different build
                if (record.LastTriedVersion == currentVersion)
                {
                    continue;
                }

                if (TryRegisterProfileToken(record.Record, out var profile, out string error, out bool setAside, out _))
                {
                    YargLogger.LogInfo($"Profile '{profile.Name}' loaded after being set aside by version {record.LastTriedVersion}.");
                    _unloadedProfiles.RemoveAt(i);
                    promotedCount++;
                }
                else if (setAside)
                {
                    YargLogger.LogWarning($"Profile '{record.Name}' (set aside by {record.LastTriedVersion}) still fails under {currentVersion}: {error}");
                    record.LastTriedVersion = currentVersion;
                    record.LastError = error;
                    retriedFailedCount++;
                }
                else
                {
                    YargLogger.LogWarning($"Profile '{record.Name}' (set aside by {record.LastTriedVersion}) cannot be registered yet: {error}");
                }
            }
        }

        private static void AddUnloadedProfile(JToken token, string error)
        {
            var name = (token as JObject)?["Name"]?.Value<string>();
            _unloadedProfiles.Add(new UnloadedProfile
            {
                Name = string.IsNullOrEmpty(name) ? "(unknown)" : name,
                LastTriedVersion = GlobalVariables.Instance.CurrentVersion,
                LastError = error,
                Record = token,
            });
        }

        private static void LoadUnloadedProfiles()
        {
            if (!File.Exists(UnloadedProfilesPath))
            {
                return;
            }

            try
            {
                var records = JsonConvert.DeserializeObject<List<UnloadedProfile>>(
                    File.ReadAllText(UnloadedProfilesPath));

                if (records is not null)
                {
                    _unloadedProfiles.AddRange(records);
                }
            }
            catch (Exception ex)
            {
                YargLogger.LogError("Failed to read the unloaded-profiles sidecar: " + ex.Message);
            }
        }

        public static void SaveUnloadedProfiles()
        {
            try
            {
                if (_unloadedProfiles.Count == 0)
                {
                    if (File.Exists(UnloadedProfilesPath))
                    {
                        File.Delete(UnloadedProfilesPath);
                    }

                    return;
                }

                File.WriteAllText(UnloadedProfilesPath,
                    JsonConvert.SerializeObject(_unloadedProfiles, Formatting.Indented));
            }
            catch (Exception ex)
            {
                YargLogger.LogError("Failed to write the unloaded-profiles sidecar: " + ex.Message);
            }
        }

        /// <summary>
        /// Parses a profiles file element-by-element so one invalid record
        /// cannot discard the valid ones.
        /// </summary>
        private static ProfileFileResult LoadProfileFile(string path, string name)
        {
            if (!File.Exists(path))
            {
                return ProfileFileResult.Missing;
            }

            string profilesJson;
            try
            {
                profilesJson = File.ReadAllText(path);
            }
            catch (Exception ex)
            {
                YargLogger.LogError($"Failed to read {name}: {ex.Message}");
                return new ProfileFileResult();
            }

            JArray root;
            try
            {
                if (JToken.Parse(profilesJson) is not JArray array)
                {
                    YargLogger.LogFormatError("{0} does not contain a JSON array.", name);
                    return new ProfileFileResult();
                }

                root = array;
            }
            catch (Exception ex)
            {
                YargLogger.LogError($"Failed to parse {name}: {ex.Message}");
                return new ProfileFileResult();
            }

            var result = new ProfileFileResult
            {
                StructurallyReadable = true,
            };

            // Records are converted at registration time so their raw form can be
            // preserved verbatim if they fail
            foreach (var token in root)
            {
                result.Tokens.Add(token);
            }

            return result;
        }

        private static void CopyAsideFailedSource(string sourcePath, string destPath)
        {
            try
            {
                if (!File.Exists(sourcePath))
                {
                    return;
                }

                if (File.Exists(destPath))
                {
                    string timestamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
                    destPath += "." + timestamp;
                }

                File.Copy(sourcePath, destPath);
                YargLogger.LogFormatWarning("Preserved failed profile source as {0}.", Path.GetFileName(destPath));
            }
            catch (Exception ex)
            {
                YargLogger.LogFormatError("Failed to preserve failed profile source: {0}", ex.Message);
            }
        }

        public static int SaveProfiles()
        {
            if (!_isInitialized)
            {
                YargLogger.LogWarning("Profiles could not be saved as they were not loaded");
                return 0;
            }

            string profilesJson = JsonConvert.SerializeObject(_profiles, Formatting.Indented);
            bool written = AtomicDataFile.TryWrite(
                path: ProfilesPath,
                json: profilesJson,
                verify: HoldsAllProfiles,
                backupPath: ProfilesBackupPath,
                isExistingValid: IsReadableProfileFile);
            if (!written)
            {
                return 0;
            }

            bool bindingsSaved = BindingsContainer.SaveBindings() >= 0;
            return bindingsSaved ? _profiles.Count : 0;
        }

        private static bool HoldsAllProfiles(string path) => VerifyProfileFile(path) == _profiles.Count;

        private static bool IsReadableProfileFile(string path) => VerifyProfileFile(path).HasValue;

        private static bool SaveBackupProfiles()
        {
            if (!_isInitialized)
            {
                YargLogger.LogWarning("Profiles could not be saved as they were not loaded");
                return false;
            }

            string profilesJson = JsonConvert.SerializeObject(_profiles, Formatting.Indented);
            return AtomicDataFile.TryWrite(
                path: ProfilesBackupPath,
                json: profilesJson,
                verify: HoldsAllProfiles);
        }

        private static int? VerifyProfileFile(string path)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            List<YargProfile> profiles;

            try
            {
                string profilesJson = File.ReadAllText(path);
                profiles = JsonConvert.DeserializeObject<List<YargProfile>>(profilesJson);
            }
            catch (Exception e)
            {
                YargLogger.LogFormatError("Failed to verify profile file: {0}", e.Message);
                return null;
            }

            return profiles?.Count;
        }

        public static void SelectAvatar(YargProfile profile, Action callback = null)
        {
            // Open file browser that allows selection of .png and .jpg images
            // TODO: Once career is merged, update this to use the new OpenChooseFile signature that allows multiple file types
            FileExplorerHelper.OpenChooseFile(null, "png", path =>
            {
                var picturePath = Path.Combine(ProfilesDirectory, profile.Id.ToString());

                // Copy to profile folder and tell the profile to load the data, then refresh the view
                File.Copy(path, picturePath, true);

                profile.Avatar?.Dispose();
                profile.Avatar = YARGImage.Load(picturePath);

                callback?.Invoke();
            });
        }

        public static void LoadAvatar(YargProfile profile)
        {
            var imagePath = Path.Join(ProfilesDirectory, profile.Id.ToString());
            if (File.Exists(imagePath))
            {
                profile.Avatar = YARGImage.Load(imagePath);
            }
        }

        public static void RemoveAvatar(YargProfile profile)
        {
            profile.Avatar?.Dispose();
            profile.Avatar = null;

            var imagePath = Path.Join(ProfilesDirectory, profile.Id.ToString());
            if (File.Exists(imagePath))
            {
                File.Delete(imagePath);
            }
        }

        public static void Destroy()
        {
            // Can't `foreach` when modifying a collection, so this will do instead
            while (_players.Count > 0)
            {
                DisposePlayer(_players[0]);
            }
        }

        public static void EnsureValidInstruments()
        {
            foreach (var profile in _profiles)
            {
                profile.EnsureValidInstrument();
            }
        }

        public static bool HasConnectedKeyboardProfile()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return false;
            }

            foreach (var player in _players)
            {
                if (player.InputsEnabled && player.DeviceInfo.ContainsController(keyboard))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool OnlyHasBotsActive()
        {
            foreach (var player in _players)
            {
                if (!player.Profile.IsBot)
                {
                    return false;
                }
            }

            return true;
        }

        public static bool HasAnyBotsActive()
        {
            return _players.Exists(i => i.Profile.IsBot);
        }

        public static int GetPlayerIndex(YargPlayer player)
        {
            int index = _players.IndexOf(player);
            if (index == -1)
            {
                throw new ArgumentException("Player not found in the active player list");
            }

            return index;
        }

        public static void MoveUp(YargPlayer player)
        {
            int index = GetPlayerIndex(player);
            if (index == 0)
            {
                return;
            }

            _players.RemoveAt(index);
            _players.Insert(index - 1, player);
            PlayerOrderChanged?.Invoke();
        }

        public static void MoveDown(YargPlayer player)
        {
            int index = GetPlayerIndex(player);
            if (index == _players.Count - 1)
            {
                return;
            }

            _players.RemoveAt(index);
            _players.Insert(index + 1, player);
            PlayerOrderChanged?.Invoke();
        }

        public static void SetPlayerOrder(List<YargPlayer> order)
        {
            var sorted = _players
                .OrderBy(player => order.IndexOf(player) is var index and >= 0 ? index : int.MaxValue)
                .ToList();
            if (sorted.SequenceEqual(_players))
            {
                return;
            }

            _players.Clear();
            _players.AddRange(sorted);
            PlayerOrderChanged?.Invoke();
        }
    }
}
