using System;
using System.Collections.Generic;
using Cysharp.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using YARG.Core.Input;
using YARG.Input.Bindings;
using YARG.Core.Logging;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Settings;

namespace YARG.Input
{
    using Enumerate = InputControlExtensions.Enumerate;

    public delegate void MenuInputEvent(YargPlayer player, ref GameInput input);

    public static class InputManager
    {
        public const Enumerate DEFAULT_CONTROL_ENUMERATION_FLAGS =
            Enumerate.IgnoreControlsInCurrentState | // Only controls that have changed
            Enumerate.IncludeNoisyControls |         // Constantly-changing controls like accelerometers
            Enumerate.IncludeSyntheticControls;      // Non-physical controls like stick up/down/left/right

        public static event Action<InputDevice> DeviceAdded;
        public static event Action<InputDevice> DeviceRemoved;

        public static event MenuInputEvent MenuInput;

        private static readonly List<Func<InputDevice, bool>> _unclaimedDeviceHandlers = new();

        private static double _latestInputTime;
        private static double _nextMicrophoneRefresh;

        /// <summary>
        /// The time to be used for gameplay input updates.
        /// </summary>
        /// <remarks>
        /// This time is the later time between the time marked in <see cref="InputSystem.onBeforeUpdate"/>
        /// and the time of the most recent input event, such that any input events that happen after an
        /// update starts are factored into input updates.
        /// </remarks>
        public static double InputUpdateTime { get; private set; }

        /// <summary>
        /// The instantaneous current time of the input system.
        /// </summary>
        public static double CurrentInputTime => InputState.currentTime;

        internal static bool IsEditorUpdate => InputState.currentUpdateType == InputUpdateType.Editor;

        internal static double ClampInputTime(double time) => Math.Min(time, CurrentInputTime);

        private static HashSet<InputDevice> _seenDevices = new();
        private static HashSet<InputDevice> _disabledDevices = new();

        private static HashSet<InputDevice> _registeredDevices = new();

        private static DefaultKeyboardMenuBindings _defaultKeyboardMenuBindings;

        // We do this song and dance of tracking focus changes manually rather than setting
        // InputSettings.backgroundBehavior to IgnoreFocus, so that input is still (largely) disabled when unfocused
        // but devices are not removed only to be re-added when coming back into focus
        private static bool _gameFocused;
        private static bool _focusChanged;
        private static HashSet<InputDevice> _backgroundDisabledDevices = new();
        private static readonly List<YargPlayer> _playersToUpdate = new();

        public static bool SuppressDeviceToasts { get; set; } = false;

        public static void Initialize()
        {
            InputSystem.pollingFrequency = SettingsManager.Settings.InputPollingFrequency.Value;

            InputSystem.onEvent += OnEvent;

            InputSystem.onBeforeUpdate += OnBeforeUpdate;
            InputSystem.onAfterUpdate += OnAfterUpdate;

            _gameFocused = Application.isFocused;
            Application.focusChanged += OnFocusChange;
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
            // On Linux, attempt to get device Serial before initializing
            LinuxDeviceIdentifier.Start();
#elif UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            WindowsDeviceIdentifier.Start();
#endif
            InputSystem.onDeviceChange += OnDeviceChange;

            _defaultKeyboardMenuBindings = new DefaultKeyboardMenuBindings();

            // Notify of all current devices
            ToastManager.ToastInformation("Devices found: " + (Microphone.devices.Length + InputSystem.devices.Count));
            foreach (var device in InputSystem.devices)
            {
                if (!device.enabled)
                {
                    _disabledDevices.Add(device);
                    continue;
                }

                DeviceAdded?.Invoke(device);
            }

            // Register formatter for device descriptions, we want them to output as JSON in logs
            Utf16ValueStringBuilder.RegisterTryFormat(
                (InputDeviceDescription value, Span<char> destination, out int charsWritten, ReadOnlySpan<char> format) =>
                {
                    string json = value.ToJson();
                    charsWritten = json.Length;
                    return json.AsSpan().TryCopyTo(destination);
                }
            );
        }

