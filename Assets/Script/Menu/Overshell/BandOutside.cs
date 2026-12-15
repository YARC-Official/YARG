using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Audio.BASS;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Input;
using YARG.Input.Bindings;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Menu.Filters;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.ProfileList;
using YARG.Player;
using YARG.Settings;
using YARG.Settings.Customization;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The single bound surface to everything outside the band: live players and profiles, devices,
    /// microphones, presets, songs, settings, navigation contracts, and the help bar. Every provider
    /// behind it is static, so it is constructed parameterless; create/dispose operations increment a
    /// suppression counter for their duration so the band can ignore its own player-change events.
    /// </summary>
    internal sealed class BandOutside
    {
        private int _ownPlayerChanges;
        private NavigationScheme _songScheme;
        private Func<NavigationContext, bool> _menuInterceptor;
        private readonly Dictionary<GameMode, UnityEngine.Sprite> _modeIcons = new();

        public IReadOnlyList<YargProfile> Profiles => PlayerContainer.Profiles;
        public IReadOnlyList<YargPlayer> Players => PlayerContainer.Players;
        public IReadOnlyList<InputDeviceInfo> ConnectedMicrophones => MicrophoneWatcher.Connected;
        public MachineSettings Machine => new(
            sensitivityDb: SettingsManager.Settings.MicrophoneSensitivity.Value,
            vocalMonitoringLevel: SettingsManager.Settings.VocalMonitoring.Value,
            wrapNavigation: SettingsManager.Settings.WrapAroundNavigation.Value);
        public bool DialogShowing => DialogManager.Instance != null && DialogManager.Instance.IsDialogShowing;
        public bool KeyboardPlayerConnected => PlayerContainer.HasConnectedKeyboardProfile();
        public bool SuppressingOwnPlayerChanges => _ownPlayerChanges > 0;

        public bool IsProfileTaken(YargProfile profile) => PlayerContainer.IsProfileTaken(profile);

        public YargProfile ProfileForDevice(InputDevice device) => PlayerContainer.GetProfileForDevice(device);

        public bool IsControllerTaken(InputDevice device) => PlayerContainer.IsControllerTaken(device);

        public bool IsIgnored(InputDevice device) => IgnoredDevices.IsIgnored(device);

        public InputDevice JoinableDevice(InputDevice rawDevice) => MidiPortHelper.GetJoinableDevice(rawDevice);

        public bool HasBindingsFor(YargPlayer player, GameMode mode)
        {
            var deviceInfo = player.DeviceInfo;
            return deviceInfo != null && deviceInfo.HasGameplayBindingsForMode(mode);
        }

        public IReadOnlyList<MicDevice> HeldMicrophones(YargPlayer player) => player.DeviceInfo.Microphones;

        public IReadOnlyList<SerializedMic> MissingMicrophones(YargPlayer player) =>
            player.DeviceInfo.UnresolvedMicrophones;

        public bool IsMissingMicrophone(YargPlayer player) => player.IsMissingMicrophone;

        public SongFacts SongFactsFor(SongEntry song) => new SongFacts(song);

        public IReadOnlyList<PresetFacts> Presets(PresetKind kind)
        {
            CustomContent container = kind switch
            {
                PresetKind.EnginePreset => CustomContentManager.EnginePresets,
                PresetKind.NoteTheme => CustomContentManager.ThemePresets,
                _ => CustomContentManager.HighwayPresets,
            };
            var defaults = container.DefaultBasePresets.ToList();
            var presets = new List<PresetFacts>(defaults.Count + container.CustomBasePresets.Count);
            foreach (var preset in defaults)
            {
                presets.Add(new PresetFacts(
                    id: preset.Id,
                    name: preset.Name,
                    kind: kind,
                    isBuiltIn: true));
            }

            foreach (var preset in container.CustomBasePresets)
            {
                presets.Add(new PresetFacts(
                    id: preset.Id,
                    name: preset.Name,
                    kind: kind,
                    isBuiltIn: false));
            }

            return presets;
        }

        public Texture2D AvatarTextureFor(YargProfile profile)
        {
            var avatar = profile.Avatar;
            return avatar != null && avatar.IsValid ? avatar.LoadTexture(false) : null;
        }

        public Sprite ModeIconFor(GameMode mode)
        {
            if (_modeIcons.TryGetValue(mode, out var sprite))
            {
                return sprite;
            }

            string resourceName = mode.ToResourceName();
            sprite = resourceName == null
                ? null
                : Addressables.LoadAssetAsync<Sprite>($"InstrumentIcons[{resourceName}]").WaitForCompletion();
            _modeIcons[mode] = sprite;
            return sprite;
        }

        public string Text(string key, params object[] args)
        {
            return args.Length switch
            {
                0 => Localize.Key(key),
                1 => Localize.KeyFormat(
                    key: key,
                    f1: args[0]),
                2 => Localize.KeyFormat(
                    key: key,
                    f1: args[0],
                    f2: args[1]),
                3 => Localize.KeyFormat(
                    key: key,
                    f1: args[0],
                    f2: args[1],
                    f3: args[2]),
                _ => Localize.Key(key),
            };
        }

        public string DisplayMicName(string rawName, MicId micId) => MicrophoneWatcher.GetDisplayName(rawName, micId);

        public MicDevice OpenFreeMic(InputDeviceInfo input) =>
            GlobalAudioHandler.CreateInputDevice(input) as MicDevice;

        public bool IsSoundServerInput(InputDeviceInfo input) => BassMicManager.IsSoundServerInput(input);

        public IReadOnlyList<InputDeviceInfo> FreeMicrophoneInputs()
        {
            var free = new List<InputDeviceInfo>();
            var withoutSoundServer = new List<InputDeviceInfo>();
            foreach (var info in MicrophoneWatcher.Connected)
            {
                PlayerContainer.GetMicrophoneUser(
                    input: info,
                    matchSavedBinding: false,
                    microphone: out var live);
                if (live != null)
                {
                    continue;
                }

                free.Add(info);
                if (!BassMicManager.IsSoundServerInput(info))
                {
                    withoutSoundServer.Add(info);
                }
            }

            return withoutSoundServer.Count > 0 ? withoutSoundServer : free;
        }

        public bool MicAtLimit(YargPlayer player, MicId micId) => MicrophoneClaim.IsAtLimit(
            player: player,
            id: micId);

        public bool TryClaimFreeMic(YargPlayer player, InputDeviceInfo input, bool matchSavedBinding) =>
            MicrophoneClaim.TryClaim(
                player: player,
                device: input,
                matchSavedBinding: matchSavedBinding) == MicrophoneClaimResult.Claimed;

        public bool TransferMic(YargPlayer from, YargPlayer to, MicDevice mic, bool uniqueDevice) =>
            from.DeviceInfo.TransferMicrophoneTo(
                microphone: mic,
                recipient: to.DeviceInfo,
                unique: uniqueDevice);

        public void RemoveMic(YargPlayer player, MicDevice mic) => player.DeviceInfo.RemoveMicrophone(mic);

        public void RemoveSavedMic(YargPlayer player, SerializedMic mic) =>
            player.DeviceInfo.RemoveMicrophone(mic);

        public void SaveProfiles() => PlayerContainer.SaveProfiles();

        public void SaveMicBindings() => BindingsContainer.SaveBindings();

        public int BorderColorIndexFor(Guid profileId) => ProfileBorderColors.GetChoice(profileId);

        public void StepBorderColor(Guid profileId, int direction) =>
            ProfileBorderColors.StepChoice(
                profileId: profileId,
                direction: direction);

        public void IgnoreDevice(InputDevice device) => IgnoredDevices.Ignore(device);

        public YargPlayer CreatePlayer(YargProfile profile, bool resolveDevices)
        {
            YargPlayer player = null;
            SuppressOwnPlayerChanges(() =>
                player = PlayerContainer.CreatePlayerFromProfile(
                    profile: profile,
                    resolveDevices: resolveDevices));
            return player;
        }

        public void AttachJoinDevice(YargPlayer player, InputDevice device)
        {
            if (device == null || PlayerContainer.IsControllerTaken(device))
            {
                return;
            }

            var deviceInfo = player.DeviceInfo;
            player.DisableInputs();
            if (deviceInfo.MatchesController(device))
            {
                deviceInfo.AddController(device);
            }
            else
            {
                deviceInfo.AddSessionController(device);
            }

            deviceInfo.ResolveMicrophones();
            player.EnableInputs();
        }

        public void ResolveMicrophones(YargPlayer player) => player.DeviceInfo?.ResolveMicrophones();

        public void DisposePlayer(YargPlayer player) =>
            SuppressOwnPlayerChanges(() => PlayerContainer.DisposePlayer(player));

        public void NotifyProfileChanged(YargProfile profile) => PlayerContainer.NotifyProfileChanged(profile);

        public void WriteSeatOrder(IReadOnlyList<YargPlayer> playersInSeatOrder) =>
            PlayerContainer.SetPlayerOrder(playersInSeatOrder.ToList());

        public void SetConfirmEnabled(bool enabled)
        {
            if (_songScheme == null)
            {
                return;
            }

            bool greenChanged = _songScheme.SetActionDisabled(
                action: MenuAction.Green,
                disabled: !enabled);
            if (greenChanged && HelpBar.Instance != null)
            {
                HelpBar.Instance.RefreshDisabledActions(_songScheme);
            }
        }

        public void SetHelpBarLift(float pixels)
        {
            if (HelpBar.Instance != null)
            {
                HelpBar.Instance.SetBottomOffsetPixels(pixels);
            }

            OvershellInset.ApplyAll();
        }

        public void ShowToast(string text) => ToastManager.ToastInformation(text);

        public void InstallSongNavigation(Action<StripKey> onKey)
        {
            _songScheme = new NavigationScheme(new()
            {
                new NavigationScheme.Entry(
                    action: MenuAction.Up,
                    localizationKey: "Menu.Common.Up",
                    handler: context => RouteSongKey(
                        context: context,
                        onKey: onKey)),
                new NavigationScheme.Entry(
                    action: MenuAction.Down,
                    localizationKey: "Menu.Common.Down",
                    handler: context => RouteSongKey(
                        context: context,
                        onKey: onKey)),
                new NavigationScheme.Entry(
                    action: MenuAction.Green,
                    localizationKey: "Menu.Common.Confirm",
                    handler: context => RouteSongKey(
                        context: context,
                        onKey: onKey)),
                new NavigationScheme.Entry(
                    action: MenuAction.Red,
                    localizationKey: "Menu.Common.Back",
                    handler: context => RouteSongKey(
                        context: context,
                        onKey: onKey)),
                new NavigationScheme.Entry(
                    action: MenuAction.Left,
                    localizationKey: "Menu.Common.Left",
                    handler: context => RouteSongKey(
                        context: context,
                        onKey: onKey),
                    hide: true),
                new NavigationScheme.Entry(
                    action: MenuAction.Right,
                    localizationKey: "Menu.Common.Right",
                    handler: context => RouteSongKey(
                        context: context,
                        onKey: onKey),
                    hide: true),
            }, allowsMusicPlayer: false)
            {
                AllowsRestrictedPlayers = true,
            };
            PushSongSchemeWhenDialogClosed(_songScheme).Forget();
        }

        private async UniTaskVoid PushSongSchemeWhenDialogClosed(NavigationScheme scheme)
        {
            while (ReferenceEquals(_songScheme, scheme) && DialogShowing)
            {
                await UniTask.Yield();
            }

            if (ReferenceEquals(_songScheme, scheme))
            {
                Navigator.Instance.PushSchemeImmediate(scheme);
            }
        }

        public void InstallMenuKeyInterceptor(Func<StripKey, bool> onKey)
        {
            _menuInterceptor = context =>
            {
                var key = MapKey(context);
                return key.HasValue && onKey(key.Value);
            };
            Navigator.Instance.AddInputInterceptor(_menuInterceptor);
        }

        public void RemoveNavigationContracts()
        {
            var navigator = Navigator.Instance;
            if (navigator == null)
            {
                _songScheme = null;
                _menuInterceptor = null;
                return;
            }

            if (_menuInterceptor != null)
            {
                navigator.RemoveInputInterceptor(_menuInterceptor);
                _menuInterceptor = null;
            }

            if (_songScheme != null)
            {
                navigator.RemoveScheme(_songScheme);
                _songScheme = null;
            }
        }

        public IDisposable PushStartInputBlocker() => Navigator.Instance.PushInputBlocker();

        public bool CanPickInstrument(SongEntry song, YargPlayer player, Instrument instrument,
            bool canGetMicrophone) =>
            PlayerSelectionRules.CanPickInstrument(
                song: song,
                player: player,
                instrument: instrument,
                canGetMicrophone: canGetMicrophone);

        public void CollectSongInstruments(SongEntry currentSong, IReadOnlyList<SongEntry> songs,
            List<Instrument> destination) =>
            PlayerSelectionRules.CollectSongInstruments(
                currentSong: currentSong,
                songs: songs,
                destination: destination);

        public Modifier CollectPossibleModifiers(YargProfile profile, List<Modifier> possible) =>
            PlayerSelectionRules.CollectPossibleModifiers(
                profile: profile,
                possibleModifiers: possible);

        public void CollectPossibleDifficulties(YargProfile profile, IReadOnlyList<SongEntry> songs,
            List<Difficulty> possible) =>
            PlayerSelectionRules.CollectPossibleDifficulties(
                profile: profile,
                songs: songs,
                possibleDifficulties: possible);

        public void PickInstrumentOnProfile(YargProfile profile, Instrument instrument,
            IReadOnlyCollection<Instrument> available) =>
            PlayerSelectionRules.PickInstrument(
                profile: profile,
                instrument: instrument,
                availableInstruments: available);

        public string NoPlayableInstrumentsText(YargPlayer player) =>
            PlayerSelectionRules.GetNoPlayableInstrumentsText(player);

        public bool ExceedsVocalMicLimit(YargPlayer player) =>
            PlayerSelectionRules.ExceedsVocalMicLimit(player);

        public bool CanPlayVocalChart(IReadOnlyList<SongEntry> songs, VocalChartSelection chart) =>
            PlayerSelectionRules.CanPlayVocalChart(
                songs: songs,
                chart: chart);

        public bool TryResolveVocalChart(SongEntry song, VocalChartSelection requested,
            out VocalChartSelection effective) =>
            VocalChartSelector.TryResolve(
                song: song,
                requested: requested,
                effective: out effective);

        public VocalChartSelection VocalChartForPreference(PartyVocalsChartPreference preference) =>
            VocalChartSelector.ForPreference(preference);

        public string InstrumentDisplayName(Instrument instrument, GameMode mode) =>
            InstrumentLabels.GetInstrumentDisplayName(
                instrument: instrument,
                gameMode: mode);

        public string InstrumentLabelWithTier(SongEntry song, Instrument instrument, GameMode mode) =>
            InstrumentLabels.GetInstrumentLabelWithTier(
                song: song,
                instrument: instrument,
                gameMode: mode);

        public string VocalChartLabel(SongEntry song, VocalChartSelection chart, bool available) =>
            InstrumentLabels.GetVocalChartLabel(
                song: song,
                chart: chart,
                available: available);

        public string AdjustmentsSummary(YargProfile profile, IReadOnlyList<Modifier> possible,
            Modifier excusable, out int optionCount) =>
            PlayerSelectionRules.BuildCardAdjustmentsSummary(
                profile: profile,
                possibleModifiers: possible,
                excusableModifiers: excusable,
                optionCount: out optionCount);

        public string ModifierSummary(YargProfile profile, IReadOnlyList<Modifier> possible, Modifier excusable) =>
            PlayerSelectionRules.BuildModifierSummary(
                profile: profile,
                possibleModifiers: possible,
                excusableModifiers: excusable);

        public string AccessibilitySummary(YargProfile profile, IReadOnlyList<Modifier> possible) =>
            PlayerSelectionRules.BuildCardAccessibilitySummary(
                profile: profile,
                possibleModifiers: possible);

        public bool HasCardAccessibilityOptions(YargProfile profile, IReadOnlyList<Modifier> possible) =>
            PlayerSelectionRules.HasCardAccessibilityOptions(
                profile: profile,
                possibleModifiers: possible);

        public bool SupportsLeftyFlip(GameMode mode) => PlayerSelectionRules.SupportsLeftyFlip(mode);

        public bool SupportsRangeShifts(GameMode mode) => PlayerSelectionRules.SupportsRangeShifts(mode);

        public bool IsAccessibilityModifier(Modifier modifier) =>
            PlayerSelectionRules.IsAccessibilityModifier(modifier);

        public bool HasNoRangeShifts(YargProfile profile, IReadOnlyList<Modifier> possible) =>
            PlayerSelectionRules.HasNoRangeShifts(
                profile: profile,
                possibleModifiers: possible);

        public void SetNoRangeShifts(YargProfile profile, IReadOnlyList<Modifier> possible, bool on) =>
            PlayerSelectionRules.SetNoRangeShifts(
                profile: profile,
                possibleModifiers: possible,
                on: on);

        public bool IsModePlayable(YargPlayer player, GameMode mode, bool canGetMicrophone) =>
            PlayerSelectionRules.IsModePlayable(
                player: player,
                mode: mode,
                canGetMicrophone: canGetMicrophone);

        public void ApplyModeDefaults(YargProfile profile, GameMode mode) =>
            ProfileSettingsCatalog.ApplyGameModeDefaults(
                profile: profile,
                mode: mode);

        public void AnnouncePartChanged(YargProfile profile)
        {
            FiltersMenu.ResetIntensityFiltersForProfile(profile);
            PlayerContainer.NotifyProfileChanged(profile);
        }

        public void ShareVocalModifiers(YargPlayer leader, IReadOnlyList<YargPlayer> players) =>
            PlayerSelectionRules.ShareVocalModifiers(
                leader: leader,
                players: players);

        public bool IsEnginePresetAllowed(GameMode mode, Guid enginePresetId) =>
            ProfileSettingsCatalog.IsEngineAllowed(
                mode: mode,
                enginePresetId: enginePresetId);

        private void SuppressOwnPlayerChanges(Action action)
        {
            _ownPlayerChanges++;
            try
            {
                action();
            }
            finally
            {
                _ownPlayerChanges--;
            }
        }

        private static void RouteSongKey(NavigationContext context, Action<StripKey> onKey)
        {
            var key = MapKey(context);
            if (key.HasValue)
            {
                onKey(key.Value);
            }
        }

        private static StripKey? MapKey(NavigationContext context)
        {
            var action = context.Action switch
            {
                MenuAction.Up => (KeyAction?) KeyAction.Up,
                MenuAction.Down => (KeyAction?) KeyAction.Down,
                MenuAction.Left => (KeyAction?) KeyAction.Left,
                MenuAction.Right => (KeyAction?) KeyAction.Right,
                MenuAction.Green => (KeyAction?) KeyAction.Confirm,
                MenuAction.Red => (KeyAction?) KeyAction.Back,
                MenuAction.Start => (KeyAction?) KeyAction.Start,
                _ => null,
            };
            return action.HasValue
                ? new StripKey(
                    kind: action.Value,
                    player: context.Player,
                    isHeldRepeat: context.IsRepeat)
                : null;
        }
    }

    /// <summary>
    /// The machine settings the band reads live: microphone sensitivity, vocal monitoring, and
    /// whether menu navigation wraps around at the ends.
    /// </summary>
    internal readonly struct MachineSettings
    {
        public readonly float SensitivityDb;
        public readonly float VocalMonitoringLevel;
        public readonly bool WrapNavigation;

        public MachineSettings(float sensitivityDb, float vocalMonitoringLevel, bool wrapNavigation)
        {
            SensitivityDb = sensitivityDb;
            VocalMonitoringLevel = vocalMonitoringLevel;
            WrapNavigation = wrapNavigation;
        }
    }
}
