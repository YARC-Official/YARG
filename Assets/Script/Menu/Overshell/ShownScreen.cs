using System;
using System.Collections.Generic;
using UnityEngine;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Song;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    internal enum ScreenId
    {
        ProfilePicker,
        BotPicker,
        Main,
        Difficulty,
        Instrument,
        Adjustments,
        Modifiers,
        Accessibility,
        OpenLane,
        SittingOut,
        Position,
        Settings,
        Highway,
        InputMode,
        EnginePreset,
        NoteTheme,
        HighwayPreset,
        Microphones,
    }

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
    /// Names one row on a card screen so it can be selected again after the screen is rebuilt or
    /// reopened: the kind of row, plus the screen, profile, option, or mic it stands for when
    /// several rows share a kind. Item equality is object equality — reference identity for
    /// profiles and mics, value equality for enums and Guids — so builders must recreate a key
    /// with the same item instance or value after a rebuild.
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

        public static RowKey LinkTo(ScreenId screen) => new(RowId.Link, screen);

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

    internal enum PickKind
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
        BorderColor,
        NoteSpeed,
        TrackLength,
    }

    /// <summary>
    /// Everything one row of a card screen shows and does when picked, as data: the builder
    /// describes the row, the view renders it, and picking it calls the card with this row (plus
    /// the pick's step direction, which overrides `BuiltDirection` only when non-zero).
    /// </summary>
    internal sealed class ShownRow
    {
        public RowKey? Key { get; set; }
        public RowKind Kind { get; set; }
        public PickKind Pick { get; set; }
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
        public YargProfile TargetProfile { get; set; }
        public Instrument? TargetInstrument { get; set; }
        public Difficulty? TargetDifficulty { get; set; }
        public Modifier? TargetModifier { get; set; }
        public PartyVocalsChartPreference? TargetChart { get; set; }
        public GameMode? TargetMode { get; set; }
        public Guid? TargetPreset { get; set; }
        public object TargetMic { get; set; }
        public OpenLaneDisplayType? TargetOpenLane { get; set; }
        public ScreenId? TargetScreen { get; set; }
        public StepperKind? StepperKind { get; set; }
        public string SettingKey { get; set; }
        public int BuiltDirection { get; set; }

        public static ShownRow Label(string body, Color? bodyColor = null, bool wrapIfLong = false,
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

        public static ShownRow Button(RowKey? key, string body, PickKind pick,
            bool enabled = true, string header = null, Color? bodyColor = null, float? baseHeight = null,
            bool wrapIfLong = false, bool isCurrent = false, bool isDefault = false, bool allowTinyText = false,
            bool isWarning = false, int builtDirection = 0) =>
            new()
            {
                Key = key,
                Kind = RowKind.Button,
                Pick = pick,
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
                BuiltDirection = builtDirection,
            };

        public static ShownRow TwoLine(RowKey? key, string body, float height,
            bool enabled = true, bool isCurrent = false, bool isDefault = false) =>
            new()
            {
                Key = key,
                Kind = RowKind.TwoLine,
                Body = body,
                IsEnabled = enabled,
                IsCurrent = isCurrent,
                IsDefault = isDefault,
                BaseHeight = height,
            };

        public static ShownRow ReadyButton(string body) =>
            new()
            {
                Key = RowId.Ready,
                Kind = RowKind.ReadyButton,
                Pick = PickKind.ToggleReady,
                Body = body,
            };

        public static ShownRow SmallButton(RowKey? key, string body, PickKind pick,
            Color? accentColor = null, Color? selectedAccentColor = null) =>
            new()
            {
                Key = key,
                Kind = RowKind.SmallButton,
                Pick = pick,
                Body = body,
                AccentColor = accentColor,
                SelectedAccentColor = selectedAccentColor,
            };

        public static ShownRow InstrumentRow(RowKey? key, string body, float height, bool enabled,
            bool wrapIfLong, string header, Color? bodyColor, IReadOnlyList<Instrument> ringInstruments,
            Instrument ringSelected, SongEntry ringSong) =>
            new()
            {
                Key = key,
                Kind = RowKind.Instrument,
                Pick = PickKind.PushScreen,
                TargetScreen = ScreenId.Instrument,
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

        public static ShownRow Profile(YargProfile profile, PickKind pick, bool isDefault = false) =>
            new()
            {
                Key = new RowKey(RowId.Profile, profile),
                Kind = RowKind.Profile,
                Pick = pick,
                TargetProfile = profile,
                Body = profile.Name,
                IsDefault = isDefault,
            };

        public static ShownRow Stepper(RowKey? key, string header, StepperKind stepper, string stepperText,
            float stepperMin, float stepperMax, float stepperStep) =>
            new()
            {
                Key = key,
                Kind = RowKind.Stepper,
                Pick = PickKind.StepperStep,
                StepperKind = stepper,
                Header = header,
                StepperText = stepperText,
                StepperMin = stepperMin,
                StepperMax = stepperMax,
                StepperStep = stepperStep,
                AllowTinyText = true,
            };

        public static ShownRow Meter(RowKey? key, string body, object mic, bool isWarning = false,
            Color? bodyColor = null) =>
            new()
            {
                Key = key,
                Kind = RowKind.Meter,
                Pick = PickKind.RemoveMic,
                TargetMic = mic,
                Body = body,
                BodyColor = bodyColor,
                IsWarning = isWarning,
                WrapIfLong = true,
            };

        public static ShownRow Toggle(RowKey? key, string body, bool toggleOn) =>
            new()
            {
                Key = key,
                Kind = RowKind.Toggle,
                Body = body,
                ToggleOn = toggleOn,
            };
    }

    /// <summary>
    /// The header of a card screen shows: its heading text or its player's profile and ready state.
    /// </summary>
    internal sealed class ShownHeader
    {
        public string Heading { get; set; }
        public YargProfile Profile { get; set; }
        public bool IsReady { get; set; }
    }

    /// <summary>
    /// Everything one card screen shows: its header, its rows, and whether it starts collapsed.
    /// </summary>
    internal sealed class ShownScreen
    {
        public ScreenId Screen { get; set; }
        public ShownHeader Header { get; set; }
        public IReadOnlyList<ShownRow> Rows { get; set; }
        public RowKey? DefaultRow { get; set; }
        public bool IsCollapsed { get; set; }
    }
}
