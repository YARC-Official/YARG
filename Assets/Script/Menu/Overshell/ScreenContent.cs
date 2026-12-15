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
        None,
        PickProfile,
        PickBot,
        IgnoreDevice,
        DropOut,
        PushScreen,
        PopDone,
        Back,
        ToggleReady,
        ExpandCard,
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
        CancelRow,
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
        public RowActionKind ActionKind { get; set; }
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
        public YargProfile TargetProfile { get; set; }
        public Instrument? TargetInstrument { get; set; }
        public PartyVocalsChartPreference? TargetChart { get; set; }
        public Difficulty? TargetDifficulty { get; set; }
        public GameMode? TargetMode { get; set; }
        public Guid? TargetPreset { get; set; }
        public object TargetMic { get; set; }
        public Modifier? TargetModifier { get; set; }
        public Screen? TargetScreen { get; set; }
        public int SeatDirection { get; set; }
        public StepperKind? StepperKind { get; set; }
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

        public static RowInfo Button(RowKey? key, string body, RowActionKind actionKind,
            bool enabled = true, string header = null, Color? bodyColor = null, float? baseHeight = null,
            bool wrapIfLong = false, bool isCurrent = false, bool isDefault = false, bool allowTinyText = false,
            Screen? targetScreen = null, Difficulty? targetDifficulty = null,
            Instrument? targetInstrument = null, PartyVocalsChartPreference? targetChart = null,
            GameMode? targetMode = null, Guid? targetPreset = null) =>
            new()
            {
                Key = key,
                Kind = RowKind.Button,
                ActionKind = actionKind,
                Header = header,
                Body = body,
                BodyColor = bodyColor,
                IsEnabled = enabled,
                IsCurrent = isCurrent,
                IsDefault = isDefault,
                AllowTinyText = allowTinyText,
                BaseHeight = baseHeight,
                WrapIfLong = wrapIfLong,
                TargetScreen = targetScreen,
                TargetDifficulty = targetDifficulty,
                TargetInstrument = targetInstrument,
                TargetChart = targetChart,
                TargetMode = targetMode,
                TargetPreset = targetPreset,
            };

        public static RowInfo TwoLine(RowKey? key, string body, RowActionKind actionKind, float height,
            bool enabled = true, bool isCurrent = false, bool isDefault = false,
            Instrument? targetInstrument = null, PartyVocalsChartPreference? targetChart = null,
            Difficulty? targetDifficulty = null) =>
            new()
            {
                Key = key,
                Kind = RowKind.TwoLine,
                ActionKind = actionKind,
                Body = body,
                IsEnabled = enabled,
                IsCurrent = isCurrent,
                IsDefault = isDefault,
                BaseHeight = height,
                TargetInstrument = targetInstrument,
                TargetChart = targetChart,
                TargetDifficulty = targetDifficulty,
            };

        public static RowInfo ReadyButton(string body) =>
            new()
            {
                Key = RowId.Ready,
                Kind = RowKind.ReadyButton,
                ActionKind = RowActionKind.ToggleReady,
                Body = body,
            };

        public static RowInfo SmallButton(RowKey? key, string body, RowActionKind actionKind,
            Color? accentColor = null, Color? selectedAccentColor = null) =>
            new()
            {
                Key = key,
                Kind = RowKind.SmallButton,
                ActionKind = actionKind,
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
                ActionKind = RowActionKind.PushScreen,
                TargetScreen = Screen.Instrument,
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

        public static RowInfo Profile(YargProfile profile, RowActionKind actionKind, bool isDefault = false) =>
            new()
            {
                Key = new RowKey(RowId.Profile, profile),
                Kind = RowKind.Profile,
                ActionKind = actionKind,
                Body = profile.Name,
                TargetProfile = profile,
                IsDefault = isDefault,
            };

        public static RowInfo Stepper(RowKey? key, string header, StepperKind stepper, string stepperText,
            float stepperMin, float stepperMax, float stepperStep) =>
            new()
            {
                Key = key,
                Kind = RowKind.Stepper,
                ActionKind = RowActionKind.StepperStep,
                Header = header,
                StepperKind = stepper,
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
                ActionKind = RowActionKind.RemoveMic,
                Body = body,
                BodyColor = bodyColor,
                IsWarning = isWarning,
                WrapIfLong = true,
                TargetMic = mic,
            };

        public static RowInfo Toggle(RowKey? key, string body, RowActionKind actionKind, bool toggleOn,
            Modifier? targetModifier = null) =>
            new()
            {
                Key = key,
                Kind = RowKind.Toggle,
                ActionKind = actionKind,
                Body = body,
                ToggleOn = toggleOn,
                TargetModifier = targetModifier,
            };
    }

    /// <summary>
    /// A picked row sent to its card handler: what kind of pick it was, in which direction or step, and
    /// the thing it picked (profile, instrument, difficulty, mic, …).
    /// </summary>
    internal sealed class RowAction
    {
        public CardState Card { get; set; }
        public RowKey? Row { get; set; }
        public RowActionKind Kind { get; set; }
        public int Direction { get; set; }
        public bool ToggleOn { get; set; }
        public YargProfile TargetProfile { get; set; }
        public Instrument? TargetInstrument { get; set; }
        public PartyVocalsChartPreference? TargetChart { get; set; }
        public Difficulty? TargetDifficulty { get; set; }
        public GameMode? TargetMode { get; set; }
        public Guid? TargetPreset { get; set; }
        public object TargetMic { get; set; }
        public Modifier? TargetModifier { get; set; }
        public Screen? TargetScreen { get; set; }
        public StepperKind? TargetStepper { get; set; }

        public static RowAction FromInfo(RowInfo info, int direction = 0, bool toggleOn = false) =>
            new()
            {
                Row = info.Key,
                Kind = info.ActionKind,
                Direction = direction,
                ToggleOn = toggleOn,
                TargetProfile = info.TargetProfile,
                TargetInstrument = info.TargetInstrument,
                TargetChart = info.TargetChart,
                TargetDifficulty = info.TargetDifficulty,
                TargetMode = info.TargetMode,
                TargetPreset = info.TargetPreset,
                TargetMic = info.TargetMic,
                TargetModifier = info.TargetModifier,
                TargetScreen = info.TargetScreen,
                TargetStepper = info.StepperKind,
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
