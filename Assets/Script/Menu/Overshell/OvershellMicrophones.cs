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
    /// Meters microphones for cards showing their Microphones screen: the mics each of those players holds, plus
    /// every free connected mic, and the mics of seated players while the strip is visible. Mics are not monitored while
    /// a card is listening, so taps are seen on the meters but not heard. When at least one card is listening, every free mic that gets tapped is added to the
    /// first listening card's player, so a group can tap their mics at once and all of them get added in the same
    /// frame; double-tapping a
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
        private readonly List<CardModel> _syncedListening = new();
        private readonly List<MicLevel> _levels = new();
        private bool _ambientMetering;

        public OvershellMicrophones(IReadOnlyList<CardModel> seats)
        {
            _seats = seats;
        }

        public bool HasFreeMicrophones => _levels.Any(level => level.IsFree);

        public CardModel TapOwner
        {
            get
            {
                foreach (var seat in _seats)
                {
                    if (seat != null && seat.Screen == CardScreen.Microphones)
                    {
                        return seat;
                    }
                }

                return null;
            }
        }

        public bool IsTapOwner(CardModel card) => TapOwner == card;

        private bool AnyListening()
        {
            foreach (var seat in _seats)
            {
                if (seat != null && seat.Screen == CardScreen.Microphones)
                {
                    return true;
                }
            }

            return false;
        }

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

        public bool SyncListening()
        {
            var listening = new List<CardModel>();

            foreach (var seat in _seats)
            {
                if (seat != null && seat.Screen == CardScreen.Microphones)
                {
                    listening.Add(seat);
                }
            }

            bool changed = !listening.SequenceEqual(_syncedListening);
            if (!changed)
            {
                return false;
            }

            _syncedListening.Clear();
            _syncedListening.AddRange(listening);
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

        public void CloseAll()
        {
            _syncedListening.Clear();
            _ambientMetering = false;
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
            bool isListening = AnyListening();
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
            bool isListening = AnyListening();
            if (!isListening && !_ambientMetering)
            {
                return false;
            }

            if (IsMeteringStale(isListening))
            {
                Sync();
            }

            float deltaTime = Time.unscaledDeltaTime;
            float loudest = MicLevel.SILENT_DB;
            foreach (var level in _levels)
            {
                level.Update(
                    deltaTime: deltaTime,
                    trackTaps: isListening);
                if (level.IsLoud)
                {
                    loudest = Mathf.Max(loudest, level.Decibels);
                }
            }

            if (!isListening)
            {
                return false;
            }

            int meteredCount = _levels.Count;
            bool added = AddTappedMics(loudest);
            if (added || _levels.Count != meteredCount)
            {
                Sync();
            }

            return added;
        }

        private bool AddTappedMics(float loudest)
        {
            var player = TapOwner.Player;
            bool addedAny = false;
            for (int i = 0; i < _levels.Count; i++)
            {
                var level = _levels[i];
                if (IsHeldBy(player, level.Device))
                {
                    continue;
                }

                int levelCount = _levels.Count;
                addedAny |= level.IsFree
                    ? TryClaimFree(player, level, loudest)
                    : TryTakeFromOwner(player, level, loudest);
                if (_levels.Count < levelCount)
                {
                    i--;
                }
            }

            return addedAny;
        }

        private bool TryTakeFromOwner(YargPlayer player, MicLevel level, float loudest)
        {
            return IsLoudEnough(level, loudest) && level.LastTap == MicTap.DoubleTap &&
                !IsSuppressedBySibling(level, player) && TakeFromOwner(player, level);
        }

        private bool TryClaimFree(YargPlayer player, MicLevel level, float loudest)
        {
            if (IsLoudEnough(level, loudest))
            {
                if (!HasSiblingOnSameDevice(level))
                {
                    return Claim(player, level);
                }

                if (!level.PendingTapAge.HasValue)
                {
                    level.StartPendingTap();
                }
            }

            if (!level.PendingTapAge.HasValue)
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
            return level.LastTap != MicTap.None && level.Decibels >= loudest - BLEED_BELOW_LOUDEST_DB;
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
            return owner.DeviceInfo.TransferMicrophoneTo(tapped.Device, player.DeviceInfo, unique);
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

        private bool IsMeteringStale(bool isListening)
        {
            int wanted = 0;
            if (isListening)
            {
                var players = PlayerContainer.Players;
                for (int i = 0; i < players.Count; i++)
                {
                    if (!players[i].IsReplay && HasUnmeteredMic(players[i], ref wanted))
                    {
                        return true;
                    }
                }
            }
            else
            {
                for (int i = 0; i < _seats.Count; i++)
                {
                    var seat = _seats[i];
                    bool counts = seat != null && seat.Player.DeviceInfo != null && !seat.Player.IsReplay;
                    if (counts && HasUnmeteredMic(seat.Player, ref wanted))
                    {
                        return true;
                    }
                }
            }

            return wanted != HeldLevelCount();
        }

        private bool HasUnmeteredMic(YargPlayer player, ref int wanted)
        {
            foreach (var mic in player.DeviceInfo.Microphones)
            {
                if (mic is not BassMicDevice)
                {
                    continue;
                }

                wanted++;
                if (LevelOf(mic) == null)
                {
                    return true;
                }
            }

            return false;
        }

        private int HeldLevelCount()
        {
            int count = 0;
            foreach (var level in _levels)
            {
                if (!level.IsFree)
                {
                    count++;
                }
            }

            return count;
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
