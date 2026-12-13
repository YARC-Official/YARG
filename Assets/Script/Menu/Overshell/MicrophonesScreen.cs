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
    /// Builds a card's Microphones screen, where a singer adds mics by tapping them and removes a mic by selecting
    /// it twice: the first pick turns its row red and asks "Remove ...?", the second removes it.
    /// </summary>
    internal sealed class MicrophonesScreen
    {
        private const string KEY_PREFIX = "Menu.DifficultySelect.Band";

        private readonly OvershellSession _session;
        private readonly CardModel _model;
        private readonly CardView _view;
        private readonly Action _fitRows;
        private readonly Dictionary<LevelFill, MicDevice> _heldMeters = new();

        /// <summary>
        /// The mic whose row is asking "Remove ...?", its name before the question replaced it, and that row.
        /// Row is null only while <see cref="Build"/> is re-adding rows and has not reached this mic yet.
        /// </summary>
        private readonly struct RemovalPrompt
        {
            public readonly object Mic;
            public readonly string Name;
            public readonly CardRow Row;

            public RemovalPrompt(object mic, string name, CardRow row)
            {
                Mic = mic;
                Name = name;
                Row = row;
            }
        }

        private RemovalPrompt? _removal;

        public MicrophonesScreen(OvershellSession session, CardModel model, CardView view, Action fitRows)
        {
            _session = session;
            _model = model;
            _view = view;
            _fitRows = fitRows;
        }

        private YargPlayer Player => _model.Player;
        private bool IsFull => Player.DeviceInfo.MicrophoneCount >= VocalsEngineParameters.MAX_PARTY_MIC_COUNT;
        private bool IsListeningForTaps
        {
            get
            {
                bool hasConnected = MicrophoneWatcher.Connected.Count > 0;
                if (IsFull || !hasConnected)
                {
                    return false;
                }

                var microphones = _session.Microphones;
                return microphones.IsTapOwner(_model) && microphones.HasFreeMicrophones;
            }
        }


        public static string Summarize(YargPlayer player)
        {
            var deviceInfo = player.DeviceInfo;
            return deviceInfo.Microphones.Count == 0
                ? Localize.Key(KEY_PREFIX, "NoMicrophones")
                : Localize.KeyFormat((KEY_PREFIX, "MicrophoneCount"), deviceInfo.Microphones.Count);
        }

        public void Build(Action done)
        {
            _heldMeters.Clear();
            if (_removal is { } asking)
            {
                _removal = new RemovalPrompt(asking.Mic, asking.Name, row: null);
            }

            string prompt = ChoosePrompt();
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

            if (_removal?.Row == null)
            {
                ForgetRemoval();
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
            foreach (var meter in _heldMeters)
            {
                float level = LevelOf(meter.Value);
                meter.Key.SetLevel(level);
            }
        }

        public bool CancelRemoval()
        {
            if (_removal is not { } asking)
            {
                return false;
            }

            asking.Row.Item.SetBody(asking.Name);
            asking.Row.Item.SetBodyColor(null);
            ForgetRemoval();
            _fitRows();
            return true;
        }

        public void OnSelectionChanged(CardRow selected)
        {
            bool movedOff = selected != null && selected != _removal?.Row;
            if (movedOff)
            {
                CancelRemoval();
            }
        }

        public void ForgetRemoval()
        {
            _removal = null;
        }

        private string ChoosePrompt()
        {
            if (IsFull)
            {
                return Localize.Key("Menu.DifficultySelect.PartyMicLimit");
            }

            if (MicrophoneWatcher.Connected.Count == 0)
            {
                return Localize.Key(KEY_PREFIX, "NoMicrophonesConnected");
            }

            if (IsListeningForTaps)
            {
                return Localize.Key(KEY_PREFIX, "TapMicrophone");
            }

            var deviceInfo = Player.DeviceInfo;
            bool hasMics = deviceInfo.MicrophoneCount > 0 || deviceInfo.UnresolvedMicrophones.Count > 0;
            bool isTapOwner = _session.Microphones.IsTapOwner(_model);
            if (hasMics || isTapOwner)
            {
                return null;
            }

            return Localize.Key(KEY_PREFIX, "OtherPlayerAddingMicrophones");
        }

        private void AddHeldRow(MicDevice device)
        {
            var row = AddMicRow(
                mic: device,
                name: FormatName(device.DisplayName, device.Id),
                remove: () => _session.RemoveMicrophone(_model, device),
                isMissing: false);

            var meter = row.Item.GetComponent<LevelFill>();
            _heldMeters[meter] = device;
            float level = LevelOf(device);
            meter.SetLevel(level);
        }

        private float LevelOf(MicDevice device) => _session.Microphones.LevelOf(device)?.Level ?? 0f;

        private void AddMissingRow(SerializedMic saved)
        {
            AddMicRow(
                mic: saved,
                name: FormatName(saved.Name, saved.Id),
                remove: () => _session.RemoveMissingMicrophone(_model, saved),
                isMissing: true);
        }

        /// <summary>
        /// Adds a removable mic row: a held mic shows a level meter, a saved mic that is not connected shows a
        /// "missing" header instead.
        /// </summary>
        private CardRow AddMicRow(object mic, string name, Action remove, bool isMissing)
        {
            CardRow row = null;
            row = _view.AddButton(
                body: name,
                picked: () => PickMicRow(row, mic, name, remove),
                style: isMissing ? CardRowStyle.Normal : CardRowStyle.Meter,
                wrapIfLong: true,
                header: isMissing ? Localize.Key(KEY_PREFIX, "MissingMicrophone") : null);

            if (_removal is { } asking && mic == asking.Mic)
            {
                _removal = new RemovalPrompt(mic, asking.Name, row);
                ShowAsking(row, name);
            }

            return row;
        }

        private void PickMicRow(CardRow row, object mic, string name, Action remove)
        {
            if (row == _removal?.Row)
            {
                ForgetRemoval();
                remove();
                return;
            }

            CancelRemoval();
            _removal = new RemovalPrompt(mic, name, row);
            ShowAsking(row, name);
            _fitRows();
        }

        private static void ShowAsking(CardRow row, string name)
        {
            string question = Localize.KeyFormat((KEY_PREFIX, "ConfirmRemoveMicrophone"), name);
            row.Item.SetBody(question);
            row.Item.SetBodyColor(CardController.WARNING_COLOR);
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
