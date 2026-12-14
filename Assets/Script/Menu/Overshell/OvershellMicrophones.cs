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
    /// Meters microphones in one of two modes. While any card shows its Microphones screen ("listening"), it meters
    /// every mic held by any player plus every free connected mic, with held mics muted so taps are seen on the
    /// meters but not heard; tapped mics are claimed for the first listening card in seat order. Otherwise, while
    /// the strip is visible ("ambient"), it meters only seated players' mics with normal monitoring. Whether a tap
    /// may be claimed (loud enough above bleed from the loudest mic; sibling channels of one device within 15 dB or
    /// silent count as the same mic; double-tap to take a held mic unless its owner is ready) is decided by
    /// <see cref="MicClaimRules"/>.
    /// </summary>
    internal sealed class OvershellMicrophones
    {
        private const float SIBLING_CONFIRM_SECONDS = 0.05f;

        private readonly OvershellSeats _seats;
        private readonly List<CardModel> _syncedListening = new();
        private readonly List<MicLevel> _levels = new();
        private bool _ambientMetering;

        public OvershellMicrophones(OvershellSeats seats)
        {
            _seats = seats;
        }

        public bool HasFreeMicrophones => _levels.Any(level => level.IsFree);

        private CardModel FirstListeningCard
        {
            get
            {
                foreach (var seat in _seats)
                {
                    if (seat != null && seat.IsOnMicrophonesScreen)
                    {
                        return seat;
                    }
                }

                return null;
            }
        }

        public bool IsTapOwner(CardModel card) => FirstListeningCard == card;

        private bool AnyListening() => FirstListeningCard != null;

        public MicLevel LevelOf(MicDevice device)
        {
            if (device is not BassMicDevice bassDevice)
            {
                return null;
            }

            foreach (var level in _levels)
            {
                if (level.Device.IsSameChannel(bassDevice))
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
            var listeningCards = ListeningCards();

            bool changed = !listeningCards.SequenceEqual(_syncedListening);
            if (!changed)
            {
                return false;
            }

            _syncedListening.Clear();
            _syncedListening.AddRange(listeningCards);
            Sync();
            return true;
        }

        private List<CardModel> ListeningCards()
        {
            var listeningCards = new List<CardModel>();
            foreach (var seat in _seats)
            {
                if (seat != null && seat.IsOnMicrophonesScreen)
                {
                    listeningCards.Add(seat);
                }
            }

            return listeningCards;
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
            var heldDevices = FindWantedHeldDevices(isListening: isListening);

            if (!isListening && heldDevices.Count == 0)
            {
                CloseAllLevels();
                return;
            }

            var freeInputs = isListening ? FindFreeInputs() : new List<InputDeviceInfo>();
            CloseUnwantedLevels(freeInputs: freeInputs, heldDevices: heldDevices);
            OpenMissingHeldLevels(heldDevices);
            OpenMissingFreeLevels(freeInputs);
            ApplyMonitoring(isListening: isListening);
        }

        private List<BassMicDevice> FindWantedHeldDevices(bool isListening)
        {
            if (!isListening && !_ambientMetering)
            {
                return new List<BassMicDevice>();
            }

            return CollectHeldDevices(WantedMicPlayers(isListening: isListening));
        }

        private IEnumerable<YargPlayer> WantedMicPlayers(bool isListening)
        {
            if (isListening)
            {
                foreach (var player in PlayerContainer.Players)
                {
                    if (!player.IsReplay)
                    {
                        yield return player;
                    }
                }
            }
            else
            {
                foreach (var player in _seats.PlayersInSeatOrder())
                {
                    if (player.DeviceInfo != null && !player.IsReplay)
                    {
                        yield return player;
                    }
                }
            }
        }

        private static List<BassMicDevice> CollectHeldDevices(IEnumerable<YargPlayer> players)
        {
            var heldDevices = new List<BassMicDevice>();
            foreach (var player in players)
            {
                foreach (var mic in player.DeviceInfo.Microphones.OfType<BassMicDevice>())
                {
                    if (!ContainsChannel(heldDevices, mic))
                    {
                        heldDevices.Add(mic);
                    }
                }
            }

            return heldDevices;
        }

        private void CloseAllLevels()
        {
            foreach (var level in _levels.ToList())
            {
                Close(level);
            }
        }

        private void CloseUnwantedLevels(List<InputDeviceInfo> freeInputs, List<BassMicDevice> heldDevices)
        {
            foreach (var level in _levels.ToList())
            {
                bool isWanted = level.IsFree
                    ? freeInputs.Any(info => level.Device.MatchesInputDevice(info))
                    : ContainsChannel(heldDevices, level.Device);
                if (!isWanted)
                {
                    Close(level);
                }
            }
        }

        private void OpenMissingHeldLevels(List<BassMicDevice> heldDevices)
        {
            foreach (var device in heldDevices)
            {
                if (LevelOf(device) == null)
                {
                    Open(new MicLevel(freeInput: null, device: device));
                }
            }
        }

        private void OpenMissingFreeLevels(List<InputDeviceInfo> freeInputs)
        {
            foreach (var info in freeInputs)
            {
                bool alreadyMetered = _levels.Any(level =>
                    level.IsFree && level.Device.MatchesInputDevice(info));
                if (!alreadyMetered && GlobalAudioHandler.CreateInputDevice(info) is BassMicDevice device)
                {
                    Open(new MicLevel(freeInput: info, device: device));
                }
            }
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
            var tapOwnerPlayer = FirstListeningCard.Player;
            bool addedAny = false;
            for (int i = 0; i < _levels.Count; i++)
            {
                var level = _levels[i];
                if (MicClaimRules.IsHeldBy(tapOwnerPlayer, level.Device))
                {
                    continue;
                }

                int levelCount = _levels.Count;
                addedAny |= level.IsFree
                    ? TryClaimFree(tapOwnerPlayer, level, loudest)
                    : TryTakeFromOwner(tapOwnerPlayer, level, loudest);
                if (_levels.Count < levelCount)
                {
                    i--;
                }
            }

            return addedAny;
        }

        private bool TryTakeFromOwner(YargPlayer player, MicLevel level, float loudest)
        {
            return MicClaimRules.IsLoudEnough(level, loudest) && level.LastTap == MicTap.DoubleTap &&
                !MicClaimRules.IsSuppressedBySibling(_levels, level, player) && TakeFromOwner(player, level);
        }

        private bool TryClaimFree(YargPlayer player, MicLevel level, float loudest)
        {
            bool isLoudEnough = MicClaimRules.IsLoudEnough(level, loudest);
            bool hasSiblingOnSameDevice = MicClaimRules.HasSiblingOnSameDevice(_levels, level);

            if (isLoudEnough && !hasSiblingOnSameDevice)
            {
                return Claim(player, level);
            }

            if (isLoudEnough && !level.PendingTapAge.HasValue)
            {
                level.StartPendingTap();
            }

            if (!level.PendingTapAge.HasValue)
            {
                return false;
            }

            if (MicClaimRules.IsSuppressedBySibling(_levels, level, player))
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

        private bool TakeFromOwner(YargPlayer player, MicLevel tapped)
        {
            if (IsHeldByReadyPlayer(tapped.Device) || MicrophoneClaim.IsAtLimit(player, tapped.Device.Id))
            {
                return false;
            }

            var owner = PlayerContainer.Players.FirstOrDefault(other =>
                !other.IsReplay && MicClaimRules.IsHeldBy(other, tapped.Device));
            if (owner == null)
            {
                return false;
            }

            bool unique = IsUniqueConnected(tapped.Device.Id);
            return owner.DeviceInfo.TransferMicrophoneTo(tapped.Device, player.DeviceInfo, unique);
        }

        private bool IsHeldByReadyPlayer(MicDevice device)
        {
            foreach (var seat in _seats)
            {
                if (seat != null && seat.IsReady && MicClaimRules.IsHeldBy(seat.Player, device))
                {
                    return true;
                }
            }

            return false;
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

        private bool IsMeteringStale(bool isListening)
        {
            var wantedDevices = CollectHeldDevices(WantedMicPlayers(isListening: isListening));
            foreach (var device in wantedDevices)
            {
                if (LevelOf(device) == null)
                {
                    return true;
                }
            }

            foreach (var level in _levels)
            {
                if (!level.IsFree && !ContainsChannel(wantedDevices, level.Device))
                {
                    return true;
                }
            }

            return false;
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

        private static bool ContainsChannel(IEnumerable<BassMicDevice> devices, BassMicDevice target)
        {
            foreach (var device in devices)
            {
                if (device.IsSameChannel(target))
                {
                    return true;
                }
            }

            return false;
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