        public static void Destroy()
        {
            _defaultKeyboardMenuBindings?.Dispose();
            _defaultKeyboardMenuBindings = null;

            InputSystem.onEvent -= OnEvent;

            InputSystem.onBeforeUpdate -= OnBeforeUpdate;
            InputSystem.onAfterUpdate -= OnAfterUpdate;

            InputSystem.onDeviceChange -= OnDeviceChange;
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
            LinuxDeviceIdentifier.Stop();
#elif UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            WindowsDeviceIdentifier.Stop();
#endif
        }

        /// <summary>
        /// Adds a handler for button presses on devices no player owns, replacing automatic profile connection while
        /// any handler is registered. The most recently added handler is active.
        /// </summary>
        public static void AddUnclaimedDeviceHandler(Func<InputDevice, bool> handler)
        {
            _unclaimedDeviceHandlers.Remove(handler);
            _unclaimedDeviceHandlers.Add(handler);
        }

        /// <summary>
        /// Removes a handler added with <see cref="AddUnclaimedDeviceHandler"/>. Does nothing if it isn't registered.
        /// </summary>
        public static void RemoveUnclaimedDeviceHandler(Func<InputDevice, bool> handler)
        {
            _unclaimedDeviceHandlers.Remove(handler);
        }

        public static void RegisterMenuInput(YargPlayer player)
        {
            player.MenuInput += OnMenuInput;
        }

        public static void UnregisterMenuInput(YargPlayer player)
        {
            player.MenuInput -= OnMenuInput;
        }

        internal static void RegisterDevices(IEnumerable<InputDevice> devices)
        {
            foreach (var device in devices)
            {
                if (!_registeredDevices.Add(device))
                {
                    YargLogger.LogFormatError("Player already registered with device: {0}", device);
                }
            }
        }

        internal static void UnregisterDevices(IEnumerable<InputDevice> devices)
        {
            foreach (var device in devices)
            {
                if (!_registeredDevices.Remove(device))
                {
                    YargLogger.LogFormatError("Player not registered with device: {0}", device);
                }
            }
        }

        internal static void RegisterDevice(InputDevice device)
        {
            _registeredDevices.Add(device);
        }

        internal static void UnregisterDevice(InputDevice device)
        {
            _registeredDevices.Remove(device);
        }

        public static void OnMenuAction(MenuAction action, bool pressed)
        {
            var input = new GameInput(CurrentInputTime, (int)action, pressed);
            MenuInput?.Invoke(null, ref input);
        }

        private static void OnMenuInput(YargPlayer player, ref GameInput input)
        {
            MenuInput?.Invoke(player, ref input);
        }

        private static void OnBeforeUpdate()
        {
            if (IsEditorUpdate)
            {
                return;
            }

            CaptureInputUpdateTime();
        }

        private static void OnAfterUpdate()
        {
            if (IsEditorUpdate)
            {
                return;
            }

            CaptureInputUpdateTime();

            if (InputUpdateTime < _latestInputTime)
            {
                YargLogger.LogFormatError(
                    "The last input event for this update is in the future! After-update time: {0}, last input time: {1}",
                    InputUpdateTime, _latestInputTime
                );
            }

            double now = Time.realtimeSinceStartupAsDouble;
            if (now >= _nextMicrophoneRefresh)
            {
                _nextMicrophoneRefresh = now + 1;
                if (BindingsContainer.RefreshMicrophones() && StatsManager.Instance != null)
                    StatsManager.Instance.UpdateActivePlayers();
            }

            // Update bindings using the input update time
            _playersToUpdate.Clear();
            _playersToUpdate.AddRange(PlayerContainer.Players);
            foreach (var player in _playersToUpdate)
            {
                player.DeviceInfo?.UpdateBindingsForFrame(InputUpdateTime);
            }
            _playersToUpdate.Clear();

#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
            LinuxDeviceIdentifier.Update();
#elif UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            WindowsDeviceIdentifier.Update();
#endif

            // Remove any devices that happened to be actually disabled
            // right as the game focus changed
            if (_focusChanged && _gameFocused)
            {
                foreach (var device in _backgroundDisabledDevices)
                {
                    YargLogger.LogFormatDebug("Device disabled: {0}", device.displayName);
                    DeviceRemoved?.Invoke(device);
                }
            }

            _focusChanged = false;
        }

