using System;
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
    internal sealed class MicMeterService
    {
        private const float SIBLING_CONFIRM_SECONDS = 0.05f;

        private readonly Seating _seats;
        private readonly List<MicLevel> _levels = new();

        private CardState _tapOwnerCard;
        private MicMetering _lastMetering;

        public MicMeterService(Seating seats)
        {
            _seats = seats;
        }

        public event Action<TapEvent> TapResolved;

        public event Action<MeterLevel[]> LevelsChanged;

        public bool HasFreeMicrophones => _levels.Any(level => level.IsFree);

        public CardState TapOwnerCard => _tapOwnerCard;

        public bool IsListening => _tapOwnerCard != null;

        public bool IsTapOwner(CardState card) => TapOwnerCard == card;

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

        public void Resync(MicMetering metering)
        {
            _lastMetering = metering;
            Sync(metering);
        }

        public void StopMetering()
        {
            _tapOwnerCard = null;
            CloseAllLevels();
        }

        public void Remove(YargPlayer player, MicDevice device)
        {
            var level = LevelOf(device);
            if (level != null)
            {
                Close(level);
            }

            player.DeviceInfo.RemoveMicrophone(device);
            Sync(_lastMetering);
        }

        private void Sync(MicMetering metering)
        {
            _tapOwnerCard = metering.TapOwner;
            bool isListening = metering.Mode == MicMode.Listening;

            if (metering.Mode == MicMode.Closed ||
                (!isListening && metering.WantedHeld.Count == 0))
            {
                CloseAllLevels();
                return;
            }

            CloseUnwantedLevels(freeInputs: metering.WantedFree, heldDevices: metering.WantedHeld);
            OpenMissingHeldLevels(metering.WantedHeld);
            OpenMissingFreeLevels(metering.WantedFree);
            ApplyMonitoring(metering);
        }

        private void CloseAllLevels()
        {
            foreach (var level in _levels.ToList())
            {
                Close(level);
            }
        }

        private void CloseUnwantedLevels(IReadOnlyList<InputDeviceInfo> freeInputs, IReadOnlyList<BassMicDevice> heldDevices)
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

        private void OpenMissingHeldLevels(IReadOnlyList<BassMicDevice> heldDevices)
        {
            foreach (var device in heldDevices)
            {
                if (LevelOf(device) == null)
                {
                    Open(new MicLevel(freeInput: null, device: device));
                }
            }
        }

        private void OpenMissingFreeLevels(IReadOnlyList<InputDeviceInfo> freeInputs)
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

        public void Tick(float deltaSeconds, MicMetering metering)
        {
            _lastMetering = metering;
            _tapOwnerCard = metering.TapOwner;
            if (metering.Mode == MicMode.Closed)
            {
                return;
            }

            bool isListening = metering.Mode == MicMode.Listening;
            if (IsMeteringStale(metering))
            {
                Sync(metering);
            }

            float loudest = MicLevel.SILENT_DB;
            foreach (var level in _levels)
            {
                level.SensitivityDb = metering.SensitivityDb;
                level.Update(
                    deltaTime: deltaSeconds,
                    trackTaps: isListening);
                if (level.IsLoud)
                {
                    loudest = Mathf.Max(loudest, level.Decibels);
                }
            }

            if (!isListening)
            {
                LevelsChanged?.Invoke(SnapshotLevels());
                return;
            }

            int meteredCount = _levels.Count;
            bool added = AddTappedMics(loudest, metering.TapOwner);
            if (added || _levels.Count != meteredCount)
            {
                Sync(metering);
            }

            LevelsChanged?.Invoke(SnapshotLevels());
        }

        private bool AddTappedMics(float loudest, CardState tapOwner)
        {
            var tapOwnerPlayer = tapOwner.Player;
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
            bool isDoubleTap = tapped.LastTap == MicTap.DoubleTap;
            if (IsHeldByReadyPlayer(tapped.Device) || MicrophoneClaim.IsAtLimit(player, tapped.Device.Id))
            {
                RaiseTap(
                    level: tapped,
                    claim: MicClaim.Rejected,
                    previousHolder: null,
                    isDoubleTap: isDoubleTap);
                return false;
            }

            var owner = PlayerContainer.Players.FirstOrDefault(other =>
                !other.IsReplay && MicClaimRules.IsHeldBy(other, tapped.Device));
            if (owner == null)
            {
                RaiseTap(
                    level: tapped,
                    claim: MicClaim.Rejected,
                    previousHolder: null,
                    isDoubleTap: isDoubleTap);
                return false;
            }

            bool unique = IsUniqueConnected(tapped.Device.Id);
            bool taken = owner.DeviceInfo.TransferMicrophoneTo(tapped.Device, player.DeviceInfo, unique);
            if (taken)
            {
                RaiseTap(
                    level: tapped,
                    claim: MicClaim.HeldTaken,
                    previousHolder: owner,
                    isDoubleTap: isDoubleTap);
            }

            return taken;
        }

        private void RaiseTap(MicLevel level, MicClaim claim, YargPlayer previousHolder, bool isDoubleTap)
        {
            TapResolved?.Invoke(new TapEvent(
                mic: level.Device,
                claim: claim,
                claimant: _tapOwnerCard,
                previousHolder: previousHolder,
                isDoubleTap: isDoubleTap));
        }

        private MeterLevel[] SnapshotLevels()
        {
            var snapshot = new MeterLevel[_levels.Count];
            for (int i = 0; i < _levels.Count; i++)
            {
                var level = _levels[i];
                snapshot[i] = new MeterLevel(
                    mic: level.Device,
                    holder: HolderOf(level.Device),
                    level: level.Level,
                    peakDb: level.Decibels,
                    noiseFloorDb: level.NoiseFloorDb,
                    recentPeakDb: level.RecentPeak,
                    isLoud: level.IsLoud);
            }

            return snapshot;
        }

        private YargPlayer HolderOf(MicDevice device)
        {
            foreach (var player in PlayerContainer.Players)
            {
                if (!player.IsReplay && MicClaimRules.IsHeldBy(player, device))
                {
                    return player;
                }
            }

            return null;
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
                RaiseTap(
                    level: tapped,
                    claim: MicClaim.Rejected,
                    previousHolder: null,
                    isDoubleTap: tapped.LastTap == MicTap.DoubleTap);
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

            RaiseTap(
                level: tapped,
                claim: MicClaim.FreeClaimed,
                previousHolder: null,
                isDoubleTap: tapped.LastTap == MicTap.DoubleTap);
            return true;
        }

        private bool IsMeteringStale(MicMetering metering)
        {
            var wantedDevices = metering.WantedHeld;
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

        private void ApplyMonitoring(MicMetering metering)
        {
            float heldMonitoring = metering.Mode == MicMode.Listening ? 0f : metering.MonitoringLevel;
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

    internal enum MicMode
    {
        Listening,
        Ambient,
        Closed,
    }

    /// <summary>
    /// The metering instructions for one tick: which mode to meter in, whose taps count, which held
    /// microphones and free inputs to meter, and the sensitivity and monitoring level to meter under.
    /// </summary>
    internal readonly struct MicMetering
    {
        public readonly MicMode Mode;
        public readonly CardState TapOwner;
        public readonly IReadOnlyList<BassMicDevice> WantedHeld;
        public readonly IReadOnlyList<InputDeviceInfo> WantedFree;
        public readonly float SensitivityDb;
        public readonly float MonitoringLevel;

        public MicMetering(MicMode mode, CardState tapOwner, IReadOnlyList<BassMicDevice> wantedHeld,
            IReadOnlyList<InputDeviceInfo> wantedFree, float sensitivityDb, float monitoringLevel)
        {
            Mode = mode;
            TapOwner = tapOwner;
            WantedHeld = wantedHeld;
            WantedFree = wantedFree;
            SensitivityDb = sensitivityDb;
            MonitoringLevel = monitoringLevel;
        }
    }

    internal enum MicClaim
    {
        FreeClaimed,
        HeldTaken,
        Suppressed,
        Deferred,
        Rejected,
    }

    /// <summary>
    /// One tapped microphone's resolution: how the tap was claimed, who claimed it, who held it before,
    /// and whether it was a double-tap.
    /// </summary>
    internal readonly struct TapEvent
    {
        public readonly MicDevice Mic;
        public readonly MicClaim Claim;
        public readonly CardState Claimant;
        public readonly YargPlayer PreviousHolder;
        public readonly bool IsDoubleTap;

        public TapEvent(MicDevice mic, MicClaim claim, CardState claimant, YargPlayer previousHolder,
            bool isDoubleTap)
        {
            Mic = mic;
            Claim = claim;
            Claimant = claimant;
            PreviousHolder = previousHolder;
            IsDoubleTap = isDoubleTap;
        }
    }

    /// <summary>
    /// One metered microphone's live reading: its smoothed level and peak against its noise floor, and
    /// who holds it (null for a free input).
    /// </summary>
    internal readonly struct MeterLevel
    {
        public readonly MicDevice Mic;
        public readonly YargPlayer Holder;
        public readonly float Level;
        public readonly float PeakDb;
        public readonly float NoiseFloorDb;
        public readonly float RecentPeakDb;
        public readonly bool IsLoud;

        public MeterLevel(MicDevice mic, YargPlayer holder, float level, float peakDb, float noiseFloorDb,
            float recentPeakDb, bool isLoud)
        {
            Mic = mic;
            Holder = holder;
            Level = level;
            PeakDb = peakDb;
            NoiseFloorDb = noiseFloorDb;
            RecentPeakDb = recentPeakDb;
            IsLoud = isLoud;
        }
    }
}
