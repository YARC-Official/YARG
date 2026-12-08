using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Switch;
using UnityEngine.InputSystem.Utilities;
using YARG.Audio.BASS.Wasapi;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Game;
using YARG.Core.Logging;
using YARG.Gameplay;
using YARG.Helpers;
using YARG.Input.Bindings;
using YARG.Input.Serialization;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Input
{
    public class PlayerDeviceInfo : IDisposable
    {
        public YargProfile Profile { get; }

        private VocalBindingMigrationState _vocalBindings;

        private readonly List<SerializedMic> _unresolvedMics = new();
        private readonly List<MicDevice> _microphones = new();

        /// <summary>
        ///     The first microphone, for gameplay that only supports one at a time.
        /// </summary>
        public MicDevice Microphone => _microphones.Count > 0 ? _microphones[0] : null;

        /// <summary>
        ///     Every microphone assigned to this profile.
        /// </summary>
        public List<MicDevice> Microphones => _microphones;
        public IReadOnlyList<SerializedMic> UnresolvedMicrophones => _unresolvedMics;

        public List<InputDevice> Controllers => _controllers;
        private bool _inputsEnabled;


        private readonly List<SerializedInputDevice> _unresolvedControllers = new();
        private readonly List<InputDevice> _controllers = new();
        private readonly HashSet<InputDevice> _sessionControllers = new();

        // The entry each controller was matched by. One with a serial number is saved as it is while the
        // controller's own is not known.
        private readonly Dictionary<InputDevice, SerializedInputDevice> _takenEntries = new();
        private readonly Dictionary<InputDevice, ReusableBindingSet> _selectedGameplayBindings = new();
        private readonly Dictionary<InputDevice, RuntimeBindingSet> _activeGameplayRuntimeBindings = new();
        private readonly Dictionary<InputDevice, RuntimeBindingSet> _activeMenuRuntimeBindings = new();
        private readonly List<RuntimeBindingSet> _bindingsToUpdate = new();
        private readonly Dictionary<(GameMode mode, ControllerFamily controllerFamily), ReusableBindingSet> _preferredBindsByContext = new();
        public IEnumerable<ReusableBindingSet> AllPreferredBindingSets => _preferredBindsByContext.Values;
        public IEnumerable<ReusableBindingSet> BindingSetsInUse {
            get
            {
                var list = _selectedGameplayBindings.Values.ToList();
                foreach (var activeMenuBinding in _activeMenuRuntimeBindings.Values)
                {
                    list.Add(activeMenuBinding.Source);
                }
                return list;
            }
        }

        private readonly RuntimeInputAggregator _gameplayInputAggregator = new();
        private readonly RuntimeInputAggregator _menuInputAggregator = new();

        public bool HasControllerAssigned => _controllers.Count > 0;
        public bool HasMicrophoneAssigned => _microphones.Count > 0;
        public int MicrophoneCount => _microphones.Count + _unresolvedMics.Count;
        public bool HasNoDevices => !HasControllerAssigned && !HasMicrophoneAssigned;

        public event Action<InputDevice> ControllerAdded;
        public event Action<InputDevice> ControllerRemoved;


        public PlayerDeviceInfo() { }

        public PlayerDeviceInfo(YargProfile profile)
        {
            Profile = profile;
        }

#nullable enable
        public PlayerDeviceInfo(YargProfile profile, SerializedPlayerDeviceInfo? serialized) : this(profile)
        {
            if (serialized is null)
            {
                return;
            }

            _vocalBindings = serialized.VocalBindings;

            foreach (var device in serialized.Controllers)
            {
                if (device is null || string.IsNullOrEmpty(device.Layout) || string.IsNullOrEmpty(device.Hash))
                {
                    YargLogger.LogFormatWarning("Encountered invalid device entry in bindings for profile {0}!", profile.Name);
                    continue;
                }

                // Devices will be resolved later
                _unresolvedControllers.Add(device);
            }

            if (serialized.Microphones.Count > 0)
            {
                foreach (var mic in serialized.Microphones)
                {
                    if (mic is not null)
                    {
                        _unresolvedMics.Add(mic);
                    }
                }
            }
            else if (serialized.Microphone is not null)
            {
                // Legacy files (v0-v2) only had a single microphone
                _unresolvedMics.Add(serialized.Microphone);
            }

            List<GameMode> modesToRemove = new();
            foreach (var (mode, modeMappings) in serialized.ModeMappings)
            {
                foreach (var (controllerFamily, bindingSetGuid) in modeMappings.MappingsByControllerFamily)
                {
                    if (bindingSetGuid.Equals(ReusableBindingSetDefaults.GUID_NONE))
                    {
                        _preferredBindsByContext[(mode, controllerFamily)] = null;
                    }
                    else if (BindingsContainer.TryGetBindingSetById(bindingSetGuid, out var modeMapping))
                    {
                        _preferredBindsByContext[(mode, controllerFamily)] = modeMapping;
                    }
                    else
                    {
                        YargLogger.LogWarning($"Referenced nonexistent binding collection GUID {bindingSetGuid}; it will be removed");
                        modesToRemove.Add(mode);
                    }
                }
            }

            foreach (var mode in modesToRemove)
            {
                serialized.ModeMappings.Remove(mode);
            }
        }

        public SerializedPlayerDeviceInfo Serialize()
        {
            var serialized = new SerializedPlayerDeviceInfo();

            foreach (var device in _controllers)
            {
                if (!_sessionControllers.Contains(device) && GetEntryToSave(device) is { } entry)
                {
                    serialized.Controllers.Add(entry);
                }
            }

            foreach (var device in _unresolvedControllers)
            {
                serialized.Controllers.Add(device);
            }

            foreach (var mic in _microphones)
            {
                serialized.Microphones.Add(mic.Serialize());
            }

            foreach (var mic in _unresolvedMics)
            {
                serialized.Microphones.Add(mic);
            }

            foreach (var ((mode, controllerFamily), bindingSet) in _preferredBindsByContext)
            {
                if (bindingSet is null)
                {
                    if (!serialized.ModeMappings.ContainsKey(mode))
                    {
                        serialized.ModeMappings[mode] = new();
                    }

                    serialized.ModeMappings[mode].MappingsByControllerFamily[controllerFamily] = ReusableBindingSetDefaults.GUID_NONE;
                }
                else
                {
                    var serializedBinds = bindingSet.Serialize();
                    if (serializedBinds is null)
                    {
                        continue;
                    }

                    if (!serialized.ModeMappings.ContainsKey(mode))
                    {
                        serialized.ModeMappings[mode] = new();
                    }

                    serialized.ModeMappings[mode].MappingsByControllerFamily[controllerFamily] = bindingSet.Guid;
                }
            }

            if (Profile != null && VocalBindingMigrationState.ActiveOrigin(Profile) is { } origin)
            {
                _vocalBindings ??= VocalBindingMigrationState.Capture(serialized);
                _vocalBindings.SaveActive(origin, serialized);
            }
            serialized.VocalBindings = _vocalBindings;
            return serialized;
        }

        public static PlayerDeviceInfo Deserialize(YargProfile profile, SerializedPlayerDeviceInfo? serialized)
        {
            return new(profile, serialized);
        }
#nullable disable

        public void ResolveDevices()
        {
            foreach (var device in InputSystem.devices)
            {
                if (!PlayerContainer.IsControllerTaken(device))
                    OnControllerAdded(device);
            }

            ResolveMicrophones();
        }

        internal static bool UsesIndependentMicrophones(YargProfile profile) =>
            profile.GameMode is GameMode.Vocals or GameMode.PartyVocals;

        public bool ResolveMicrophones()
        {
            bool resolvedAny = false;
            List<InputDeviceInfo> available = null;
            for (int i = 0; i < _unresolvedMics.Count;)
            {
                var binding = _unresolvedMics[i].Id;
                MicDevice device = null;
                bool unique = binding.EndpointId != null;
                if (unique)
                {
                    var input = new InputDeviceInfo(-1, binding.BaseName, binding.Channel,
                        binding.Channel + 1, binding.EndpointId);
                    var owner = PlayerContainer.GetMicrophoneUser(input, true, out var live);
                    if (live == null && (owner == null || owner.DeviceInfo == this))
                    {
                        device = GlobalAudioHandler.GetInputDevice(binding);
                    }
                }
                else
                {
                    // Adopt one free input per old name/channel binding. Leave explicitly bound endpoints reserved.
                    available ??= GlobalAudioHandler.GetAllInputDevices();
                    foreach (var input in available)
                    {
                        if (!MatchesMicrophoneBinding(binding, input.Id) ||
                            _microphones.Any(mic => mic.MatchesInputDevice(input)) ||
                            (input.Id.EndpointId != null && _unresolvedMics.Any(saved => saved.Id == input.Id)))
                            continue;

                        unique = input.Id.EndpointId != null || available.Count(other => other.Id == input.Id) == 1;
                        var owner = PlayerContainer.GetMicrophoneUser(input, unique, out var live);
                        if (live != null || (owner != null && owner.DeviceInfo != this)) continue;
                        device = GlobalAudioHandler.CreateInputDevice(input);
                        if (device != null) break;
                    }
                }

                if (device == null)
                {
                    i++;
                    continue;
                }
                _unresolvedMics.RemoveAt(i);
                ClaimMicrophone(device, unique);
                resolvedAny = true;
            }

            if (resolvedAny) GetPaneForThisProfile()?.RefreshMicrophones();
            return resolvedAny;
        }

        public bool DisconnectUnavailableMicrophones()
        {
            bool changed = MicrophoneConnectionRecovery.DisconnectUnavailable(_microphones, _unresolvedMics);
            if (changed) GetPaneForThisProfile()?.RefreshMicrophones();
            return changed;
        }

        public bool HasSavedMicrophone(MicId input) =>
            _unresolvedMics.Any(saved => MatchesMicrophoneBinding(saved.Id, input));

        private static bool MatchesMicrophoneBinding(MicId binding, MicId input)
        {
            var comparison = BassWasapiOutput.IsWasapiDevice(input.BaseName)
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return binding.MatchesInput(input, comparison);
        }

        public void ReleaseMicrophones()
        {
            foreach (var mic in _microphones)
            {
                _unresolvedMics.Add(mic.Serialize());
                mic.Dispose();
            }

            _microphones.Clear();
        }

        public void EnableInputs()
        {
            _inputsEnabled = true;

            foreach (var bindings in _activeGameplayRuntimeBindings.Values)
            {
                bindings.EnableInputs();
            }

            foreach (var bindings in _activeMenuRuntimeBindings.Values)
            {
                bindings.EnableInputs();
            }
        }

        public void DisableInputs()
        {
            _inputsEnabled = false;

            foreach (var bindings in _activeGameplayRuntimeBindings.Values)
            {
                bindings.DisableInputs();
            }

            foreach (var bindings in _activeMenuRuntimeBindings.Values)
            {
                bindings.DisableInputs();
            }
        }

        public void SubscribeToGameplayInputs(GameInputProcessed onInputProcessed)
        {
            _gameplayInputAggregator.InputProcessed += onInputProcessed;
        }

        public void UnsubscribeFromGameplayInputs(GameInputProcessed onInputProcessed)
        {
            _gameplayInputAggregator.InputProcessed -= onInputProcessed;
        }

        public void SubscribeToMenuInputs(GameInputProcessed onInputProcessed)
        {
            _menuInputAggregator.InputProcessed += onInputProcessed;
        }

        public void UnsubscribeFromMenuInputs(GameInputProcessed onInputProcessed)
        {
            _menuInputAggregator.InputProcessed -= onInputProcessed;
        }

        public bool AddController(InputDevice controller)
        {
            // Ignore already-added devices
            if (ContainsController(controller))
                return false;

            // Remove corresponding serialized entry
            TakeSerializedEntry(controller);

            // Add device to bindings
            _controllers.Add(controller);
            NotifyControllerAdded(controller);

            return true;
        }

        public bool AddSessionController(InputDevice controller)
        {
            if (!AddController(controller))
                return false;

            _sessionControllers.Add(controller);
            return true;
        }

        public bool RemoveController(InputDevice controller)
        {
            // Remove without serializing
            if (!_controllers.Remove(controller))
                return false;

            _sessionControllers.Remove(controller);
            _takenEntries.Remove(controller);
            _selectedGameplayBindings.Remove(controller);

            NotifyControllerRemoved(controller);
            return true;
        }

        public bool ContainsController(InputDevice controller)
        {
            return _controllers.Contains(controller);
        }

        public List<T> GetDevicesByType<T>()
        {
            var interfaces = new List<T>();
            foreach (var controller in _controllers)
            {
                if (controller is T iface)
                {
                    interfaces.Add(iface);
                }
            }

            return interfaces;
        }

        public void SetGameplayBindingsForController(InputDevice controller, ReusableBindingSet bindingSet)
        {
            _preferredBindsByContext[(Profile.GameMode, LayoutHelper.InputDeviceToControllerFamily(controller))] = bindingSet;
            _selectedGameplayBindings[controller] = bindingSet;
        }

        private void SetActiveGameplayBindingsForController(InputDevice controller, ReusableBindingSet bindingSet)
        {
            if (_activeGameplayRuntimeBindings.Remove(controller, out var oldBindings))
            {
                _gameplayInputAggregator.Remove(oldBindings);
                oldBindings.Dispose();
            }

            if (bindingSet is null)
            {
                return;
            }

            var runtimeBindings = bindingSet.GetRuntimeBindings(Profile, controller);

            _activeGameplayRuntimeBindings[controller] = runtimeBindings;
            _gameplayInputAggregator.Add(runtimeBindings);

            if (_inputsEnabled)
            {
                runtimeBindings.EnableInputs();
            }
        }

        public ReusableBindingSet GetSelectedGameplayBindingsForController(InputDevice controller)
        {
            return _selectedGameplayBindings.GetValueOrDefault(controller, null);
        }

        public void SetActiveMenuBindingsForController(InputDevice controller, ReusableBindingSet bindingSet)
        {
            if (_activeMenuRuntimeBindings.Remove(controller, out var oldRuntimeBindings))
            {
                oldRuntimeBindings.Source.Changed -= OnMenuBindingSetChanged;
                _menuInputAggregator.Remove(oldRuntimeBindings);
                oldRuntimeBindings.Dispose();
            }

            if (bindingSet is null)
            {
                return;
            }

            bindingSet.Changed += OnMenuBindingSetChanged;

            var newRuntimeBindings = bindingSet.GetRuntimeBindings(Profile, controller);

            _activeMenuRuntimeBindings[controller] = newRuntimeBindings;
            _menuInputAggregator.Add(newRuntimeBindings);

            if (_inputsEnabled)
            {
                newRuntimeBindings.EnableInputs();
            }
        }

        public ReusableBindingSet GetActiveMenuBindingsForController(InputDevice controller)
        {
            return _activeMenuRuntimeBindings.GetValueOrDefault(controller, null)?.Source;
        }

        public void ActivateGameplayBindings()
        {
            foreach (var existingRuntimeBindings in _activeGameplayRuntimeBindings.Values)
            {
                _gameplayInputAggregator.Remove(existingRuntimeBindings);
                existingRuntimeBindings.Dispose();
            }

            _activeGameplayRuntimeBindings.Clear();

            foreach (var controller in _controllers)
            {
                if (!_selectedGameplayBindings.TryGetValue(controller, out var bindingSet) || bindingSet is null)
                {
                    continue;
                }

                var runtimeBindings = bindingSet.GetRuntimeBindings(Profile, controller);

                _activeGameplayRuntimeBindings[controller] = runtimeBindings;
                _gameplayInputAggregator.Add(runtimeBindings);

                if (_inputsEnabled)
                {
                    runtimeBindings.EnableInputs();
                }
            }
        }

        private int FindSerializedIndex(InputDevice controller)
        {
            if (DeviceIdentity.IsAwaitingIdentity(controller))
            {
                return -1;
            }

            int index = _unresolvedControllers.FindIndex((dev) => dev.MatchesDevice(controller));
            if (index >= 0)
            {
                return index;
            }

            if (DeviceIdentity.GetUsbSerial(controller) is not null)
            {
                // An entry without a serial number is for any controller of that model, so it is this one's
                // only while no profile remembers this very controller
                if (!PlayerContainer.IsControllerRemembered(controller))
                {
                    index = _unresolvedControllers.FindIndex(
                        (dev) => !dev.HasSerial && dev.MatchesDescription(controller));
                }
            }
            else if (!DeviceIdentity.HasUsbIdentity(controller))
            {
                // Where it can't be found out which USB device the controller is, an entry with a serial
                // number is for any controller of that model as well
                index = _unresolvedControllers.FindIndex(
                    (dev) => dev.HasSerial && dev.MatchesDescription(controller));
            }

            return index;
        }

        private bool TakeSerializedEntry(InputDevice controller)
        {
            int index = FindSerializedIndex(controller);
            if (index < 0)
            {
                return false;
            }

            var entry = _unresolvedControllers[index];
            _unresolvedControllers.RemoveAt(index);

            // The entry it was matched by until now is another controller's
            if (_takenEntries.Remove(controller, out var previous))
            {
                _unresolvedControllers.Add(previous);
            }

            _takenEntries[controller] = entry;
            return true;
        }

        // Null if an unresolved entry stands for the controller
        private SerializedInputDevice GetEntryToSave(InputDevice controller)
        {
            if (_takenEntries.TryGetValue(controller, out var taken))
            {
                return taken.HasSerial && DeviceIdentity.GetUsbSerial(controller) is null
                    ? taken
                    : controller.Serialize();
            }

            // No entry could be taken until it is settled which USB device the controller is, so one of
            // its model may be its own
            if (DeviceIdentity.IsAwaitingIdentity(controller) &&
                _unresolvedControllers.Exists((dev) => dev.MatchesDescription(controller)))
            {
                return null;
            }

            return controller.Serialize();
        }

        private void RestoreSerializedEntry(InputDevice controller)
        {
            // Ensure devices aren't serialized twice
            if (GetEntryToSave(controller) is { } entry &&
                !_unresolvedControllers.Exists((dev) => dev.Layout == entry.Layout && dev.Hash == entry.Hash))
            {
                _unresolvedControllers.Add(entry);
            }

            _takenEntries.Remove(controller);
        }

        public bool MatchesController(InputDevice controller)
        {
            return FindSerializedIndex(controller) >= 0;
        }

        public bool RemembersController(InputDevice controller)
        {
            return _unresolvedControllers.Any(dev => dev.MatchesDevice(controller));
        }

        public (ReusableBindingSet gameplay, ReusableBindingSet menu) GetBindingSetsForGamepad(GamepadBindingMode bindingMode, GameMode gameMode)
        {
            ReusableBindingSet gameplay = null;
            ReusableBindingSet menu = null;

            // We'll still honor an explicit preference if it exists, but our fallback is the provided
            // default rather than just whatever's listed first in the dictionary's list. If the provided
            // default is null, then we do fall back to that as usual
            ReusableBindingSet GetPreferenceOrDefault(GameMode mode, ReusableBindingSet @default)
            {
                if (_preferredBindsByContext.TryGetValue((mode, ControllerFamily.Gamepad), out var preferred))
                    return preferred;
                if (mode == GameMode.PartyVocals &&
                    _preferredBindsByContext.TryGetValue((GameMode.Vocals, ControllerFamily.Gamepad), out preferred))
                    return preferred;
                return @default ?? GetBindingSetForControllerFamily(ControllerFamily.Gamepad, mode is GameMode.Menu);
            }

            switch (bindingMode)
            {
                case GamepadBindingMode.Gamepad:
                    gameplay = GetBindingSetForControllerFamily(ControllerFamily.Gamepad, false);
                    menu = GetBindingSetForControllerFamily(ControllerFamily.Gamepad, true);
                    break;
                case GamepadBindingMode.CrkdGuitar_Mode1:
                    gameplay = GetPreferenceOrDefault(gameMode, gameMode is GameMode.FiveFretGuitar ? ReusableBindingSetDefaults.DefaultCrkdMode1Gameplay : null);
                    menu = GetPreferenceOrDefault(GameMode.Menu, ReusableBindingSetDefaults.DefaultCrkdMode1Menu);
                    break;
                case GamepadBindingMode.CrkdGuitar_Mode1_Fw30:
                    gameplay = GetPreferenceOrDefault(gameMode, gameMode is GameMode.FiveFretGuitar ? ReusableBindingSetDefaults.DefaultCrkdMode1Fw30Gameplay : null);
                    menu = GetPreferenceOrDefault(GameMode.Menu, ReusableBindingSetDefaults.DefaultCrkdMode1Menu);
                    break;
                case GamepadBindingMode.WiitarThing_Guitar or GamepadBindingMode.RB4InstrumentMapper_Guitar:
                    gameplay = GetPreferenceOrDefault(gameMode, gameMode is GameMode.FiveFretGuitar ? ReusableBindingSetDefaults.DefaultGamepadFiveFretGuitarGameplay : null);
                    menu = GetPreferenceOrDefault(GameMode.Menu, ReusableBindingSetDefaults.DefaultGamepadFiveFretGuitarMenu);
                    break;
                case GamepadBindingMode.WiitarThing_Drums:
                    gameplay = GetPreferenceOrDefault(gameMode, gameMode is GameMode.FiveLaneDrums ? ReusableBindingSetDefaults.DefaultGamepadFiveLaneDrumkitGameplay : null);
                    menu = GetPreferenceOrDefault(GameMode.Menu, ReusableBindingSetDefaults.DefaultGamepadFiveLaneDrumkitMenu);
                    break;
                case GamepadBindingMode.RB4InstrumentMapper_GHLGuitar:
                    gameplay = GetPreferenceOrDefault(gameMode, gameMode is GameMode.SixFretGuitar ? ReusableBindingSetDefaults.DefaultGamepadSixFretGuitarGameplay : null);
                    menu = GetPreferenceOrDefault(GameMode.Menu, ReusableBindingSetDefaults.DefaultGamepadSixFretGuitarMenu);
                    break;
                case GamepadBindingMode.RB4InstrumentMapper_Drums:
                    gameplay = GetPreferenceOrDefault(gameMode, gameMode is GameMode.FourLaneDrums ? ReusableBindingSetDefaults.DefaultGamepadFourLaneDrumkitGameplay : null);
                    menu = GetPreferenceOrDefault(GameMode.Menu, ReusableBindingSetDefaults.DefaultGamepadFourLaneDrumkitMenu);
                    break;
            }

            return (gameplay, menu);
        }

        public void OnControllerAdded(InputDevice controller)
        {
            // Ignore already-added devices
            if (ContainsController(controller))
                return;

            // Ignore devices not registered to this profile
            if (!TakeSerializedEntry(controller))
                return;

            _controllers.Add(controller);
            NotifyControllerAdded(controller);
        }

        public void OnControllerRemoved(InputDevice controller)
        {
            // Ignore devices not registered to this profile
            if (!ContainsController(controller))
                return;

            _controllers.Remove(controller);

            if (!_sessionControllers.Remove(controller))
            {
                RestoreSerializedEntry(controller);
            }

            _takenEntries.Remove(controller);

            NotifyControllerRemoved(controller);
        }

        /// <summary>
        /// Call when it is settled which USB device a controller is. If the profile has had the controller
        /// since before then, this leaves it as it would be had that been known from the start.
        /// </summary>
        public void OnControllerIdentified(InputDevice controller)
        {
            if (!ContainsController(controller))
            {
                return;
            }

            if (_takenEntries.TryGetValue(controller, out var taken))
            {
                // Nothing new is known about it, or what is known agrees with its entry
                if (!DeviceIdentity.HasUsbIdentity(controller) || taken.MatchesDevice(controller))
                {
                    return;
                }

                if (taken.HasSerial)
                {
                    // The entry it was matched by turns out to be another controller's
                    _takenEntries.Remove(controller);
                    _unresolvedControllers.Add(taken);
                    _sessionControllers.Add(controller);
                }
            }

            // An entry that could not be matched before is still here
            if (TakeSerializedEntry(controller))
            {
                _sessionControllers.Remove(controller);
            }
        }

        public void RefreshGameMode()
        {
            foreach (var controller in _controllers)
            {
                var newGameplayBindings = GetBindingSetForController(controller, menu: false);

                if (newGameplayBindings is null)
                {
                    _selectedGameplayBindings.Remove(controller);
                }
                else
                {
                    _selectedGameplayBindings[controller] = newGameplayBindings;
                }
            }
        }

        public void OnBindingSetDeleted(ReusableBindingSet deleted)
        {
            _vocalBindings?.RemoveBinding(deleted.Guid);
            var key = (deleted.Mode, deleted.ControllerFamily);
            if (_preferredBindsByContext.TryGetValue(key, out var existingPreference) && existingPreference == deleted)
            {
                _preferredBindsByContext.Remove(key);
            }

            // If we deleted a binding set that was being used by an actively-connected player, then
            // we might have some extra work to do, especially if this was a menu binding set since
            // those are always wired up
            if (PlayerContainer.IsProfileTaken(Profile))
            {
                if (deleted.Mode is GameMode.Menu)
                {
                    foreach (var controller in Controllers)
                    {
                        if (_activeMenuRuntimeBindings.ContainsKey(controller) && _activeMenuRuntimeBindings[controller].Source == deleted)
                        {
                            var layout = LayoutHelper.LayoutStringToControllerFamily(controller.layout);
                            var newMenuBindings = BindingsContainer.GetBindingSetsForControllerInMode(layout, GameMode.Menu).FirstOrDefault();

                            if (newMenuBindings is not null)
                            {
                                SetActiveMenuBindingsForController(controller, newMenuBindings);
                            }
                        }
                    }
                }
                else if (deleted.Mode == Profile.GameMode ||
                    (Profile.GameMode == GameMode.PartyVocals && deleted.Mode == GameMode.Vocals))
                {
                    foreach (var controller in Controllers)
                    {
                        if (_selectedGameplayBindings.ContainsKey(controller) && _selectedGameplayBindings[controller] == deleted)
                        {
                            var layout = LayoutHelper.LayoutStringToControllerFamily(controller.layout);
                            var newGameplayBindings = BindingsContainer.GetBindingSetsForControllerInMode(layout, Profile.GameMode).FirstOrDefault();

                            if (newGameplayBindings is not null)
                            {
                                _selectedGameplayBindings[controller] = newGameplayBindings;
                            }
                        }
                    }
                }
            }
        }

        private void NotifyControllerAdded(InputDevice controller)
        {
            if (!_selectedGameplayBindings.ContainsKey(controller))
            {
                var selectedGameplayBindings = GetBindingSetForController(controller, menu: false);
                if (selectedGameplayBindings is not null)
                {
                    _selectedGameplayBindings[controller] = selectedGameplayBindings;
                }
            }

            SetActiveMenuBindingsForController(controller, GetBindingSetForController(controller, menu: true));

            var gameManager = UnityEngine.Object.FindAnyObjectByType<GameManager>();
            if (gameManager is not null)
            {
                SetActiveGameplayBindingsForController(controller, GetBindingSetForController(controller, menu: false));
            }

            ControllerAdded?.Invoke(controller);

            GetPaneForThisProfile()?.RefreshControllers();
        }

        private void NotifyControllerRemoved(InputDevice controller)
        {
            if (_activeGameplayRuntimeBindings.Remove(controller, out var gameplayBindings))
            {
                _gameplayInputAggregator.Remove(gameplayBindings);
                gameplayBindings.Dispose();
            }

            if (_activeMenuRuntimeBindings.Remove(controller, out var menuBindings))
            {
                menuBindings.Source.Changed -= OnMenuBindingSetChanged;
                _menuInputAggregator.Remove(menuBindings);
                menuBindings.Dispose();
            }

            ControllerRemoved?.Invoke(controller);

            GetPaneForThisProfile()?.RefreshControllers();
        }

        private ProfileCenterPane GetPaneForThisProfile()
        {
            var pane = UnityEngine.Object.FindAnyObjectByType<ProfileCenterPane>();
            if (pane is null || pane.Profile != Profile)
            {
                return null;
            }

            return pane;
        }

        public void ActivateMenuBindings()
        {
            foreach (var controller in _controllers)
            {
                if (_activeMenuRuntimeBindings.ContainsKey(controller))
                {
                    continue;
                }

                var menuBindings = GetBindingSetForController(controller, menu: true);
                SetActiveMenuBindingsForController(controller, menuBindings);
            }
        }

        public void SetMenuBindingsForController(InputDevice controller, ReusableBindingSet bindingSet)
        {
            var family = LayoutHelper.LayoutStringToControllerFamily(controller.layout);
            _preferredBindsByContext[(GameMode.Menu, family)] = bindingSet;
            SetActiveMenuBindingsForController(controller, bindingSet);
        }

        public void SuppressDummyControllerMenuInputs(InputDevice controller)
        {
            _menuInputAggregator.SuppressController(controller);
        }

        public void UnsuppressDummyControllerMenuInputs()
        {
            _menuInputAggregator.UnsuppressController();
        }

        public bool HasGameplayBindingsForMode(GameMode mode)
        {
            foreach (var controller in _controllers)
            {
                if (GetBindingSetForController(controller, mode) is not null)
                {
                    return true;
                }
            }

            return false;
        }

        private ReusableBindingSet GetBindingSetForController(InputDevice controller, bool menu)
        {
            return GetBindingSetForController(controller, menu ? GameMode.Menu : Profile.GameMode);
        }

        private ReusableBindingSet GetBindingSetForController(InputDevice controller, GameMode mode)
        {
            var family = LayoutHelper.InputDeviceToControllerFamily(controller);

            if (_preferredBindsByContext.TryGetValue((mode, family), out var preferredBindingSet))
            {
                return preferredBindingSet;
            }

            // Migrated Free Harmonies profiles retain their existing vocal controller preference.
            if (mode == GameMode.PartyVocals &&
                _preferredBindsByContext.TryGetValue((GameMode.Vocals, family), out preferredBindingSet))
            {
                return preferredBindingSet;
            }

            var defaults = BindingsContainer.GetBindingSetsForControllerInMode(family, mode);
            if (defaults.Count > 0)
            {
                // Special cases to catch certain controller types - move to a helper if this gets too long
                switch ((family, mode))
                {
                    case (ControllerFamily.Gamepad, GameMode.Menu):
                        if (controller is SwitchProControllerHID)
                        {
                            return ReusableBindingSetDefaults.DefaultSwitchGamepadMenu;
                        }
                        break;
                    case (ControllerFamily.Gamepad, GameMode.Vocals or GameMode.PartyVocals):
                        if (controller is SwitchProControllerHID)
                        {
                            return ReusableBindingSetDefaults.DefaultSwitchGamepadVocalGameplay;
                        }
                        break;
                    case (ControllerFamily.FiveFretGuitar, GameMode.FiveFretGuitar):
                        if (controller.name.Contains("Riffmaster"))
                        {
                            return ReusableBindingSetDefaults.DefaultRiffmasterGuitar;
                        }
                        break;
                    case (ControllerFamily.MidiDevice, GameMode.EliteDrums):
                        if (controller.name.Contains("Alesis Nitro") || controller.name.Contains("Alesis Surge"))
                        {
                            return ReusableBindingSetDefaults.AlesisNitroDrumkit;
                        }
                        break;
                }

                return defaults.First();
            }

            return null;
        }

        private ReusableBindingSet GetBindingSetForControllerFamily(ControllerFamily family, bool menu)
        {
            var mode = menu ? GameMode.Menu : Profile.GameMode;

            if (_preferredBindsByContext.TryGetValue((mode, family), out var preferredBindingSet))
            {
                return preferredBindingSet;
            }

            // Migrated Free Harmonies profiles retain their existing vocal controller preference.
            if (mode == GameMode.PartyVocals &&
                _preferredBindsByContext.TryGetValue((GameMode.Vocals, family), out preferredBindingSet))
            {
                return preferredBindingSet;
            }

            var defaults = BindingsContainer.GetBindingSetsForControllerInMode(family, mode);
            if (defaults.Count > 0)
            {
                return defaults.First();
            }

            return null;
        }

        public void UpdateBindingsForFrame(double updateTime)
        {
            _bindingsToUpdate.Clear();
            _bindingsToUpdate.AddRange(_activeGameplayRuntimeBindings.Values);
            _bindingsToUpdate.AddRange(_activeMenuRuntimeBindings.Values);

            foreach (var bindings in _bindingsToUpdate)
            {
                bindings.UpdateBindingsForFrame(updateTime);
            }

            _bindingsToUpdate.Clear();

            _gameplayInputAggregator.UpdateForFrame(updateTime);
            _menuInputAggregator.UpdateForFrame(updateTime);
        }

        public void AddMicrophone(MicDevice microphone, bool unique = false)
        {
            if (_microphones.Contains(microphone)) return;

            var id = microphone.Id;
            int saved = _unresolvedMics.FindIndex(m => m.Id == id);
            if (saved < 0) saved = _unresolvedMics.FindIndex(m => MatchesMicrophoneBinding(m.Id, id));
            if (saved >= 0) _unresolvedMics.RemoveAt(saved);
            ClaimMicrophone(microphone, unique);
        }

        private void ClaimMicrophone(MicDevice microphone, bool unique)
        {
            _microphones.Add(microphone);
            // Without a persistent ID, another copy of the same saved binding can be a different mic.
            if (!unique && microphone.Id.EndpointId == null) return;
            if (microphone.Id.EndpointId != null)
                _unresolvedMics.RemoveAll(m => m.Id == microphone.Id);
            foreach (var player in PlayerContainer.Players)
            {
                if (!player.IsReplay && player.DeviceInfo != this)
                    player.DeviceInfo._unresolvedMics.RemoveAll(m => m.Id == microphone.Id);
            }
        }

        public bool TransferMicrophoneTo(MicDevice microphone, PlayerDeviceInfo recipient, bool unique = false)
        {
            if (!_microphones.Remove(microphone)) return false;

            recipient.AddMicrophone(microphone, unique);
            GetPaneForThisProfile()?.RefreshMicrophones();
            return true;
        }

        public void OnMicrophoneAdded(MicId id)
        {
            if (!_unresolvedMics.Any(m => MatchesMicrophoneBinding(m.Id, id)))
            {
                return;
            }

            ResolveMicrophones();
        }

        public void OnMicrophoneRemoved(MicId id)
        {
            var mic = _microphones.Find(m => m.Id == id);
            if (mic is null)
            {
                return;
            }

            _microphones.Remove(mic);
            _unresolvedMics.Add(mic.Serialize());
            mic.Dispose();

            GetPaneForThisProfile()?.RefreshMicrophones();
        }

        public bool ContainsMicrophone(MicId id) =>
            _microphones.Any(m => m.Id == id) ||
            _unresolvedMics.Any(m => m.Id == id);

        public bool RemoveMicrophone(MicId id)
        {
            bool removed = _unresolvedMics.RemoveAll(m => m.Id == id) > 0;

            int index = _microphones.FindIndex(m => m.Id == id);
            if (index >= 0)
            {
                _microphones[index].Dispose();
                _microphones.RemoveAt(index);
                removed = true;
            }

            return removed;
        }

        public void RemoveMicrophone(MicDevice microphone)
        {
            if (_microphones.Remove(microphone)) microphone.Dispose();
        }

        public void RemoveMicrophone(SerializedMic microphone) => _unresolvedMics.Remove(microphone);

        public void RemoveAllMicrophones()
        {
            foreach (var mic in _microphones)
            {
                mic.Dispose();
            }

            _microphones.Clear();
            _unresolvedMics.Clear();
        }

        public void Dispose()
        {
            ControllerAdded = null;
            ControllerRemoved = null;

            foreach (var runtimeGameplayBindings in _activeGameplayRuntimeBindings.Values)
            {
                _gameplayInputAggregator.Remove(runtimeGameplayBindings);
                runtimeGameplayBindings.Dispose();
            }
            _activeGameplayRuntimeBindings.Clear();

            foreach (var runtimeMenuBindings in _activeMenuRuntimeBindings.Values)
            {
                runtimeMenuBindings.Source.Changed -= OnMenuBindingSetChanged;
                _menuInputAggregator.Remove(runtimeMenuBindings);
                runtimeMenuBindings.Dispose();
            }
            _activeMenuRuntimeBindings.Clear();

            ReleaseControllers();
            ReleaseMicrophones();
        }

        private void ReleaseControllers()
        {
            foreach (var controller in _controllers)
            {
                if (_sessionControllers.Contains(controller))
                {
                    _selectedGameplayBindings.Remove(controller);
                }
                else
                {
                    RestoreSerializedEntry(controller);
                }
            }

            _controllers.Clear();
            _sessionControllers.Clear();
            _takenEntries.Clear();
        }

#nullable enable
        private void OnMenuBindingSetChanged(ReusableBindingSet bindingSet)
        {
            foreach (var (controller, runtimeBindings) in _activeMenuRuntimeBindings.ToList())
            {
                if (runtimeBindings.Source != bindingSet)
                {
                    continue;
                }

                SetActiveMenuBindingsForController(controller, bindingSet);
            }
        }
#nullable disable
    }
}