        private static void CaptureInputUpdateTime()
        {
            InputUpdateTime = CurrentInputTime;
        }

        // For input time handling/debugging
        private static void OnEvent(InputEventPtr eventPtr, InputDevice device)
        {
            if (IsEditorUpdate)
            {
                return;
            }

            double currentTime = CurrentInputTime;

            // Only check state events
            if (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>())
            {
                return;
            }

            // Rare edge-case, but the input system very much allows this
            if (eventPtr.time > currentTime)
            {
                YargLogger.LogFormatError(
                    "An input event is in the future!\nCurrent time: {0}, event time: {1}, device: {2}",
                    currentTime, eventPtr.time, device);
            }

            // Keep track of the latest input event
            double inputTime = ClampInputTime(eventPtr.time);
            if (inputTime > _latestInputTime)
            {
                _latestInputTime = inputTime;
            }

            // TODO: It would be nice to suppress the following for keyboard/mouse when there is no
            //  profile bound to the keyboard or mouse. Just seems like a waste of cycles to check
            //  on every input event.

            // For now, ignore keyboard, mouse, and pen entirely
            if (device is Keyboard or Mouse or Pen)
            {
                return;
            }

            if (!_registeredDevices.Contains(device))
            {
                // Don't ask me why, but we get events with no controls changed, so we have to check that there
                // was a change in addition to checking if it was a noisy control that did change
                bool controlChanged = false;
                bool buttonPressed = false;

                foreach (var control in eventPtr.EnumerateChangedControls())
                {
                    if (control.noisy || control is not ButtonControl button)
                    {
                        continue;
                    }
                    controlChanged = true;

                    if (button.IsValueConsideredPressed(button.ReadValueFromEvent(eventPtr)))
                    {
                        buttonPressed = true;
                        break;
                    }
                }

                if (controlChanged)
                {
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
                    // Which profile remembers the controller depends on which USB device it is, which this press
                    // may tell. If it does, a player that remembers the controller takes it right away.
                    if (buttonPressed &&
                        (!LinuxDeviceIdentifier.OnUnclaimedPress(device, eventPtr) || _registeredDevices.Contains(device)))
                    {
                        return;
                    }
#elif UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
                    // The controller's USB device is looked for again if it wasn't found. If it is now, a player
                    // that remembers the controller takes it right away.
                    if (buttonPressed &&
                        (!WindowsDeviceIdentifier.OnUnclaimedPress(device) || _registeredDevices.Contains(device)))
                    {
                        return;
                    }
#endif

                    bool hasUnclaimedDeviceHandler = _unclaimedDeviceHandlers.Count > 0;
                    if (!hasUnclaimedDeviceHandler)
                    {
                        eventPtr.handled = PlayerContainer.TryConnectProfile(device);
                    }
                    else if (buttonPressed)
                    {
                        var activeHandler = _unclaimedDeviceHandlers[_unclaimedDeviceHandlers.Count - 1];
                        eventPtr.handled = activeHandler(device);
                    }
                }
            }

// Leaving these for posterity
#if false
            // This check is handled by the engine
            // It can still happen on occasion despite the fixes we've made to prevent it
            if (eventPtr.time < InputUpdateTime)
                YargLogger.LogFormatError("An input event caused time to go backwards!\nInput update time: {0}, event time: {1}, current time: {2}, device: {3}",
                    InputUpdateTime, eventPtr.time, currentTime, device);

            // This check happens much too often for it to be of any use
            if (eventPtr.time < _afterUpdateTime)
                YargLogger.LogFormatWarning("An input event was missed in the previous update!\nPrevious update time: {0}, event time: {1}, current time: {2}, device: {3}",
                    _afterUpdateTime, eventPtr.time, currentTime, device);

            // The engine also has this check
            // I've only seen this happen when:
            // - starting the game
            // - re-focusing the window
            // - transitioning to the score screen
            if (_previousEventTimes.TryGetValue(device, out double previousTime))
            {
                if (eventPtr.time < previousTime)
                    YargLogger.LogFormatWarning("An input event is out of order!\nPrevious event time: {0}, incoming event time: {1}, current time: {2}, device: {3}",
                        previousTime, eventPtr.time, currentTime, device);
            }
            _previousEventTimes[device] = eventPtr.time;
#endif
        }

