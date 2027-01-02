using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Core.Engine.Vocals;
using YARG.Helpers.Extensions;
using YARG.Assets.Script.Helpers;
using YARG.Input;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Builds the current screen of one card as immutable data: its header and rows, read from the
    /// card, its band and the game, with no writes — applying a pick is the card's job. Setting
    /// availability is collected across the card's current mode and Vocals.
    /// </summary>
    internal sealed class ScreenRows
    {
        private const float MODIFIER_LINE_HEIGHT = 34f;
        private static readonly Color IGNORE_COLOR = new Color32(0xFF, 0x8C, 0x1A, 0xFF);
        private const string INPUT_CALIBRATION_LABEL = "InputCalibration";
        private const string INPUT_MODE_LABEL = "InputMode";
        private const string NOTE_SPEED_LABEL = "NoteSpeed";
        private const string HIGHWAY_LENGTH_LABEL = "HighwayLength";
        private const string BORDER_COLOR_LABEL = "BorderColor";
        private const string MENU_CONTROL_LABEL = "MenuControl";
        private const string ENGINE_PRESET_LABEL = "EnginePreset";
        private const string NOTE_THEME_LABEL = "NoteTheme";
        private const string HIGHWAY_PRESET_LABEL = "HighwayPreset";

        private readonly Game _game;
        private readonly Band _band;
        private readonly ProfileGuess _profileGuess;

        public ScreenRows(Game game, Band band)
        {
            _game = game;
            _band = band;
            _profileGuess = new ProfileGuess(game);
        }

        public ShownScreen For(Card card)
        {
            var rows = new List<ShownRow>();
            switch (card.Screen)
            {
                case ScreenId.ProfilePicker:
                    BuildProfilePicker(card, rows);
                    break;
                case ScreenId.BotPicker:
                    BuildBotPicker(card, rows);
                    break;
                case ScreenId.Main:
                    BuildMain(card, rows);
                    break;
                case ScreenId.Difficulty:
                    BuildDifficultyPicker(card, rows);
                    break;
                case ScreenId.Instrument:
                    if (!BuildInstrumentPicker(card, rows) && card.IsAtHome)
                    {
                        AddBandRows(card, rows, blocker: null);
                    }

                    break;
                case ScreenId.Adjustments:
                    BuildAdjustments(card, rows);
                    break;
                case ScreenId.Modifiers:
                    BuildModifiers(card, rows);
                    break;
                case ScreenId.Accessibility:
                    BuildAccessibility(card, rows);
                    break;
                case ScreenId.OpenLane:
                    BuildOpenLane(card, rows);
                    break;
                case ScreenId.SittingOut:
                    BuildSittingOut(card, rows);
                    break;
                case ScreenId.Position:
                    BuildPosition(card, rows);
                    break;
                case ScreenId.Settings:
                    BuildSettings(card, rows);
                    break;
                case ScreenId.HitTiming:
                    BuildHitTiming(card.Player.Profile, rows);
                    break;
                case ScreenId.Highway:
                    BuildHighway(card, rows);
                    break;
                case ScreenId.Microphones:
                    BuildMicrophones(card, rows);
                    break;
                case ScreenId.InputMode:
                    BuildInputModeOptions(card, rows);
                    break;
                case ScreenId.EnginePreset:
                    BuildPresetOptions(card, rows, setting: ScreenId.EnginePreset);
                    break;
                case ScreenId.NoteTheme:
                    BuildPresetOptions(card, rows, setting: ScreenId.NoteTheme);
                    break;
                case ScreenId.HighwayPreset:
                    BuildPresetOptions(card, rows, setting: ScreenId.HighwayPreset);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(card), card.Screen, null);
            }

            return new ShownScreen(BuildHeader(card), rows);
        }

        private ShownHeader BuildHeader(Card card)
        {
            return card.Screen switch
            {
                ScreenId.ProfilePicker => ShownHeader.Titled(_game.Text("Menu.DifficultySelect.Band.ChooseProfile")),
                ScreenId.BotPicker => ShownHeader.Titled(_game.Text("Menu.ProfileList.Bots")),
                _ => ShownHeader.ForPlayer(card.Player.Profile, isReady: card.IsReady),
            };
        }

        private static ShownRow ScreenLinkRow(string body, ScreenId screen, bool enabled = true,
            string header = null, Color? bodyColor = null, float? baseHeight = null, bool wrapIfLong = false,
            bool isDefault = false, bool allowTinyText = false) =>
            ShownRow.Button(
                key: RowKey.LinkTo(screen),
                body: body,
                pick: RowPick.OpenScreen(screen),
                enabled: enabled,
                header: header,
                bodyColor: bodyColor,
                baseHeight: baseHeight,
                wrapIfLong: wrapIfLong,
                isDefault: isDefault,
                allowTinyText: allowTinyText);

        private void AddScreenRow(List<ShownRow> rows, string header, string body, ScreenId screen,
            bool enabled = true, float height = CardView.TWO_LINE_ROW_HEIGHT)
        {
            rows.Add(ScreenLinkRow(
                body: body,
                screen: screen,
                enabled: enabled,
                header: header,
                baseHeight: height));
        }

        private void AddDoneRow(List<ShownRow> rows)
        {
            rows.Add(ShownRow.Button(
                key: RowId.Done,
                body: _game.Text("Menu.DifficultySelect.Done"),
                pick: RowPick.DONE));
        }

        private void BuildMain(Card card, List<ShownRow> rows)
        {
            if (card.IsCollapsed)
            {
                return;
            }

            ReadyBlocker? blocker = null;
            if (!_band.IsEverywhere)
            {
                blocker = card.IsReady ? null : _band.BlockerFor(card);
                AddSongRows(card, rows, blocker);
            }

            AddBandRows(card, rows, blocker);
        }

        private void BuildSittingOut(Card card, List<ShownRow> rows)
        {
            rows.Add(ShownRow.Button(
                key: RowId.SittingOut,
                body: _game.Text("Menu.DifficultySelect.Band.SittingOut"),
                pick: RowPick.OpenScreen(ScreenId.Instrument),
                enabled: !_band.IsInstrumentLocked(card)));
        }

        private void BuildProfilePicker(Card card, List<ShownRow> rows)
        {
            var device = card.JoinDevice;
            if (device != null)
            {
                rows.Add(ShownRow.Label(DeviceIdentity.GetName(device)));
            }

            var profiles = _game.Profiles;
            bool unassigned = _game.IsUnassignedProfile(card.Player.Profile);
            var likelyProfile = unassigned ? _profileGuess.For(device) : card.Player.Profile;
            var people = profiles
                .Where(profile => !profile.IsBot)
                .OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase);
            foreach (var profile in people)
            {
                AddProfileRow(card, rows, profile, isDefault: profile == likelyProfile);
            }

            int botCount = profiles.Count(profile => profile.IsBot);
            if (botCount > 0)
            {
                string available = _game.Text("Menu.DifficultySelect.Band.BotsAvailable", new object[] { botCount });
                rows.Add(ScreenLinkRow(
                    body: available,
                    screen: ScreenId.BotPicker,
                    header: _game.Text("Menu.ProfileList.Bots"),
                    baseHeight: CardView.TWO_LINE_ROW_HEIGHT,
                    isDefault: card.Player.Profile.IsBot));
            }

            rows.Add(ShownRow.GuestProfile(
                _game.Text("Menu.DifficultySelect.Band.GuestProfile"),
                isDefault: likelyProfile == null || _game.IsGuestProfile(likelyProfile)));

            if (!card.IsJoining)
            {
                AddCancelRow(rows, RowPick.DONE);
                return;
            }

            if (device != null)
            {
                AddIgnoreDeviceRow(card, rows);
            }

            if (unassigned)
            {
                AddCancelRow(rows, RowPick.DROP_OUT);
            }
            else
            {
                AddDropOutRow(rows);
            }
        }

        private void AddIgnoreDeviceRow(Card card, List<ShownRow> rows)
        {
            string textKey = card.IsConfirmingIgnore
                ? "Menu.DifficultySelect.Band.ConfirmIgnoreDevice"
                : "Menu.DifficultySelect.Band.IgnoreDevice";
            rows.Add(ShownRow.SmallButton(
                key: RowId.IgnoreDevice,
                body: _game.Text(textKey),
                pick: RowPick.IGNORE_DEVICE,
                accentColor: IGNORE_COLOR,
                selectedAccentColor: Color.white));
        }

        private void BuildBotPicker(Card card, List<ShownRow> rows)
        {
            var bots = _game.Profiles
                .Where(profile => profile.IsBot)
                .OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase);
            foreach (var profile in bots)
            {
                AddProfileRow(card, rows, profile, isDefault: profile == card.Player.Profile);
            }

            AddCancelRow(rows, RowPick.DONE);
        }

        private void AddCancelRow(List<ShownRow> rows, RowPick pick)
        {
            rows.Add(ShownRow.SmallButton(
                key: RowId.Cancel,
                body: _game.Text("Menu.Common.Cancel"),
                pick: pick));
        }

        private void AddProfileRow(Card card, List<ShownRow> rows, YargProfile profile, bool isDefault)
        {
            bool isAsking = card.PendingProfileTake == profile;
            var text = ProfileRowTextFor(card, profile, isAsking);
            rows.Add(ShownRow.Profile(
                profile: profile,
                body: text.Body,
                bodyColor: isAsking ? Card.WARNING_COLOR : null,
                isDefault: isDefault,
                seatTag: text.SeatTag));
        }

        private ProfileRowText ProfileRowTextFor(Card card, YargProfile profile, bool isAsking)
        {
            if (isAsking)
            {
                return new ProfileRowText(
                    _game.Text("Menu.DifficultySelect.Band.ConfirmTakeProfile", new object[] { profile.Name }),
                    seatTag: null);
            }

            var holder = _band.FindHolder(card, profile);
            int? seat = null;
            if (holder != null && !holder.IsJoining)
            {
                seat = _band.Seating.SeatIndexOf(holder);
            }

            if (seat == null)
            {
                return new ProfileRowText(body: profile.Name, seatTag: null);
            }

            var seatTag = new SeatTagInfo(seatNumber: seat.Value + 1, ProfileBorderColors.ForProfile(profile.Id));
            return new ProfileRowText(body: profile.Name, seatTag: seatTag);
        }

        private readonly struct ProfileRowText
        {
            public ProfileRowText(string body, SeatTagInfo? seatTag)
            {
                Body = body;
                SeatTag = seatTag;
            }

            public string Body { get; }
            public SeatTagInfo? SeatTag { get; }
        }

        private void AddSongRows(Card card, List<ShownRow> rows, ReadyBlocker? blocker)
        {
            var profile = card.Player.Profile;
            if (blocker.HasValue)
            {
                bool showsReasonHere = blocker.Value.Place == ReadyBlockerPlace.SittingOutRow;
                rows.Add(ShownRow.SittingOut(
                    body: _game.Text("Menu.DifficultySelect.Band.SittingOutButton"),
                    reason: showsReasonHere ? blocker.Value.Text : null));
            }
            else
            {
                string readyKey = card.IsReady ? "Unready" : "Ready";
                rows.Add(ShownRow.ReadyButton(_game.Text($"Menu.DifficultySelect.Band.{readyKey}")));
            }

            var instruments = _band.Rules.PickerOptions(card);
            if (_band.Rules.HasPickableInstrument(card))
            {
                AddInstrumentRow(
                    card: card,
                    rows: rows,
                    profile: profile,
                    instruments: instruments,
                    blocker: blocker);
                AddScreenRow(
                    rows: rows,
                    header: _game.Text("Menu.DifficultySelect.Difficulty"),
                    body: profile.CurrentDifficulty.ToLocalizedName(),
                    screen: ScreenId.Difficulty,
                    enabled: !card.IsReady && card.Options.Difficulties.Count > 0);
            }

            string adjustments = _game.AdjustmentsSummary(
                profile: profile,
                possible: card.Options.Modifiers,
                excusable: card.Options.ExcusableModifiers,
                optionCount: out int optionCount);
            int extraLines = Mathf.Max(0, optionCount - 1);
            AddScreenRow(
                rows: rows,
                header: _game.Text("Menu.DifficultySelect.Adjustments"),
                body: adjustments,
                screen: ScreenId.Adjustments,
                enabled: !card.IsReady,
                height: CardView.TWO_LINE_ROW_HEIGHT + extraLines * MODIFIER_LINE_HEIGHT);
        }

        private void AddBandRows(Card card, List<ShownRow> rows, ReadyBlocker? blocker)
        {
            AddMicrophonesRow(card, rows, blocker);
            rows.Add(ScreenLinkRow(
                body: _game.Text("Menu.DifficultySelect.Band.Settings"),
                screen: ScreenId.Settings,
                enabled: !card.IsReady));
            AddDropOutRow(rows);
        }

        private void AddDropOutRow(List<ShownRow> rows)
        {
            rows.Add(ShownRow.SmallButton(
                key: RowId.DropOut,
                body: _game.Text("Menu.DifficultySelect.Band.DropOut"),
                pick: RowPick.DROP_OUT));
        }

        private static (string Text, Color? Color, bool Wrap) BlockerRowBody(
            string normalBody, ReadyBlocker? blocker, ReadyBlockerPlace place)
        {
            if (blocker.HasValue && blocker.Value.Place == place)
            {
                return (Text: blocker.Value.Text, Color: Card.WARNING_COLOR, Wrap: true);
            }

            return (Text: normalBody, Color: null, Wrap: false);
        }

        private (string Text, Color? Color, bool Wrap, Instrument Selected, bool HasNoteLine) InstrumentRowBody(
            Card card, ReadyBlocker? blocker)
        {
            var profile = card.Player.Profile;
            var currentInstrument = profile.CurrentInstrument;
            string displayName = _game.InstrumentDisplayName(currentInstrument, profile.GameMode);
            bool hasNoteLine = false;
            if (currentInstrument == Instrument.PartyVocals)
            {
                var vocalInfo = _band.VocalChartFor(card);
                var displayChart = vocalInfo.EffectiveChart;
                currentInstrument = displayChart.ToSourceInstrument();
                var notes = new List<string>();
                if (vocalInfo.IsFallback)
                {
                    notes.Add(_game.Text("Menu.DifficultySelect.ChartFallback"));
                }

                if (!vocalInfo.IsLeader)
                {
                    notes.Add(_game.Text(
                        key: "Menu.DifficultySelect.ChartFollowing",
                        args: new object[] { vocalInfo.FollowingName }));
                }

                hasNoteLine = notes.Count > 0;
                displayName = hasNoteLine
                    ? displayChart.ToLocalizedName() + "\n" + string.Join(" ", notes)
                    : displayChart.ToLocalizedName();
            }

            var body = BlockerRowBody(
                normalBody: displayName,
                blocker: blocker,
                place: ReadyBlockerPlace.InstrumentRow);
            return (
                Text: body.Text,
                Color: body.Color,
                Wrap: body.Wrap,
                Selected: currentInstrument,
                HasNoteLine: hasNoteLine && body.Text == displayName);
        }

        private void AddInstrumentRow(Card card, List<ShownRow> rows, YargProfile profile,
            IReadOnlyList<Instrument> instruments, ReadyBlocker? blocker)
        {
            bool showRings = _band.RingTemplateAvailable;
            float height = CardView.TWO_LINE_ROW_HEIGHT;
            if (showRings)
            {
                height += DifficultyItemRings.RingRowHeight(
                    size: DifficultyItemRings.INSTRUMENT_RING_SIZE,
                    count: instruments.Count);
            }

            var rowBody = InstrumentRowBody(card: card, blocker: blocker);
            if (rowBody.HasNoteLine)
            {
                height += CardView.WRAPPED_LINE_HEIGHT;
            }

            IReadOnlyList<Instrument> instrumentsShownInRings = null;
            if (showRings)
            {
                instrumentsShownInRings = instruments;
                if (profile.CurrentInstrument == Instrument.PartyVocals)
                {
                    var shown = new List<Instrument>(instruments);
                    int partyVocalsRingIndex = shown.IndexOf(Instrument.PartyVocals);
                    if (partyVocalsRingIndex >= 0)
                    {
                        shown[partyVocalsRingIndex] = rowBody.Selected;
                    }

                    instrumentsShownInRings = shown;
                }
            }

            rows.Add(ShownRow.InstrumentRow(
                body: rowBody.Text,
                height: height,
                enabled: !card.IsReady,
                wrapIfLong: rowBody.Wrap,
                header: _game.Text("Menu.DifficultySelect.Instrument"),
                bodyColor: rowBody.Color,
                ringInstruments: instrumentsShownInRings,
                ringSelected: rowBody.Selected,
                ringSong: _band.Songs.CurrentSong));
        }

        private void BuildPosition(Card card, List<ShownRow> rows)
        {
            rows.Add(MoveRow(card, direction: -1));
            rows.Add(MoveRow(card, direction: 1));
            AddDoneRow(rows);
        }

        private ShownRow MoveRow(Card card, int direction)
        {
            bool movedLeft = direction < 0;
            return ShownRow.Button(
                key: movedLeft ? RowId.MoveLeft : RowId.MoveRight,
                body: _game.Text(movedLeft
                    ? "Menu.DifficultySelect.Band.MoveLeft"
                    : "Menu.DifficultySelect.Band.MoveRight"),
                pick: RowPick.MoveSeat(direction),
                enabled: _band.Seating.CanMove(card, direction));
        }

        private void AddMicrophonesRow(Card card, List<ShownRow> rows, ReadyBlocker? blocker)
        {
            var player = card.Player;
            if (!card.UsesMicrophones)
            {
                return;
            }

            var rowBody = BlockerRowBody(
                normalBody: SummarizeMicrophones(player),
                blocker: blocker,
                place: ReadyBlockerPlace.MicrophonesRow);
            rows.Add(ScreenLinkRow(
                body: rowBody.Text,
                screen: ScreenId.Microphones,
                enabled: !card.IsReady,
                header: _game.Text("Menu.DifficultySelect.Band.Microphones"),
                bodyColor: rowBody.Color,
                baseHeight: CardView.TWO_LINE_ROW_HEIGHT,
                wrapIfLong: rowBody.Wrap,
                isDefault: player.IsMissingMicrophone));
        }

        private string SummarizeMicrophones(YargPlayer player)
        {
            var deviceInfo = player.DeviceInfo;
            return deviceInfo.Microphones.Count == 0
                ? _game.Text("Menu.DifficultySelect.Band.NoMicrophones")
                : _game.Text(
                    key: "Menu.DifficultySelect.Band.MicrophoneCount",
                    args: new object[] { deviceInfo.Microphones.Count });
        }

        private void BuildDifficultyPicker(Card card, List<ShownRow> rows)
        {
            var current = card.Player.Profile.CurrentDifficulty;
            foreach (var difficulty in EnumExtensions<Difficulty>.Values)
            {
                if (!card.Options.Difficulties.Contains(difficulty))
                {
                    continue;
                }

                rows.Add(ShownRow.Button(
                    key: new RowKey(RowId.Option, difficulty),
                    body: difficulty.ToLocalizedName(),
                    pick: RowPick.PickDifficulty(difficulty),
                    isCurrent: difficulty == current));
            }
        }

        private bool BuildInstrumentPicker(Card card, List<ShownRow> rows)
        {
            var profile = card.Player.Profile;
            bool isFirstScreen = card.IsAtHome;
            var instruments = _band.Rules.PickerOptions(card);
            foreach (var instrument in instruments)
            {
                if (instrument == Instrument.PartyVocals)
                {
                    AddVocalChartChoices(card, rows, isFirstScreen);
                    continue;
                }

                rows.Add(ShownRow.TwoLine(
                    key: new RowKey(RowId.Option, instrument),
                    body: _game.InstrumentLabelWithTier(_band.Songs.CurrentSong, instrument, profile.GameMode),
                    pick: RowPick.PickInstrument(instrument),
                    height: CardView.TWO_LINE_ROW_HEIGHT,
                    isDefault: instrument == profile.CurrentInstrument && !isFirstScreen));
            }

            if (instruments.Count > 0)
            {
                return true;
            }

            rows.Add(ShownRow.Label(
                body: _game.NoPlayableInstrumentsText(card.Player),
                wrapIfLong: true,
                baseHeight: CardView.TWO_LINE_ROW_HEIGHT));
            return false;
        }

        private void AddVocalChartChoices(Card card, List<ShownRow> rows, bool isFirstScreen)
        {
            var vocalInfo = _band.VocalChartFor(card);
            var leaderPreference = vocalInfo.Leader.Player.Profile.PartyVocalsChartPreference;
            var preferences = new[]
            {
                PartyVocalsChartPreference.Solo,
                PartyVocalsChartPreference.Harmony,
            };
            bool anyEnabled = false;
            foreach (var preference in preferences)
            {
                bool isLeadersPreference = preference == leaderPreference;
                if (!vocalInfo.IsLeader && !isLeadersPreference)
                {
                    continue;
                }

                bool available = _band.Rules.CanPlayChartEverySong(preference, _band.Songs);
                anyEnabled |= available;
                var requestedChart = _game.VocalChartForPreference(preference);
                rows.Add(ShownRow.TwoLine(
                    key: new RowKey(RowId.Option, preference),
                    body: _game.VocalChartLabel(_band.Songs.CurrentSong, requestedChart, available),
                    pick: RowPick.PickVocalChart(preference),
                    height: CardView.TWO_LINE_ROW_HEIGHT,
                    enabled: available,
                    isDefault: isLeadersPreference &&
                        card.Player.Profile.CurrentInstrument == Instrument.PartyVocals && !isFirstScreen));
            }

            if (!anyEnabled && !isFirstScreen)
            {
                AddDoneRow(rows);
            }
        }

        private void BuildAdjustments(Card card, List<ShownRow> rows)
        {
            var profile = card.Player.Profile;
            AddSummaryRow(
                rows: rows,
                header: _game.Text("Menu.DifficultySelect.Modifiers"),
                body: _game.ModifierSummary(profile, card.Options.Modifiers, card.Options.ExcusableModifiers),
                screen: ScreenId.Modifiers);
            if (_game.HasCardAccessibilityOptions(profile, possible: card.Options.Modifiers))
            {
                AddSummaryRow(
                    rows: rows,
                    header: _game.Text("Menu.DifficultySelect.Accessibility"),
                    body: _game.AccessibilitySummary(profile, possible: card.Options.Modifiers),
                    screen: ScreenId.Accessibility);
            }

            AddDoneRow(rows);
        }

        private void AddSummaryRow(List<ShownRow> rows, string header, string body, ScreenId screen)
        {
            int extraLines = Mathf.Max(0, body.Split('\n').Length - 1);
            AddScreenRow(
                rows: rows,
                header: header,
                body: body,
                screen: screen,
                height: CardView.TWO_LINE_ROW_HEIGHT + extraLines * MODIFIER_LINE_HEIGHT);
        }

        private void BuildModifiers(Card card, List<ShownRow> rows)
        {
            var profile = card.Player.Profile;
            foreach (var modifier in card.Options.Modifiers)
            {
                if (!_game.IsAccessibilityModifier(modifier))
                {
                    AddModifierToggle(rows, profile, modifier);
                }
            }

            if (profile.GameMode == GameMode.ProKeys)
            {
                AddScreenRow(
                    rows: rows,
                    header: _game.Text("Menu.DifficultySelect.DedicatedOpenLane"),
                    body: profile.OpenLaneDisplayType.ToLocalizedName(),
                    screen: ScreenId.OpenLane);
            }

            AddDoneRow(rows);
        }

        private void BuildAccessibility(Card card, List<ShownRow> rows)
        {
            var profile = card.Player.Profile;
            if (_game.SupportsRangeShifts(profile.GameMode))
            {
                rows.Add(ModifierToggleRow(
                    key: new RowKey(RowId.Toggle, Modifier.RangeCompress),
                    body: _game.Text("Menu.DifficultySelect.NoRangeShifts"),
                    modifier: Modifier.RangeCompress,
                    toggleOn: _game.HasNoRangeShifts(profile, possible: card.Options.Modifiers)));
            }

            foreach (var modifier in card.Options.Modifiers)
            {
                if (_game.IsAccessibilityModifier(modifier) && modifier != Modifier.RangeCompress)
                {
                    AddModifierToggle(rows, profile, modifier);
                }
            }

            AddDoneRow(rows);
        }

        private void AddModifierToggle(List<ShownRow> rows, YargProfile profile, Modifier modifier)
        {
            rows.Add(ModifierToggleRow(
                key: new RowKey(RowId.Toggle, modifier),
                body: modifier.ToLocalizedName(),
                modifier: modifier,
                toggleOn: profile.IsModifierActive(modifier)));
        }

        private void BuildOpenLane(Card card, List<ShownRow> rows)
        {
            var profile = card.Player.Profile;
            foreach (var displayType in ProfileSettingsCatalog.OPEN_LANE_DISPLAY_TYPES)
            {
                rows.Add(ShownRow.Button(
                    key: new RowKey(RowId.Option, displayType),
                    body: displayType.ToLocalizedName(),
                    pick: RowPick.PickOpenLane(displayType),
                    wrapIfLong: true,
                    isCurrent: displayType == profile.OpenLaneDisplayType));
            }
        }

        private void BuildSettings(Card card, List<ShownRow> rows)
        {
            var profile = card.Player.Profile;
            var available = CollectAvailableSettings(profile);
            AddSettingRow(card, rows, setting: ScreenId.InputMode);
            if (profile.GameMode != GameMode.Vocals)
            {
                AddScreenRow(
                    rows: rows,
                    header: _game.Text("Menu.DifficultySelect.Band.Highway"),
                    body: SummarizeHighway(profile, available),
                    screen: ScreenId.Highway);
            }

            if (available.Contains(ProfileSettingStrings.ENGINE_PRESET))
            {
                AddSettingRow(card, rows, setting: ScreenId.EnginePreset);
            }

            if (!profile.IsBot && !card.Player.IsReplay)
            {
                rows.Add(ScreenLinkRow(
                    body: _game.Text("Menu.DifficultySelect.Band.HitTiming"),
                    screen: ScreenId.HitTiming));
            }

            AddBorderColorStepper(rows, profile);
            if (available.Contains(ProfileSettingStrings.MENU_CONTROL))
            {
                rows.Add(ProfileToggleRow(
                    body: GetSettingLabel(MENU_CONTROL_LABEL),
                    setting: ProfileSetting.MenuControl,
                    toggleOn: profile.CanControlMenus));
            }

            if (!card.Player.IsReplay)
            {
                rows.Add(ScreenLinkRow(
                    body: _game.Text("Menu.DifficultySelect.Band.ChangeProfile"),
                    screen: ScreenId.ProfilePicker));
            }

            rows.Add(ScreenLinkRow(body: _game.Text("Menu.DifficultySelect.Band.Position"), screen: ScreenId.Position));
            AddDoneRow(rows);
        }

        private void BuildHitTiming(YargProfile profile, List<ShownRow> rows)
        {
            var timing = SessionTiming.For(profile.Id);
            double calibration = profile.InputCalibrationSeconds;
            string average = timing.Count == 0
                ? "—"
                : $"{timing.GetAverageOffset(calibration) * 1000:+0.0;-0.0;0.0} ms";

            rows.Add(ShownRow.Histogram(timing.RawOffsets, calibration));
            rows.Add(ShownRow.Stat(_game.Text("Menu.DifficultySelect.Band.AverageOffset"), average));
            rows.Add(ShownRow.Stat(_game.Text("Menu.DifficultySelect.Band.SessionHits"), timing.Count.ToString("N0")));
            AddNumberStepper(rows, INPUT_CALIBRATION_LABEL, StepperKind.InputCalibration,
                $"{profile.InputCalibrationMilliseconds} ms");
            rows.Add(ShownRow.Button(
                key: RowId.ClearSessionHits,
                body: _game.Text("Menu.DifficultySelect.Band.ClearSessionHits"),
                pick: RowPick.CLEAR_SESSION_HITS,
                enabled: timing.Count > 0));
            AddDoneRow(rows);
        }

        private void BuildHighway(Card card, List<ShownRow> rows)
        {
            var profile = card.Player.Profile;
            var available = CollectAvailableSettings(profile);
            AddNumberStepper(
                rows: rows,
                labelKey: NOTE_SPEED_LABEL,
                stepper: StepperKind.NoteSpeed,
                valueText: FormatSettingNumber(profile.NoteSpeed));
            AddNumberStepper(
                rows: rows,
                labelKey: HIGHWAY_LENGTH_LABEL,
                stepper: StepperKind.TrackLength,
                valueText: FormatSettingNumber(profile.HighwayLength));
            if (available.Contains(ProfileSettingStrings.HIGHWAY_PRESET))
            {
                AddSettingRow(card, rows, setting: ScreenId.HighwayPreset);
            }

            if (available.Contains(ProfileSettingStrings.THEME_SELECT))
            {
                AddSettingRow(card, rows, setting: ScreenId.NoteTheme);
            }

            if (_game.SupportsLeftyFlip(profile.GameMode))
            {
                rows.Add(ProfileToggleRow(
                    body: _game.Text("Menu.DifficultySelect.LeftyFlip"),
                    setting: ProfileSetting.LeftyFlip,
                    toggleOn: profile.LeftyFlip));
            }

            AddDoneRow(rows);
        }

        private HashSet<string> CollectAvailableSettings(YargProfile profile)
        {
            var available = new HashSet<string>();
            var modesToConsider = new[] { GameMode.Vocals, profile.GameMode };
            foreach (var mode in modesToConsider)
            {
                foreach (var (setting, _) in mode.PossibleProfileSettings())
                {
                    available.Add(setting);
                }
            }

            if (profile.IsBot)
            {
                available.ExceptWith(ProfileSettingsCatalog.BOT_IRRELEVANT_SETTINGS);
            }

            return available;
        }

        private string SummarizeHighway(YargProfile profile, HashSet<string> available)
        {
            string speedSummary = _game.Text(
                key: "Menu.DifficultySelect.Band.NoteSpeedSummary",
                args: new object[] { FormatSettingNumber(profile.NoteSpeed) });
            if (!available.Contains(ProfileSettingStrings.THEME_SELECT))
            {
                return speedSummary;
            }

            string theme = CurrentPresetName(kind: PresetKind.NoteTheme, presetId: profile.ThemePreset);
            return _game.Text("Menu.DifficultySelect.Band.HighwaySummary", new object[] { speedSummary, theme });
        }

        private static string FormatSettingNumber(float value) =>
            value.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture);

        private void AddNumberStepper(List<ShownRow> rows, string labelKey, StepperKind stepper, string valueText)
        {
            rows.Add(ShownRow.Stepper(
                key: new RowKey(RowId.Stepper, labelKey),
                header: GetSettingLabel(labelKey),
                stepper: stepper,
                stepperText: valueText));
        }

        private void AddBorderColorStepper(List<ShownRow> rows, YargProfile profile)
        {
            rows.Add(ShownRow.Stepper(
                key: new RowKey(RowId.Stepper, BORDER_COLOR_LABEL),
                header: GetSettingLabel(BORDER_COLOR_LABEL),
                stepper: StepperKind.BorderColor,
                stepperText: _game.Text($"Menu.ProfileList.BorderColors.{BorderColorKey(_game.BorderColorIndexFor(profile.Id))}")));
        }

        private static string BorderColorKey(int choice) =>
            choice switch
            {
                1 => "Orange",
                2 => "Magenta",
                3 => "Lime",
                4 => "Violet",
                5 => "Yellow",
                6 => "Red",
                7 => "Mint",
                _ => "Blue",
            };

        private void AddSettingRow(Card card, List<ShownRow> rows, ScreenId setting)
        {
            rows.Add(ScreenLinkRow(
                body: CurrentSettingLabel(card, setting),
                screen: setting,
                header: GetSettingLabel(LabelKeyOf(setting)),
                baseHeight: CardView.TWO_LINE_ROW_HEIGHT,
                wrapIfLong: true,
                allowTinyText: true));
        }

        private string CurrentSettingLabel(Card card, ScreenId setting)
        {
            var profile = card.Player.Profile;
            if (setting == ScreenId.InputMode)
            {
                return profile.GameMode.ToLocalizedName();
            }

            var (kind, presetId) = setting switch
            {
                ScreenId.EnginePreset => (PresetKind.EnginePreset, profile.EnginePreset),
                ScreenId.NoteTheme => (PresetKind.NoteTheme, profile.ThemePreset),
                ScreenId.HighwayPreset => (PresetKind.HighwayPreset, profile.HighwayPreset),
                _ => throw new ArgumentOutOfRangeException(nameof(setting), setting, null),
            };
            return CurrentPresetName(kind, presetId);
        }

        private string CurrentPresetName(PresetKind kind, Guid presetId)
        {
            var presets = _game.Presets(kind);
            foreach (var preset in presets)
            {
                if (preset.Id == presetId)
                {
                    return preset.Name;
                }
            }

            return presets.Count > 0 ? presets[0].Name : string.Empty;
        }

        private static string LabelKeyOf(ScreenId setting) => setting switch
        {
            ScreenId.InputMode => INPUT_MODE_LABEL,
            ScreenId.EnginePreset => ENGINE_PRESET_LABEL,
            ScreenId.NoteTheme => NOTE_THEME_LABEL,
            ScreenId.HighwayPreset => HIGHWAY_PRESET_LABEL,
            _ => throw new ArgumentOutOfRangeException(nameof(setting), setting, null),
        };

        private PresetKind KindOf(ScreenId setting) => setting switch
        {
            ScreenId.EnginePreset => PresetKind.EnginePreset,
            ScreenId.NoteTheme => PresetKind.NoteTheme,
            ScreenId.HighwayPreset => PresetKind.HighwayPreset,
            _ => throw new ArgumentOutOfRangeException(nameof(setting), setting, null),
        };

        private void BuildInputModeOptions(Card card, List<ShownRow> rows)
        {
            rows.Add(ShownRow.Label(body: GetSettingLabel(INPUT_MODE_LABEL), wrapIfLong: true));
            var player = card.Player;
            bool canGetMicrophone = _band.Rules.CanGetMicrophone(card);
            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                bool isCurrent = mode == player.Profile.GameMode;
                if (!player.Profile.IsBot && !isCurrent && !_game.IsModePlayable(player, mode, canGetMicrophone))
                {
                    continue;
                }

                rows.Add(ShownRow.Button(
                    key: new RowKey(RowId.Option, mode),
                    body: mode.ToLocalizedName(),
                    pick: RowPick.PickMode(mode),
                    isCurrent: isCurrent));
            }
        }

        private void BuildPresetOptions(Card card, List<ShownRow> rows, ScreenId setting)
        {
            rows.Add(ShownRow.Label(body: GetSettingLabel(LabelKeyOf(setting)), wrapIfLong: true));
            var profile = card.Player.Profile;
            var kind = KindOf(setting);
            var state = PresetStateFor(profile, setting);
            foreach (var preset in _game.Presets(kind))
            {
                if (!state.IsAllowed(preset.Id))
                {
                    continue;
                }

                rows.Add(ShownRow.Button(
                    key: new RowKey(RowId.Option, preset.Id),
                    body: preset.Name,
                    pick: RowPick.PickPreset(presetScreen: setting, preset: preset.Id),
                    wrapIfLong: true,
                    isCurrent: preset.Id == state.Current));
            }
        }

        private PresetState PresetStateFor(YargProfile profile, ScreenId setting)
        {
            return setting switch
            {
                ScreenId.EnginePreset => new PresetState(
                    current: profile.EnginePreset,
                    isAllowed: id => _game.IsEnginePresetAllowed(profile.GameMode, id)
                    ),
                ScreenId.NoteTheme => new PresetState(current: profile.ThemePreset, isAllowed: _ => true),
                ScreenId.HighwayPreset => new PresetState(current: profile.HighwayPreset, isAllowed: _ => true),
                _ => throw new ArgumentOutOfRangeException(nameof(setting), setting, null),
            };
        }

        private readonly struct PresetState
        {
            public readonly Guid Current;
            public readonly Func<Guid, bool> IsAllowed;

            public PresetState(Guid current, Func<Guid, bool> isAllowed)
            {
                Current = current;
                IsAllowed = isAllowed;
            }
        }

        private string GetSettingLabel(string key) =>
            _game.Text($"Menu.ProfileList.Tooltip.Profiles.Settings.{key}.Title");

        private bool IsFull(Card card) =>
            card.Player.DeviceInfo.MicrophoneCount >= VocalsEngineParameters.MAX_PARTY_MIC_COUNT;

        private bool IsListeningForTaps(Card card)
        {
            if (IsFull(card) || _game.ConnectedMicrophones.Count == 0)
            {
                return false;
            }

            return _band.TapOwner == card && _game.FreeMicrophoneInputs().Count > 0;
        }

        private void BuildMicrophones(Card card, List<ShownRow> rows)
        {
            string prompt = ChoosePrompt(card);
            if (prompt != null)
            {
                rows.Add(ShownRow.Label(body: prompt, wrapIfLong: true));
            }

            foreach (var device in card.Player.DeviceInfo.Microphones)
            {
                AddHeldRow(card, rows, device);
            }

            rows.Add(ShownRow.Button(
                key: RowId.Done,
                body: _game.Text("Menu.DifficultySelect.Done"),
                pick: RowPick.DONE,
                isDefault: card.Player.DeviceInfo.HasMicrophoneAssigned));
        }

        private string ChoosePrompt(Card card)
        {
            if (IsFull(card))
            {
                return _game.Text("Menu.DifficultySelect.PartyMicLimit");
            }

            if (_game.ConnectedMicrophones.Count == 0)
            {
                return _game.Text("Menu.DifficultySelect.Band.NoMicrophonesConnected");
            }

            if (IsListeningForTaps(card))
            {
                return _game.Text("Menu.DifficultySelect.Band.TapMicrophone");
            }

            bool playerHasMicrophones = card.Player.DeviceInfo.MicrophoneCount > 0;
            bool thisCardIsTapOwner = _band.TapOwner == card;
            if (playerHasMicrophones || thisCardIsTapOwner)
            {
                return null;
            }

            return _game.Text("Menu.DifficultySelect.Band.OtherPlayerAddingMicrophones");
        }

        private void AddHeldRow(Card card, List<ShownRow> rows, MicDevice device)
        {
            string name = FormatName(card, device.DisplayName, device.Id);
            bool isAsking = card.PendingMicRemoval == device;
            rows.Add(ShownRow.Meter(
                mic: device,
                body: isAsking ? ConfirmRemoveText(name) : name,
                bodyColor: isAsking ? Card.WARNING_COLOR : null));
        }

        private string ConfirmRemoveText(string micName) =>
            _game.Text("Menu.DifficultySelect.Band.ConfirmRemoveMicrophone", new object[] { micName });

        private string FormatName(Card card, string displayName, MicId id)
        {
            string raw = HasSiblingChannel(card, id)
                ? displayName
                : id.BaseName;
            return _game.DisplayMicName(raw, id);
        }

        private bool HasSiblingChannel(Card card, MicId id)
        {
            foreach (var device in card.Player.DeviceInfo.Microphones)
            {
                if (IsSiblingChannel(device.Id, id))
                {
                    return true;
                }
            }

            foreach (var saved in card.Player.DeviceInfo.UnresolvedMicrophones)
            {
                if (IsSiblingChannel(saved.Id, id))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsSiblingChannel(MicId candidate, MicId id) =>
            candidate.Channel != id.Channel && MicMetering.IsSameDevice(candidate, id);

        private static ShownRow ModifierToggleRow(RowKey key, string body, Modifier modifier, bool toggleOn) =>
            ShownRow.Toggle(
                key: key,
                body: body,
                pick: RowPick.ToggleModifier(modifier),
                toggleOn: toggleOn);

        private static ShownRow ProfileToggleRow(string body, ProfileSetting setting, bool toggleOn) =>
            ShownRow.Toggle(
                key: new RowKey(RowId.Toggle, setting),
                body: body,
                pick: RowPick.ToggleSetting(setting),
                toggleOn: toggleOn);
    }

}
