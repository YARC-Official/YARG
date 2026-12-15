using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Extensions;
using YARG.Assets.Script.Helpers;
using YARG.Core.Engine.Vocals;
using YARG.Core.Game;
using YARG.Helpers.Extensions;
using YARG.Input;
using YARG.Core.Audio;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Menu.MusicLibrary;
using YARG.Menu.ProfileList;
using YARG.Player;
using YARG.Settings.Customization;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Builds the current screen of one card as data: the screen's header and rows for a bound card info,
    /// with no writes — applying a pick is the card handler's job. Setting availability is collected across
    /// the card's current mode and Vocals (see CollectAvailableSettings).
    /// </summary>
    internal sealed class ScreenBuilder
    {
        private const float MODIFIER_LINE_HEIGHT = 34f;
        private static readonly Color IGNORE_COLOR = new Color32(0xFF, 0x8C, 0x1A, 0xFF);
        private const string KEY_PREFIX = "Menu.DifficultySelect.Band";
        private const string SETTING_LABEL_PREFIX = "Menu.ProfileList.Tooltip.Profiles.Settings";
        private const string INPUT_MODE_LABEL = "InputMode";
        private const string NOTE_SPEED_LABEL = "NoteSpeed";
        private const string HIGHWAY_LENGTH_LABEL = "HighwayLength";
        private const string BORDER_COLOR_LABEL = "BorderColor";
        private const string MENU_CONTROL_LABEL = "MenuControl";
        private const string LEFTY_FLIP_LABEL = "LeftyFlip";
        private const string ENGINE_PRESET_LABEL = "EnginePreset";
        private const string NOTE_THEME_LABEL = "NoteTheme";
        private const string HIGHWAY_PRESET_LABEL = "HighwayPreset";
        private const int STEP_PRECISION_DIGITS = 3;

        private readonly StripSession _session;
        private readonly CardState _model;
        private readonly DifficultyRing _ringTemplate;

        public ScreenBuilder(StripSession session, CardState model, DifficultyRing ringTemplate)
        {
            _session = session;
            _model = model;
            _ringTemplate = ringTemplate;
        }

        public ScreenContent Build(CardInfo info)
        {
            var rows = new List<RowInfo>();
            switch (info.Screen)
            {
                case Screen.ProfilePicker:
                    BuildProfilePicker(rows);
                    break;
                case Screen.BotPicker:
                    BuildBotPicker(rows);
                    break;
                case Screen.Main:
                    BuildMain(rows);
                    break;
                case Screen.Difficulty:
                    BuildDifficultyPicker(rows);
                    break;
                case Screen.Instrument:
                    if (!BuildInstrumentPicker(rows) && info.IsAtHome)
                    {
                        AddBandRows(rows, blocker: null);
                    }

                    break;
                case Screen.Adjustments:
                    BuildAdjustments(rows);
                    break;
                case Screen.Modifiers:
                    BuildModifiers(rows);
                    break;
                case Screen.Accessibility:
                    BuildAccessibility(rows);
                    break;
                case Screen.OpenLane:
                    BuildOpenLane(rows);
                    break;
                case Screen.SittingOut:
                    BuildSittingOut(rows);
                    break;
                case Screen.Position:
                    BuildPosition(rows);
                    break;
                case Screen.Settings:
                    BuildSettings(rows);
                    break;
                case Screen.Highway:
                    BuildHighway(rows);
                    break;
                case Screen.Microphones:
                    BuildMicrophones(rows);
                    break;
                case Screen.InputMode:
                    BuildInputModeOptions(rows);
                    break;
                case Screen.EnginePreset:
                    BuildPresetOptions(rows, Screen.EnginePreset);
                    break;
                case Screen.NoteTheme:
                    BuildPresetOptions(rows, Screen.NoteTheme);
                    break;
                case Screen.HighwayPreset:
                    BuildPresetOptions(rows, Screen.HighwayPreset);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(info), info.Screen, null);
            }

            return new ScreenContent
            {
                Screen = info.Screen,
                Header = BuildHeader(info),
                Rows = rows,
                DefaultRow = FirstDefaultRow(rows),
                IsCollapsed = info.IsCollapsed,
            };
        }

        private HeaderInfo BuildHeader(CardInfo info)
        {
            return info.Screen switch
            {
                Screen.ProfilePicker => new HeaderInfo
                {
                    Heading = Localize.Key("Menu.DifficultySelect.Band.ChooseProfile"),
                },
                Screen.BotPicker => new HeaderInfo
                {
                    Heading = Localize.Key("Menu.ProfileList.Bots"),
                },
                _ => new HeaderInfo
                {
                    Profile = _model.Player.Profile,
                    IsReady = _model.IsReady,
                },
            };
        }

        private static RowKey? FirstDefaultRow(List<RowInfo> rows)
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

        private CardInfo Info() => _session.InfoFor(_model);

        private void AddScreenRow(List<RowInfo> rows, string header, RowBody body, Screen screen,
            bool enabled = true, float height = CardPresenter.TWO_LINE_ROW_HEIGHT)
        {
            rows.Add(RowInfo.Button(
                key: RowKey.LinkTo(screen),
                body: body.Text,
                actionKind: RowActionKind.PushScreen,
                enabled: enabled,
                header: header,
                bodyColor: body.Color,
                baseHeight: height,
                wrapIfLong: body.WrapIfLong,
                targetScreen: screen));
        }

        private void AddDoneRow(List<RowInfo> rows)
        {
            rows.Add(RowInfo.Button(
                key: RowId.Done,
                body: Localize.Key("Menu.DifficultySelect.Done"),
                actionKind: RowActionKind.PopDone));
        }

        private void BuildMain(List<RowInfo> rows)
        {
            if (_model.IsCollapsed)
            {
                return;
            }

            ReadyBlocker? blocker = null;
            if (!_session.IsEverywhere)
            {
                blocker = _model.IsReady ? null : _session.ReadyRules.ReadyBlockerFor(Info());
                AddSongRows(rows, blocker);
            }

            AddBandRows(rows, blocker);
        }

        private void BuildSittingOut(List<RowInfo> rows)
        {
            rows.Add(RowInfo.Button(
                key: RowId.SittingOut,
                body: Localize.Key("Menu.DifficultySelect.Band.SittingOut"),
                actionKind: RowActionKind.PushScreen,
                enabled: !_session.InstrumentRules.IsLocked(Info()),
                targetScreen: Screen.Instrument));
        }

        private void BuildProfilePicker(List<RowInfo> rows)
        {
            var device = _model.JoinDevice;
            if (device != null)
            {
                rows.Add(RowInfo.Label(device.displayName));
            }

            var choosable = _session.ProfileRules.ChoosableProfiles(Info());
            foreach (var profile in choosable
                .Where(profile => !profile.IsBot)
                .OrderByDescending(profile => profile.LastUsed)
                .ThenBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                AddProfileRow(rows, profile, RowActionKind.PickProfile);
            }

            int botCount = choosable.Count(profile => profile.IsBot);
            if (botCount > 0)
            {
                AddBotsRow(rows, botCount);
            }

            if (device != null)
            {
                AddIgnoreDeviceRow(rows);
            }

            AddDropOutRow(rows);
        }

        private void AddBotsRow(List<RowInfo> rows, int botCount)
        {
            string available = Localize.KeyFormat("Menu.DifficultySelect.Band.BotsAvailable", botCount);
            var row = RowInfo.Button(
                key: RowKey.LinkTo(Screen.BotPicker),
                body: available,
                actionKind: RowActionKind.PushScreen,
                header: Localize.Key("Menu.ProfileList.Bots"),
                baseHeight: CardPresenter.TWO_LINE_ROW_HEIGHT,
                isDefault: _model.Player.Profile.IsBot,
                targetScreen: Screen.BotPicker);
            rows.Add(row);
        }

        private void AddIgnoreDeviceRow(List<RowInfo> rows)
        {
            rows.Add(RowInfo.SmallButton(
                key: RowId.IgnoreDevice,
                body: Localize.Key("Menu.DifficultySelect.Band.IgnoreDevice"),
                actionKind: RowActionKind.IgnoreDevice,
                accentColor: IGNORE_COLOR,
                selectedAccentColor: Color.white));
        }

        private void BuildBotPicker(List<RowInfo> rows)
        {
            foreach (var profile in _session.ProfileRules.ChoosableBots(Info())
                .OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                AddProfileRow(rows, profile, RowActionKind.PickBot);
            }

            rows.Add(RowInfo.SmallButton(
                key: RowId.Cancel,
                body: Localize.Key("Menu.Common.Cancel"),
                actionKind: RowActionKind.PopDone));
        }

        private void AddProfileRow(List<RowInfo> rows, YargProfile profile, RowActionKind actionKind)
        {
            rows.Add(RowInfo.Profile(
                profile: profile,
                actionKind: actionKind,
                isDefault: profile == _model.Player.Profile));
        }

        private void AddSongRows(List<RowInfo> rows, ReadyBlocker? blocker)
        {
            var profile = _model.Player.Profile;
            bool blockerBelongsOnTopLabel =
                blocker.HasValue && blocker.Value.Place == ReadyBlockerPlace.TopLabel;
            if (blockerBelongsOnTopLabel)
            {
                rows.Add(RowInfo.Label(
                    body: blocker.Value.Text,
                    bodyColor: CardHandler.WARNING_COLOR,
                    wrapIfLong: true));
            }
            else if (!blocker.HasValue)
            {
                AddMissingMicrophonesWarning(rows);
                string readyKey = _model.IsReady ? "Unready" : "Ready";
                var readyRow = RowInfo.ReadyButton(Localize.Key("Menu.DifficultySelect.Band", readyKey));
                rows.Add(readyRow);
            }

            var instruments = _session.InstrumentRules.PickerOptions(Info());
            if (_session.InstrumentRules.HasPickableInstrument(Info()))
            {
                AddInstrumentRow(rows, profile, instruments, blocker);

                AddScreenRow(
                    rows: rows,
                    header: Localize.Key("Menu.DifficultySelect.Difficulty"),
                    body: RowBody.Plain(profile.CurrentDifficulty.ToLocalizedName()),
                    screen: Screen.Difficulty,
                    enabled: !_model.IsReady && _model.Difficulties.Count > 0);
            }

            string adjustments = PlayerSelectionRules.BuildCardAdjustmentsSummary(
                profile: profile,
                possibleModifiers: _model.Modifiers,
                excusableModifiers: _model.ExcusableModifiers,
                optionCount: out int optionCount);
            int extraLines = Mathf.Max(0, optionCount - 1);
            AddScreenRow(
                rows: rows,
                header: Localize.Key("Menu.DifficultySelect.Adjustments"),
                body: RowBody.Plain(adjustments),
                screen: Screen.Adjustments,
                enabled: !_model.IsReady,
                height: CardPresenter.TWO_LINE_ROW_HEIGHT + extraLines * MODIFIER_LINE_HEIGHT);
        }

        private void AddMissingMicrophonesWarning(List<RowInfo> rows)
        {
            var devices = _model.Player.DeviceInfo;
            if (!_model.UsesMicrophones || devices.UnresolvedMicrophones.Count == 0)
            {
                return;
            }

            int boundCount = devices.Microphones.Count;
            int totalCount = boundCount + devices.UnresolvedMicrophones.Count;
            var missingNames = devices.UnresolvedMicrophones.Select(mic => mic.Name);
            string missingList = string.Join(", ", missingNames);
            string warning = Localize.KeyFormat(
                key: "Menu.DifficultySelect.WarningMissingBoundMicrophones",
                f1: boundCount,
                f2: totalCount,
                f3: missingList);
            rows.Add(RowInfo.Label(
                body: warning,
                bodyColor: CardHandler.WARNING_COLOR));
        }

        private void AddBandRows(List<RowInfo> rows, ReadyBlocker? blocker)
        {
            AddMicrophonesRow(rows, blocker);

            var settingsKey = RowKey.LinkTo(Screen.Settings);
            rows.Add(RowInfo.Button(
                key: settingsKey,
                body: Localize.Key("Menu.DifficultySelect.Band.Settings"),
                actionKind: RowActionKind.PushScreen,
                enabled: !_model.IsReady,
                targetScreen: Screen.Settings));

            AddDropOutRow(rows);
        }

        private void AddDropOutRow(List<RowInfo> rows)
        {
            rows.Add(RowInfo.SmallButton(
                key: RowId.DropOut,
                body: Localize.Key("Menu.DifficultySelect.Band.DropOut"),
                actionKind: RowActionKind.DropOut));
        }

        private static RowBody GetBlockerRowBody(string normalBody, ReadyBlocker? blocker,
            ReadyBlockerPlace place)
        {
            if (blocker.HasValue && blocker.Value.Place == place)
            {
                return new RowBody(
                    text: blocker.Value.Text,
                    color: CardHandler.WARNING_COLOR,
                    wrapIfLong: true);
            }

            return RowBody.Plain(normalBody);
        }

        private RowBody InstrumentRowBody(ReadyBlocker? blocker, out Instrument selectedInstrument)
        {
            var profile = _model.Player.Profile;
            var currentInstrument = profile.CurrentInstrument;
            string displayName = InstrumentLabels.GetInstrumentDisplayName(currentInstrument, profile.GameMode);

            if (currentInstrument == Instrument.PartyVocals)
            {
                var vocalInfo = _session.InstrumentRules.VocalChartInfoFor(Info());
                var displayChart = vocalInfo.EffectiveChart;

                currentInstrument = displayChart.ToSourceInstrument();
                displayName = displayChart.ToLocalizedName();

                if (vocalInfo.IsFallback)
                {
                    displayName += " " + Localize.Key("Menu.DifficultySelect.ChartFallback");
                }

                if (!vocalInfo.IsLeader)
                {
                    displayName += " " +
                        Localize.KeyFormat(
                            "Menu.DifficultySelect.ChartFollowing",
                            vocalInfo.FollowingName);
                }
            }

            selectedInstrument = currentInstrument;
            return GetBlockerRowBody(
                normalBody: displayName,
                blocker: blocker,
                place: ReadyBlockerPlace.InstrumentRow);
        }

        private void AddInstrumentRow(List<RowInfo> rows, YargProfile profile, List<Instrument> instruments,
            ReadyBlocker? blocker)
        {
            bool showRings = _ringTemplate != null;
            float height = CardPresenter.TWO_LINE_ROW_HEIGHT;
            if (showRings)
            {
                height += DifficultyItemRings.RingRowHeight(DifficultyItemRings.INSTRUMENT_RING_SIZE, instruments.Count);
            }

            var rowBody = InstrumentRowBody(
                blocker: blocker,
                selectedInstrument: out var selected);

            List<Instrument> instrumentsShownInRings = null;
            if (showRings)
            {
                instrumentsShownInRings = instruments;
                if (profile.CurrentInstrument == Instrument.PartyVocals)
                {
                    instrumentsShownInRings = new List<Instrument>(instruments);
                    int partyVocalsRingIndex = instrumentsShownInRings.IndexOf(Instrument.PartyVocals);

                    if (partyVocalsRingIndex >= 0)
                    {
                        instrumentsShownInRings[partyVocalsRingIndex] = selected;
                    }
                }
            }

            rows.Add(RowInfo.Instrument(
                key: RowKey.LinkTo(Screen.Instrument),
                body: rowBody.Text,
                height: height,
                enabled: !_model.IsReady,
                wrapIfLong: rowBody.WrapIfLong,
                header: Localize.Key("Menu.DifficultySelect.Instrument"),
                bodyColor: rowBody.Color,
                ringInstruments: instrumentsShownInRings,
                ringSelected: selected,
                ringSong: _session.CurrentSong));
        }

        private void BuildPosition(List<RowInfo> rows)
        {
            rows.Add(MoveRow(rows, direction: -1));
            rows.Add(MoveRow(rows, direction: 1));
            AddDoneRow(rows);
        }

        private RowInfo MoveRow(List<RowInfo> rows, int direction)
        {
            bool movedLeft = direction < 0;
            return RowInfo.Button(
                key: movedLeft ? RowId.MoveLeft : RowId.MoveRight,
                body: Localize.Key(movedLeft
                    ? "Menu.DifficultySelect.Band.MoveLeft"
                    : "Menu.DifficultySelect.Band.MoveRight"),
                actionKind: RowActionKind.MoveSeat,
                enabled: _session.CanMoveSeat(_model, direction));
        }

        private void AddMicrophonesRow(List<RowInfo> rows, ReadyBlocker? blocker)
        {
            var player = _model.Player;
            if (!_model.UsesMicrophones)
            {
                return;
            }

            var rowBody = GetBlockerRowBody(
                normalBody: SummarizeMicrophones(player),
                blocker: blocker,
                place: ReadyBlockerPlace.MicrophonesRow);

            var key = RowKey.LinkTo(Screen.Microphones);
            var row = RowInfo.Button(
                key: key,
                body: rowBody.Text,
                actionKind: RowActionKind.PushScreen,
                enabled: !_model.IsReady,
                header: Localize.Key("Menu.DifficultySelect.Band.Microphones"),
                bodyColor: rowBody.Color,
                baseHeight: CardPresenter.TWO_LINE_ROW_HEIGHT,
                wrapIfLong: rowBody.WrapIfLong,
                isDefault: player.IsMissingMicrophone,
                targetScreen: Screen.Microphones);
            rows.Add(row);
        }

        public static string SummarizeMicrophones(YargPlayer player)
        {
            var deviceInfo = player.DeviceInfo;
            return deviceInfo.Microphones.Count == 0
                ? Localize.Key(KEY_PREFIX, "NoMicrophones")
                : Localize.KeyFormat((KEY_PREFIX, "MicrophoneCount"), deviceInfo.Microphones.Count);
        }

        private void BuildDifficultyPicker(List<RowInfo> rows)
        {
            var current = _model.Player.Profile.CurrentDifficulty;
            foreach (var difficulty in EnumExtensions<Difficulty>.Values)
            {
                if (!_model.Difficulties.Contains(difficulty))
                {
                    continue;
                }

                rows.Add(RowInfo.TwoLine(
                    key: new RowKey(RowId.Option, difficulty),
                    body: difficulty.ToLocalizedName(),
                    actionKind: RowActionKind.PickDifficulty,
                    height: CardPresenter.TWO_LINE_ROW_HEIGHT,
                    isCurrent: difficulty == current,
                    targetDifficulty: difficulty));
            }
        }

        private bool BuildInstrumentPicker(List<RowInfo> rows)
        {
            var profile = _model.Player.Profile;
            bool isFirstScreen = _model.IsAtHome;
            var instruments = _session.InstrumentRules.PickerOptions(Info());

            foreach (var instrument in instruments)
            {
                if (instrument == Instrument.PartyVocals)
                {
                    AddVocalChartChoices(rows, isFirstScreen);
                    continue;
                }

                rows.Add(RowInfo.TwoLine(
                    key: new RowKey(RowId.Option, instrument),
                    body: InstrumentLabels.GetInstrumentLabelWithTier(_session.CurrentSong, instrument, profile.GameMode),
                    actionKind: RowActionKind.PickInstrument,
                    height: CardPresenter.TWO_LINE_ROW_HEIGHT,
                    isDefault: instrument == profile.CurrentInstrument && !isFirstScreen,
                    targetInstrument: instrument));
            }

            if (instruments.Count > 0)
            {
                return true;
            }

            rows.Add(RowInfo.Label(
                body: PlayerSelectionRules.GetNoPlayableInstrumentsText(_model.Player),
                wrapIfLong: true,
                baseHeight: CardPresenter.TWO_LINE_ROW_HEIGHT));
            return false;
        }

        private void AddVocalChartChoices(List<RowInfo> rows, bool isFirstScreen)
        {
            var vocalInfo = _session.InstrumentRules.VocalChartInfoFor(Info());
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

                bool available = _session.InstrumentRules.CanPlayVocalChart(preference);
                var requestedChart = VocalChartSelector.ForPreference(preference);
                rows.Add(RowInfo.TwoLine(
                    key: new RowKey(RowId.Option, preference),
                    body: InstrumentLabels.GetVocalChartLabel(_session.CurrentSong, requestedChart, available),
                    actionKind: RowActionKind.PickVocalChart,
                    height: CardPresenter.TWO_LINE_ROW_HEIGHT,
                    enabled: available,
                    isDefault: isLeadersPreference &&
                        _model.Player.Profile.CurrentInstrument == Instrument.PartyVocals && !isFirstScreen,
                    targetChart: preference));
            }
        }

        private void BuildAdjustments(List<RowInfo> rows)
        {
            var profile = _model.Player.Profile;
            string modifierSummary = PlayerSelectionRules.BuildModifierSummary(
                profile, _model.Modifiers, _model.ExcusableModifiers);
            AddScreenRow(
                rows: rows,
                header: Localize.Key("Menu.DifficultySelect.Modifiers"),
                body: RowBody.Plain(modifierSummary),
                screen: Screen.Modifiers);

            if (PlayerSelectionRules.HasCardAccessibilityOptions(profile, _model.Modifiers))
            {
                AddScreenRow(
                    rows: rows,
                    header: Localize.Key("Menu.DifficultySelect.Accessibility"),
                    body: RowBody.Plain(PlayerSelectionRules.BuildCardAccessibilitySummary(profile, _model.Modifiers)),
                    screen: Screen.Accessibility);
            }

            AddDoneRow(rows);
        }

        private void BuildModifiers(List<RowInfo> rows)
        {
            var profile = _model.Player.Profile;
            foreach (var modifier in _model.Modifiers)
            {
                if (!PlayerSelectionRules.IsAccessibilityModifier(modifier))
                {
                    AddModifierToggle(rows, profile, modifier);
                }
            }

            if (profile.GameMode == GameMode.ProKeys)
            {
                AddScreenRow(
                    rows: rows,
                    header: Localize.Key("Menu.DifficultySelect.DedicatedOpenLane"),
                    body: RowBody.Plain(profile.OpenLaneDisplayType.ToLocalizedName()),
                    screen: Screen.OpenLane);
            }

            AddDoneRow(rows);
        }

        private void BuildAccessibility(List<RowInfo> rows)
        {
            var profile = _model.Player.Profile;
            if (PlayerSelectionRules.SupportsRangeShifts(profile.GameMode))
            {
                rows.Add(RowInfo.Toggle(
                    key: new RowKey(RowId.Toggle, Modifier.RangeCompress),
                    body: Localize.Key("Menu.DifficultySelect.NoRangeShifts"),
                    actionKind: RowActionKind.ToggleModifier,
                    toggleOn: PlayerSelectionRules.HasNoRangeShifts(profile, _model.Modifiers),
                    targetModifier: Modifier.RangeCompress));
            }

            foreach (var modifier in _model.Modifiers)
            {
                if (IsGenericAccessibilityModifier(modifier))
                {
                    AddModifierToggle(rows, profile, modifier);
                }
            }

            AddDoneRow(rows);
        }

        private static bool IsGenericAccessibilityModifier(Modifier modifier) =>
            PlayerSelectionRules.IsAccessibilityModifier(modifier) && modifier != Modifier.RangeCompress;

        private void AddModifierToggle(List<RowInfo> rows, YargProfile profile, Modifier modifier)
        {
            rows.Add(RowInfo.Toggle(
                key: new RowKey(RowId.Toggle, modifier),
                body: modifier.ToLocalizedName(),
                actionKind: RowActionKind.ToggleModifier,
                toggleOn: profile.IsModifierActive(modifier),
                targetModifier: modifier));
        }

        private void BuildOpenLane(List<RowInfo> rows)
        {
            var profile = _model.Player.Profile;
            foreach (var displayType in ProfileSettingsCatalog.OPEN_LANE_DISPLAY_TYPES)
            {
                rows.Add(RowInfo.Button(
                    key: new RowKey(RowId.Option, displayType),
                    body: displayType.ToLocalizedName(),
                    actionKind: RowActionKind.PickOpenLane,
                    wrapIfLong: true,
                    isCurrent: displayType == profile.OpenLaneDisplayType));
            }
        }

        private void BuildSettings(List<RowInfo> rows)
        {
            var profile = _model.Player.Profile;
            var available = CollectAvailableSettings(profile);

            AddSettingRow(rows, Screen.InputMode);
            bool hasHighway = profile.GameMode != GameMode.Vocals;
            if (hasHighway)
            {
                string summary = SummarizeHighway(profile, available);
                AddScreenRow(
                    rows: rows,
                    header: Localize.Key("Menu.DifficultySelect.Band.Highway"),
                    body: RowBody.Wrapped(summary),
                    screen: Screen.Highway);
            }

            if (available.Contains(ProfileSettingStrings.ENGINE_PRESET))
            {
                AddSettingRow(rows, Screen.EnginePreset);
            }

            AddBorderColorStepper(rows, profile);
            if (available.Contains(ProfileSettingStrings.MENU_CONTROL))
            {
                AddProfileToggle(
                    rows: rows,
                    labelKey: MENU_CONTROL_LABEL,
                    label: GetSettingLabel(MENU_CONTROL_LABEL),
                    toggleOn: profile.CanControlMenus);
            }

            var positionKey = RowKey.LinkTo(Screen.Position);
            rows.Add(RowInfo.Button(
                key: positionKey,
                body: Localize.Key("Menu.DifficultySelect.Band.Position"),
                actionKind: RowActionKind.PushScreen,
                targetScreen: Screen.Position));

            AddDoneRow(rows);
        }

        private void BuildHighway(List<RowInfo> rows)
        {
            var profile = _model.Player.Profile;
            var available = CollectAvailableSettings(profile);

            AddNumberStepper(
                rows: rows,
                labelKey: NOTE_SPEED_LABEL,
                stepper: StepperKind.NoteSpeed,
                valueText: FormatSettingNumber(profile.NoteSpeed),
                range: new StepRange(
                    step: ProfileSettingsCatalog.NOTE_SPEED_STEP,
                    min: ProfileSettingsCatalog.NOTE_SPEED_MIN,
                    max: ProfileSettingsCatalog.NOTE_SPEED_MAX));
            AddNumberStepper(
                rows: rows,
                labelKey: HIGHWAY_LENGTH_LABEL,
                stepper: StepperKind.TrackLength,
                valueText: FormatSettingNumber(profile.HighwayLength),
                range: new StepRange(
                    step: ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP,
                    min: ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP_MIN,
                    max: ProfileSettingsCatalog.HIGHWAY_LENGTH_MAX));

            if (available.Contains(ProfileSettingStrings.HIGHWAY_PRESET))
            {
                AddSettingRow(rows, Screen.HighwayPreset);
            }

            if (available.Contains(ProfileSettingStrings.THEME_SELECT))
            {
                AddSettingRow(rows, Screen.NoteTheme);
            }

            if (PlayerSelectionRules.SupportsLeftyFlip(profile.GameMode))
            {
                AddProfileToggle(
                    rows: rows,
                    labelKey: LEFTY_FLIP_LABEL,
                    label: Localize.Key("Menu.DifficultySelect.LeftyFlip"),
                    toggleOn: profile.LeftyFlip);
            }

            AddDoneRow(rows);
        }

        private static HashSet<string> CollectAvailableSettings(YargProfile profile)
        {
            var available = new HashSet<string>();
            var modesToConsider = new[] { GameMode.Vocals, profile.GameMode };
            foreach (var mode in modesToConsider)
            {
                var modeSettings = mode.PossibleProfileSettings(new());
                foreach (var (setting, _) in modeSettings)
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
            string speed = FormatSettingNumber(profile.NoteSpeed);
            string speedSummary = Localize.KeyFormat("Menu.DifficultySelect.Band.NoteSpeedSummary", speed);
            if (!available.Contains(ProfileSettingStrings.THEME_SELECT))
            {
                return speedSummary;
            }

            string theme = GetCurrentSettingLabel(Screen.NoteTheme);
            return Localize.KeyFormat("Menu.DifficultySelect.Band.HighwaySummary", speedSummary, theme);
        }

        private static string FormatSettingNumber(float value) =>
            value.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture);

        private void AddNumberStepper(List<RowInfo> rows, string labelKey, StepperKind stepper,
            string valueText, StepRange range)
        {
            rows.Add(RowInfo.Stepper(
                key: new RowKey(RowId.Stepper, labelKey),
                header: GetSettingLabel(labelKey),
                stepper: stepper,
                stepperText: valueText,
                stepperMin: range.Min,
                stepperMax: range.Max,
                stepperStep: range.Step));
        }

        private void AddBorderColorStepper(List<RowInfo> rows, YargProfile profile)
        {
            rows.Add(RowInfo.Stepper(
                key: new RowKey(RowId.Stepper, BORDER_COLOR_LABEL),
                header: GetSettingLabel(BORDER_COLOR_LABEL),
                stepper: StepperKind.BorderHue,
                stepperText: ProfileBorderColors.GetLabel(ProfileBorderColors.GetChoice(profile.Id)),
                stepperMin: 0f,
                stepperMax: 0f,
                stepperStep: 0f));
        }

        private void AddProfileToggle(List<RowInfo> rows, string labelKey, string label, bool toggleOn)
        {
            rows.Add(RowInfo.Toggle(
                key: new RowKey(RowId.Toggle, labelKey),
                body: label,
                actionKind: RowActionKind.ToggleSetting,
                toggleOn: toggleOn));
        }

        private void AddSettingRow(List<RowInfo> rows, Screen setting)
        {
            rows.Add(RowInfo.Button(
                key: RowKey.LinkTo(setting),
                body: GetCurrentSettingLabel(setting),
                actionKind: RowActionKind.PushScreen,
                header: GetSettingLabel(LabelKeyOf(setting)),
                baseHeight: CardPresenter.TWO_LINE_ROW_HEIGHT,
                wrapIfLong: true,
                allowTinyText: true,
                targetScreen: setting));
        }

        private string GetCurrentSettingLabel(Screen setting)
        {
            var profile = _model.Player.Profile;
            if (setting == Screen.InputMode)
            {
                return profile.GameMode.ToLocalizedName();
            }

            var binding = GetPresetBinding(setting, profile);
            return binding.Container.GetBasePresetById(binding.Current)?.Name ?? string.Empty;
        }

        private static string LabelKeyOf(Screen setting) => setting switch
        {
            Screen.InputMode     => INPUT_MODE_LABEL,
            Screen.EnginePreset  => ENGINE_PRESET_LABEL,
            Screen.NoteTheme     => NOTE_THEME_LABEL,
            Screen.HighwayPreset => HIGHWAY_PRESET_LABEL,
            _                        => throw new ArgumentOutOfRangeException(nameof(setting), setting, null),
        };

        private readonly struct PresetBinding
        {
            public readonly CustomContent Container;
            public readonly Guid Current;
            public readonly Action<YargProfile, Guid> Pick;
            public readonly Func<Guid, bool> IsAllowed;

            public PresetBinding(CustomContent container, Guid current, Action<YargProfile, Guid> pick,
                Func<Guid, bool> isAllowed)
            {
                Container = container;
                Current = current;
                Pick = pick;
                IsAllowed = isAllowed;
            }
        }

        private static PresetBinding GetPresetBinding(Screen setting, YargProfile profile)
        {
            return setting switch
            {
                Screen.EnginePreset => new PresetBinding(
                    container: CustomContentManager.EnginePresets,
                    current: profile.EnginePreset,
                    pick: (target, id) => target.EnginePreset = id,
                    isAllowed: id => ProfileSettingsCatalog.IsEngineAllowed(profile.GameMode, id)),
                Screen.NoteTheme => new PresetBinding(
                    container: CustomContentManager.ThemePresets,
                    current: profile.ThemePreset,
                    pick: (target, id) => target.ThemePreset = id,
                    isAllowed: id => true),
                Screen.HighwayPreset => new PresetBinding(
                    container: CustomContentManager.HighwayPresets,
                    current: profile.HighwayPreset,
                    pick: (target, id) => target.HighwayPreset = id,
                    isAllowed: id => true),
                _ => throw new ArgumentOutOfRangeException(nameof(setting), setting, null),
            };
        }

        internal static void ApplyPreset(Screen setting, YargProfile target, Guid presetId)
        {
            var binding = GetPresetBinding(setting, target);
            binding.Pick(target, presetId);
        }

        private void BuildInputModeOptions(List<RowInfo> rows)
        {
            AddOptionsTitle(rows, INPUT_MODE_LABEL);
            var player = _model.Player;
            bool canGetMicrophone = InstrumentRules.CanGetMicrophone(Info());
            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                bool isCurrent = mode == player.Profile.GameMode;
                if (!player.Profile.IsBot && !isCurrent && !PlayerSelectionRules.IsModePlayable(player, mode, canGetMicrophone))
                {
                    continue;
                }

                rows.Add(RowInfo.Button(
                    key: new RowKey(RowId.Option, mode),
                    body: mode.ToLocalizedName(),
                    actionKind: RowActionKind.PickMode,
                    isCurrent: isCurrent,
                    targetMode: mode));
            }
        }

        private void BuildPresetOptions(List<RowInfo> rows, Screen setting)
        {
            var binding = GetPresetBinding(setting, _model.Player.Profile);
            AddOptionsTitle(rows, LabelKeyOf(setting));
            var container = binding.Container;
            foreach (var preset in container.DefaultBasePresets.Concat(container.CustomBasePresets))
            {
                if (!binding.IsAllowed(preset.Id))
                {
                    continue;
                }

                var id = preset.Id;
                rows.Add(RowInfo.Button(
                    key: new RowKey(RowId.Option, id),
                    body: preset.Name,
                    actionKind: RowActionKind.PickPreset,
                    wrapIfLong: true,
                    isCurrent: id == binding.Current,
                    targetPreset: id));
            }
        }

        private void AddOptionsTitle(List<RowInfo> rows, string labelKey)
        {
            rows.Add(RowInfo.Label(
                body: GetSettingLabel(labelKey),
                wrapIfLong: true));
        }

        private static string GetSettingLabel(string key) => Localize.Key(SETTING_LABEL_PREFIX, key, "Title");

        private readonly struct StepRange
        {
            public readonly float Step;
            public readonly float Min;
            public readonly float Max;

            public StepRange(float step, float min, float max)
            {
                Step = step;
                Min = min;
                Max = max;
            }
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

        private void BuildMicrophones(List<RowInfo> rows)
        {
            string prompt = ChoosePrompt();
            if (prompt != null)
            {
                rows.Add(RowInfo.Label(
                    body: prompt,
                    wrapIfLong: true));
            }

            foreach (var device in Player.DeviceInfo.Microphones)
            {
                AddHeldRow(rows, device);
            }

            foreach (var saved in Player.DeviceInfo.UnresolvedMicrophones)
            {
                AddMissingRow(rows, saved);
            }

            if (_model.PendingMicRemoval != null &&
                !HasMicRow(rows, _model.PendingMicRemoval))
            {
                _model.ClearMicRemoval();
            }

            var doneRow = RowInfo.Button(
                key: RowId.Done,
                body: Localize.Key("Menu.DifficultySelect.Done"),
                actionKind: RowActionKind.PopDone,
                isDefault: Player.DeviceInfo.HasMicrophoneAssigned);
            rows.Add(doneRow);
        }

        private static bool HasMicRow(List<RowInfo> rows, object mic)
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

        private void AddHeldRow(List<RowInfo> rows, MicDevice device)
        {
            string name = FormatName(device.DisplayName, device.Id);
            bool isAsking = IsAskingToRemove(device);
            rows.Add(RowInfo.Meter(
                key: new RowKey(RowId.Microphone, device),
                body: isAsking
                    ? Localize.KeyFormat((KEY_PREFIX, "ConfirmRemoveMicrophone"), name)
                    : name,
                mic: device,
                isWarning: isAsking,
                bodyColor: isAsking ? CardHandler.WARNING_COLOR : null));
        }

        private void AddMissingRow(List<RowInfo> rows, SerializedMic saved)
        {
            string name = FormatName(saved.Name, saved.Id);
            bool isAsking = IsAskingToRemove(saved);
            rows.Add(new RowInfo
            {
                Key = new RowKey(RowId.Microphone, saved),
                Kind = RowKind.Button,
                ActionKind = RowActionKind.RemoveMic,
                Header = Localize.Key(KEY_PREFIX, "MissingMicrophone"),
                Body = isAsking
                    ? Localize.KeyFormat((KEY_PREFIX, "ConfirmRemoveMicrophone"), name)
                    : name,
                BodyColor = isAsking ? CardHandler.WARNING_COLOR : null,
                IsWarning = isAsking,
                WrapIfLong = true,
                TargetMic = saved,
            });
        }

        private bool IsAskingToRemove(object mic) => Equals(_model.PendingMicRemoval, mic);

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