        private static void OnFocusChange(bool focused)
        {
            _gameFocused = focused;
            _focusChanged = true;
        }

        private static void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (SuppressDeviceToasts)
            {
                return;
            }

            switch (change)
            {
                case InputDeviceChange.Added:
                {
                    if (SettingsManager.Settings.InputDeviceLogging.Value)
                    {
                        YargLogger.LogFormatInfo("Device added: {0}\nDescription:\n{1}\n", device.displayName, device.description);
                    }

                    // Don't toast if the device disabled itself
                    if (device.enabled)
                    {
                        ToastManager.ToastMessage($"Device added: {DeviceIdentity.GetName(device)}");
                        DeviceAdded?.Invoke(device);
                    }
                    else
                    {
                        _disabledDevices.Add(device);
                    }

                    _seenDevices.Add(device);
                    break;
                }
                case InputDeviceChange.Removed:
                {
                    YargLogger.LogFormatDebug("Device removed: {0}", device.displayName);

                    // Don't toast for disabled devices
                    if (!_disabledDevices.Remove(device))
                    {
                        ToastManager.ToastMessage($"Device removed: {DeviceIdentity.GetName(device)}");
                        DeviceRemoved?.Invoke(device);
                    }

                    _seenDevices.Remove(device);
                    break;
                }
                // case InputDeviceChange.Reconnected: // Fired alongside Added, not needed
                case InputDeviceChange.Enabled:
                {
                    // Devices are enabled when gaining window focus,
                    // but we don't want to add devices when this happens
                    if (_focusChanged || Application.isFocused != _gameFocused)
                    {
                        _focusChanged = true;
                        // Keep track of which devices were re-enabled, so any devices that actually get
                        // disabled can be removed after coming back into focus in OnAfterUpdate
                        _backgroundDisabledDevices.Remove(device);
                        return;
                    }

                    YargLogger.LogFormatDebug("Device enabled: {0}", device.displayName);
                    if (_disabledDevices.Remove(device))
                    {
                        // Toast as a newly-added device, for simplicity to the user
                        ToastManager.ToastMessage($"Device added: {DeviceIdentity.GetName(device)}");
                        DeviceAdded?.Invoke(device);
                    }

                    _seenDevices.Add(device);
                    break;
                }
                // case InputDeviceChange.Disconnected: // Fired alongside Removed, not needed
                case InputDeviceChange.Disabled:
                {
                    // Devices are disabled when losing window focus,
                    // but we don't want to remove devices when this happens
                    if (_focusChanged || Application.isFocused != _gameFocused)
                    {
                        _focusChanged = true;
                        // Keep track of disabled devices so any devices that actually get
                        // disabled can be removed after coming back into focus in OnAfterUpdate
                        _backgroundDisabledDevices.Add(device);
                        return;
                    }

                    YargLogger.LogFormatDebug("Device disabled: {0}", device.displayName);

                    // Only toast if the device was disabled *after* its addition
                    if (!_disabledDevices.Contains(device) && _seenDevices.Contains(device))
                    {
                        // Toast as a removed device, for simplicity to the user
                        ToastManager.ToastMessage($"Device removed: {DeviceIdentity.GetName(device)}");
                        DeviceRemoved?.Invoke(device);
                    }

                    _seenDevices.Add(device);
                    _disabledDevices.Add(device);
                    break;
                }
            }
        }
    }
}
