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
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Builds the current screen of one card as data: the screen's header and rows for a card,
    /// written through the band and the outside surface, with no other writes — applying a pick is
    /// the card's job. Setting availability is collected across the card's current mode and Vocals.
    /// </summary>
    internal sealed class ScreenRows
    {
        private const float MODIFIER_LINE_HEIGHT = 34f;
        private static readonly Color IGNORE_COLOR = new Color32(0xFF, 0x8C, 0x1A, 0xFF);
        private const string INPUT_MODE_LABEL = "InputMode";
        private const string NOTE_SPEED_LABEL = "NoteSpeed";
        private const string HIGHWAY_LENGTH_LABEL = "HighwayLength";
        private const string BORDER_COLOR_LABEL = "BorderColor";
        private const string MENU_CONTROL_LABEL = "MenuControl";
        private const string LEFTY_FLIP_LABEL = "LeftyFlip";
        private const string ENGINE_PRESET_LABEL = "EnginePreset";
        private const string NOTE_THEME_LABEL = "NoteTheme";
        private const string HIGHWAY_PRESET_LABEL = "HighwayPreset";

        private readonly BandOutside _outside;
        private readonly Band _band;

        public ScreenRows(BandOutside outside, Band band)
        {
            _outside = outside;
            _band = band;
        }

        public ShownScreen For(Card card)
        {
            var rows = new List<ShownRow>();
            switch (card.Screen)
            {
                case ScreenId.ProfilePicker:
                    BuildProfilePicker(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.BotPicker:
                    BuildBotPicker(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.Main:
                    BuildMain(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.Difficulty:
                    BuildDifficultyPicker(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.Instrument:
                    if (!BuildInstrumentPicker(
                        card: card,
                        rows: rows) && card.IsAtHome)
                    {
                        AddBandRows(
                            card: card,
                            rows: rows,
                            blocker: null);
                    }

                    break;
                case ScreenId.Adjustments:
                    BuildAdjustments(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.Modifiers:
                    BuildModifiers(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.Accessibility:
                    BuildAccessibility(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.OpenLane:
                    BuildOpenLane(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.SittingOut:
                    BuildSittingOut(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.Position:
                    BuildPosition(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.Settings:
                    BuildSettings(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.Highway:
                    BuildHighway(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.Microphones:
                    BuildMicrophones(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.InputMode:
                    BuildInputModeOptions(
                        card: card,
                        rows: rows);
                    break;
                case ScreenId.EnginePreset:
                    BuildPresetOptions(
                        card: card,
                        rows: rows,
                        setting: ScreenId.EnginePreset);
                    break;
                case ScreenId.NoteTheme:
                    BuildPresetOptions(
                        card: card,
                        rows: rows,
                        setting: ScreenId.NoteTheme);
                    break;
                case ScreenId.HighwayPreset:
                    BuildPresetOptions(
                        card: card,
                        rows: rows,
                        setting: ScreenId.HighwayPreset);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(card), card.Screen, null);
            }

            return new ShownScreen
            {
                Screen = card.Screen,
                Header = BuildHeader(card),
                Rows = rows,
                DefaultRow = FirstDefaultRow(rows),
                IsCollapsed = card.IsCollapsed,
            };
        }

        internal static void ApplyPreset(ScreenId setting, YargProfile target, Guid presetId)
        {
            switch (setting)
            {
                case ScreenId.EnginePreset:
                    target.EnginePreset = presetId;
                    break;
                case ScreenId.NoteTheme:
                    target.ThemePreset = presetId;
                    break;
                case ScreenId.HighwayPreset:
                    target.HighwayPreset = presetId;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(setting), setting, null);
            }
        }

        private ShownHeader BuildHeader(Card card)
        {
            return card.Screen switch
            {
                ScreenId.ProfilePicker => new ShownHeader
                {
                    Heading = _outside.Text("Menu.DifficultySelect.Band.ChooseProfile"),
                },
                ScreenId.BotPicker => new ShownHeader
                {
                    Heading = _outside.Text("Menu.ProfileList.Bots"),
                },
                _ => new ShownHeader
                {
                    Profile = card.Player.Profile,
                    IsReady = card.IsReady,
                },
            };
        }

        private static RowKey? FirstDefaultRow(List<ShownRow> rows)
        {
            foreach (var row in rows)
            {
                if (row.IsCurrent || row.IsDefault)
                {
                    return row.Key;
                }
            }

            return null;
        }

        private ShownRow ScreenLinkRow(RowKey? key, string body, ScreenId screen, bool enabled = true,
            string header = null, Color? bodyColor = null, float? baseHeight = null, bool wrapIfLong = false,
            bool isDefault = false, bool allowTinyText = false)
        {
            return new ShownRow
            {
                Key = key,
                Kind = RowKind.Button,
                Pick = PickKind.PushScreen,
                TargetScreen = screen,
                Header = header,
                Body = body,
                BodyColor = bodyColor,
                IsEnabled = enabled,
                IsDefault = isDefault,
                AllowTinyText = allowTinyText,
                BaseHeight = baseHeight,
                WrapIfLong = wrapIfLong,
            };
        }

        private void AddScreenRow(List<ShownRow> rows, string header, string body, ScreenId screen,
            bool enabled = true, float height = CardView.TWO_LINE_ROW_HEIGHT)
        {
            rows.Add(ScreenLinkRow(
                key: RowKey.LinkTo(screen),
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
                body: _outside.Text("Menu.DifficultySelect.Done"),
                pick: PickKind.PopDone));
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
                AddSongRows(
                    card: card,
                    rows: rows,
                    blocker: blocker);
            }

            AddBandRows(
                card: card,
                rows: rows,
                blocker: blocker);
        }

        private void BuildSittingOut(Card card, List<ShownRow> rows)
        {
            var row = ShownRow.Button(
                key: RowId.SittingOut,
                body: _outside.Text("Menu.DifficultySelect.Band.SittingOut"),
                pick: PickKind.PushScreen,
                enabled: !_band.IsInstrumentLocked(card));
            row.TargetScreen = ScreenId.Instrument;
            rows.Add(row);
        }

        private void BuildProfilePicker(Card card, List<ShownRow> rows)
        {
            var device = card.JoinDevice;
            if (device != null)
            {
                rows.Add(ShownRow.Label(device.displayName));
            }

            var choosable = _band.ChoosableProfiles(card);
            foreach (var profile in choosable
                .Where(profile => !profile.IsBot)
                .OrderByDescending(profile => profile.LastUsed)
                .ThenBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                AddProfileRow(
                    card: card,
                    rows: rows,
                    profile: profile,
                    pick: PickKind.PickProfile);
            }

            int botCount = choosable.Count(profile => profile.IsBot);
            if (botCount > 0)
            {
                string available = _outside.Text(
                    key: "Menu.DifficultySelect.Band.BotsAvailable",
                    args: new object[] { botCount });
                rows.Add(ScreenLinkRow(
                    key: RowKey.LinkTo(ScreenId.BotPicker),
                    body: available,
                    screen: ScreenId.BotPicker,
                    header: _outside.Text("Menu.ProfileList.Bots"),
                    baseHeight: CardView.TWO_LINE_ROW_HEIGHT,
                    isDefault: card.Player.Profile.IsBot));
            }

            if (device != null)
            {
                AddIgnoreDeviceRow(rows);
            }

            AddDropOutRow(rows);
        }

        private void AddIgnoreDeviceRow(List<ShownRow> rows)
        {
            rows.Add(ShownRow.SmallButton(
                key: RowId.IgnoreDevice,
                body: _outside.Text("Menu.DifficultySelect.Band.IgnoreDevice"),
                pick: PickKind.IgnoreDevice,
                accentColor: IGNORE_COLOR,
                selectedAccentColor: Color.white));
        }

        private void BuildBotPicker(Card card, List<ShownRow> rows)
        {
            foreach (var profile in _band.ChoosableBots(card)
                .OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                AddProfileRow(
                    card: card,
                    rows: rows,
                    profile: profile,
                    pick: PickKind.PickBot);
            }

            rows.Add(ShownRow.SmallButton(
                key: RowId.Cancel,
                body: _outside.Text("Menu.Common.Cancel"),
                pick: PickKind.PopDone));
        }

        private void AddProfileRow(Card card, List<ShownRow> rows, YargProfile profile, PickKind pick)
        {
            rows.Add(ShownRow.Profile(
                profile: profile,
                pick: pick,
                isDefault: profile == card.Player.Profile));
        }

        private void AddSongRows(Card card, List<ShownRow> rows, ReadyBlocker? blocker)
        {
            var profile = card.Player.Profile;
            bool blockerBelongsOnTopLabel =
                blocker.HasValue && blocker.Value.Place == ReadyBlockerPlace.TopLabel;
            if (blockerBelongsOnTopLabel)
            {
                rows.Add(ShownRow.Label(
                    body: blocker.Value.Text,
                    bodyColor: Card.WARNING_COLOR,
                    wrapIfLong: true));
            }
            else if (!blocker.HasValue)
            {
                AddMissingMicrophonesWarning(
                    card: card,
                    rows: rows);
                string readyKey = card.IsReady ? "Unready" : "Ready";
                rows.Add(ShownRow.ReadyButton(_outside.Text($"Menu.DifficultySelect.Band.{readyKey}")));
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
                    header: _outside.Text("Menu.DifficultySelect.Difficulty"),
                    body: profile.CurrentDifficulty.ToLocalizedName(),
                    screen: ScreenId.Difficulty,
                    enabled: !card.IsReady && card.Options.Difficulties.Count > 0);
            }

            string adjustments = _outside.AdjustmentsSummary(
                profile: profile,
                possible: card.Options.Modifiers,
                excusable: card.Options.ExcusableModifiers,
                optionCount: out int optionCount);
            int extraLines = Mathf.Max(0, optionCount - 1);
            AddScreenRow(
                rows: rows,
                header: _outside.Text("Menu.DifficultySelect.Adjustments"),
                body: adjustments,
                screen: ScreenId.Adjustments,
                enabled: !card.IsReady,
                height: CardView.TWO_LINE_ROW_HEIGHT + extraLines * MODIFIER_LINE_HEIGHT);
        }

        private void AddMissingMicrophonesWarning(Card card, List<ShownRow> rows)
        {
            var devices = card.Player.DeviceInfo;
            if (!card.UsesMicrophones || devices.UnresolvedMicrophones.Count == 0)
            {
                return;
            }

            int boundCount = devices.Microphones.Count;
            int totalCount = boundCount + devices.UnresolvedMicrophones.Count;
            var missingList = string.Join(", ", devices.UnresolvedMicrophones.Select(mic => mic.Name));
            string warning = _outside.Text(
                key: "Menu.DifficultySelect.WarningMissingBoundMicrophones",
                args: new object[] { boundCount, totalCount, missingList });
            rows.Add(ShownRow.Label(
                body: warning,
                bodyColor: Card.WARNING_COLOR));
        }

        private void AddBandRows(Card card, List<ShownRow> rows, ReadyBlocker? blocker)
        {
            AddMicrophonesRow(
                card: card,
                rows: rows,
                blocker: blocker);
            rows.Add(ScreenLinkRow(
                key: RowKey.LinkTo(ScreenId.Settings),
                body: _outside.Text("Menu.DifficultySelect.Band.Settings"),
                screen: ScreenId.Settings,
                enabled: !card.IsReady));
            AddDropOutRow(rows);
        }

        private void AddDropOutRow(List<ShownRow> rows)
        {
            rows.Add(ShownRow.SmallButton(
                key: RowId.DropOut,
                body: _outside.Text("Menu.DifficultySelect.Band.DropOut"),
                pick: PickKind.DropOut));
        }

        private static (string Text, Color? Color, bool Wrap) BlockerRowBody(
            string normalBody, ReadyBlocker? blocker, ReadyBlockerPlace place)
        {
            if (blocker.HasValue && blocker.Value.Place == place)
            {
                return (
                    Text: blocker.Value.Text,
                    Color: Card.WARNING_COLOR,
                    Wrap: true);
            }

            return (Text: normalBody, Color: null, Wrap: false);
        }

        private (string Text, Color? Color, bool Wrap, Instrument Selected) InstrumentRowBody(
            Card card, ReadyBlocker? blocker)
        {
            var profile = card.Player.Profile;
            var currentInstrument = profile.CurrentInstrument;
            string displayName = _outside.InstrumentDisplayName(
                instrument: currentInstrument,
                mode: profile.GameMode);
            if (currentInstrument == Instrument.PartyVocals)
            {
                var vocalInfo = _band.VocalChartFor(card);
                var displayChart = vocalInfo.EffectiveChart;
                currentInstrument = displayChart.ToSourceInstrument();
                displayName = displayChart.ToLocalizedName();
                if (vocalInfo.IsFallback)
                {
                    displayName += " " + _outside.Text("Menu.DifficultySelect.ChartFallback");
                }

                if (!vocalInfo.IsLeader)
                {
                    displayName += " " + _outside.Text(
                        key: "Menu.DifficultySelect.ChartFollowing",
                        args: new object[] { vocalInfo.FollowingName });
                }
            }

            var body = BlockerRowBody(
                normalBody: displayName,
                blocker: blocker,
                place: ReadyBlockerPlace.InstrumentRow);
            return (
                Text: body.Text,
                Color: body.Color,
                Wrap: body.Wrap,
                Selected: currentInstrument);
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

            var rowBody = InstrumentRowBody(
                card: card,
                blocker: blocker);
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
                key: RowKey.LinkTo(ScreenId.Instrument),
                body: rowBody.Text,
                height: height,
                enabled: !card.IsReady,
                wrapIfLong: rowBody.Wrap,
                header: _outside.Text("Menu.DifficultySelect.Instrument"),
                bodyColor: rowBody.Color,
                ringInstruments: instrumentsShownInRings,
                ringSelected: rowBody.Selected,
                ringSong: _band.Songs.CurrentSong));
        }

        private void BuildPosition(Card card, List<ShownRow> rows)
        {
            rows.Add(MoveRow(
                card: card,
                direction: -1));
            rows.Add(MoveRow(
                card: card,
                direction: 1));
            AddDoneRow(rows);
        }

        private ShownRow MoveRow(Card card, int direction)
        {
            bool movedLeft = direction < 0;
            return ShownRow.Button(
                key: movedLeft ? RowId.MoveLeft : RowId.MoveRight,
                body: _outside.Text(movedLeft
                    ? "Menu.DifficultySelect.Band.MoveLeft"
                    : "Menu.DifficultySelect.Band.MoveRight"),
                pick: PickKind.MoveSeat,
                enabled: _band.CanMoveSeat(
                    card: card,
                    direction: direction),
                builtDirection: direction);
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
                key: RowKey.LinkTo(ScreenId.Microphones),
                body: rowBody.Text,
                screen: ScreenId.Microphones,
                enabled: !card.IsReady,
                header: _outside.Text("Menu.DifficultySelect.Band.Microphones"),
                bodyColor: rowBody.Color,
                baseHeight: CardView.TWO_LINE_ROW_HEIGHT,
                wrapIfLong: rowBody.Wrap,
                isDefault: player.IsMissingMicrophone));
        }

        private string SummarizeMicrophones(YargPlayer player)
        {
            var deviceInfo = player.DeviceInfo;
            return deviceInfo.Microphones.Count == 0
                ? _outside.Text("Menu.DifficultySelect.Band.NoMicrophones")
                : _outside.Text(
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

                var row = ShownRow.TwoLine(
                    key: new RowKey(RowId.Option, difficulty),
                    body: difficulty.ToLocalizedName(),
                    height: CardView.TWO_LINE_ROW_HEIGHT,
                    isCurrent: difficulty == current);
                row.Pick = PickKind.PickDifficulty;
                row.TargetDifficulty = difficulty;
                rows.Add(row);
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
                    AddVocalChartChoices(
                        card: card,
                        rows: rows,
                        isFirstScreen: isFirstScreen);
                    continue;
                }

                var row = ShownRow.TwoLine(
                    key: new RowKey(RowId.Option, instrument),
                    body: _outside.InstrumentLabelWithTier(
                        song: _band.Songs.CurrentSong,
                        instrument: instrument,
                        mode: profile.GameMode),
                    height: CardView.TWO_LINE_ROW_HEIGHT,
                    isDefault: instrument == profile.CurrentInstrument && !isFirstScreen);
                row.Pick = PickKind.PickInstrument;
                row.TargetInstrument = instrument;
                rows.Add(row);
            }

            if (instruments.Count > 0)
            {
                return true;
            }

            rows.Add(ShownRow.Label(
                body: _outside.NoPlayableInstrumentsText(card.Player),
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
            foreach (var preference in preferences)
            {
                bool isLeadersPreference = preference == leaderPreference;
                if (!vocalInfo.IsLeader && !isLeadersPreference)
                {
                    continue;
                }

                bool available = _band.Rules.CanPlayChartEverySong(
                    preference: preference,
                    songs: _band.Songs);
                var requestedChart = _outside.VocalChartForPreference(preference);
                var row = ShownRow.TwoLine(
                    key: new RowKey(RowId.Option, preference),
                    body: _outside.VocalChartLabel(
                        song: _band.Songs.CurrentSong,
                        chart: requestedChart,
                        available: available),
                    height: CardView.TWO_LINE_ROW_HEIGHT,
                    enabled: available,
                    isDefault: isLeadersPreference &&
                        card.Player.Profile.CurrentInstrument == Instrument.PartyVocals && !isFirstScreen);
                row.Pick = PickKind.PickVocalChart;
                row.TargetChart = preference;
                rows.Add(row);
            }
        }

        private void BuildAdjustments(Card card, List<ShownRow> rows)
        {
            var profile = card.Player.Profile;
            AddScreenRow(
                rows: rows,
                header: _outside.Text("Menu.DifficultySelect.Modifiers"),
                body: _outside.ModifierSummary(
                    profile: profile,
                    possible: card.Options.Modifiers,
                    excusable: card.Options.ExcusableModifiers),
                screen: ScreenId.Modifiers);
            if (_outside.HasCardAccessibilityOptions(
                profile: profile,
                possible: card.Options.Modifiers))
            {
                AddScreenRow(
                    rows: rows,
                    header: _outside.Text("Menu.DifficultySelect.Accessibility"),
                    body: _outside.AccessibilitySummary(
                        profile: profile,
                        possible: card.Options.Modifiers),
                    screen: ScreenId.Accessibility);
            }

            AddDoneRow(rows);
        }

        private void BuildModifiers(Card card, List<ShownRow> rows)
        {
            var profile = card.Player.Profile;
            foreach (var modifier in card.Options.Modifiers)
            {
                if (!_outside.IsAccessibilityModifier(modifier))
                {
                    AddModifierToggle(
                        rows: rows,
                        profile: profile,
                        modifier: modifier);
                }
            }

            if (profile.GameMode == GameMode.ProKeys)
            {
                AddScreenRow(
                    rows: rows,
                    header: _outside.Text("Menu.DifficultySelect.DedicatedOpenLane"),
                    body: profile.OpenLaneDisplayType.ToLocalizedName(),
                    screen: ScreenId.OpenLane);
            }

            AddDoneRow(rows);
        }

        private void BuildAccessibility(Card card, List<ShownRow> rows)
        {
            var profile = card.Player.Profile;
            if (_outside.SupportsRangeShifts(profile.GameMode))
            {
                rows.Add(ModifierToggleRow(
                    key: new RowKey(RowId.Toggle, Modifier.RangeCompress),
                    body: _outside.Text("Menu.DifficultySelect.NoRangeShifts"),
                    modifier: Modifier.RangeCompress,
                    toggleOn: _outside.HasNoRangeShifts(
                        profile: profile,
                        possible: card.Options.Modifiers)));
            }

            foreach (var modifier in card.Options.Modifiers)
            {
                if (_outside.IsAccessibilityModifier(modifier) && modifier != Modifier.RangeCompress)
                {
                    AddModifierToggle(
                        rows: rows,
                        profile: profile,
                        modifier: modifier);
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
                var row = ShownRow.Button(
                    key: new RowKey(RowId.Option, displayType),
                    body: displayType.ToLocalizedName(),
                    pick: PickKind.PickOpenLane,
                    wrapIfLong: true,
                    isCurrent: displayType == profile.OpenLaneDisplayType);
                row.TargetOpenLane = displayType;
                rows.Add(row);
            }
        }

        private void BuildSettings(Card card, List<ShownRow> rows)
        {
            var profile = card.Player.Profile;
            var available = CollectAvailableSettings(profile);
            AddSettingRow(
                card: card,
                rows: rows,
                setting: ScreenId.InputMode);
            if (profile.GameMode != GameMode.Vocals)
            {
                AddScreenRow(
                    rows: rows,
                    header: _outside.Text("Menu.DifficultySelect.Band.Highway"),
                    body: SummarizeHighway(
                        profile: profile,
                        available: available),
                    screen: ScreenId.Highway);
            }

            if (available.Contains(ProfileSettingStrings.ENGINE_PRESET))
            {
                AddSettingRow(
                    card: card,
                    rows: rows,
                    setting: ScreenId.EnginePreset);
            }

            AddBorderColorStepper(
                rows: rows,
                profile: profile);
            if (available.Contains(ProfileSettingStrings.MENU_CONTROL))
            {
                rows.Add(ProfileToggleRow(
                    key: new RowKey(RowId.Toggle, MENU_CONTROL_LABEL),
                    body: GetSettingLabel(MENU_CONTROL_LABEL),
                    settingKey: MENU_CONTROL_LABEL,
                    toggleOn: profile.CanControlMenus));
            }

            rows.Add(ScreenLinkRow(
                key: RowKey.LinkTo(ScreenId.Position),
                body: _outside.Text("Menu.DifficultySelect.Band.Position"),
                screen: ScreenId.Position));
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
                valueText: FormatSettingNumber(profile.NoteSpeed),
                step: ProfileSettingsCatalog.NOTE_SPEED_STEP,
                min: ProfileSettingsCatalog.NOTE_SPEED_MIN,
                max: ProfileSettingsCatalog.NOTE_SPEED_MAX);
            AddNumberStepper(
                rows: rows,
                labelKey: HIGHWAY_LENGTH_LABEL,
                stepper: StepperKind.TrackLength,
                valueText: FormatSettingNumber(profile.HighwayLength),
                step: ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP,
                min: ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP_MIN,
                max: ProfileSettingsCatalog.HIGHWAY_LENGTH_MAX);
            if (available.Contains(ProfileSettingStrings.HIGHWAY_PRESET))
            {
                AddSettingRow(
                    card: card,
                    rows: rows,
                    setting: ScreenId.HighwayPreset);
            }

            if (available.Contains(ProfileSettingStrings.THEME_SELECT))
            {
                AddSettingRow(
                    card: card,
                    rows: rows,
                    setting: ScreenId.NoteTheme);
            }

            if (_outside.SupportsLeftyFlip(profile.GameMode))
            {
                rows.Add(ProfileToggleRow(
                    key: new RowKey(RowId.Toggle, LEFTY_FLIP_LABEL),
                    body: _outside.Text("Menu.DifficultySelect.LeftyFlip"),
                    settingKey: LEFTY_FLIP_LABEL,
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
                foreach (var (setting, _) in mode.PossibleProfileSettings(new()))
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
            string speedSummary = _outside.Text(
                key: "Menu.DifficultySelect.Band.NoteSpeedSummary",
                args: new object[] { FormatSettingNumber(profile.NoteSpeed) });
            if (!available.Contains(ProfileSettingStrings.THEME_SELECT))
            {
                return speedSummary;
            }

            string theme = CurrentPresetName(
                kind: PresetKind.NoteTheme,
                presetId: profile.ThemePreset);
            return _outside.Text(
                key: "Menu.DifficultySelect.Band.HighwaySummary",
                args: new object[] { speedSummary, theme });
        }

        private static string FormatSettingNumber(float value) =>
            value.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture);

        private void AddNumberStepper(List<ShownRow> rows, string labelKey, StepperKind stepper,
            string valueText, float step, float min, float max)
        {
            rows.Add(ShownRow.Stepper(
                key: new RowKey(RowId.Stepper, labelKey),
                header: GetSettingLabel(labelKey),
                stepper: stepper,
                stepperText: valueText,
                stepperMin: min,
                stepperMax: max,
                stepperStep: step));
        }

        private void AddBorderColorStepper(List<ShownRow> rows, YargProfile profile)
        {
            rows.Add(ShownRow.Stepper(
                key: new RowKey(RowId.Stepper, BORDER_COLOR_LABEL),
                header: GetSettingLabel(BORDER_COLOR_LABEL),
                stepper: StepperKind.BorderColor,
                stepperText: _outside.Text($"Menu.ProfileList.BorderColors.{BorderColorKey(_outside.BorderColorIndexFor(profile.Id))}"),
                stepperMin: 0f,
                stepperMax: 0f,
                stepperStep: 0f));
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
                key: RowKey.LinkTo(setting),
                body: CurrentSettingLabel(
                    card: card,
                    setting: setting),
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
            return CurrentPresetName(
                kind: kind,
                presetId: presetId);
        }

        private string CurrentPresetName(PresetKind kind, Guid presetId)
        {
            foreach (var preset in _outside.Presets(kind))
            {
                if (preset.Id == presetId)
                {
                    return preset.Name;
                }
            }

            return string.Empty;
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
            rows.Add(ShownRow.Label(
                body: GetSettingLabel(INPUT_MODE_LABEL),
                wrapIfLong: true));
            var player = card.Player;
            bool canGetMicrophone = _band.Rules.CanGetMicrophone(card);
            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                bool isCurrent = mode == player.Profile.GameMode;
                if (!player.Profile.IsBot && !isCurrent && !_outside.IsModePlayable(
                    player: player,
                    mode: mode,
                    canGetMicrophone: canGetMicrophone))
                {
                    continue;
                }

                var row = ShownRow.Button(
                    key: new RowKey(RowId.Option, mode),
                    body: mode.ToLocalizedName(),
                    pick: PickKind.PickMode,
                    isCurrent: isCurrent);
                row.TargetMode = mode;
                rows.Add(row);
            }
        }

        private void BuildPresetOptions(Card card, List<ShownRow> rows, ScreenId setting)
        {
            rows.Add(ShownRow.Label(
                body: GetSettingLabel(LabelKeyOf(setting)),
                wrapIfLong: true));
            var profile = card.Player.Profile;
            var kind = KindOf(setting);
            var state = PresetStateFor(
                profile: profile,
                setting: setting);
            foreach (var preset in _outside.Presets(kind))
            {
                if (!state.IsAllowed(preset.Id))
                {
                    continue;
                }

                var row = ShownRow.Button(
                    key: new RowKey(RowId.Option, preset.Id),
                    body: preset.Name,
                    pick: PickKind.PickPreset,
                    wrapIfLong: true,
                    isCurrent: preset.Id == state.Current);
                row.TargetPreset = preset.Id;
                rows.Add(row);
            }
        }

        private PresetState PresetStateFor(YargProfile profile, ScreenId setting)
        {
            return setting switch
            {
                ScreenId.EnginePreset => new PresetState(
                    current: profile.EnginePreset,
                    isAllowed: id => _outside.IsEnginePresetAllowed(
                        mode: profile.GameMode,
                        enginePresetId: id)),
                ScreenId.NoteTheme => new PresetState(
                    current: profile.ThemePreset,
                    isAllowed: _ => true),
                ScreenId.HighwayPreset => new PresetState(
                    current: profile.HighwayPreset,
                    isAllowed: _ => true),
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
            _outside.Text($"Menu.ProfileList.Tooltip.Profiles.Settings.{key}.Title");

        private bool IsFull(Card card) =>
            card.Player.DeviceInfo.MicrophoneCount >= VocalsEngineParameters.MAX_PARTY_MIC_COUNT;

        private bool IsListeningForTaps(Card card)
        {
            if (IsFull(card) || _outside.ConnectedMicrophones.Count == 0)
            {
                return false;
            }

            return _band.TapOwner == card && _outside.FreeMicrophoneInputs().Count > 0;
        }

        private void BuildMicrophones(Card card, List<ShownRow> rows)
        {
            string prompt = ChoosePrompt(card);
            if (prompt != null)
            {
                rows.Add(ShownRow.Label(
                    body: prompt,
                    wrapIfLong: true));
            }

            foreach (var device in card.Player.DeviceInfo.Microphones)
            {
                AddHeldRow(
                    card: card,
                    rows: rows,
                    device: device);
            }

            foreach (var saved in card.Player.DeviceInfo.UnresolvedMicrophones)
            {
                AddMissingRow(
                    card: card,
                    rows: rows,
                    saved: saved);
            }

            if (card.PendingMicRemoval != null && !HasMicRow(
                rows: rows,
                mic: card.PendingMicRemoval))
            {
                card.ClearPendingMicRemoval();
            }

            var doneRow = ShownRow.Button(
                key: RowId.Done,
                body: _outside.Text("Menu.DifficultySelect.Done"),
                pick: PickKind.PopDone,
                isDefault: card.Player.DeviceInfo.HasMicrophoneAssigned);
            rows.Add(doneRow);
        }

        private static bool HasMicRow(List<ShownRow> rows, object mic)
        {
            foreach (var row in rows)
            {
                if (row.Key is RowKey key && key.Id == RowId.Microphone && Equals(key.Item, mic))
                {
                    return true;
                }
            }

            return false;
        }

        private string ChoosePrompt(Card card)
        {
            if (IsFull(card))
            {
                return _outside.Text("Menu.DifficultySelect.PartyMicLimit");
            }

            if (_outside.ConnectedMicrophones.Count == 0)
            {
                return _outside.Text("Menu.DifficultySelect.Band.NoMicrophonesConnected");
            }

            if (IsListeningForTaps(card))
            {
                return _outside.Text("Menu.DifficultySelect.Band.TapMicrophone");
            }

            var deviceInfo = card.Player.DeviceInfo;
            bool playerHasMicrophones =
                deviceInfo.MicrophoneCount > 0 || deviceInfo.UnresolvedMicrophones.Count > 0;
            bool thisCardIsTapOwner = _band.TapOwner == card;
            if (playerHasMicrophones || thisCardIsTapOwner)
            {
                return null;
            }

            return _outside.Text("Menu.DifficultySelect.Band.OtherPlayerAddingMicrophones");
        }

        private void AddHeldRow(Card card, List<ShownRow> rows, MicDevice device)
        {
            string name = FormatName(
                card: card,
                displayName: device.DisplayName,
                id: device.Id);
            bool isAsking = IsAskingToRemove(
                card: card,
                mic: device);
            rows.Add(ShownRow.Meter(
                key: new RowKey(RowId.Microphone, device),
                body: isAsking
                    ? _outside.Text(
                        key: "Menu.DifficultySelect.Band.ConfirmRemoveMicrophone",
                        args: new object[] { name })
                    : name,
                mic: device,
                isWarning: isAsking,
                bodyColor: isAsking ? Card.WARNING_COLOR : null));
        }

        private void AddMissingRow(Card card, List<ShownRow> rows, SerializedMic saved)
        {
            string name = FormatName(
                card: card,
                displayName: saved.Name,
                id: saved.Id);
            bool isAsking = IsAskingToRemove(
                card: card,
                mic: saved);
            var row = ShownRow.Button(
                key: new RowKey(RowId.Microphone, saved),
                body: isAsking
                    ? _outside.Text(
                        key: "Menu.DifficultySelect.Band.ConfirmRemoveMicrophone",
                        args: new object[] { name })
                    : name,
                pick: PickKind.RemoveMic,
                header: _outside.Text("Menu.DifficultySelect.Band.MissingMicrophone"),
                bodyColor: isAsking ? Card.WARNING_COLOR : null,
                wrapIfLong: true,
                isWarning: isAsking);
            row.TargetMic = saved;
            rows.Add(row);
        }

        private static bool IsAskingToRemove(Card card, object mic) =>
            Equals(card.PendingMicRemoval, mic);

        private string FormatName(Card card, string displayName, MicId id)
        {
            string raw = HasSiblingChannel(
                card: card,
                id: id)
                ? displayName
                : id.BaseName;
            return _outside.DisplayMicName(
                rawName: raw,
                micId: id);
        }

        private bool HasSiblingChannel(Card card, MicId id)
        {
            foreach (var device in card.Player.DeviceInfo.Microphones)
            {
                if (IsSiblingChannel(
                    candidate: device.Id,
                    id: id))
                {
                    return true;
                }
            }

            foreach (var saved in card.Player.DeviceInfo.UnresolvedMicrophones)
            {
                if (IsSiblingChannel(
                    candidate: saved.Id,
                    id: id))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsSiblingChannel(MicId candidate, MicId id) =>
            candidate.Channel != id.Channel && MicMetering.IsSameDevice(candidate, id);

        private static ShownRow ModifierToggleRow(RowKey key, string body, Modifier modifier, bool toggleOn)
        {
            var row = ShownRow.Toggle(
                key: key,
                body: body,
                toggleOn: toggleOn);
            row.Pick = PickKind.ToggleModifier;
            row.TargetModifier = modifier;
            return row;
        }

        private static ShownRow ProfileToggleRow(RowKey key, string body, string settingKey, bool toggleOn)
        {
            var row = ShownRow.Toggle(
                key: key,
                body: body,
                toggleOn: toggleOn);
            row.Pick = PickKind.ToggleSetting;
            row.SettingKey = settingKey;
            return row;
        }
    }

}
