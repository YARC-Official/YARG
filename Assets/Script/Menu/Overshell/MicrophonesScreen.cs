using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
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
        private readonly CardRowFactory _rowFactory;
        private readonly Action _fitRows;
        private readonly Dictionary<LevelFill, MicDevice> _heldMeters = new();

        /// <summary>
        /// The mic whose row is asking "Remove ...?" and its name before the question replaced it.
        /// </summary>
        private readonly struct RemovalPrompt
        {
            public readonly object MicIdentity;
            public readonly string Name;

            public RemovalPrompt(object micIdentity, string name)
            {
                MicIdentity = micIdentity;
                Name = name;
            }
        }

        private RemovalPrompt? _removal;

        public MicrophonesScreen(OvershellSession session, CardModel model, CardView view,
            CardRowFactory rowFactory, Action fitRows)
        {
            _session = session;
            _model = model;
            _view = view;
            _rowFactory = rowFactory;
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
            string prompt = ChoosePrompt();
            if (prompt != null)
            {
                _rowFactory.AddLabel(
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

            if (_removal.HasValue && RowOf(_removal.Value.MicIdentity) == null)
            {
                ForgetRemoval();
            }

            var doneRow = _rowFactory.AddButton(
                key: RowId.Done,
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
            if (!_removal.HasValue)
            {
                return false;
            }

            var asking = _removal.Value;
            var row = RowOf(asking.MicIdentity);
            ForgetRemoval();
            if (row != null)
            {
                row.Item.SetBody(asking.Name);
                row.Item.SetBodyColor(null);
                _fitRows();
            }

            return true;
        }

        public void OnSelectionChanged(CardRow selected)
        {
            bool selectionMovedOffPromptRow =
                selected != null && _removal.HasValue && selected != RowOf(_removal.Value.MicIdentity);
            if (selectionMovedOffPromptRow)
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
            bool playerHasMicrophones =
                deviceInfo.MicrophoneCount > 0 || deviceInfo.UnresolvedMicrophones.Count > 0;
            bool thisCardIsTapOwner = _session.Microphones.IsTapOwner(_model);
            if (playerHasMicrophones || thisCardIsTapOwner)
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
            Debug.Assert(meter != null, "Meter rows need a LevelFill on the meter prefab.");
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
        private ItemCardRow AddMicRow(object mic, string name, Action remove, bool isMissing)
        {
            var key = KeyOf(mic);
            Action picked = () => PickMicRow(mic, name, remove);
            var row = isMissing
                ? _rowFactory.AddWrappingButton(key, name, picked, header: Localize.Key(KEY_PREFIX, "MissingMicrophone"))
                : _rowFactory.AddMeterButton(key, name, picked);

            if (IsAskingToRemove(mic))
            {
                ShowAsking(row, name);
            }

            return row;
        }

        private void PickMicRow(object mic, string name, Action remove)
        {
            if (IsAskingToRemove(mic))
            {
                ForgetRemoval();
                remove();
                return;
            }

            CancelRemoval();
            _removal = new RemovalPrompt(mic, name);
            ShowAsking(RowOf(mic), name);
            _fitRows();
        }

        private bool IsAskingToRemove(object micIdentity) =>
            _removal.HasValue && _removal.Value.MicIdentity == micIdentity;

        private static RowKey KeyOf(object mic) => new(RowId.Microphone, mic);

        private ItemCardRow RowOf(object mic) => _view.RowFor(KeyOf(mic)) as ItemCardRow;

        private static void ShowAsking(ItemCardRow row, string name)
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
            return candidate.Channel != id.Channel && MicClaimRules.IsSameDevice(candidate, id);
        }
    }
}
