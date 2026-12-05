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
    /// Tracks its smoothed level and whether it is currently loud or was just tapped.
    /// </summary>
    internal sealed class MicLevel
    {
        public const float SILENT_DB = -160f;

        public InputDeviceInfo? FreeInput { get; private set; }
        public BassMicDevice Device { get; private set; }
        public float Level { get; set; }
        public float Decibels { get; set; } = float.NegativeInfinity;
        public float RecentPeak { get; set; } = float.NegativeInfinity;
        public bool IsLoud { get; set; }
        public bool WasTapped { get; set; }
        public float? NoiseFloor { get; set; }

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
        }
    }

    /// <summary>
    /// Meters microphones for cards showing their Microphones screen: the mics each of those players holds, plus
    /// every free connected mic. When exactly one card is listening, every free mic that gets tapped is added to that
    /// card's player, so a group can tap their mics at once and all of them get added; tapping a mic another player
    /// holds takes it from them. A mic that only hears a tap on another mic, or that is another channel of a mic
    /// already held, is never added; see <see cref="MicChannelTwins"/> for how channels of one device are told apart.
    /// </summary>
    internal sealed class OvershellMicrophones
    {
        private const float METER_RANGE_DB = 40f;
        private const float METER_FALL_PER_SECOND = 1.5f;
        private const float LOUD_ABOVE_NOISE_DB = 15f;
        private const float NOISE_FLOOR_RISE_PER_SECOND = 3f;
        private const float BLEED_BELOW_LOUDEST_DB = 15f;
        private const float RECENT_PEAK_FALL_PER_SECOND = 60f;

        private readonly List<CardModel> _listeningCards = new();
        private readonly List<MicLevel> _levels = new();
        private readonly MicChannelTwins _twins = new();

        public bool HasClaimableMicrophones(YargPlayer player)
        {
            return _levels.Any(level => level.IsFree || !IsHeldBy(player, level.Device));
        }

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

        public void StartListening(CardModel card)
        {
            if (_listeningCards.Contains(card))
            {
                return;
            }

            if (_listeningCards.Count == 0)
            {
                MicrophoneWatcher.MicrophonesChanged += Sync;
            }

            _listeningCards.Add(card);
            Sync();
        }

        public void StopListening(CardModel card)
        {
            if (!_listeningCards.Remove(card))
            {
                return;
            }

            if (_listeningCards.Count == 0)
            {
                MicrophoneWatcher.MicrophonesChanged -= Sync;
            }

            Sync();
        }

        public void StopAll()
        {
            if (_listeningCards.Count > 0)
            {
                MicrophoneWatcher.MicrophonesChanged -= Sync;
            }

            _listeningCards.Clear();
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

        public CardModel Tick()
        {
            if (_listeningCards.Count == 0)
            {
                return null;
            }

            float sensitivity = SettingsManager.Settings.MicrophoneSensitivity.Value;
            float deltaTime = Time.unscaledDeltaTime;
            float loudest = MicLevel.SILENT_DB;
            foreach (var level in _levels)
            {
                UpdateLevel(level, sensitivity, deltaTime);
                if (level.IsLoud)
                {
                    loudest = Mathf.Max(loudest, level.Decibels);
                }
            }

            for (int first = 0; first < _levels.Count; first++)
            {
                for (int second = first + 1; second < _levels.Count; second++)
                {
                    _twins.Observe(_levels[first], _levels[second], deltaTime);
                }
            }

            return _listeningCards.Count == 1 ? AddTappedMic(loudest) : null;
        }

        private CardModel AddTappedMic(float loudest)
        {
            var card = _listeningCards[0];
            var player = card.Player;
            foreach (var level in _levels)
            {
                if (IsHeldBy(player, level.Device) || !IsOwnTap(level, loudest, player))
                {
                    continue;
                }

                bool added = level.IsFree ? Claim(player, level) : TakeFromOwner(player, level);
                return added ? card : null;
            }

            return null;
        }

        private bool IsOwnTap(MicLevel tapped, float loudest, YargPlayer listener)
        {
            if (!tapped.WasTapped || !tapped.IsLoud || tapped.Decibels < loudest - BLEED_BELOW_LOUDEST_DB)
            {
                return false;
            }

            foreach (var other in _levels)
            {
                if (other != tapped && Outranks(other, tapped, listener) && _twins.AreSameMic(tapped, other))
                {
                    return false;
                }
            }

            return true;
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
            var owner = PlayerContainer.Players.FirstOrDefault(other =>
                !other.IsReplay && IsHeldBy(other, tapped.Device));
            if (owner == null)
            {
                return false;
            }

            bool unique = MicrophoneClaim.IsUniqueAmongConnected(tapped.Device.Id, MicrophoneWatcher.Connected);
            if (!owner.DeviceInfo.TransferMicrophoneTo(tapped.Device, player.DeviceInfo, unique))
            {
                return false;
            }

            Sync();
            return true;
        }

        private static bool IsHeldBy(YargPlayer player, MicDevice device) => player.DeviceInfo.Microphones.Contains(device);

        private bool Claim(YargPlayer player, MicLevel tapped)
        {
            var input = tapped.FreeInput.Value;
            tapped.Device.Dispose();
            var result = MicrophoneClaim.TryClaim(
                player: player,
                device: input,
                matchSavedBinding: MicrophoneClaim.IsUniqueAmongConnected(input.Id, MicrophoneWatcher.Connected));
            bool claimed = result == MicrophoneClaimResult.Claimed;
            if (claimed && player.DeviceInfo.Microphones.Find(mic => mic.MatchesInputDevice(input)) is BassMicDevice held)
            {
                tapped.HandTo(held);
                StartRecording(held);
            }
            else
            {
                _levels.Remove(tapped);
            }

            Sync();
            return claimed;
        }

        private void Sync()
        {
            if (_listeningCards.Count == 0)
            {
                foreach (var level in _levels.ToList())
                {
                    Close(level);
                }

                return;
            }

            var freeInputs = FindFreeInputs();
            var heldDevices = FindHeldDevices();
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
            StartRecording(level.Device);
            _levels.Add(level);
        }

        private static void StartRecording(MicDevice device)
        {
            device.ClearOutputQueue();
            device.IsRecordingOutput = true;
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
        }

        private static void UpdateLevel(MicLevel level, float sensitivity, float deltaTime)
        {
            level.WasTapped = DrainTaps(level.Device);
            float decibels = level.Device.TakePeakDecibels();
            level.Decibels = decibels;
            level.RecentPeak = Mathf.Max(decibels, level.RecentPeak - RECENT_PEAK_FALL_PER_SECOND * deltaTime);
            if (decibels <= MicLevel.SILENT_DB)
            {
                level.Level = Mathf.Max(0f, level.Level - METER_FALL_PER_SECOND * deltaTime);
                level.IsLoud = false;
                return;
            }

            float aboveNoise = decibels - TrackNoiseFloor(level, decibels, deltaTime);
            float target = Mathf.Clamp01(aboveNoise / METER_RANGE_DB);
            level.Level = Mathf.Max(target, level.Level - METER_FALL_PER_SECOND * deltaTime);
            level.IsLoud = decibels >= sensitivity && aboveNoise >= LOUD_ABOVE_NOISE_DB;
        }

        private static bool DrainTaps(MicDevice device)
        {
            bool tapped = false;
            while (device.DequeueOutputFrame(out var frame))
            {
                tapped |= frame.IsHit;
            }

            return tapped;
        }

        private static float TrackNoiseFloor(MicLevel level, float decibels, float deltaTime)
        {
            float floor = level.NoiseFloor.HasValue
                ? Mathf.Min(decibels, level.NoiseFloor.Value + NOISE_FLOOR_RISE_PER_SECOND * deltaTime)
                : decibels;
            level.NoiseFloor = floor;
            return floor;
        }
    }
}
