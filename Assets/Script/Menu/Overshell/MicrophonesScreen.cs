using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Audio;
using YARG.Core.Engine.Vocals;
using YARG.Input;
using YARG.Localization;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Builds a card's Microphones screen, where a singer adds mics by tapping them and removes mics they no longer
    /// use, and keeps its level meters moving.
    /// </summary>
    internal sealed class MicrophonesScreen
    {
        private const string KEY_PREFIX = "Menu.DifficultySelect.Band";

        private readonly OvershellSession _session;
        private readonly CardModel _model;
        private readonly CardView _view;
        private readonly Dictionary<LevelFill, MicDevice> _heldMeters = new();

        public MicrophonesScreen(OvershellSession session, CardModel model, CardView view)
        {
            _session = session;
            _model = model;
            _view = view;
        }

        private YargPlayer Player => _model.Player;
        private bool IsFull => Player.DeviceInfo.MicrophoneCount >= VocalsEngineParameters.MAX_PARTY_MIC_COUNT;
        private bool IsListeningForTaps => !IsFull && MicrophoneWatcher.Connected.Count > 0 &&
            _session.Microphones.IsTapOwner(_model) && _session.Microphones.HasFreeMicrophones;

        public static string Summarize(YargPlayer player)
        {
            var deviceInfo = player.DeviceInfo;
            int connected = deviceInfo.Microphones.Count;
            int missing = deviceInfo.UnresolvedMicrophones.Count;
            if (connected == 0)
            {
                return missing > 0
                    ? Localize.KeyFormat((KEY_PREFIX, "MicrophoneCountMissingOnly"), missing)
                    : Localize.Key(KEY_PREFIX, "NoMicrophones");
            }

            return missing > 0
                ? Localize.KeyFormat((KEY_PREFIX, "MicrophoneCountMissing"), connected, missing)
                : Localize.KeyFormat((KEY_PREFIX, "MicrophoneCount"), connected);
        }

        public void Build(Action done)
        {
            _heldMeters.Clear();

            bool isListeningForTaps = IsListeningForTaps;
            string prompt = ChoosePrompt(isListeningForTaps);
            if (prompt != null)
            {
                _view.AddLabel(
                    text: prompt,
                    wrapText: true);
            }

            foreach (var device in Player.DeviceInfo.Microphones)
            {
                AddHeldRow(device);
            }

            foreach (var saved in Player.DeviceInfo.UnresolvedMicrophones)
            {
                AddMissingRow(saved);
            }

            if (isListeningForTaps)
            {
                _view.AddLabel(Localize.Key(KEY_PREFIX, "ListeningForTaps"));
            }

            var doneRow = _view.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Done"),
                picked: done);
            if (Player.DeviceInfo.HasMicrophoneAssigned)
            {
                _view.MarkDefault(doneRow);
            }
        }

        public void UpdateMeters()
        {
            var microphones = _session.Microphones;
            foreach (var meter in _heldMeters)
            {
                meter.Key.SetLevel(microphones.LevelOf(meter.Value)?.Level ?? 0f);
            }
        }

        private string ChoosePrompt(bool isListeningForTaps)
        {
            if (IsFull)
            {
                return Localize.Key("Menu.DifficultySelect.PartyMicLimit");
            }

            if (MicrophoneWatcher.Connected.Count == 0)
            {
                return Localize.Key(KEY_PREFIX, "NoMicrophonesConnected");
            }

            bool isTapOwner = _session.Microphones.IsTapOwner(_model);
            var lines = new List<string>();
            if (isListeningForTaps)
            {
                lines.Add(Localize.Key(KEY_PREFIX, "TapMicrophone"));
            }

            if (Player.DeviceInfo.MicrophoneCount > 0)
            {
                lines.Add(Localize.Key(KEY_PREFIX, "SelectMicrophone"));
            }

            if (lines.Count > 0)
            {
                return string.Join("\n", lines);
            }

            bool hasMissingMics = Player.DeviceInfo.UnresolvedMicrophones.Count > 0;
            return !isTapOwner && !hasMissingMics
                ? Localize.Key(KEY_PREFIX, "OtherPlayerAddingMicrophones")
                : null;
        }

        private void AddHeldRow(MicDevice device)
        {
            var row = _view.AddButton(
                body: FormatName(device.DisplayName, device.Id),
                picked: () => _session.RemoveMicrophone(_model, device),
                style: CardRowStyle.Meter,
                wrapIfLong: true);
            var meter = row.Item.GetComponent<LevelFill>();
            _heldMeters[meter] = device;
            meter.SetLevel(_session.Microphones.LevelOf(device)?.Level ?? 0f);
        }

        private void AddMissingRow(SerializedMic saved)
        {
            _view.AddButton(
                body: FormatName(saved.Name, saved.Id),
                picked: () => _session.RemoveMissingMicrophone(_model, saved),
                wrapIfLong: true,
                header: Localize.Key(KEY_PREFIX, "MissingMicrophone"));
        }

        private string FormatName(string displayName, MicId id)
        {
            string raw = HasSiblingChannel(id) ? displayName : id.BaseName;
            return MicrophoneWatcher.GetDisplayName(raw, id);
        }

        private bool HasSiblingChannel(MicId id)
        {
            return Player.DeviceInfo.Microphones.Any(device => IsSiblingChannel(device.Id, id)) ||
                Player.DeviceInfo.UnresolvedMicrophones.Any(saved => IsSiblingChannel(saved.Id, id));
        }

        private static bool IsSiblingChannel(MicId candidate, MicId id)
        {
            return candidate.Channel != id.Channel && OvershellMicrophones.IsSameDevice(candidate, id);
        }
    }
}
