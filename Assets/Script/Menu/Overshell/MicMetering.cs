using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Audio.BASS;
using YARG.Core.Audio;
using YARG.Input;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Meters microphones in one of two modes. While any card shows its Microphones screen
    /// ("listening"), it meters every mic held by any player plus every free connected mic, with
    /// held mics muted so taps are seen on the meters but not heard; claimable tapped mics are
    /// claimed for the tap owner here, and `TapHeard` then tells the band to save and refresh.
    /// Otherwise, while the strip is showing cards ("ambient"), it meters only seated players'
    /// mics with normal monitoring and never claims. A tap may be claimed when it is loud enough
    /// above the bleed from the loudest mic and not suppressed by a sibling channel of the same
    /// device (channels within 15 dB of each other, or silent, count as the same mic); a held mic
    /// additionally needs a double-tap and a holder who is not ready.
    /// </summary>
    internal sealed class MicMetering
    {
        private const float SAME_MIC_DB = 15f;
        private const float BLEED_BELOW_LOUDEST_DB = 15f;
        private const float SIBLING_CONFIRM_SECONDS = 0.05f;

        private readonly Band _band;
        private readonly BandOutside _outside;
        private readonly List<MicLevel> _levels = new();
        private Card _tapOwnerCard;
        private bool _ambientMetering;
        private MicMeteringInstructions _lastInstructions;

        public MicMetering(Band band, BandOutside outside)
        {
            _band = band;
            _outside = outside;
        }

        public event Action<MicDevice, bool> TapHeard;
        public event Action ListeningChanged;

        public IReadOnlyList<MicLevel> Levels => _levels;
        public bool HasFreeMicrophones => _levels.Any(level => level.IsFree);
        public Card TapOwnerCard => _tapOwnerCard;
        public bool IsListening => _tapOwnerCard != null;
        public bool IsTapOwner(Card card) => TapOwnerCard == card;

        internal static bool IsSameDevice(MicId first, MicId second) =>
            (first.EndpointId ?? first.BaseName) == (second.EndpointId ?? second.BaseName);

        internal float LevelOf(MicDevice mic) => LevelOfLevel(mic)?.Level ?? 0f;

        private MicLevel LevelOfLevel(MicDevice device)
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
                var micLevel = LevelOfLevel(microphone);
                if (micLevel != null && micLevel.Level > level)
                {
                    level = micLevel.Level;
                }
            }

            return level;
        }

        public void SetStripShowingCards(bool active)
        {
            if (_ambientMetering == active)
            {
                return;
            }

            _ambientMetering = active;
            Sync(BuildInstructions());
        }

        public void SyncListening()
        {
            var wasListening = ListeningCards();
            Sync(BuildInstructions());
            var nowListening = ListeningCards();
            if (!wasListening.SequenceEqual(nowListening))
            {
                ListeningChanged?.Invoke();
            }
        }

        public void UpdateMetering(float deltaSeconds)
        {
            var instructions = BuildInstructions();
            _lastInstructions = instructions;
            _tapOwnerCard = instructions.TapOwner;
            if (instructions.Mode == MicMode.Closed)
            {
                return;
            }

            bool isListening = instructions.Mode == MicMode.Listening;
            if (IsMeteringStale(instructions))
            {
                Sync(instructions);
            }

            float loudest = MicLevel.SILENT_DB;
            foreach (var level in _levels)
            {
                level.SensitivityDb = instructions.SensitivityDb;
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
                return;
            }

            int meteredCount = _levels.Count;
            bool added = AddTappedMics(
                loudest: loudest,
                tapOwner: instructions.TapOwner);
            if (added || _levels.Count != meteredCount)
            {
                Sync(instructions);
            }
        }

        public void StopAll()
        {
            _tapOwnerCard = null;
            CloseAllLevels();
        }

        private List<Card> ListeningCards()
        {
            var listening = new List<Card>();
            foreach (var card in _band.CardsInSeatOrder)
            {
                if (card.IsOnMicrophonesScreen)
                {
                    listening.Add(card);
                }
            }

            return listening;
        }

        private MicMeteringInstructions BuildInstructions()
        {
            var tapOwner = _band.TapOwner;
            var mode = tapOwner != null
                ? MicMode.Listening
                : _ambientMetering ? MicMode.Ambient : MicMode.Closed;
            var wantedHeld = new List<BassMicDevice>();
            if (mode == MicMode.Listening)
            {
                foreach (var player in _outside.Players)
                {
                    if (!player.IsReplay)
                    {
                        CollectHeldDevices(
                            player: player,
                            heldDevices: wantedHeld);
                    }
                }
            }
            else if (mode == MicMode.Ambient)
            {
                foreach (var card in _band.CardsInSeatOrder)
                {
                    var player = card.Player;
                    if (player.DeviceInfo != null && !player.IsReplay)
                    {
                        CollectHeldDevices(
                            player: player,
                            heldDevices: wantedHeld);
                    }
                }
            }

            var wantedFree = mode == MicMode.Listening
                ? _outside.FreeMicrophoneInputs()
                : new List<InputDeviceInfo>();
            var machine = _outside.Machine;
            return new MicMeteringInstructions(
                mode: mode,
                tapOwner: tapOwner,
                wantedHeld: wantedHeld,
                wantedFree: wantedFree,
                sensitivityDb: machine.SensitivityDb,
                monitoringLevel: machine.VocalMonitoringLevel);
        }

        private static void CollectHeldDevices(YargPlayer player, List<BassMicDevice> heldDevices)
        {
            foreach (var mic in player.DeviceInfo.Microphones.OfType<BassMicDevice>())
            {
                if (!ContainsChannel(
                    devices: heldDevices,
                    target: mic))
                {
                    heldDevices.Add(mic);
                }
            }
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

        private void Sync(MicMeteringInstructions instructions)
        {
            _lastInstructions = instructions;
            _tapOwnerCard = instructions.TapOwner;
            bool isListening = instructions.Mode == MicMode.Listening;
            if (instructions.Mode == MicMode.Closed ||
                (!isListening && instructions.WantedHeld.Count == 0))
            {
                CloseAllLevels();
                return;
            }

            CloseUnwantedLevels(
                freeInputs: instructions.WantedFree,
                heldDevices: instructions.WantedHeld);
            OpenMissingHeldLevels(instructions.WantedHeld);
            OpenMissingFreeLevels(instructions.WantedFree);
            ApplyMonitoring(instructions);
        }

        private void CloseAllLevels()
        {
            foreach (var level in _levels.ToList())
            {
                Close(level);
            }
        }

        private void CloseUnwantedLevels(IReadOnlyList<InputDeviceInfo> freeInputs,
            IReadOnlyList<BassMicDevice> heldDevices)
        {
            foreach (var level in _levels.ToList())
            {
                bool isWanted = level.IsFree
                    ? freeInputs.Any(info => level.Device.MatchesInputDevice(info))
                    : ContainsChannel(
                        devices: heldDevices,
                        target: level.Device);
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
                if (LevelOfLevel(device) == null)
                {
                    Open(new MicLevel(
                        freeInput: null,
                        device: device));
                }
            }
        }

        private void OpenMissingFreeLevels(IReadOnlyList<InputDeviceInfo> freeInputs)
        {
            foreach (var info in freeInputs)
            {
                bool alreadyMetered = _levels.Any(level =>
                    level.IsFree && level.Device.MatchesInputDevice(info));
                if (!alreadyMetered && _outside.OpenFreeMic(info) is BassMicDevice device)
                {
                    Open(new MicLevel(
                        freeInput: info,
                        device: device));
                }
            }
        }

        private bool IsMeteringStale(MicMeteringInstructions instructions)
        {
            foreach (var device in instructions.WantedHeld)
            {
                if (LevelOfLevel(device) == null)
                {
                    return true;
                }
            }

            foreach (var level in _levels)
            {
                if (!level.IsFree && !ContainsChannel(
                    devices: instructions.WantedHeld,
                    target: level.Device))
                {
                    return true;
                }
            }

            return false;
        }

        private bool AddTappedMics(float loudest, Card tapOwner)
        {
            var tapOwnerPlayer = tapOwner.Player;
            bool addedAny = false;
            for (int i = 0; i < _levels.Count; i++)
            {
                var level = _levels[i];
                if (IsHeldBy(
                    player: tapOwnerPlayer,
                    device: level.Device))
                {
                    continue;
                }

                int levelCount = _levels.Count;
                addedAny |= level.IsFree
                    ? TryClaimFree(
                        player: tapOwnerPlayer,
                        level: level,
                        loudest: loudest)
                    : TryTakeFromOwner(
                        player: tapOwnerPlayer,
                        level: level,
                        loudest: loudest);
                if (_levels.Count < levelCount)
                {
                    i--;
                }
            }

            return addedAny;
        }

        private bool TryTakeFromOwner(YargPlayer player, MicLevel level, float loudest)
        {
            return IsLoudEnough(
                    level: level,
                    loudest: loudest) &&
                level.LastTap == MicTap.DoubleTap &&
                !IsSuppressedBySibling(
                    levels: _levels,
                    tapped: level,
                    listener: player) &&
                TakeFromOwner(
                    player: player,
                    tapped: level);
        }

        private bool TryClaimFree(YargPlayer player, MicLevel level, float loudest)
        {
            bool isLoudEnough = IsLoudEnough(
                level: level,
                loudest: loudest);
            bool hasSiblingOnSameDevice = HasSiblingOnSameDevice(
                levels: _levels,
                target: level);
            if (isLoudEnough && !hasSiblingOnSameDevice)
            {
                return Claim(
                    player: player,
                    tapped: level);
            }

            if (isLoudEnough && !level.PendingTapAge.HasValue)
            {
                level.StartPendingTap();
            }

            if (!level.PendingTapAge.HasValue)
            {
                return false;
            }

            if (IsSuppressedBySibling(
                levels: _levels,
                tapped: level,
                listener: player))
            {
                level.ClearPendingTap();
                return false;
            }

            if (level.PendingTapAge < SIBLING_CONFIRM_SECONDS)
            {
                return false;
            }

            level.ClearPendingTap();
            return Claim(
                player: player,
                tapped: level);
        }

        private bool TakeFromOwner(YargPlayer player, MicLevel tapped)
        {
            if (IsHeldByReadyPlayer(tapped.Device) ||
                _outside.MicAtLimit(
                    player: player,
                    micId: tapped.Device.Id))
            {
                return false;
            }

            var owner = _outside.Players.FirstOrDefault(other =>
                !other.IsReplay && IsHeldBy(
                    player: other,
                    device: tapped.Device));
            if (owner == null)
            {
                return false;
            }

            bool unique = IsUniqueConnected(tapped.Device.Id);
            bool taken = _outside.TransferMic(
                from: owner,
                to: player,
                mic: tapped.Device,
                uniqueDevice: unique);
            if (taken)
            {
                RaiseTapHeard(
                    mic: tapped.Device,
                    isDoubleTap: true);
            }

            return taken;
        }

        private bool Claim(YargPlayer player, MicLevel tapped)
        {
            var input = tapped.FreeInput.Value;
            if (_outside.MicAtLimit(
                player: player,
                micId: input.Id))
            {
                return false;
            }

            tapped.Device.Dispose();
            bool claimed = _outside.TryClaimFreeMic(
                player: player,
                input: input,
                matchSavedBinding: IsUniqueConnected(input.Id));
            if (!claimed)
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

            RaiseTapHeard(
                mic: tapped.Device,
                isDoubleTap: tapped.LastTap == MicTap.DoubleTap);
            return true;
        }

        private void RaiseTapHeard(MicDevice mic, bool isDoubleTap) =>
            TapHeard?.Invoke(mic, isDoubleTap);

        private bool IsUniqueConnected(MicId id) =>
            _outside.ConnectedMicrophones.Count(other => other.Id == id) == 1;

        private bool IsHeldByReadyPlayer(MicDevice device)
        {
            foreach (var card in _band.CardsInSeatOrder)
            {
                if (card.IsReady && IsHeldBy(
                    player: card.Player,
                    device: device))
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

        private void ApplyMonitoring(MicMeteringInstructions instructions)
        {
            float heldMonitoring = instructions.Mode == MicMode.Listening
                ? 0f
                : instructions.MonitoringLevel;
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
            level.Device.SetMonitoringLevel(_outside.Machine.VocalMonitoringLevel);
        }

        private static bool IsLoudEnough(MicLevel level, float loudest) =>
            level.LastTap != MicTap.None && level.Decibels >= loudest - BLEED_BELOW_LOUDEST_DB;

        private static bool HasSiblingOnSameDevice(IReadOnlyList<MicLevel> levels, MicLevel target)
        {
            foreach (var other in levels)
            {
                if (other != target && IsSameDevice(
                    first: other.Device.Id,
                    second: target.Device.Id))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsSuppressedBySibling(IReadOnlyList<MicLevel> levels, MicLevel tapped,
            YargPlayer listener)
        {
            foreach (var otherMic in levels)
            {
                bool listenerHoldsOtherMic = IsHeldBy(
                    player: listener,
                    device: otherMic.Device);
                bool otherMicOutranksTapped = Outranks(
                    otherMic: otherMic,
                    candidateMic: tapped,
                    listenerHoldsOtherMic: listenerHoldsOtherMic);
                if (otherMic != tapped && otherMicOutranksTapped && AreSameMic(
                    firstMic: tapped,
                    secondMic: otherMic))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool AreSameMic(MicLevel firstMic, MicLevel secondMic)
        {
            if (!IsSameDevice(
                first: firstMic.Device.Id,
                second: secondMic.Device.Id))
            {
                return false;
            }

            bool eitherMicSilent = firstMic.Decibels <= MicLevel.SILENT_DB ||
                secondMic.Decibels <= MicLevel.SILENT_DB;
            bool peaksWithinSameMicRange =
                Mathf.Abs(firstMic.RecentPeak - secondMic.RecentPeak) <= SAME_MIC_DB;
            return eitherMicSilent || peaksWithinSameMicRange;
        }

        private static bool Outranks(MicLevel otherMic, MicLevel candidateMic, bool listenerHoldsOtherMic)
        {
            bool otherMicIsLoudLowerChannel =
                otherMic.IsLoud && otherMic.Device.Id.Channel < candidateMic.Device.Id.Channel;
            if (otherMic.IsFree)
            {
                return otherMicIsLoudLowerChannel;
            }

            return candidateMic.IsFree || listenerHoldsOtherMic || otherMicIsLoudLowerChannel;
        }

        internal static bool IsHeldBy(YargPlayer player, MicDevice device)
        {
            foreach (var heldMic in player.DeviceInfo.Microphones)
            {
                if (heldMic == device)
                {
                    return true;
                }

                if (heldMic is BassMicDevice heldBass && device is BassMicDevice tappedBass &&
                    heldBass.IsSameChannel(tappedBass))
                {
                    return true;
                }
            }

            return false;
        }

        private readonly struct MicMeteringInstructions
        {
            public readonly MicMode Mode;
            public readonly Card TapOwner;
            public readonly IReadOnlyList<BassMicDevice> WantedHeld;
            public readonly IReadOnlyList<InputDeviceInfo> WantedFree;
            public readonly float SensitivityDb;
            public readonly float MonitoringLevel;

            public MicMeteringInstructions(MicMode mode, Card tapOwner,
                IReadOnlyList<BassMicDevice> wantedHeld, IReadOnlyList<InputDeviceInfo> wantedFree,
                float sensitivityDb, float monitoringLevel)
            {
                Mode = mode;
                TapOwner = tapOwner;
                WantedHeld = wantedHeld;
                WantedFree = wantedFree;
                SensitivityDb = sensitivityDb;
                MonitoringLevel = monitoringLevel;
            }
        }
    }

    internal enum MicMode
    {
        Listening,
        Ambient,
        Closed,
    }
}
