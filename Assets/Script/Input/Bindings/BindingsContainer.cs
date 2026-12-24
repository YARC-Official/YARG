using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Logging;
using YARG.Input.Serialization;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Input.Bindings
{
    /// <summary>
    /// Manages all of the <see cref="PlayerDeviceInfo"/> for <see cref="YargProfile"/>/<see cref="YargPlayer"/>s.
    /// </summary>
    public static class BindingsContainer
    {
        static BindingsContainer()
        {
            _reusableBindingSetsByControllerFamily = _defaultsByControllerFamily;
        }

        private static string BindingsPath => Path.Combine(PlayerContainer.ProfilesDirectory, "bindings.json");
        private static string BindingsBackupPath => Path.Combine(PlayerContainer.ProfilesDirectory, "bindings.json.bak");

        private static readonly Dictionary<Guid, PlayerDeviceInfo> _profileDeviceInfo = new(); // GUID is YargProfile GUID

        // A recovered profiles file can predate newer binding records. Keep those
        // records serialized until a load can match them with their profile again.
        private static readonly Dictionary<Guid, SerializedPlayerDeviceInfo> _unmatchedBindings = new();
        private static VocalBindingSetMigration _vocalSets = new();

        private static Dictionary<Guid, ReusableBindingSet> _allReusableBindingSetsByGuid; // GUID is ReusableBindingSet GUID
        public static IEnumerable<PlayerDeviceInfo> AllPlayerDeviceInfo => _profileDeviceInfo.Values;

        private static readonly Dictionary<ControllerFamily, Dictionary<GameMode, List<ReusableBindingSet>>> _reusableBindingSetsByControllerFamily;

        public static PlayerDeviceInfo GetDeviceInfoForProfile(YargProfile profile)
        {
            if (!_profileDeviceInfo.TryGetValue(profile.Id, out var bindings))
            {
                // Nothing to deserialize; constructor will apply defaults
                bindings = new(profile);
                _profileDeviceInfo.Add(profile.Id, bindings);
            }

            return bindings;
        }

        public static void ForgetDeviceInfoForProfile(YargProfile profile)
        {
            _profileDeviceInfo.Remove(profile.Id);
        }

        public static Dictionary<GameMode, List<ReusableBindingSet>> GetBindingSetsForControllerFamily(ControllerFamily controllerFamily)
        {
            return _reusableBindingSetsByControllerFamily.GetValueOrDefault(controllerFamily, new());
        }

        public static List<GameMode> GetTypicalGameModesForControllerFamily(ControllerFamily controllerFamily)
        {
            return controllerFamily switch {
                ControllerFamily.FiveFretGuitar => new() { GameMode.FiveFretGuitar },
                ControllerFamily.SixFretGuitar => new() { GameMode.SixFretGuitar },
                ControllerFamily.FourLaneDrumkit => new() { GameMode.FourLaneDrums },
                ControllerFamily.FiveLaneDrumkit => new() { GameMode.FiveLaneDrums },
                ControllerFamily.ProKeyboard => new() { GameMode.ProKeys },
                ControllerFamily.MidiDevice => new() { GameMode.ProKeys, GameMode.EliteDrums },
                ControllerFamily.ProGuitar => new() { GameMode.ProGuitar, GameMode.FiveFretGuitar },
                ControllerFamily.Turntable => new() { /* GameMode.Dj */ },
                ControllerFamily.Gamepad => new() { GameMode.Vocals, GameMode.FiveFretGuitar, GameMode.SixFretGuitar, GameMode.FourLaneDrums, GameMode.FiveLaneDrums, GameMode.EliteDrums, GameMode.ProKeys },
                ControllerFamily.ComputerKeyboard => new() { GameMode.FiveFretGuitar, GameMode.SixFretGuitar, GameMode.FourLaneDrums, GameMode.FiveLaneDrums, GameMode.EliteDrums, GameMode.ProKeys, GameMode.Vocals },
                ControllerFamily.Mouse => new() { GameMode.Vocals },
                _ => new() { }
            };
        }

        public static List<ReusableBindingSet> GetBindingSetsForControllerInMode(ControllerFamily controllerFamily, GameMode mode)
        {
            if (_reusableBindingSetsByControllerFamily.TryGetValue(controllerFamily, out var familySets))
            {
                if (mode == GameMode.PartyVocals)
                {
                    var sets = new List<ReusableBindingSet>(familySets.GetValueOrDefault(mode, new()));
                    sets.AddRange(familySets.GetValueOrDefault(GameMode.Vocals, new()));
                    return sets;
                }
                return familySets.GetValueOrDefault(mode, new());
            }

            return new();
        }


        public static bool TryGetBindingSetById(Guid guid, out ReusableBindingSet bindingSet)
        {
            if (_allReusableBindingSetsByGuid.TryGetValue(guid, out bindingSet))
            {
                return true;
            }

            bindingSet = null;
            return false;
        }

        public static void LoadBindings()
        {
            foreach (var deviceInfo in _profileDeviceInfo.Values)
            {
                deviceInfo.Dispose();
            }
            _profileDeviceInfo.Clear();
            _unmatchedBindings.Clear();
            foreach (var set in _allReusableBindingSetsByGuid.Values.Where(set => !set.IsHardcoded).ToArray())
            {
                DeleteBindingSet(set);
            }

            var bindings = ReadBindingsForProfiles(BindingsPath);
            bool usedBackup = false;
            if (bindings is null)
            {
                bindings = ReadBindingsForProfiles(BindingsBackupPath);
                usedBackup = bindings is not null;
            }
            if (bindings is null)
            {
                _vocalSets = new();
                return;
            }

            _vocalSets = bindings.VocalSets;
            foreach (var (guid, serializedReusableBindingSet) in bindings.ReusableBindingSets)
            {
                var bindingSet = new ReusableBindingSet(serializedReusableBindingSet);
                AddBindingSet(bindingSet);
            }

            foreach (var (id, serialized) in bindings.Profiles)
            {
                var profile = PlayerContainer.GetProfileById(id);
                if (profile is null)
                {
                    if (serialized.Microphones.Count == 0 && serialized.Microphone is { } legacyMicrophone)
                    {
                        serialized.Microphones.Add(legacyMicrophone);
                    }
                    _unmatchedBindings.Add(id, serialized);
                    continue;
                }

                // Don't load bindings for bots
                if (profile.IsBot)
                    continue;

                var deserialized = PlayerDeviceInfo.Deserialize(profile, serialized);
                _profileDeviceInfo.Add(id, deserialized);
            }

            // If we used the backup save the backup data to the main path, otherwise save main to backup
            if (usedBackup)
            {
                SaveBindings(BindingsPath);
            }
            else
            {
                SaveBindings(BindingsBackupPath);
            }
        }

        private static SerializedBindings ReadBindingsForProfiles(string path)
        {
            try
            {
                var bindings = BindingSerialization.DeserializeBindings(path);
                bindings?.VocalSets.Project(bindings, PlayerContainer.GetProfileById, FindHardcodedBinding);
                return bindings;
            }
            catch (Exception exception)
            {
                YargLogger.LogException(exception, "Failed to restore vocal binding preferences.");
                return null;
            }
        }

        private static ReusableBindingSet FindHardcodedBinding(Guid id) =>
            TryGetBindingSetById(id, out var binding) && binding.IsHardcoded ? binding : null;

        public static int SaveBindings(string path = null)
        {
            path ??= BindingsPath;

            var serialized = new SerializedBindings
            {
                Profiles = new(_unmatchedBindings),
                VocalSets = _vocalSets,
            };
            foreach (var (profileId, deviceInfo) in _profileDeviceInfo)
            {
                var profile = PlayerContainer.GetProfileById(profileId);
                if (profile is null || profile.IsBot) // Don't save device info for bots
                    continue;

                serialized.Profiles[profileId] = deviceInfo.Serialize();
            }

            foreach (var bindingSet in _allReusableBindingSetsByGuid.Values)
            {
                if (!bindingSet.IsHardcoded && bindingSet.Serialize() is { } set)
                {
                    serialized.ReusableBindingSets[bindingSet.Guid] = set;
                }
            }

            string backupPath = path == BindingsPath ? BindingsBackupPath : null;
            return BindingSerialization.SerializeBindings(serialized, path, backupPath,
                path => ReadBindingsForProfiles(path) is not null) ? serialized.Profiles.Count : -1;
        }

        public static void AddBindingSet(ReusableBindingSet newSet)
        {
            RegisterBindingSetGuid(newSet);

            if (!_reusableBindingSetsByControllerFamily.ContainsKey(newSet.ControllerFamily))
            {
                _reusableBindingSetsByControllerFamily[newSet.ControllerFamily] = new();
            }

            if (!_reusableBindingSetsByControllerFamily[newSet.ControllerFamily].ContainsKey(newSet.Mode))
            {
                _reusableBindingSetsByControllerFamily[newSet.ControllerFamily][newSet.Mode] = new();
            }

            _reusableBindingSetsByControllerFamily[newSet.ControllerFamily][newSet.Mode].Add(newSet);
        }

        // Do not call directly except when creating hardcoded binding sets!
        // If you are making a user-defined binding set at runtime, call AddBindingSet so it is also added
        // to the controller family dictionary
        public static void RegisterBindingSetGuid(ReusableBindingSet bindingSet)
        {
            _allReusableBindingSetsByGuid ??= new();
            _allReusableBindingSetsByGuid[bindingSet.Guid] = bindingSet;
        }

        public static void DeleteBindingSet(ReusableBindingSet bindingSet)
        {
            _allReusableBindingSetsByGuid.Remove(bindingSet.Guid);
            _reusableBindingSetsByControllerFamily[bindingSet.ControllerFamily][bindingSet.Mode].Remove(bindingSet);

            if (_reusableBindingSetsByControllerFamily[bindingSet.ControllerFamily][bindingSet.Mode].Count is 0)
            {
                _reusableBindingSetsByControllerFamily[bindingSet.ControllerFamily].Remove(bindingSet.Mode);

                if (_reusableBindingSetsByControllerFamily[bindingSet.ControllerFamily].Count is 0)
                {
                    _reusableBindingSetsByControllerFamily.Remove(bindingSet.ControllerFamily);
                }
            }

            foreach (var deviceInfo in _profileDeviceInfo.Values)
            {
                deviceInfo.OnBindingSetDeleted(bindingSet);
            }
        }

        public static bool RefreshMicrophones()
        {
            bool changed = false;
            // Release every failed channel before reopening any shared capture.
            foreach (var player in PlayerContainer.Players)
                if (!player.IsReplay) changed |= player.DeviceInfo.DisconnectUnavailableMicrophones();
            foreach (var player in PlayerContainer.Players)
                if (!player.IsReplay) changed |= player.DeviceInfo.ResolveMicrophones();
            return changed;
        }

        public static void ReleaseMicrophones()
        {
            foreach (var player in PlayerContainer.Players)
            {
                player.DeviceInfo.ReleaseMicrophones();
            }
        }

        public static void ResolveMicrophones()
        {
            foreach (var player in PlayerContainer.Players)
            {
                player.DeviceInfo.ResolveMicrophones();
            }
        }

        public static string GetNameWithNumber(string name, ControllerFamily family, GameMode mode)
        {
            var existing = GetBindingSetsForControllerInMode(family, mode);

            if (existing.All(existingBindingSet => existingBindingSet.Name != name))
            {
                return name;
            }

            for (var number = 2; true; number++)
            {
                var candidateName = $"{name} #{number}";

                if (existing.All(existingBindingSet => existingBindingSet.Name != candidateName))
                {
                    return candidateName;
                }
            }
        }

        private static Dictionary<ControllerFamily, Dictionary<GameMode, List<ReusableBindingSet>>> _defaultsByControllerFamily = new()
        {
            { ControllerFamily.FiveFretGuitar, new() {
                { GameMode.FiveFretGuitar, new() {
                    ReusableBindingSetDefaults.DefaultFiveFretGuitar,
                    ReusableBindingSetDefaults.DefaultRiffmasterGuitar,
                }},
                { GameMode.Menu, new() {
                    ReusableBindingSetDefaults.DefaultFiveFretGuitarMenu,
                }},
            }},

            { ControllerFamily.SixFretGuitar, new() {
                { GameMode.SixFretGuitar, new() {
                    ReusableBindingSetDefaults.DefaultSixFretGuitar,
                }},
                { GameMode.Menu, new() {
                    ReusableBindingSetDefaults.DefaultSixFretGuitarMenu,
                }},
            }},

            { ControllerFamily.FourLaneDrumkit, new() {
                { GameMode.FourLaneDrums, new() {
                    ReusableBindingSetDefaults.DefaultFourLaneDrumkit,
                }},
                { GameMode.Menu, new() {
                    ReusableBindingSetDefaults.DefaultFourLaneDrumkitMenu,
                    ReusableBindingSetDefaults.FourLaneDrumkitControllerOnlyMenu,
                }},
            }},

            { ControllerFamily.FiveLaneDrumkit, new() {
                { GameMode.FiveLaneDrums, new() {
                    ReusableBindingSetDefaults.DefaultFiveLaneDrumkit,
                }},
                { GameMode.Menu, new() {
                    ReusableBindingSetDefaults.DefaultFiveLaneDrumkitMenu,
                    ReusableBindingSetDefaults.FiveLaneDrumkitControllerOnlyMenu,
                }},
            }},

            { ControllerFamily.ProKeyboard, new() {
                { GameMode.ProKeys, new() {
                    ReusableBindingSetDefaults.DefaultProKeyboard,
                }},
                { GameMode.Menu, new() {
                    ReusableBindingSetDefaults.DefaultProKeyboardMenu,
                }},
            }},

            { ControllerFamily.ProGuitar, new() {
                { GameMode.FiveFretGuitar, new() {
                    ReusableBindingSetDefaults.DefaultFiveFretGuitarOnProGuitar,
                }},
                { GameMode.Menu, new() {
                    ReusableBindingSetDefaults.DefaultProGuitarMenu,
                }},
            }},

            { ControllerFamily.Turntable, new() {
                { GameMode.Menu, new() {
                    ReusableBindingSetDefaults.DefaultTurntableMenu,
                }},
            }},

            { ControllerFamily.MidiDevice, new() {
                { GameMode.ProKeys, new() {
                    ReusableBindingSetDefaults.DefaultMidiKeyboard,
                }},
                { GameMode.EliteDrums, new() {
                    ReusableBindingSetDefaults.GeneralMidiDrumkit,
                    ReusableBindingSetDefaults.AlesisNitroDrumkit,
                }},
            }},

            { ControllerFamily.Gamepad, new() {
                { GameMode.Menu, new() {
                    ReusableBindingSetDefaults.DefaultGamepadMenu,
                    ReusableBindingSetDefaults.DefaultSwitchGamepadMenu,
                    ReusableBindingSetDefaults.DefaultGamepadFiveFretGuitarMenu,
                    ReusableBindingSetDefaults.DefaultCrkdMode1Menu,
                    ReusableBindingSetDefaults.DefaultGamepadSixFretGuitarMenu,
                    ReusableBindingSetDefaults.DefaultGamepadFourLaneDrumkitMenu,
                    ReusableBindingSetDefaults.DefaultGamepadFiveLaneDrumkitMenu,
                }},
                { GameMode.Vocals, new() {
                    ReusableBindingSetDefaults.DefaultGamepadVocalGameplay,
                    ReusableBindingSetDefaults.DefaultSwitchGamepadVocalGameplay,
                }},
                { GameMode.FiveFretGuitar, new() {
                    ReusableBindingSetDefaults.DefaultGamepadFiveFretGuitarGameplay,
                    ReusableBindingSetDefaults.DefaultCrkdMode1Gameplay,
                    ReusableBindingSetDefaults.DefaultCrkdMode1Fw30Gameplay,
                }},
                { GameMode.SixFretGuitar, new() {
                    ReusableBindingSetDefaults.DefaultGamepadSixFretGuitarGameplay,
                }},
                { GameMode.FourLaneDrums, new() {
                    ReusableBindingSetDefaults.DefaultGamepadFourLaneDrumkitGameplay,
                }},
                { GameMode.FiveLaneDrums, new() {
                    ReusableBindingSetDefaults.DefaultGamepadFiveLaneDrumkitGameplay,
                }},
                { GameMode.EliteDrums, new() {
                    ReusableBindingSetDefaults.DefaultGamepadMidiDrumkitGameplay,
                }},
                { GameMode.ProKeys, new() {
                    ReusableBindingSetDefaults.DefaultGamepadKeysGameplay,
                }},
            }},

            { ControllerFamily.ComputerKeyboard, new() {
                { GameMode.Menu, new() {
                    ReusableBindingSetDefaults.DefaultComputerKeyboardMenu,
                    ReusableBindingSetDefaults.ComputerKeyboardMenuArrowKeysOnly,
                    ReusableBindingSetDefaults.ComputerKeyboardMenuWASDOnly,
                }},
                { GameMode.FiveFretGuitar, new() {
                    ReusableBindingSetDefaults.DefaultComputerKeyboardFiveFretGuitarGameplay,
                }},
                { GameMode.SixFretGuitar, new() {
                    ReusableBindingSetDefaults.DefaultComputerKeyboardSixFretGuitarGameplay,
                }},
                { GameMode.FourLaneDrums, new() {
                    ReusableBindingSetDefaults.DefaultComputerKeyboardFourLaneDrumsGameplay,
                }},
                { GameMode.FiveLaneDrums, new() {
                    ReusableBindingSetDefaults.DefaultComputerKeyboardFiveLaneDrumsGameplay,
                }},
                { GameMode.EliteDrums, new() {
                    ReusableBindingSetDefaults.DefaultComputerKeyboardDrumsGameplay,
                }},
                { GameMode.ProKeys, new() {
                    ReusableBindingSetDefaults.DefaultComputerKeyboardKeysGameplay,
                }},
                { GameMode.Vocals, new() {
                    ReusableBindingSetDefaults.DefaultComputerKeyboardVocalGameplay,
                }}
            }},

            { ControllerFamily.Mouse, new() {
                { GameMode.Vocals, new() {
                    ReusableBindingSetDefaults.DefaultMouseVocalGameplay,
                }}
            }},
        };
    }
}
