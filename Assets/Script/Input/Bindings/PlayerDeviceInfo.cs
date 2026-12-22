using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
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
        private readonly HashSet<SerializedMic> _openingMics = new();
        private int _releaseCount;

        public static event Action<PlayerDeviceInfo> MicrophonesAttached;
        public static event Action AssignedDevicesChanged;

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
        private readonly List<SerializedInputDevice> _droppedControllers = new();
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

            if (!serialized.InputCalibrationMigrated && profile.InputCalibrationMilliseconds != 0)
            {
                MigrateInputCalibration(profile.InputCalibrationMilliseconds);
            }
        }

        private void MigrateInputCalibration(long calibration)
        {
            foreach (var context in _preferredBindsByContext.Keys.ToArray())
            {
                var original = _preferredBindsByContext[context];
                if (context.mode != GameMode.Menu && original != null)
                {
                    _preferredBindsByContext[context] = CopyWithCalibration(original, calibration);
                }
            }

            foreach (var controller in _unresolvedControllers)
            {
                var family = LayoutHelper.LayoutStringToControllerFamily(controller.BaseLayout);
                var context = (Profile.GameMode, family);
                if (_preferredBindsByContext.ContainsKey(context))
                    continue;

                InputDevice connected = null;
                foreach (var device in InputSystem.devices)
                {
                    if (controller.MatchesDevice(device))
                    {
                        connected = device;
                        break;
                    }
                }

                var original = connected != null
                    ? GetBindingSetForController(connected, Profile.GameMode)
                    : BindingsContainer.GetBindingSetsForControllerInMode(family, Profile.GameMode).FirstOrDefault();
                if (original != null)
                    _preferredBindsByContext[context] = CopyWithCalibration(original, calibration);
            }
        }

        private ReusableBindingSet CopyWithCalibration(ReusableBindingSet original, long calibration)
        {
            var copy = new ReusableBindingSet(original)
            {
                Name = BindingsContainer.GetNameWithNumber(
                    $"{original.Name} ({Profile.Name})", original.ControllerFamily, original.Mode),
                Description = original.Description,
                InputCalibrationMilliseconds = calibration
            };
            BindingsContainer.AddBindingSet(copy);
            return copy;
        }

        public SerializedPlayerDeviceInfo Serialize()
        {
            var serialized = new SerializedPlayerDeviceInfo { InputCalibrationMigrated = true };

            foreach (var device in _controllers)
            {
                if (!_sessionControllers.Contains(device))
                {
                    serialized.Controllers.Add(device.Serialize());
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

            ResolveMicrophonesInBackground().Forget();
        }

        internal static bool UsesIndependentMicrophones(YargProfile profile) =>
            profile.GameMode is GameMode.Vocals or GameMode.PartyVocals;

        public bool ResolveMicrophones()
        {
            bool resolvedAny = false;
            List<InputDeviceInfo> available = null;
            foreach (var saved in _unresolvedMics.ToList())
            {
                if (!_unresolvedMics.Contains(saved) || _openingMics.Contains(saved))
                {
                    continue;
                }

                var request = PlanMicOpen(saved, ref available);
                if (request != null)
                {
                    resolvedAny |= AttachOpenedMic(OpenMic(request), releasedWhileOpening: false);
                }
            }

            if (resolvedAny) GetPaneForThisProfile()?.RefreshMicrophones();
            return resolvedAny;
        }

        public async UniTaskVoid ResolveMicrophonesInBackground()
        {
            var requests = PlanBackgroundMicOpens();
            if (requests.Count == 0)
            {
                return;
            }

            int releaseCountAtStart = _releaseCount;
            bool attachedAny = false;
            try
            {
                foreach (var request in requests)
                {
                    var opened = await OpenMicAsync(request);
                    await UniTask.SwitchToMainThread();
                    bool releasedWhileOpening = _releaseCount != releaseCountAtStart;
                    attachedAny |= AttachOpenedMic(opened, releasedWhileOpening);
                }
            }
            finally
            {
                foreach (var request in requests)
                {
                    _openingMics.Remove(request.Saved);
                }
            }

            bool releasedDuringResolve = _releaseCount != releaseCountAtStart;
            if (releasedDuringResolve)
            {
                RetryIfReused();
                return;
            }

            if (attachedAny)
            {
                GetPaneForThisProfile()?.RefreshMicrophones();
                MicrophonesAttached?.Invoke(this);
            }
        }

        private List<MicOpenRequest> PlanBackgroundMicOpens()
        {
            var requests = new List<MicOpenRequest>();
            List<InputDeviceInfo> available = null;
            foreach (var saved in _unresolvedMics)
            {
                if (_openingMics.Contains(saved))
                {
                    continue;
                }

                var request = PlanMicOpen(saved, ref available);
                if (request != null)
                {
                    requests.Add(request);
                    _openingMics.Add(saved);
                }
            }

            return requests;
        }

        private MicOpenRequest PlanMicOpen(SerializedMic saved, ref List<InputDeviceInfo> available)
        {
            var binding = saved.Id;
            if (binding.EndpointId != null)
            {
                var input = new InputDeviceInfo(-1, binding.BaseName, binding.Channel, binding.Channel + 1,
                    binding.EndpointId);
                var candidate = new MicOpenCandidate(input, unique: true);
                return IsFreeForThisPlayer(candidate) ? new MicOpenRequest(saved, new[] { candidate }) : null;
            }

            // Adopt one free input per old name/channel binding. Leave explicitly bound endpoints reserved.
            available ??= GlobalAudioHandler.GetAllInputDevices();
            var candidates = new List<MicOpenCandidate>();
            foreach (var input in available)
            {
                bool isReservedEndpoint = input.Id.EndpointId != null &&
                    _unresolvedMics.Any(other => other.Id == input.Id);
                if (!MatchesMicrophoneBinding(binding, input.Id) || HoldsInput(input) || isReservedEndpoint)
                {
                    continue;
                }

                bool unique = input.Id.EndpointId != null || available.Count(other => other.Id == input.Id) == 1;
                var candidate = new MicOpenCandidate(input, unique);
                if (IsFreeForThisPlayer(candidate))
                {
                    candidates.Add(candidate);
                }
            }

            return candidates.Count > 0 ? new MicOpenRequest(saved, candidates) : null;
        }

        private static OpenedMic OpenMic(MicOpenRequest request)
        {
            foreach (var candidate in request.Candidates)
            {
                var device = GlobalAudioHandler.CreateInputDevice(candidate.Input);
                if (device != null)
                {
                    return new OpenedMic(request, candidate, device);
                }
            }

            return new OpenedMic(request, default, null);
        }

        private static async UniTask<OpenedMic> OpenMicAsync(MicOpenRequest request)
        {
            foreach (var candidate in request.Candidates)
            {
                MicDevice device;
                try
                {
                    device = await GlobalAudioHandler.CreateInputDeviceAsync(candidate.Input);
                }
                catch (Exception exception)
                {
                    YargLogger.LogException(exception, $"Failed to open microphone '{candidate.Input.Name}'");
                    continue;
                }

                if (device != null)
                {
                    return new OpenedMic(request, candidate, device);
                }
            }

            return new OpenedMic(request, default, null);
        }

        private void RetryIfReused()
        {
            bool reused = PlayerContainer.Players.Any(player => player.DeviceInfo == this);
            if (reused)
            {
                ResolveMicrophonesInBackground().Forget();
            }
        }

        private bool AttachOpenedMic(OpenedMic opened, bool releasedWhileOpening)
        {
            if (opened.Device == null)
            {
                return false;
            }

            bool stillWanted = !releasedWhileOpening && _unresolvedMics.Contains(opened.Request.Saved);
            if (!stillWanted || HoldsInput(opened.Candidate.Input) || !IsFreeForThisPlayer(opened.Candidate))
            {
                opened.Device.Dispose();
                return false;
            }

            _unresolvedMics.Remove(opened.Request.Saved);
            ClaimMicrophone(opened.Device, opened.Candidate.Unique);
            AssignedDevicesChanged?.Invoke();
            return true;
        }

        private bool HoldsInput(InputDeviceInfo input) => _microphones.Any(mic => mic.MatchesInputDevice(input));

        private bool IsFreeForThisPlayer(MicOpenCandidate candidate)
        {
            var owner = PlayerContainer.GetMicrophoneUser(candidate.Input, candidate.Unique, out var live);
            return live == null && (owner == null || owner.DeviceInfo == this);
        }

        private readonly struct MicOpenCandidate
        {
            public readonly InputDeviceInfo Input;
            public readonly bool Unique;

            public MicOpenCandidate(InputDeviceInfo input, bool unique)
            {
                Input = input;
                Unique = unique;
            }
        }

        private sealed class MicOpenRequest
        {
            public readonly SerializedMic Saved;
            public readonly IReadOnlyList<MicOpenCandidate> Candidates;

            public MicOpenRequest(SerializedMic saved, IReadOnlyList<MicOpenCandidate> candidates)
            {
                Saved = saved;
                Candidates = candidates;
            }
        }

        private readonly struct OpenedMic
        {
            public readonly MicOpenRequest Request;
            public readonly MicOpenCandidate Candidate;
            public readonly MicDevice Device;

            public OpenedMic(MicOpenRequest request, MicOpenCandidate candidate, MicDevice device)
            {
                Request = request;
                Candidate = candidate;
                Device = device;
            }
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

        public void SubscribeToGameplayInputs(CalibratedGameInputProcessed onInputProcessed)
        {
            _gameplayInputAggregator.CalibratedInputProcessed += onInputProcessed;
        }

        public void UnsubscribeFromGameplayInputs(CalibratedGameInputProcessed onInputProcessed)
        {
            _gameplayInputAggregator.CalibratedInputProcessed -= onInputProcessed;
        }

        public double? MaximumGameplayCalibration
        {
            get
            {
                double? maximum = null;
                foreach (var bindings in _activeGameplayRuntimeBindings.Values)
                {
                    double calibration = bindings.Source.InputCalibrationMilliseconds / 1000.0;
                    maximum = maximum.HasValue ? Math.Max(maximum.Value, calibration) : calibration;
                }

                return maximum;
            }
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
            if (IgnoredDevices.IsIgnored(controller))
                return false;

            // Ignore already-added devices
            if (ContainsController(controller))
                return false;

            // Remove corresponding serialized entry
            int index = FindSerializedIndex(controller);
            if (index >= 0)
                _unresolvedControllers.RemoveAt(index);

            ForgetDropped(controller);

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
            ForgetDropped(controller);

            // Remove without serializing
            if (!_controllers.Remove(controller))
                return false;

            _sessionControllers.Remove(controller);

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
            return _unresolvedControllers.FindIndex((dev) => dev.MatchesDevice(controller));
        }

        private int FindDropped(InputDevice controller)
        {
            return _droppedControllers.FindIndex((dev) => dev.MatchesDevice(controller));
        }

        private void ForgetDropped(InputDevice controller)
        {
            _droppedControllers.RemoveAll((dev) => dev.MatchesDevice(controller));
        }

        public void RememberDropped(InputDevice controller)
        {
            if (controller == null)
            {
                return;
            }

            if (ContainsController(controller))
            {
                return;
            }

            if (MatchesController(controller))
            {
                return;
            }

            if (FindDropped(controller) >= 0)
            {
                return;
            }

            _droppedControllers.Add(controller.Serialize());
        }

        public bool MatchesController(InputDevice controller)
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
            {
                return;
            }

            if (IgnoredDevices.IsIgnored(controller))
            {
                return;
            }

            // Ignore devices not registered to this profile
            int serializedIndex = FindSerializedIndex(controller);
            int droppedIndex = FindDropped(controller);

            if (serializedIndex >= 0)
            {
                _unresolvedControllers.RemoveAt(serializedIndex);
            }
            else if (droppedIndex >= 0)
            {
                _droppedControllers.RemoveAt(droppedIndex);
            }
            else
            {
                return;
            }

            _controllers.Add(controller);
            if (serializedIndex < 0)
            {
                _sessionControllers.Add(controller);
            }

            NotifyControllerAdded(controller);
        }

        public void OnControllerRemoved(InputDevice controller)
        {
            // Ignore devices not registered to this profile
            if (!ContainsController(controller))
                return;

            _controllers.Remove(controller);
            if (_sessionControllers.Remove(controller))
            {
                _droppedControllers.Add(controller.Serialize());
            }
            else
            {
                _unresolvedControllers.Add(controller.Serialize());
            }

            NotifyControllerRemoved(controller);
        }

        public void RefreshGameMode()
        {
            foreach (var controller in _selectedGameplayBindings.Keys.Except(_controllers).ToList())
            {
                _selectedGameplayBindings.Remove(controller);
            }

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
            foreach (var (context, preferred) in _preferredBindsByContext.ToList())
            {
                if (preferred == deleted)
                {
                    _preferredBindsByContext.Remove(context);
                }
            }

            foreach (var (controller, selected) in _selectedGameplayBindings.ToList())
            {
                if (selected == deleted)
                {
                    RevertToDefaultGameplayBindings(controller);
                }
            }

            foreach (var (controller, runtimeBindings) in _activeMenuRuntimeBindings.ToList())
            {
                if (runtimeBindings.Source == deleted)
                {
                    SetActiveMenuBindingsForController(controller, GetDefaultBindingSetForController(controller, GameMode.Menu));
                }
            }
        }

        private void RevertToDefaultGameplayBindings(InputDevice controller)
        {
            var defaultBindings = ContainsController(controller)
                ? GetDefaultBindingSetForController(controller, Profile.GameMode)
                : null;

            if (defaultBindings is null)
            {
                _selectedGameplayBindings.Remove(controller);
            }
            else
            {
                _selectedGameplayBindings[controller] = defaultBindings;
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
            AssignedDevicesChanged?.Invoke();

            GetPaneForThisProfile()?.RefreshControllers();
        }

        private void NotifyControllerRemoved(InputDevice controller)
        {
            _selectedGameplayBindings.Remove(controller);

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
            AssignedDevicesChanged?.Invoke();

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

        public bool IsMenuActionPressedOnController(int action)
        {
            foreach (var (device, bindings) in _activeMenuRuntimeBindings)
            {
                if (device is Keyboard)
                {
                    continue;
                }

                foreach (var binding in bindings)
                {
                    if (binding is RuntimeButtonBinding { State: true } button && button.Action == action)
                    {
                        return true;
                    }
                }
            }

            return false;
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

            return GetDefaultBindingSetForController(controller, mode);
        }

        private static ReusableBindingSet GetDefaultBindingSetForController(InputDevice controller, GameMode mode)
        {
            var family = LayoutHelper.InputDeviceToControllerFamily(controller);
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
            AssignedDevicesChanged?.Invoke();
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

            ResolveMicrophonesInBackground().Forget();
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
            AssignedDevicesChanged?.Invoke();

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
                AssignedDevicesChanged?.Invoke();
            }

            return removed;
        }

        public void RemoveMicrophone(MicDevice microphone)
        {
            if (!_microphones.Remove(microphone))
            {
                return;
            }

            microphone.Dispose();
            AssignedDevicesChanged?.Invoke();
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
            _releaseCount++;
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
                    _unresolvedControllers.Add(controller.Serialize());
                }
            }

            _controllers.Clear();
            _sessionControllers.Clear();
            _droppedControllers.Clear();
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
