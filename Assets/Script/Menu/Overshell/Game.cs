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
using YARG.Core.IO;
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
    /// The rest of the game as the band reads and changes it: live players and profiles, devices,
    /// microphones, presets, song selection rules, labels, settings, toasts, and the help bar. Every
    /// provider behind it is static, so it is constructed parameterless; creating and disposing
    /// players are counted while they run so the band can ignore its own player-change events.
    /// </summary>
    internal sealed class Game
    {
        private const int AVATAR_THUMBNAIL_SIZE = 128;
        private const int AVATAR_SAMPLES_PER_AXIS = 4;

        private int _ownPlayerChanges;
        private readonly Dictionary<GameMode, UnityEngine.Sprite> _modeIcons = new();
        private readonly Dictionary<YARGImage, Sprite> _avatarThumbnails = new();
        private readonly Dictionary<YargProfile, YARGImage> _avatarImages = new();

        public IReadOnlyList<YargProfile> Profiles => PlayerContainer.Profiles;
        public IReadOnlyList<YargPlayer> Players => PlayerContainer.Players;
        public IReadOnlyList<InputDeviceInfo> ConnectedMicrophones => MicrophoneWatcher.Connected;
        public MachineSettings Machine => new(
            sensitivityDb: SettingsManager.Settings.MicrophoneSensitivity.Value,
            vocalMonitoringLevel: SettingsManager.Settings.VocalMonitoring.Value);
        public bool DialogShowing => DialogManager.Instance != null && DialogManager.Instance.IsDialogShowing;
        public bool KeyboardPlayerConnected => PlayerContainer.HasConnectedKeyboardProfile();
        public bool SuppressingOwnPlayerChanges => _ownPlayerChanges > 0;

        public bool IsProfileTaken(YargProfile profile) => PlayerContainer.IsProfileTaken(profile);

        public YargProfile ProfileForDevice(InputDevice device) => PlayerContainer.GetProfileForDevice(device);

        public bool IsControllerTaken(InputDevice device) => PlayerContainer.IsControllerTaken(device);

        public bool IsIgnored(InputDevice device) => IgnoredDevices.IsIgnored(device);

        public InputDevice JoinableDevice(InputDevice rawDevice) => MidiPortHelper.GetJoinableDevice(rawDevice);

        public bool IsMissingMicrophone(YargPlayer player) => player.IsMissingMicrophone;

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

        public Sprite AvatarSpriteFor(YargProfile profile)
        {
            var avatar = profile.Avatar;
            ForgetReplacedAvatarThumbnail(profile, avatar);
            if (avatar == null || !avatar.IsValid)
            {
                return null;
            }

            if (!_avatarThumbnails.TryGetValue(key: avatar, value: out var sprite))
            {
                sprite = CreateAvatarThumbnail(avatar);
                _avatarThumbnails[avatar] = sprite;
            }

            return sprite;
        }

        private void ForgetReplacedAvatarThumbnail(YargProfile profile, YARGImage currentAvatar)
        {
            var previousAvatar = _avatarImages.GetValueOrDefault(profile);
            if (previousAvatar == currentAvatar)
            {
                return;
            }

            _avatarImages[profile] = currentAvatar;
            if (previousAvatar == null)
            {
                return;
            }

            bool hadThumbnail = _avatarThumbnails.Remove(previousAvatar, out var replacedThumbnail);
            if (!hadThumbnail)
            {
                return;
            }

            UnityEngine.Object.Destroy(replacedThumbnail.texture);
            UnityEngine.Object.Destroy(replacedThumbnail);
        }

        public void ReleaseAvatars()
        {
            foreach (var sprite in _avatarThumbnails.Values)
            {
                UnityEngine.Object.Destroy(sprite.texture);
                UnityEngine.Object.Destroy(sprite);
            }

            _avatarThumbnails.Clear();
            _avatarImages.Clear();
        }

        private static Sprite CreateAvatarThumbnail(YARGImage image)
        {
            int channels = image.Format switch
            {
                ImageFormat.Grayscale => 1,
                ImageFormat.GrayScale_Alpha => 2,
                ImageFormat.RGB => 3,
                ImageFormat.RGBA => 4,
                _ => 0,
            };
            if (channels == 0)
            {
                return CenterSquareSprite(image.LoadTexture(false));
            }

            int side = Mathf.Min(image.Width, image.Height);
            int size = Mathf.Min(AVATAR_THUMBNAIL_SIZE, side);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    pixels[y * size + x] = AverageAvatarPixel(
                        image: image,
                        channels: channels,
                        side: side,
                        size: size,
                        x: x,
                        y: y);
                }
            }

            var texture = new Texture2D(
                width: size,
                height: size,
                textureFormat: TextureFormat.RGBA32,
                mipChain: false)
            {
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixels32(pixels);
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            var whole = new Rect(
                x: 0f,
                y: 0f,
                width: size,
                height: size);
            return Sprite.Create(texture: texture, rect: whole, pivot: new Vector2(0.5f, 0.5f));
        }

        private static unsafe Color32 AverageAvatarPixel(YARGImage image, int channels, int side, int size, int x,
            int y)
        {
            int left = (image.Width - side) / 2;
            int top = (image.Height - side) / 2;
            int r = 0;
            int g = 0;
            int b = 0;
            int a = 0;
            for (int sampleY = 0; sampleY < AVATAR_SAMPLES_PER_AXIS; sampleY++)
            {
                for (int sampleX = 0; sampleX < AVATAR_SAMPLES_PER_AXIS; sampleX++)
                {
                    float offsetX = (sampleX + 0.5f) / AVATAR_SAMPLES_PER_AXIS;
                    float offsetY = (sampleY + 0.5f) / AVATAR_SAMPLES_PER_AXIS;
                    int sourceX = left + Mathf.Min(side - 1, (int) ((x + offsetX) * side / size));
                    int sourceY = top + Mathf.Min(side - 1, (int) ((y + offsetY) * side / size));
                    byte* pixel = image.Data + ((long) sourceY * image.Width + sourceX) * channels;
                    bool isGray = channels <= 2;
                    bool hasAlpha = channels == 2 || channels == 4;
                    r += pixel[0];
                    g += isGray ? pixel[0] : pixel[1];
                    b += isGray ? pixel[0] : pixel[2];
                    a += hasAlpha ? pixel[channels - 1] : byte.MaxValue;
                }
            }

            const int SAMPLE_COUNT = AVATAR_SAMPLES_PER_AXIS * AVATAR_SAMPLES_PER_AXIS;
            return new Color32(
                (byte) (r / SAMPLE_COUNT),
                (byte) (g / SAMPLE_COUNT),
                (byte) (b / SAMPLE_COUNT),
                (byte) (a / SAMPLE_COUNT));
        }

        private static Sprite CenterSquareSprite(Texture2D texture)
        {
            float side = Mathf.Min(texture.width, texture.height);
            var square = new Rect(
                x: (texture.width - side) / 2f,
                y: (texture.height - side) / 2f,
                width: side,
                height: side);
            return Sprite.Create(texture: texture, rect: square, pivot: new Vector2(0.5f, 0.5f));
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
            if (sprite != null)
            {
                _modeIcons[mode] = sprite;
            }

            return sprite;
        }

        public string Text(string key, params object[] args)
        {
            return args.Length switch
            {
                0 => Localize.Key(key),
                1 => Localize.KeyFormat(key, f1: args[0]),
                2 => Localize.KeyFormat(key: key, f1: args[0], f2: args[1]),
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

        public IReadOnlyList<InputDeviceInfo> FreeMicrophoneInputs()
        {
            var free = new List<InputDeviceInfo>();
            var withoutSoundServer = new List<InputDeviceInfo>();
            foreach (var info in MicrophoneWatcher.Connected)
            {
                PlayerContainer.GetMicrophoneUser(input: info, matchSavedBinding: false, microphone: out var live);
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

        public bool MicAtLimit(YargPlayer player, MicId micId) => MicrophoneClaim.IsAtLimit(player, micId);

        public bool TryClaimFreeMic(YargPlayer player, InputDeviceInfo input, bool matchSavedBinding)
        {
            bool claimed = MicrophoneClaim.TryClaim(player, input, matchSavedBinding) == MicrophoneClaimResult.Claimed;
            if (claimed)
            {
                SeatMemory.RememberTappedMic(player.Profile, input.Id);
            }

            return claimed;
        }

        public bool TransferMic(YargPlayer from, YargPlayer to, MicDevice mic, bool uniqueDevice)
        {
            var micId = mic.Id;
            bool transferred = from.DeviceInfo.TransferMicrophoneTo(mic, to.DeviceInfo, uniqueDevice);
            if (transferred)
            {
                SeatMemory.RememberTappedMic(to.Profile, micId);
            }

            return transferred;
        }

        public void ReturnTappedMics(YargPlayer player)
        {
            var tappedMics = SeatMemory.TakeTappedMics(player.Profile);
            if (tappedMics.Count == 0)
            {
                return;
            }

            foreach (var micId in tappedMics)
            {
                player.DeviceInfo.RemoveMicrophone(micId);
            }

            SaveMicBindings();
        }

        public void RemoveMic(YargPlayer player, MicDevice mic)
        {
            SeatMemory.ForgetTappedMic(player.Profile, mic.Id);
            player.DeviceInfo.RemoveMicrophone(mic);
        }

        public void SaveProfiles() => PlayerContainer.SaveProfiles();

        public bool IsFreeProfile(YargProfile profile) =>
            PlayerContainer.Profiles.Contains(profile) && !PlayerContainer.IsProfileTaken(profile);

        public bool IsGuestProfile(YargProfile profile)
        {
            if (profile == null || profile.IsBot)
            {
                return false;
            }

            if (Profiles.Contains(profile))
            {
                return false;
            }

            return IsGuestName(profile.Name);
        }

        private static bool IsGuestName(string name)
        {
            if (name == Band.GUEST_PROFILE_NAME)
            {
                return true;
            }

            if (name == null || name.Length <= Band.GUEST_PROFILE_NAME.Length)
            {
                return false;
            }

            if (!name.StartsWith(Band.GUEST_PROFILE_NAME))
            {
                return false;
            }

            if (name[Band.GUEST_PROFILE_NAME.Length] != ' ')
            {
                return false;
            }

            return int.TryParse(name.Substring(Band.GUEST_PROFILE_NAME.Length + 1), out _);
        }

        public void SaveMicBindings() => BindingsContainer.SaveBindings();

        public int BorderColorIndexFor(Guid profileId) => ProfileBorderColors.GetChoice(profileId);

        public void StepBorderColor(Guid profileId, int direction) =>
            ProfileBorderColors.StepChoice(profileId, direction);

        public void IgnoreDevice(InputDevice device) => IgnoredDevices.Ignore(device);

        public YargPlayer CreatePlayer(YargProfile profile, bool resolveDevices) =>
            SuppressOwnPlayerChanges(() =>
                PlayerContainer.CreatePlayerFromProfile(profile, resolveDevices, claimProfile: false));

        public YargPlayer CreateRehearsalPlayer()
        {
            var profile = TransientProfile("Rehearsal");
            var player = new YargPlayer(profile, new PlayerDeviceInfo(profile));
            player.RefreshPresets();
            return player;
        }

        public YargPlayer CreateGuestPlayer(string name) =>
            SuppressOwnPlayerChanges(() =>
                PlayerContainer.CreateTransientPlayer(TransientProfile(name)));

        private static YargProfile TransientProfile(string name) =>
            new() { Name = name, GameMode = GameMode.FiveFretGuitar };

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

            deviceInfo.ResolveMicrophonesInBackground().Forget();
            player.EnableInputs();
        }

        public void DisposePlayer(YargPlayer player)
        {
            bool disposed = SuppressOwnPlayerChanges(() => PlayerContainer.DisposePlayer(player));
            if (!disposed)
            {
                player.Dispose();
            }
        }

        public void NotifyProfileChanged(YargProfile profile) => PlayerContainer.NotifyProfileChanged(profile);

        public void WriteSeatOrder(IReadOnlyList<YargPlayer> playersInSeatOrder) =>
            PlayerContainer.SetPlayerOrder(playersInSeatOrder.ToList());

        public void SetHelpBarLift(float pixels)
        {
            if (HelpBar.Instance != null)
            {
                HelpBar.Instance.SetBottomOffsetPixels(pixels);
            }

            OvershellInset.ApplyAll();
        }

        public void ShowToast(string text) => ToastManager.ToastInformation(text);

        public bool CanPickInstrument(SongEntry song, YargPlayer player, Instrument instrument,
            bool canGetMicrophone) =>
            PlayerSelectionRules.CanPickInstrument(
                song: song,
                player: player,
                instrument: instrument,
                canGetMicrophone: canGetMicrophone);

        public void CollectSongInstruments(SongEntry currentSong, IReadOnlyList<SongEntry> songs,
            List<Instrument> destination) =>
            PlayerSelectionRules.CollectSongInstruments(currentSong, songs, destination);

        public Modifier CollectPossibleModifiers(YargProfile profile, List<Modifier> possible) =>
            PlayerSelectionRules.CollectPossibleModifiers(profile, possibleModifiers: possible);

        public void CollectPossibleDifficulties(YargProfile profile, IReadOnlyList<SongEntry> songs,
            List<Difficulty> possible) =>
            PlayerSelectionRules.CollectPossibleDifficulties(profile, songs, possibleDifficulties: possible);

        public void PickInstrumentOnProfile(YargProfile profile, Instrument instrument,
            IReadOnlyCollection<Instrument> available) =>
            PlayerSelectionRules.PickInstrument(profile: profile, instrument, availableInstruments: available);

        public string NoPlayableInstrumentsText(YargPlayer player) =>
            PlayerSelectionRules.GetNoPlayableInstrumentsText(player);

        public bool ExceedsVocalMicLimit(YargPlayer player) =>
            PlayerSelectionRules.ExceedsVocalMicLimit(player);

        public bool CanPlayVocalChart(IReadOnlyList<SongEntry> songs, VocalChartSelection chart) =>
            PlayerSelectionRules.CanPlayVocalChart(songs, chart);

        public bool TryResolveVocalChart(SongEntry song, VocalChartSelection requested,
            out VocalChartSelection effective) =>
            VocalChartSelector.TryResolve(song: song, requested, effective: out effective);

        public VocalChartSelection VocalChartForPreference(PartyVocalsChartPreference preference) =>
            VocalChartSelector.ForPreference(preference);

        public string InstrumentDisplayName(Instrument instrument, GameMode mode) =>
            InstrumentLabels.GetInstrumentDisplayName(instrument, mode);

        public string InstrumentLabelWithTier(SongEntry song, Instrument instrument, GameMode mode) =>
            InstrumentLabels.GetInstrumentLabelWithTier(song, instrument, mode);

        public string VocalChartLabel(SongEntry song, VocalChartSelection chart, bool available) =>
            InstrumentLabels.GetVocalChartLabel(song, chart, available);

        public string AdjustmentsSummary(YargProfile profile, IReadOnlyList<Modifier> possible,
            Modifier excusable, out int optionCount) =>
            PlayerSelectionRules.BuildCardAdjustmentsSummary(
                profile: profile,
                possibleModifiers: possible,
                excusableModifiers: excusable,
                optionCount: out optionCount);

        public string ModifierSummary(YargProfile profile, IReadOnlyList<Modifier> possible, Modifier excusable) =>
            PlayerSelectionRules.BuildModifierSummary(profile, possible, excusable);

        public string AccessibilitySummary(YargProfile profile, IReadOnlyList<Modifier> possible) =>
            PlayerSelectionRules.BuildCardAccessibilitySummary(profile, possible);

        public bool HasCardAccessibilityOptions(YargProfile profile, IReadOnlyList<Modifier> possible) =>
            PlayerSelectionRules.HasCardAccessibilityOptions(profile, possibleModifiers: possible);

        public bool SupportsLeftyFlip(GameMode mode) => PlayerSelectionRules.SupportsLeftyFlip(mode);

        public bool SupportsRangeShifts(GameMode mode) => PlayerSelectionRules.SupportsRangeShifts(mode);

        public bool IsAccessibilityModifier(Modifier modifier) =>
            PlayerSelectionRules.IsAccessibilityModifier(modifier);

        public bool HasNoRangeShifts(YargProfile profile, IReadOnlyList<Modifier> possible) =>
            PlayerSelectionRules.HasNoRangeShifts(profile, possibleModifiers: possible);

        public void SetNoRangeShifts(YargProfile profile, IReadOnlyList<Modifier> possible, bool on) =>
            PlayerSelectionRules.SetNoRangeShifts(profile, possible, on);

        public bool IsModePlayable(YargPlayer player, GameMode mode, bool canGetMicrophone) =>
            PlayerSelectionRules.IsModePlayable(player, mode, canGetMicrophone);

        public void ApplyModeDefaults(YargProfile profile, GameMode mode) =>
            ProfileSettingsCatalog.ApplyGameModeDefaults(profile, mode);

        public void AnnouncePartChanged(YargProfile profile)
        {
            FiltersMenu.ResetIntensityFiltersForProfile(profile);
            PlayerContainer.NotifyProfileChanged(profile);
        }

        public void ShareVocalModifiers(YargPlayer leader, IReadOnlyList<YargPlayer> players) =>
            PlayerSelectionRules.ShareVocalModifiers(leader, players);

        public bool IsEnginePresetAllowed(GameMode mode, Guid enginePresetId) =>
            ProfileSettingsCatalog.IsEngineAllowed(mode, enginePresetId);

        private T SuppressOwnPlayerChanges<T>(Func<T> action)
        {
            _ownPlayerChanges++;
            try
            {
                return action();
            }
            finally
            {
                _ownPlayerChanges--;
            }
        }
    }

    /// <summary>
    /// The machine settings the band reads live: microphone sensitivity and vocal monitoring.
    /// </summary>
    internal readonly struct MachineSettings
    {
        public readonly float SensitivityDb;
        public readonly float VocalMonitoringLevel;

        public MachineSettings(float sensitivityDb, float vocalMonitoringLevel)
        {
            SensitivityDb = sensitivityDb;
            VocalMonitoringLevel = vocalMonitoringLevel;
        }
    }
}
