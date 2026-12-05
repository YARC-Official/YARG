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

        public static string Summarize(YargPlayer player)
        {
            var deviceInfo = player.DeviceInfo;
            int missing = deviceInfo.UnresolvedMicrophones.Count;
            return missing > 0
                ? Localize.KeyFormat((KEY_PREFIX, "MicrophoneCountMissing"), deviceInfo.Microphones.Count, missing)
                : Localize.KeyFormat((KEY_PREFIX, "MicrophoneCount"), deviceInfo.Microphones.Count);
        }

        public void Build(Action done)
        {
            _heldMeters.Clear();

            AddPrompt();

            foreach (var device in Player.DeviceInfo.Microphones.ToList())
            {
                AddHeldRow(device);
            }

            foreach (var saved in Player.DeviceInfo.UnresolvedMicrophones.ToList())
            {
                AddMissingRow(saved);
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

        private void AddPrompt()
        {
            string prompt = ChoosePrompt();
            if (prompt != null)
            {
                _view.AddLabel(
                    text: prompt,
                    wrapText: true);
            }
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

            bool canTap = _session.Microphones.HasClaimableMicrophones(Player);
            bool canRemove = Player.DeviceInfo.MicrophoneCount > 0;
            if (canTap)
            {
                string prompt = Localize.Key(KEY_PREFIX, canRemove ? "TapOrSelectMicrophone" : "TapMicrophone");
                bool anotherPlayerHasMic = PlayerContainer.Players.Any(other =>
                    other != Player && !other.IsReplay && other.DeviceInfo.HasMicrophoneAssigned);
                if (anotherPlayerHasMic)
                {
                    prompt = $"{prompt}\n{Localize.Key(KEY_PREFIX, "TapStealNote")}";
                }

                return prompt;
            }

            return canRemove ? Localize.Key(KEY_PREFIX, "SelectMicrophone") : null;
        }

        private void AddHeldRow(MicDevice device)
        {
            var row = _view.AddButton(
                body: FormatName(device.DisplayName, device.Id),
                picked: () => _session.RemoveMicrophone(_model, device),
                style: CardRowStyle.Meter,
                wrapIfLong: true);
            _heldMeters[row.Meter] = device;
            row.Meter.SetLevel(_session.Microphones.LevelOf(device)?.Level ?? 0f);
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
            foreach (var device in Player.DeviceInfo.Microphones)
            {
                if (device.Id.Channel != id.Channel && MicChannelTwins.IsSameDevice(device.Id, id))
                {
                    return true;
                }
            }

            foreach (var saved in Player.DeviceInfo.UnresolvedMicrophones)
            {
                if (saved.Id.Channel != id.Channel && MicChannelTwins.IsSameDevice(saved.Id, id))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
