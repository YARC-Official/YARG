using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Engine.Vocals;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Helpers;
using YARG.Input;
using YARG.Input.Bindings;
using YARG.Input.Serialization;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Editor
{
    public static class VocalBindingAcceptance
    {
        private static readonly Guid _party = new("11000000-0000-0000-0000-000000000001");
        private static readonly Guid _ordinary = new("11000000-0000-0000-0000-000000000002");
        private static readonly Guid _profileA = new("22000000-0000-0000-0000-000000000001");
        private static readonly Guid _profileB = new("22000000-0000-0000-0000-000000000002");
        private static readonly string[] _checkpoints = { "TempVerified", "Published" };

        private static string _interruptPath;
        private static string _interruptStage;

        public static void RunChecks()
        {
            Check(Application.isBatchMode && !EditorApplication.isPlaying, "Run this check in an isolated batch editor.");
            string tempRoot = Path.Combine(Path.GetTempPath(), "yarg-vocal-bindings-" + Guid.NewGuid().ToString("N"));
            var pathProperty = typeof(PathHelper).GetProperty(nameof(PathHelper.PersistentDataPath));
            string savedPath = PathHelper.PersistentDataPath;
            var checkpoint = typeof(PathHelper).Assembly.GetType("YARG.Helpers.AtomicProfileDataFile")
                .GetField("OnCheckpoint", BindingFlags.Static | BindingFlags.NonPublic);
            Gamepad gamepad = null;
            try
            {
                pathProperty.SetValue(null, tempRoot);
                gamepad = InputSystem.AddDevice<Gamepad>();
                Directory.CreateDirectory(PlayerContainer.ProfilesDirectory);
                CheckMigration(gamepad, checkpoint);
                CheckVocalProfileDefaults();
                CheckMicrophoneOwners();
                CheckMicrophoneSlots();
                CheckEndpointSlots();
            }
            finally
            {
                checkpoint.SetValue(null, null);
                if (gamepad != null)
                {
                    InputSystem.RemoveDevice(gamepad);
                }
                try
                {
                    if (Directory.Exists(tempRoot))
                    {
                        Directory.Delete(tempRoot, true);
                    }
                    // Clear the loaded test data while the isolated path is still active.
                    PlayerContainer.LoadProfiles();
                }
                finally
                {
                    pathProperty.SetValue(null, savedPath);
                }
            }
        }

        private static void CheckMigration(Gamepad gamepad, FieldInfo checkpoint)
        {
            string profiles = Path.Combine(PlayerContainer.ProfilesDirectory, "profiles.json");
            string bindings = Path.Combine(PlayerContainer.ProfilesDirectory, "bindings.json");
            string oldPartyProfiles = JsonConvert.SerializeObject(new[]
            {
                LegacyProfile(_profileA, GameMode.PartyVocals),
                LegacyProfile(_profileB, GameMode.PartyVocals),
            });
            // Use the same profile ID with a different saved origin to exercise independent backup recovery.
            string oldVocalsProfiles = JsonConvert.SerializeObject(new[]
            {
                LegacyProfile(_profileA, GameMode.Vocals),
                LegacyProfile(_profileB, GameMode.PartyVocals),
            });
            string newPartyProfiles = NormalizeProfiles(oldPartyProfiles);
            string newVocalsProfiles = NormalizeProfiles(oldVocalsProfiles);

            var old = new SerializedBindings();
            old.ReusableBindingSets.Add(_party, new SerializedReusableBindingSet("Party custom", ControllerFamily.Gamepad, GameMode.PartyVocals));
            old.ReusableBindingSets.Add(_ordinary, new SerializedReusableBindingSet("Vocals custom", ControllerFamily.Gamepad, GameMode.Vocals));
            Guid keyboard = BindingsContainer.GetBindingSetsForControllerInMode(ControllerFamily.ComputerKeyboard, GameMode.Vocals)
                .First().Guid;
            Guid menu = BindingsContainer.GetBindingSetsForControllerInMode(ControllerFamily.Gamepad, GameMode.Menu).First().Guid;
            foreach (Guid id in new[] { _profileA, _profileB })
            {
                var device = new SerializedPlayerDeviceInfo();
                device.ModeMappings[GameMode.Vocals] = Context(_ordinary, keyboard);
                device.ModeMappings[GameMode.Menu] = new SerializedModeMappingCollection();
                device.ModeMappings[GameMode.Menu].MappingsByControllerFamily.Add(ControllerFamily.Gamepad, menu);
                device.ModeMappings[GameMode.PartyVocals] = new SerializedModeMappingCollection
                {
                    MappingsByControllerFamily = new Dictionary<ControllerFamily, Guid>
                    {
                        [ControllerFamily.Gamepad] = _party,
                    },
                };
                device.Microphones.Add(new SerializedMic("unavailable", 1));
                device.Microphones.Add(new SerializedMic("unavailable", 1));
                device.Controllers.Add(new SerializedInputDevice("Gamepad", "Gamepad", "test-unresolved"));
                old.Profiles.Add(id, device);
            }
            old.Profiles[_profileA].ModeMappings[GameMode.PartyVocals].MappingsByControllerFamily.Add(
                ControllerFamily.ComputerKeyboard, Guid.Empty);

            string v4 = JsonConvert.SerializeObject(new SerializedBindingsV4(old));
            File.WriteAllText(profiles, oldPartyProfiles);
            File.WriteAllText(bindings + ".bak", v4);
            Check(PlayerContainer.LoadProfiles() == 2, "Bindings must recover from a missing primary.");
            var savedProfiles = JsonConvert.DeserializeObject<YargProfile[]>(File.ReadAllText(profiles));
            Check(savedProfiles.All(profile => profile.GameMode == GameMode.Vocals &&
                    profile.CurrentInstrument == Instrument.PartyVocals && profile.VocalBindingOrigin.HasValue),
                "Loading raw Party profiles must persist live Vocals and their binding origin.");
            string migrated = File.ReadAllText(bindings);
            var saved = JObject.Parse(migrated);
            Check(saved.Value<int>("Version") == 5, "Binding envelope must write version five.");
            Guid expectedTarget = new("c1b6f429-d005-bbf2-bc76-42cf907bcfda");
            AssertBinding(_profileA, ControllerFamily.Gamepad, expectedTarget);
            AssertBinding(_profileB, ControllerFamily.Gamepad, expectedTarget);
            Check(Guid.Parse(saved["VocalSets"]["GuidMap"].Children<JProperty>().Single().Value.ToString()) == expectedTarget,
                "Identical legacy references must map to one stable mode-15 custom set.");
            AssertBinding(_profileA, ControllerFamily.ComputerKeyboard, Guid.Empty);
            AssertBinding(_profileB, ControllerFamily.ComputerKeyboard, keyboard);
            var devices = Device(_profileA);
            Check(devices.Serialize().ModeMappings[GameMode.Menu].MappingsByControllerFamily[ControllerFamily.Gamepad] == menu,
                "A nonvocal binding context changed during migration.");
            Check(devices.UnresolvedMicrophones.Count == 2 && devices.Serialize().Controllers.Single().Hash == "test-unresolved",
                "Migration must preserve device ordering and duplicate unavailable slots.");

            File.WriteAllText(profiles, newVocalsProfiles);
            PlayerContainer.LoadProfiles();
            AssertBinding(_profileA, ControllerFamily.Gamepad, _ordinary);
            AssertBinding(_profileA, ControllerFamily.ComputerKeyboard, keyboard);
            Device(_profileA).SetGameplayBindingsForController(gamepad, null);
            Check(PlayerContainer.SaveProfiles(false) == 2, "Saving the second origin must succeed.");
            string v5 = File.ReadAllText(bindings);

            File.Delete(profiles);
            File.WriteAllText(profiles + ".bak", newPartyProfiles);
            File.WriteAllText(bindings, "{malformed");
            File.WriteAllText(bindings + ".bak", v5);
            Check(PlayerContainer.LoadProfiles() == 2, "Independent profile and bindings backups must recover.");
            AssertBinding(_profileA, ControllerFamily.Gamepad, expectedTarget);
            File.WriteAllText(profiles, "{malformed");
            File.WriteAllText(profiles + ".bak", newVocalsProfiles);
            PlayerContainer.LoadProfiles();
            AssertBinding(_profileA, ControllerFamily.Gamepad, Guid.Empty);

            // Save a newer binding revision, then recover a profile backup made
            // before profile B existed. Both binding copies must survive the rollback.
            var fixtureKeyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                Device(_profileB).SetGameplayBindingsForController(fixtureKeyboard, null);
                Check(PlayerContainer.SaveProfiles(false) == 2, "Saving the newer profile bindings must succeed.");
            }
            finally
            {
                InputSystem.RemoveDevice(fixtureKeyboard);
            }

            string profileKey = _profileB.ToString();
            var beforeRecovery = JObject.Parse(File.ReadAllText(bindings));
            var olderProfiles = PlayerContainer.Profiles.Where(profile => profile.Id == _profileA).ToArray();
            File.Delete(profiles);
            File.WriteAllText(profiles + ".bak", JsonConvert.SerializeObject(olderProfiles));
            Check(PlayerContainer.LoadProfiles() == 1 && PlayerContainer.GetProfileById(_profileB) == null,
                "Profile backup fixture must predate the newer profile.");

            // An additional startup refreshes the backup from the recovered main.
            Check(PlayerContainer.LoadProfiles() == 1, "Reloading the recovered profile generation must succeed.");
            foreach (string path in new[] { bindings, bindings + ".bak" })
            {
                var afterRecovery = JObject.Parse(File.ReadAllText(path));
                Check(JToken.DeepEquals(afterRecovery["Profiles"][profileKey], beforeRecovery["Profiles"][profileKey]) &&
                    JToken.DeepEquals(afterRecovery["VocalProfiles"][profileKey], beforeRecovery["VocalProfiles"][profileKey]),
                    "Profile rollback must retain the newer device and origin-specific binding records.");
            }

            File.WriteAllText(profiles, newVocalsProfiles);
            Check(PlayerContainer.LoadProfiles() == 2, "Restoring a newer profiles file must restore both profiles.");
            AssertBinding(_profileB, ControllerFamily.Gamepad, expectedTarget);
            AssertBinding(_profileB, ControllerFamily.ComputerKeyboard, Guid.Empty);
            Check(Device(_profileB).UnresolvedMicrophones.Count == 2 &&
                Device(_profileB).Serialize().Controllers.Single().Hash == "test-unresolved",
                "The restored profile lost its saved unavailable microphones or controller.");

            // Restoring an older binding file must produce the same GUID and no extra copy.
            File.WriteAllText(profiles, newPartyProfiles);
            var reversed = new SerializedBindingsV4(old);
            reversed.Profiles = reversed.Profiles.Reverse().ToDictionary(entry => entry.Key, entry => entry.Value);
            reversed.BindingCollections = reversed.BindingCollections.Reverse().ToDictionary(entry => entry.Key, entry => entry.Value);
            File.WriteAllText(bindings, JsonConvert.SerializeObject(reversed));
            PlayerContainer.LoadProfiles();
            PlayerContainer.SaveProfiles(false);
            AssertBinding(_profileA, ControllerFamily.Gamepad, expectedTarget);
            AssertSingleMigratedCopy();
            PlayerContainer.LoadProfiles();
            PlayerContainer.SaveProfiles(false);
            AssertSingleMigratedCopy();

            Check(BindingsContainer.TryGetBindingSetById(expectedTarget, out var converted), "Cannot export the migrated controls.");
            string export = Path.Combine(PlayerContainer.ProfilesDirectory, "export.yargbinds");
            File.WriteAllText(export, JsonConvert.SerializeObject(converted.Serialize(export: true)));
            Check(JObject.Parse(File.ReadAllText(export)).Value<int>("Version") == 4 &&
                BindingSerialization.DeserializeImport(export)?.Mode == GameMode.Vocals, "Standalone export must round-trip as v4.");
            File.WriteAllText(export, "{\"Version\":4,\"Name\":\"Old standalone\",\"Mode\":15,\"Family\":" + (int)ControllerFamily.Gamepad + "}");
            Check(BindingSerialization.DeserializeImport(export)?.Name == "Old standalone", "Old standalone v4 import failed.");

            foreach (string path in new[] { profiles, bindings })
            {
                foreach (string stage in _checkpoints)
                {
                    PlayerContainer.LoadProfiles();
                    string nextName = "Fault " + Path.GetFileName(path) + " " + stage;
                    PlayerContainer.GetProfileById(_profileA).Name = nextName;
                    bool nextNone = Device(_profileA).Serialize().ModeMappings[GameMode.Vocals]
                        .MappingsByControllerFamily[ControllerFamily.Gamepad] != Guid.Empty;
                    Check(BindingsContainer.TryGetBindingSetById(expectedTarget, out converted), "Missing migrated binding.");
                    Device(_profileA).SetGameplayBindingsForController(gamepad, nextNone ? null : converted);
                    byte[] oldProfiles = File.ReadAllBytes(profiles);
                    byte[] oldBindings = File.ReadAllBytes(bindings);
                    byte[] oldProfilesBackup = File.ReadAllBytes(profiles + ".bak");
                    byte[] oldBindingsBackup = File.ReadAllBytes(bindings + ".bak");
                    InterruptSave(checkpoint, path, stage);

                    bool profilePublished = path == bindings || stage == "Published";
                    bool bindingsPublished = path == bindings && stage == "Published";
                    Check(File.ReadAllBytes(profiles + ".bak").SequenceEqual(profilePublished ? oldProfiles : oldProfilesBackup),
                        "Interrupted profile publication rotated the wrong backup.");
                    Check(File.ReadAllBytes(bindings + ".bak").SequenceEqual(bindingsPublished ? oldBindings : oldBindingsBackup),
                        "Interrupted binding publication rotated the wrong backup.");
                    PlayerContainer.LoadProfiles();
                    Check((PlayerContainer.GetProfileById(_profileA).Name == nextName) == profilePublished,
                        "The wrong profile generation survived the interrupted write.");
                    AssertBinding(_profileA, ControllerFamily.Gamepad, bindingsPublished == nextNone ? Guid.Empty : expectedTarget);
                }
            }

            Check(BindingsContainer.TryGetBindingSetById(expectedTarget, out converted), "Missing migrated binding.");
            BindingsContainer.DeleteBindingSet(converted);
            PlayerContainer.SaveProfiles(false);
            PlayerContainer.LoadProfiles();
            Check(!BindingsContainer.TryGetBindingSetById(expectedTarget, out _), "A deleted canonical set was resurrected.");

            void AssertSingleMigratedCopy()
            {
                var envelope = JObject.Parse(File.ReadAllText(bindings));
                Check(envelope["VocalSets"]["GuidMap"].Children<JProperty>().Count() == 1,
                    "Reloading created more than one migrated copy.");
                Check(envelope["BindingCollections"].Children<JProperty>().Count() == 3,
                    "Reloading changed the number of user-owned binding sets.");
            }
        }

        private static void InterruptSave(FieldInfo field, string path, string stage)
        {
            _interruptPath = path;
            _interruptStage = stage;
            var method = typeof(VocalBindingAcceptance).GetMethod(nameof(InterruptAt), BindingFlags.Static | BindingFlags.NonPublic);
            var hook = method.MakeGenericMethod(field.FieldType.GetGenericArguments()[1]).CreateDelegate(field.FieldType);
            field.SetValue(null, hook);
            try
            {
                Check(PlayerContainer.SaveProfiles(false) == 0, "An interrupted save reported success.");
                Check(_interruptPath == null, "The save did not reach the expected checkpoint.");
            }
            finally
            {
                field.SetValue(null, null);
            }
        }

        private static void InterruptAt<T>(string path, T stage) where T : struct
        {
            if (path == _interruptPath && stage.ToString() == _interruptStage)
            {
                _interruptPath = null;
                throw new IOException("Intentional vocal binding acceptance interruption.");
            }
        }

        private static void CheckVocalProfileDefaults()
        {
            var profile = new YargProfile { GameMode = GameMode.FiveFretGuitar, EnginePreset = EnginePreset.SoloTaps.Id };
            ProfileSettingsCatalog.ApplyGameModeDefaults(profile, GameMode.Vocals);
            Check(profile.GameMode == GameMode.Vocals && profile.CurrentInstrument == Instrument.PartyVocals &&
                profile.PartyVocalsChartPreference == PartyVocalsChartPreference.Harmony &&
                profile.EnginePreset == EnginePreset.Default.Id && profile.CanControlMenus,
                "Switching to vocals must select multi-mic Harmonies and validate the engine preset.");
            profile.PartyVocalsChartPreference = PartyVocalsChartPreference.Solo;
            profile.CanControlMenus = false;
            ProfileSettingsCatalog.ApplyGameModeDefaults(profile, GameMode.Vocals);
            Check(profile.PartyVocalsChartPreference == PartyVocalsChartPreference.Solo && !profile.CanControlMenus,
                "Reapplying vocal defaults changed the existing chart or menu permission.");
        }

        private static void CheckMicrophoneOwners()
        {
            var firstProfile = new YargProfile();
            var secondProfile = new YargProfile();
            VocalProfileMigration.SelectVocals(firstProfile);
            VocalProfileMigration.SelectVocals(secondProfile);
            using var ownerDevices = new PlayerDeviceInfo(firstProfile, new SerializedPlayerDeviceInfo());
            using var recipientDevices = new PlayerDeviceInfo(secondProfile, new SerializedPlayerDeviceInfo());
            var owner = new YargPlayer(firstProfile, ownerDevices);
            var recipient = new YargPlayer(secondProfile, recipientDevices);
            var players = (List<YargPlayer>) typeof(PlayerContainer)
                .GetField("_players", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            players.Add(owner);
            players.Add(recipient);
            try
            {
                using var first = new TestMic("Identical mic", 101);
                using var second = new TestMic("Identical mic", 102);
                ownerDevices.AddMicrophone(first);
                ownerDevices.AddMicrophone(second);
                var input = new InputDeviceInfo(102, "Identical mic", 0, 1);
                Check(PlayerContainer.GetMicrophoneUser(input, false, out var found) == owner && found == second,
                    "The profile picker must see the active owner of the exact selected input.");
                Check(ownerDevices.TransferMicrophoneTo(found, recipientDevices) && second.IsConnected,
                    "A transfer must retain the active microphone capture.");
                Check(ownerDevices.Microphones.SequenceEqual(new[] { first }) &&
                    recipientDevices.Microphones.SequenceEqual(new[] { second }) &&
                    PlayerContainer.GetMicrophoneUser(input, false, out found) == recipient && found == second,
                    "Transferring one input affected its same-name neighbor or retained the old owner.");
                var freeInput = new InputDeviceInfo(103, "Identical mic", 0, 1);
                Check(PlayerContainer.GetMicrophoneUser(freeInput, false, out _) == null,
                    "An available same-name input was treated as occupied.");
            }
            finally
            {
                players.Remove(recipient);
                players.Remove(owner);
            }
        }

        private static void CheckEndpointSlots()
        {
            using var first = new TestMic("Identical", 2, "port-A");
            using var second = new TestMic("Identical", 1, "port-B");
            using var unrelated = new TestMic("Identical", 3, "port-C");
            var saved = new[] { new SerializedMic("Identical", 0), second.Serialize() };
            var devices = new List<MicDevice> { second, first };
            var context = new MicInputContext(devices, null, true, saved);
            context.Start();
            try
            {
                second.Frames.Enqueue(new MicOutputFrame(1, true, 0, 0));
                Check(context.GetInputsFromMic().Single().Action == PartyVocalsInput.Pack(1, VocalsAction.Hit),
                    "A legacy slot took the endpoint reserved for the second singer.");
                devices.Remove(first);
                devices.Add(unrelated);
                context.GetInputsFromMic().ToArray();
                unrelated.Frames.Enqueue(new MicOutputFrame(2, true, 0, 0));
                Check(!context.GetInputsFromMic().Any(), "A different same-name endpoint took over a singer's slot.");
            }
            finally
            {
                context.Stop();
            }

            var profile = new YargProfile();
            var savedDevices = new SerializedPlayerDeviceInfo();
            savedDevices.Microphones.Add(second.Serialize());
            using var stale = new PlayerDeviceInfo(profile, savedDevices);
            using var active = new PlayerDeviceInfo(new YargProfile());
            var player = new YargPlayer(profile, stale);
            var players = (List<YargPlayer>) typeof(PlayerContainer)
                .GetField("_players", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            players.Add(player);
            try
            {
                active.AddMicrophone(first);
                Check(stale.UnresolvedMicrophones.Count == 1, "Another endpoint erased a saved assignment.");
                active.AddMicrophone(second);
                Check(stale.UnresolvedMicrophones.Count == 0, "A competing profile kept a stale endpoint claim.");
                var wire = new SerializedMicV3(active.Serialize().Microphones[1]);
                var restored = JsonConvert.DeserializeObject<SerializedMicV3>(JsonConvert.SerializeObject(wire));
                Check(restored.Deserialize().Id == second.Id, "The profile binding lost its endpoint on disk.");
            }
            finally
            {
                players.Remove(player);
            }
        }

        private static void CheckMicrophoneSlots()
        {
            var profile = new YargProfile { GameMode = GameMode.PartyVocals };
            VocalProfileMigration.NormalizeLive(profile);
            var saved = new SerializedPlayerDeviceInfo();
            saved.Microphones.Add(new SerializedMic("identical", 0));
            saved.Microphones.Add(new SerializedMic("identical", 0));
            using var devices = new PlayerDeviceInfo(profile, saved);
            using var first = new TestMic("identical");
            using var second = new TestMic("identical");
            devices.AddMicrophone(first);
            Check(devices.UnresolvedMicrophones.Count == 1, "Resolving one identical mic consumed both slots.");
            devices.AddMicrophone(second);
            Check(devices.UnresolvedMicrophones.Count == 0 && devices.Microphones.Count == 2,
                "Identical-model microphones must have separate slots.");
            using var replacement = new TestMic("identical");
            using var late = new TestMic("late");
            var identities = devices.Microphones.Select(mic => mic.Serialize()).Concat(
                Enumerable.Range(0, 5).Select(index => new SerializedMic("missing" + index, 0))).ToArray();
            var context = new MicInputContext(devices.Microphones, null, true, identities);
            context.Start();
            try
            {
                first.Frames.Enqueue(new MicOutputFrame(1, true, 0, 0));
                second.Frames.Enqueue(new MicOutputFrame(1, false, 440, 0));
                var inputs = context.GetInputsFromMic().ToArray();
                Check(context.MicrophoneCount == 7 && inputs.Length == 2 &&
                    inputs[0].Time == 1 && inputs[1].Time == 1 &&
                    inputs[0].Action == PartyVocalsInput.Pack(0, VocalsAction.Hit) && inputs[0].Integer == 1 &&
                    inputs[1].Action == PartyVocalsInput.Pack(1, VocalsAction.Pitch) &&
                    inputs[1].Integer == BitConverter.SingleToInt32Bits(69f), "Packed tied frames lost slot order or payload bits.");

                first.Disconnected = true;
                devices.DisconnectUnavailableMicrophones();
                Check(devices.UnresolvedMicrophones.Count == 1 && devices.Microphones.Single() == second,
                    "Disconnect removed the wrong instance.");
                devices.RemoveMicrophone(devices.UnresolvedMicrophones[0]);
                Check(devices.UnresolvedMicrophones.Count == 0 && devices.Microphones.Single() == second,
                    "Removing one unavailable occurrence affected a connected mic.");
                devices.AddMicrophone(late);
                devices.AddMicrophone(replacement);
                context.GetInputsFromMic().ToArray();
                replacement.Frames.Enqueue(new MicOutputFrame(2, true, 0, 0));
                second.Frames.Enqueue(new MicOutputFrame(2, true, 0, 0));
                late.Frames.Enqueue(new MicOutputFrame(2, true, 0, 0));
                inputs = context.GetInputsFromMic().ToArray();
                Check(inputs.Length == 2 && inputs[0].Action == PartyVocalsInput.Pack(0, VocalsAction.Hit) &&
                    inputs[1].Action == PartyVocalsInput.Pack(1, VocalsAction.Hit), "Reconnection changed slots or added a new singer.");

                var one = new MicInputContext(new List<MicDevice> { second }, null, true);
                Check(one.MicrophoneCount == 1, "One microphone is a valid independent session.");
                try
                {
                    _ = new MicInputContext(devices.Microphones, null, true, identities.Append(late.Serialize()).ToArray());
                    throw new InvalidOperationException("An eighth slot was accepted.");
                }
                catch (ArgumentOutOfRangeException) { }
            }
            finally
            {
                context.Stop();
            }
        }

        private static YargProfile LegacyProfile(Guid id, GameMode mode) => new(id)
        {
            Name = id.ToString(),
            GameMode = mode,
            CurrentInstrument = Instrument.PartyVocals,
            PreferredInstrument = Instrument.PartyVocals,
        };

        private static string NormalizeProfiles(string json)
        {
            var profiles = JsonConvert.DeserializeObject<YargProfile[]>(json);
            foreach (var profile in profiles)
            {
                VocalProfileMigration.NormalizeLive(profile);
                Check(profile.GameMode == GameMode.Vocals && profile.VocalBindingOrigin.HasValue,
                    "Core failed to produce a normalized profile with sticky origin.");
            }
            return JsonConvert.SerializeObject(profiles);
        }

        private static SerializedModeMappingCollection Context(Guid gamepad, Guid keyboard) => new()
        {
            MappingsByControllerFamily = new Dictionary<ControllerFamily, Guid>
            {
                [ControllerFamily.Gamepad] = gamepad,
                [ControllerFamily.ComputerKeyboard] = keyboard,
            },
        };

        private static PlayerDeviceInfo Device(Guid id) => BindingsContainer.GetDeviceInfoForProfile(PlayerContainer.GetProfileById(id));

        private static void AssertBinding(Guid id, ControllerFamily family, Guid expected)
        {
            var mappings = Device(id).Serialize().ModeMappings[GameMode.Vocals].MappingsByControllerFamily;
            Check(mappings.TryGetValue(family, out var actual) && actual == expected,
                $"Vocal binding preference for profile {id} and family {family} should be {expected}.");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private sealed class TestMic : MicDevice
        {
            public bool Disconnected;
            public readonly Queue<MicOutputFrame> Frames = new();
            private readonly int? _deviceId;

            public TestMic(string name, int? deviceId = null, string endpointId = null) : base(name)
            {
                _deviceId = deviceId;
                Id = new MicId(name, 0, endpointId);
            }

            public override bool MatchesInputDevice(InputDeviceInfo input) =>
                (!_deviceId.HasValue || _deviceId == input.DeviceId) && base.MatchesInputDevice(input);
            public override int Reset() => 0;
            public override bool IsConnected => base.IsConnected && !Disconnected;
            public override bool DequeueOutputFrame(out MicOutputFrame frame) => Frames.TryDequeue(out frame);
            public override void ClearOutputQueue() => Frames.Clear();
            public override void SetMonitoringLevel(float volume) { }
            public override void SetReverbLevel(float wet) { }
            public override MicBufferInfo? GetBufferInfo() => null;
            public override MicId Id { get; }
            public override SerializedMic Serialize() => new(Id);
        }
    }
}