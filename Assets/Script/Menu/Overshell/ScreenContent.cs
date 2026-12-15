using System;
using System.Collections.Generic;
using UnityEngine;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Song;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// What kind of row a <see cref="RowKey"/> names.
    /// </summary>
    internal enum RowId
    {
        Ready,
        Link,
        MoveLeft,
        MoveRight,
        Done,
        Cancel,
        DropOut,
        IgnoreDevice,
        SittingOut,
        Profile,
        Option,
        Toggle,
        Stepper,
        Microphone,
    }

    /// <summary>
    /// Names one row on a card screen so it can be selected again after the screen is rebuilt or reopened: the kind
    /// of row, plus the screen, profile, option or mic it stands for when several rows share a kind. Item equality
    /// is object equality — reference identity for profiles and mics, value equality for enums and Guids — so
    /// builders must recreate a key with the same item instance or value after a rebuild.
    /// </summary>
    internal readonly struct RowKey : IEquatable<RowKey>
    {
        public readonly RowId Id;
        public readonly object Item;

        public RowKey(RowId id, object item = null)
        {
            Id = id;
            Item = item;
        }

        public static RowKey LinkTo(Screen screen) => new(RowId.Link, screen);

        public static implicit operator RowKey(RowId id) => new(id);

        public bool Equals(RowKey other) => Id == other.Id && Equals(Item, other.Item);

        public override bool Equals(object obj) => obj is RowKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Id, Item);
    }

    internal enum RowKind
    {
        Button,
        TwoLine,
        ReadyButton,
        SmallButton,
        Instrument,
        Profile,
        Stepper,
        Meter,
        Toggle,
        Label,
    }

    internal enum RowActionKind
    {
        PickProfile,
        PickBot,
        IgnoreDevice,
        DropOut,
        PushScreen,
        PopDone,
        ToggleReady,
        PickInstrument,
        PickVocalChart,
        PickDifficulty,
        ToggleModifier,
        PickOpenLane,
        MoveSeat,
        PickMode,
        PickPreset,
        StepperStep,
        ToggleSetting,
        RemoveMic,
    }

    internal enum StepperKind
    {
        BorderHue,
        NoteSpeed,
        TrackLength,
    }

    /// <summary>
    /// The body text of a row and how it is drawn.
    /// </summary>
    internal readonly struct RowBody
    {
        public readonly string Text;
        public readonly Color? Color;
        public readonly bool WrapIfLong;

        public RowBody(string text, Color? color, bool wrapIfLong)
        {
            Text = text;
            Color = color;
            WrapIfLong = wrapIfLong;
        }

        public static RowBody Plain(string text) => new(text, null, false);

        public static RowBody Wrapped(string text) => new(text, null, true);
    }

    /// <summary>
    /// Everything one row of a card screen shows and does when picked, as data: the builder describes the row,
    /// the presenter renders it, and picking it raises a <see cref="RowAction"/> the card handler interprets.
    /// </summary>
    internal sealed class RowInfo
    {
        public RowKey? Key { get; set; }
        public RowKind Kind { get; set; }
        public RowAction Action { get; set; }
        public string Header { get; set; }
        public string Body { get; set; }
        public Color? AccentColor { get; set; }
        public Color? SelectedAccentColor { get; set; }
        public Color? BodyColor { get; set; }
        public bool IsEnabled { get; set; } = true;
        public bool IsDefault { get; set; }
        public bool IsCurrent { get; set; }
        public bool IsWarning { get; set; }
        public bool WrapIfLong { get; set; }
        public float? BaseHeight { get; set; }
        public bool AllowTinyText { get; set; }
        public string StepperText { get; set; }
        public float StepperMin { get; set; }
        public float StepperMax { get; set; }
        public float StepperStep { get; set; }
        public bool ToggleOn { get; set; }
        public IReadOnlyList<Instrument> RingInstruments { get; set; }
        public Instrument RingSelected { get; set; }
        public SongEntry RingSong { get; set; }

        public static RowInfo Label(string body, Color? bodyColor = null, bool wrapIfLong = false,
            float? baseHeight = null) =>
            new()
            {
                Kind = RowKind.Label,
                Body = body,
                BodyColor = bodyColor,
                WrapIfLong = wrapIfLong,
                BaseHeight = baseHeight,
                IsEnabled = false,
            };

        public static RowInfo Button(RowKey? key, string body, RowAction action,
            bool enabled = true, string header = null, Color? bodyColor = null, float? baseHeight = null,
            bool wrapIfLong = false, bool isCurrent = false, bool isDefault = false, bool allowTinyText = false,
            bool isWarning = false) =>
            new()
            {
                Key = key,
                Kind = RowKind.Button,
                Action = action,
                Header = header,
                Body = body,
                BodyColor = bodyColor,
                IsEnabled = enabled,
                IsCurrent = isCurrent,
                IsDefault = isDefault,
                AllowTinyText = allowTinyText,
                BaseHeight = baseHeight,
                WrapIfLong = wrapIfLong,
                IsWarning = isWarning,
            };

        public static RowInfo TwoLine(RowKey? key, string body, RowAction action, float height,
            bool enabled = true, bool isCurrent = false, bool isDefault = false) =>
            new()
            {
                Key = key,
                Kind = RowKind.TwoLine,
                Action = action,
                Body = body,
                IsEnabled = enabled,
                IsCurrent = isCurrent,
                IsDefault = isDefault,
                BaseHeight = height,
            };

        public static RowInfo ReadyButton(string body) =>
            new()
            {
                Key = RowId.Ready,
                Kind = RowKind.ReadyButton,
                Action = RowAction.ToggleReady(),
                Body = body,
            };

        public static RowInfo SmallButton(RowKey? key, string body, RowAction action,
            Color? accentColor = null, Color? selectedAccentColor = null) =>
            new()
            {
                Key = key,
                Kind = RowKind.SmallButton,
                Action = action,
                Body = body,
                AccentColor = accentColor,
                SelectedAccentColor = selectedAccentColor,
            };

        public static RowInfo Instrument(RowKey? key, string body, float height, bool enabled,
            bool wrapIfLong, string header, Color? bodyColor, IReadOnlyList<Instrument> ringInstruments,
            Instrument ringSelected, SongEntry ringSong) =>
            new()
            {
                Key = key,
                Kind = RowKind.Instrument,
                Action = RowAction.PushScreen(Screen.Instrument),
                Body = body,
                Header = header,
                BodyColor = bodyColor,
                IsEnabled = enabled,
                WrapIfLong = wrapIfLong,
                BaseHeight = height,
                RingInstruments = ringInstruments,
                RingSelected = ringSelected,
                RingSong = ringSong,
            };

        public static RowInfo Profile(YargProfile profile, RowAction action, bool isDefault = false) =>
            new()
            {
                Key = new RowKey(RowId.Profile, profile),
                Kind = RowKind.Profile,
                Action = action,
                Body = profile.Name,
                IsDefault = isDefault,
            };

        public static RowInfo Stepper(RowKey? key, string header, StepperKind stepper, string stepperText,
            float stepperMin, float stepperMax, float stepperStep) =>
            new()
            {
                Key = key,
                Kind = RowKind.Stepper,
                Action = RowAction.StepStepper(stepper),
                Header = header,
                StepperText = stepperText,
                StepperMin = stepperMin,
                StepperMax = stepperMax,
                StepperStep = stepperStep,
                AllowTinyText = true,
            };

        public static RowInfo Meter(RowKey? key, string body, object mic, bool isWarning = false,
            Color? bodyColor = null) =>
            new()
            {
                Key = key,
                Kind = RowKind.Meter,
                Action = RowAction.RemoveMic(mic),
                Body = body,
                BodyColor = bodyColor,
                IsWarning = isWarning,
                WrapIfLong = true,
            };

        public static RowInfo Toggle(RowKey? key, string body, RowAction action, bool toggleOn) =>
            new()
            {
                Key = key,
                Kind = RowKind.Toggle,
                Action = action,
                Body = body,
                ToggleOn = toggleOn,
            };
    }

    /// <summary>
    /// What picking a row does, built complete by the named factory for its kind: the factory for a kind takes
    /// exactly the payload that kind needs, and only that payload is set. <see cref="AtPick"/> copies an action
    /// with the row that was picked and the direction or toggle state of the pick.
    /// </summary>
    internal sealed class RowAction
    {
        public RowActionKind Kind { get; }
        public YargProfile Profile { get; }
        public Instrument Instrument { get; }
        public PartyVocalsChartPreference Chart { get; }
        public Difficulty Difficulty { get; }
        public GameMode Mode { get; }
        public Guid Preset { get; }
        public object Mic { get; }
        public Modifier Modifier { get; }
        public Screen Screen { get; }
        public StepperKind Stepper { get; }
        public OpenLaneDisplayType OpenLane { get; }
        public string SettingKey { get; }

        public CardState Card { get; internal set; }
        public RowKey? Row { get; internal set; }
        public int Direction { get; internal set; }
        public bool ToggleOn { get; internal set; }

        private RowAction(RowActionKind kind, YargProfile profile = null, Instrument instrument = default,
            PartyVocalsChartPreference chart = default, Difficulty difficulty = default, GameMode mode = default,
            Guid preset = default, object mic = null, Modifier modifier = default, Screen screen = default,
            StepperKind stepper = default, OpenLaneDisplayType openLane = default, string settingKey = null)
        {
            Kind = kind;
            Profile = profile;
            Instrument = instrument;
            Chart = chart;
            Difficulty = difficulty;
            Mode = mode;
            Preset = preset;
            Mic = mic;
            Modifier = modifier;
            Screen = screen;
            Stepper = stepper;
            OpenLane = openLane;
            SettingKey = settingKey;
        }

        public static RowAction PickProfile(YargProfile profile) =>
            new(RowActionKind.PickProfile, profile: profile);

        public static RowAction PickBot(YargProfile profile) =>
            new(RowActionKind.PickBot, profile: profile);

        public static RowAction IgnoreDevice() => new(RowActionKind.IgnoreDevice);

        public static RowAction DropOut() => new(RowActionKind.DropOut);

        public static RowAction PushScreen(Screen screen) =>
            new(RowActionKind.PushScreen, screen: screen);

        public static RowAction PopDone() => new(RowActionKind.PopDone);

        public static RowAction ToggleReady() => new(RowActionKind.ToggleReady);

        public static RowAction PickInstrument(Instrument instrument) =>
            new(RowActionKind.PickInstrument, instrument: instrument);

        public static RowAction PickVocalChart(PartyVocalsChartPreference chart) =>
            new(RowActionKind.PickVocalChart, chart: chart);

        public static RowAction PickDifficulty(Difficulty difficulty) =>
            new(RowActionKind.PickDifficulty, difficulty: difficulty);

        public static RowAction ToggleModifier(Modifier modifier) =>
            new(RowActionKind.ToggleModifier, modifier: modifier);

        public static RowAction PickOpenLane(OpenLaneDisplayType openLane) =>
            new(RowActionKind.PickOpenLane, openLane: openLane);

        public static RowAction MoveSeat() => new(RowActionKind.MoveSeat);

        public static RowAction PickMode(GameMode mode) =>
            new(RowActionKind.PickMode, mode: mode);

        public static RowAction PickPreset(Guid preset) =>
            new(RowActionKind.PickPreset, preset: preset);

        public static RowAction StepStepper(StepperKind stepper) =>
            new(RowActionKind.StepperStep, stepper: stepper);

        public static RowAction ToggleSetting(string settingKey) =>
            new(RowActionKind.ToggleSetting, settingKey: settingKey);

        public static RowAction RemoveMic(object mic) =>
            new(RowActionKind.RemoveMic, mic: mic);

        internal RowAction AtPick(RowKey? row, int direction = 0, bool toggleOn = false) =>
            new(
                kind: Kind,
                profile: Profile,
                instrument: Instrument,
                chart: Chart,
                difficulty: Difficulty,
                mode: Mode,
                preset: Preset,
                mic: Mic,
                modifier: Modifier,
                screen: Screen,
                stepper: Stepper,
                openLane: OpenLane,
                settingKey: SettingKey)
            {
                Row = row,
                Direction = direction,
                ToggleOn = toggleOn,
            };
    }

    /// <summary>
    /// The header of a card screen shows: its heading text or its player's profile and ready state.
    /// </summary>
    internal sealed class HeaderInfo
    {
        public string Heading { get; set; }
        public YargProfile Profile { get; set; }
        public bool IsReady { get; set; }
    }

    /// <summary>
    /// Everything one card screen shows: its header, its rows, and whether it starts collapsed.
    /// </summary>
    internal sealed class ScreenContent
    {
        public Screen Screen { get; set; }
        public HeaderInfo Header { get; set; }
        public IReadOnlyList<RowInfo> Rows { get; set; }
        public RowKey? DefaultRow { get; set; }
        public bool IsCollapsed { get; set; }
    }
}
