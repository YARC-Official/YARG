using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Audio.BASS;
using YARG.Core.Audio;
using YARG.Input;
using YARG.Player;
using YARG.Settings;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// One microphone input being metered: either a free input opened just for metering, or a mic a player holds.
    /// Tracks its smoothed level, whether it is currently loud, and whether it was just tapped once or twice in a row.
    /// </summary>
    internal sealed class MicLevel
    {
        public const float SILENT_DB = -160f;
        private const float METER_RANGE_DB = 40f;
        private const float METER_FALL_PER_SECOND = 1.5f;
        private const float LOUD_ABOVE_NOISE_DB = 15f;
        private const float NOISE_FLOOR_RISE_PER_SECOND = 3f;
        private const float RECENT_PEAK_FALL_PER_SECOND = 60f;
        private const float DOUBLE_TAP_MIN_SECONDS = 0.1f;
        private const float DOUBLE_TAP_MAX_SECONDS = 1f;

        private float? _noiseFloor;
        private float _secondsSinceLoudTap = float.PositiveInfinity;

        public InputDeviceInfo? FreeInput { get; private set; }
        public BassMicDevice Device { get; private set; }
        public float Level { get; private set; }
        public float Decibels { get; private set; } = float.NegativeInfinity;
        public float RecentPeak { get; private set; } = float.NegativeInfinity;
        public bool IsLoud { get; private set; }
        public bool IsLoudTap { get; private set; }
        public bool IsDoubleTap { get; private set; }
        public bool HasPendingTap { get; private set; }
        public float PendingTapAge { get; private set; }

        public bool IsFree => FreeInput.HasValue;

        public MicLevel(InputDeviceInfo? freeInput, BassMicDevice device)
        {
            FreeInput = freeInput;
            Device = device;
        }

        public void HandTo(BassMicDevice heldDevice)
        {
            FreeInput = null;
            Device = heldDevice;
            ClearPendingTap();
        }

        public void StartPendingTap()
        {
            HasPendingTap = true;
            PendingTapAge = 0f;
        }

        public void ClearPendingTap()
        {
            HasPendingTap = false;
            PendingTapAge = 0f;
        }

        public void Update(float sensitivity, float deltaTime, bool trackTaps)
        {
            bool tapped = DrainTaps();
            Decibels = Device.TakePeakDecibels();
            RecentPeak = Mathf.Max(Decibels, RecentPeak - RECENT_PEAK_FALL_PER_SECOND * deltaTime);
            UpdateLevel(sensitivity, deltaTime);
            bool isLoudTap = tapped && IsLoud && trackTaps;
            UpdateTaps(isLoudTap, deltaTime);
            if (HasPendingTap)
            {
                PendingTapAge += deltaTime;
            }
        }

        private void UpdateLevel(float sensitivity, float deltaTime)
        {
            if (Decibels <= SILENT_DB)
            {
                Level = Mathf.Max(0f, Level - METER_FALL_PER_SECOND * deltaTime);
                IsLoud = false;
                return;
            }

            float aboveNoise = Decibels - TrackNoiseFloor(Decibels, deltaTime);
            float target = Mathf.Clamp01(aboveNoise / METER_RANGE_DB);
            Level = Mathf.Max(target, Level - METER_FALL_PER_SECOND * deltaTime);
            IsLoud = Decibels >= sensitivity && aboveNoise >= LOUD_ABOVE_NOISE_DB;
        }

        private void UpdateTaps(bool isLoudTap, float deltaTime)
        {
            _secondsSinceLoudTap += deltaTime;
            IsLoudTap = isLoudTap;
            bool inTapWindow = _secondsSinceLoudTap >= DOUBLE_TAP_MIN_SECONDS &&
                _secondsSinceLoudTap <= DOUBLE_TAP_MAX_SECONDS;
            IsDoubleTap = isLoudTap && inTapWindow;
            if (isLoudTap)
            {
                _secondsSinceLoudTap = 0f;
            }
        }

        private bool DrainTaps()
        {
            bool tapped = false;
            while (Device.DequeueOutputFrame(out var frame))
            {
                tapped |= frame.IsHit;
            }

            return tapped;
        }

        private float TrackNoiseFloor(float decibels, float deltaTime)
        {
            float floor = _noiseFloor.HasValue
                ? Mathf.Min(decibels, _noiseFloor.Value + NOISE_FLOOR_RISE_PER_SECOND * deltaTime)
                : decibels;
            _noiseFloor = floor;
            return floor;
        }
    }

    /// <summary>
    /// Meters microphones for cards showing their Microphones screen: the mics each of those players holds, plus
    /// every free connected mic, and the mics of seated players while the strip is visible. Mics are not monitored while
    /// a card is listening, so taps are seen on the meters but not heard. When at least one card is listening, every free mic that gets tapped is added to the
    /// first listening card's player, so a group can tap their mics at once and all of them get added; double-tapping a
    /// mic another player holds takes it from them, unless that player is ready. A mic that only hears a tap on
    /// another mic, or that is another channel of a mic already held, is never added (channels of one device within
    /// 15 dB or with no signal yet count as the same mic).
    /// </summary>
    internal sealed class OvershellMicrophones
    {
        private const float SAME_MIC_DB = 15f;
        private const float BLEED_BELOW_LOUDEST_DB = 15f;
        private const float SIBLING_CONFIRM_SECONDS = 0.05f;

        private readonly IReadOnlyList<CardModel> _seats;
        private readonly List<CardModel> _listeningCards = new();
        private readonly List<MicLevel> _levels = new();
        private bool _ambientMetering;
        private int _syncedAmbientMicCount = -1;

        public OvershellMicrophones(IReadOnlyList<CardModel> seats)
        {
            _seats = seats;
        }

        public bool HasFreeMicrophones => _levels.Any(level => level.IsFree);

        public bool IsTapOwner(CardModel card) => _listeningCards.Count > 0 && _listeningCards[0] == card;

        public static bool IsSameDevice(MicId a, MicId b) => (a.EndpointId ?? a.BaseName) == (b.EndpointId ?? b.BaseName);

        public MicLevel LevelOf(MicDevice device)
        {
            foreach (var level in _levels)
            {
                if (level.Device == device)
                {
                    return level;
                }
            }

            return null;
        }

        public float LevelOfPlayer(YargPlayer player)
        {
            var deviceInfo = player.DeviceInfo;
            if (deviceInfo == null)
            {
                return 0f;
            }

            float level = 0f;

            foreach (var microphone in deviceInfo.Microphones)
            {
                var micLevel = LevelOf(microphone);
                if (micLevel != null && micLevel.Level > level)
                {
                    level = micLevel.Level;
                }
            }

            return level;
        }

        public bool StartListening(CardModel card)
        {
            if (_listeningCards.Contains(card))
            {
                return false;
            }

            _listeningCards.Add(card);
            Sync();
            return true;
        }

        public bool StopListening(CardModel card)
        {
            if (!_listeningCards.Remove(card))
            {
                return false;
            }

            Sync();
            return true;
        }

        public void SetAmbientMetering(bool enabled)
        {
            if (_ambientMetering == enabled)
            {
                return;
            }

            _ambientMetering = enabled;
            Sync();
        }

        public void Remove(YargPlayer player, MicDevice device)
        {
            var level = LevelOf(device);
            if (level != null)
            {
                Close(level);
            }

            player.DeviceInfo.RemoveMicrophone(device);
            Sync();
        }

        public void Sync()
        {
            bool isListening = _listeningCards.Count > 0;
            HashSet<BassMicDevice> heldDevices;
            if (isListening)
            {
                heldDevices = FindHeldDevices();
            }
            else if (_ambientMetering)
            {
                heldDevices = FindAmbientHeldDevices();
            }
            else
            {
                heldDevices = new HashSet<BassMicDevice>();
            }

            if (!isListening && heldDevices.Count == 0)
            {
                foreach (var level in _levels.ToList())
                {
                    Close(level);
                }

                return;
            }

            var freeInputs = isListening ? FindFreeInputs() : new List<InputDeviceInfo>();
            foreach (var level in _levels.ToList())
            {
                bool wanted = level.IsFree
                    ? freeInputs.Any(info => IsSameInput(info, level.FreeInput.Value))
                    : heldDevices.Contains(level.Device);
                if (!wanted)
                {
                    Close(level);
                }
            }

            foreach (var device in heldDevices)
            {
                if (LevelOf(device) == null)
                {
                    Open(new MicLevel(freeInput: null, device: device));
                }
            }

            foreach (var info in freeInputs)
            {
                bool metered = _levels.Any(level => level.IsFree && IsSameInput(level.FreeInput.Value, info));
                if (!metered && GlobalAudioHandler.CreateInputDevice(info) is BassMicDevice device)
                {
                    Open(new MicLevel(freeInput: info, device: device));
                }
            }

            ApplyMonitoring(isListening);
        }

        public bool Tick()
        {
            bool isListening = _listeningCards.Count > 0;
            if (!isListening && !_ambientMetering)
            {
                return false;
            }

            if (_ambientMetering)
            {
                SyncAmbientIfChanged();
            }

            float sensitivity = SettingsManager.Settings.MicrophoneSensitivity.Value;
            float deltaTime = Time.unscaledDeltaTime;
            float loudest = MicLevel.SILENT_DB;
            foreach (var level in _levels)
            {
                level.Update(
                    sensitivity: sensitivity,
                    deltaTime: deltaTime,
                    trackTaps: isListening);
                if (level.IsLoud)
                {
                    loudest = Mathf.Max(loudest, level.Decibels);
                }
            }

            return isListening && AddTappedMic(loudest);
        }

        private bool AddTappedMic(float loudest)
        {
            var player = _listeningCards[0].Player;
            foreach (var level in _levels)
            {
                if (IsHeldBy(player, level.Device))
                {
                    continue;
                }

                if (level.IsFree)
                {
                    if (TryClaimFree(player, level, loudest))
                    {
                        return true;
                    }

                    continue;
                }

                if (IsLoudEnough(level, loudest) && level.IsDoubleTap && !IsSuppressedBySibling(level, player) && TakeFromOwner(player, level))
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryClaimFree(YargPlayer player, MicLevel level, float loudest)
        {
            if (IsLoudEnough(level, loudest))
            {
                if (!HasSiblingOnSameDevice(level))
                {
                    return Claim(player, level);
                }

                if (!level.HasPendingTap)
                {
                    level.StartPendingTap();
                }
            }

            if (!level.HasPendingTap)
            {
                return false;
            }

            if (IsSuppressedBySibling(level, player))
            {
                level.ClearPendingTap();
                return false;
            }

            if (level.PendingTapAge < SIBLING_CONFIRM_SECONDS)
            {
                return false;
            }

            level.ClearPendingTap();
            return Claim(player, level);
        }

        private static bool IsLoudEnough(MicLevel level, float loudest)
        {
            return level.IsLoudTap && level.Decibels >= loudest - BLEED_BELOW_LOUDEST_DB;
        }

        private bool HasSiblingOnSameDevice(MicLevel target)
        {
            foreach (var other in _levels)
            {
                if (other != target && IsSameDevice(other.Device.Id, target.Device.Id))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsSuppressedBySibling(MicLevel tapped, YargPlayer listener)
        {
            foreach (var other in _levels)
            {
                if (other != tapped && Outranks(other, tapped, listener) && AreSameMic(tapped, other))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool AreSameMic(MicLevel a, MicLevel b)
        {
            if (!IsSameDevice(a.Device.Id, b.Device.Id))
            {
                return false;
            }

            bool eitherSilent = a.Decibels <= MicLevel.SILENT_DB || b.Decibels <= MicLevel.SILENT_DB;
            return eitherSilent || Mathf.Abs(a.RecentPeak - b.RecentPeak) <= SAME_MIC_DB;
        }

        private static bool Outranks(MicLevel other, MicLevel tapped, YargPlayer listener)
        {
            bool isLoudLowerChannel = other.IsLoud && other.Device.Id.Channel < tapped.Device.Id.Channel;
            if (other.IsFree)
            {
                return isLoudLowerChannel;
            }

            return tapped.IsFree || IsHeldBy(listener, other.Device) || isLoudLowerChannel;
        }

        private bool TakeFromOwner(YargPlayer player, MicLevel tapped)
        {
            if (IsHeldByReadyPlayer(tapped.Device) || MicrophoneClaim.IsAtLimit(player, tapped.Device.Id))
            {
                return false;
            }

            var owner = PlayerContainer.Players.FirstOrDefault(other =>
                !other.IsReplay && IsHeldBy(other, tapped.Device));
            if (owner == null)
            {
                return false;
            }

            bool unique = IsUniqueConnected(tapped.Device.Id);
            if (!owner.DeviceInfo.TransferMicrophoneTo(tapped.Device, player.DeviceInfo, unique))
            {
                return false;
            }

            Sync();
            return true;
        }

        private static bool IsHeldBy(YargPlayer player, MicDevice device) => player.DeviceInfo.Microphones.Contains(device);

        private bool IsHeldByReadyPlayer(MicDevice device)
        {
            return _seats.Any(seat => seat != null && seat.IsReady && IsHeldBy(seat.Player, device));
        }

        private static bool IsUniqueConnected(MicId id) => MicrophoneWatcher.Connected.Count(other => other.Id == id) == 1;

        private bool Claim(YargPlayer player, MicLevel tapped)
        {
            var input = tapped.FreeInput.Value;
            if (MicrophoneClaim.IsAtLimit(player, input.Id))
            {
                return false;
            }

            tapped.Device.Dispose();
            var result = MicrophoneClaim.TryClaim(
                player: player,
                device: input,
                matchSavedBinding: IsUniqueConnected(input.Id));
            if (result != MicrophoneClaimResult.Claimed)
            {
                _levels.Remove(tapped);
                Sync();
                return false;
            }

            if (player.DeviceInfo.Microphones.Find(mic => mic.MatchesInputDevice(input)) is BassMicDevice held)
            {
                tapped.HandTo(held);
                StartMetering(held);
            }
            else
            {
                _levels.Remove(tapped);
            }

            Sync();
            return true;
        }

        private static HashSet<BassMicDevice> FindHeldDevices()
        {
            var held = new HashSet<BassMicDevice>();
            foreach (var player in PlayerContainer.Players)
            {
                if (!player.IsReplay)
                {
                    held.UnionWith(player.DeviceInfo.Microphones.OfType<BassMicDevice>());
                }
            }

            return held;
        }

        private void SyncAmbientIfChanged()
        {
            int count = 0;
            foreach (var seat in _seats)
            {
                if (seat == null)
                {
                    continue;
                }

                var deviceInfo = seat.Player.DeviceInfo;
                if (deviceInfo == null)
                {
                    continue;
                }

                count += deviceInfo.Microphones.Count;
            }

            if (count == _syncedAmbientMicCount)
            {
                return;
            }

            _syncedAmbientMicCount = count;
            Sync();
        }

        private HashSet<BassMicDevice> FindAmbientHeldDevices()
        {
            var held = new HashSet<BassMicDevice>();
            foreach (var seat in _seats)
            {
                if (seat == null)
                {
                    continue;
                }

                var deviceInfo = seat.Player.DeviceInfo;
                if (deviceInfo == null || seat.Player.IsReplay)
                {
                    continue;
                }

                held.UnionWith(deviceInfo.Microphones.OfType<BassMicDevice>());
            }

            return held;
        }

        private static List<InputDeviceInfo> FindFreeInputs()
        {
            var free = MicrophoneWatcher.Connected.Where(IsFree).ToList();
            var withoutSoundServer = free.Where(info => !BassMicManager.IsSoundServerInput(info)).ToList();
            return withoutSoundServer.Count > 0 ? withoutSoundServer : free;
        }

        private static bool IsFree(InputDeviceInfo info)
        {
            PlayerContainer.GetMicrophoneUser(info, false, out var live);
            return live == null;
        }

        private static bool IsSameInput(InputDeviceInfo a, InputDeviceInfo b)
        {
            return a.DeviceId == b.DeviceId && a.Channel == b.Channel && a.Id == b.Id;
        }

        private void Open(MicLevel level)
        {
            StartMetering(level.Device);
            _levels.Add(level);
        }

        private static void StartMetering(MicDevice device)
        {
            device.ClearOutputQueue();
            device.IsRecordingOutput = true;
        }

        private void ApplyMonitoring(bool isListening)
        {
            float heldMonitoring = isListening ? 0f : SettingsManager.Settings.VocalMonitoring.Value;
            foreach (var level in _levels)
            {
                level.Device.SetMonitoringLevel(level.IsFree ? 0f : heldMonitoring);
            }
        }

        private void Close(MicLevel level)
        {
            _levels.Remove(level);
            if (level.IsFree)
            {
                level.Device.Dispose();
                return;
            }

            level.Device.IsRecordingOutput = false;
            level.Device.ClearOutputQueue();
            level.Device.SetMonitoringLevel(SettingsManager.Settings.VocalMonitoring.Value);
        }
    }
}
