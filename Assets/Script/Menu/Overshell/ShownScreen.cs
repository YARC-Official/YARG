using System;
using System.Collections.Generic;
using UnityEngine;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Game;
using YARG.Core.Song;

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
        HitTiming,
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
        GuestProfile,
        Option,
        Toggle,
        Stepper,
        Microphone,
        ClearSessionHits,
    }

    /// <summary>
    /// Names one row on a card screen so it can be selected again after the screen is rebuilt or
    /// reopened: the kind of row, plus the screen, profile, option, or mic it stands for when
    /// several rows share a kind. Item equality is object equality — reference identity for
    /// profiles, value equality for enums, Guids and mic choices — so builders must recreate a key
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
        SittingOut,
        SmallButton,
        Instrument,
        Profile,
        Stepper,
        Meter,
        Toggle,
        Label,
        Histogram,
        Stat,
    }

    internal enum RowPickKind
    {
        None,
        Profile,
        GuestProfile,
        IgnoreDevice,
        DropOut,
        OpenScreen,
        Done,
        Ready,
        Instrument,
        VocalChart,
        Difficulty,
        Modifier,
        Setting,
        OpenLane,
        MoveSeat,
        Mode,
        Preset,
        Stepper,
        Mic,
        ClearSessionHits,
    }

    internal enum StepperKind
    {
        BorderColor,
        NoteSpeed,
        TrackLength,
        InputCalibration,
    }

    internal enum ProfileSetting
    {
        MenuControl,
        LeftyFlip,
    }

    /// <summary>
    /// The seat a profile row's holder sits in and the colour of its dot: the values the view
    /// formats into the seat-tag text.
    /// </summary>
    internal readonly struct SeatTagInfo
    {
        public readonly int SeatNumber;
        public readonly Color DotColor;

        public SeatTagInfo(int seatNumber, Color dotColor)
        {
            SeatNumber = seatNumber;
            DotColor = dotColor;
        }
    }

    /// <summary>
    /// What picking a row does, with exactly the value that pick needs. Built by one factory per
    /// pick; the card reads only the field its kind names.
    /// </summary>
    internal sealed class RowPick
    {
        public static readonly RowPick NONE = new(RowPickKind.None);
        public static readonly RowPick IGNORE_DEVICE = new(RowPickKind.IgnoreDevice);
        public static readonly RowPick DROP_OUT = new(RowPickKind.DropOut);
        public static readonly RowPick DONE = new(RowPickKind.Done);
        public static readonly RowPick CLEAR_SESSION_HITS = new(RowPickKind.ClearSessionHits);
        public static readonly RowPick READY = new(RowPickKind.Ready);

        private RowPick(RowPickKind kind)
        {
            Kind = kind;
        }

        public RowPickKind Kind { get; }
        public YargProfile Profile { get; private set; }
        public ScreenId Screen { get; private set; }
        public Instrument Instrument { get; private set; }
        public PartyVocalsChartPreference Chart { get; private set; }
        public Difficulty Difficulty { get; private set; }
        public Modifier Modifier { get; private set; }
        public ProfileSetting Setting { get; private set; }
        public OpenLaneDisplayType OpenLane { get; private set; }
        public int Direction { get; private set; }
        public GameMode Mode { get; private set; }
        public Guid Preset { get; private set; }
        public StepperKind Stepper { get; private set; }
        public MicDevice Mic { get; private set; }

        public static RowPick ChooseProfile(YargProfile profile) =>
            new(RowPickKind.Profile) { Profile = profile };

        public static RowPick ChooseGuestProfile() =>
            new(RowPickKind.GuestProfile);

        public static RowPick OpenScreen(ScreenId screen) =>
            new(RowPickKind.OpenScreen) { Screen = screen };

        public static RowPick PickInstrument(Instrument instrument) =>
            new(RowPickKind.Instrument) { Instrument = instrument };

        public static RowPick PickVocalChart(PartyVocalsChartPreference chart) =>
            new(RowPickKind.VocalChart) { Chart = chart };

        public static RowPick PickDifficulty(Difficulty difficulty) =>
            new(RowPickKind.Difficulty) { Difficulty = difficulty };

        public static RowPick ToggleModifier(Modifier modifier) =>
            new(RowPickKind.Modifier) { Modifier = modifier };

        public static RowPick ToggleSetting(ProfileSetting setting) =>
            new(RowPickKind.Setting) { Setting = setting };

        public static RowPick PickOpenLane(OpenLaneDisplayType openLane) =>
            new(RowPickKind.OpenLane) { OpenLane = openLane };

        public static RowPick MoveSeat(int direction) =>
            new(RowPickKind.MoveSeat) { Direction = direction };

        public static RowPick PickMode(GameMode mode) =>
            new(RowPickKind.Mode) { Mode = mode };

        public static RowPick PickPreset(ScreenId presetScreen, Guid preset) =>
            new(RowPickKind.Preset) { Screen = presetScreen, Preset = preset };

        public static RowPick StepStepper(StepperKind stepper) =>
            new(RowPickKind.Stepper) { Stepper = stepper };

        public static RowPick RemoveMic(MicDevice mic) =>
            new(RowPickKind.Mic) { Mic = mic };
    }

    /// <summary>
    /// Everything one row of a card screen shows and what picking it does, as immutable data built
    /// by one factory per row kind: the builder describes the row, the view renders it, and picking
    /// it hands the row's pick to the card.
    /// </summary>
    internal sealed class ShownRow
    {
        private ShownRow(RowKey? key, RowKind kind, RowPick pick)
        {
            Key = key;
            Kind = kind;
            Pick = pick;
        }

        public RowKey? Key { get; }
        public RowKind Kind { get; }
        public RowPick Pick { get; }
        public string Header { get; private set; }
        public string Body { get; private set; }
        public string Reason { get; private set; }
        public Color? AccentColor { get; private set; }
        public Color? SelectedAccentColor { get; private set; }
        public Color? BodyColor { get; private set; }
        public bool IsEnabled { get; private set; } = true;
        public bool IsDefault { get; private set; }
        public bool IsCurrent { get; private set; }
        public bool WrapIfLong { get; private set; }
        public float? BaseHeight { get; private set; }
        public bool AllowTinyText { get; private set; }
        public string StepperText { get; private set; }
        public SeatTagInfo? SeatTag { get; private set; }
        public bool ToggleOn { get; private set; }
        public IReadOnlyList<Instrument> RingInstruments { get; private set; }
        public Instrument RingSelected { get; private set; }
        public SongEntry RingSong { get; private set; }

        public IReadOnlyList<double> RawOffsets { get; private set; }
        public double Calibration { get; private set; }

        public static ShownRow Histogram(IReadOnlyList<double> rawOffsets, double calibration) =>
            new(key: null, kind: RowKind.Histogram, pick: RowPick.NONE)
            {
                RawOffsets = rawOffsets,
                Calibration = calibration,
                IsEnabled = false,
            };

        public static ShownRow Stat(string label, string value) =>
            new(key: null, kind: RowKind.Stat, pick: RowPick.NONE)
            {
                Header = label,
                Body = value,
                IsEnabled = false,
            };

        public static ShownRow Label(string body, Color? bodyColor = null, bool wrapIfLong = false,
            float? baseHeight = null) =>
            new(key: null, kind: RowKind.Label, pick: RowPick.NONE)
            {
                Body = body,
                BodyColor = bodyColor,
                WrapIfLong = wrapIfLong,
                BaseHeight = baseHeight,
                IsEnabled = false,
            };

        public static ShownRow Button(RowKey key, string body, RowPick pick, bool enabled = true,
            string header = null, Color? bodyColor = null, float? baseHeight = null, bool wrapIfLong = false,
            bool isCurrent = false, bool isDefault = false, bool allowTinyText = false) =>
            new(key: key, kind: RowKind.Button, pick: pick)
            {
                Header = header,
                Body = body,
                BodyColor = bodyColor,
                IsEnabled = enabled,
                IsCurrent = isCurrent,
                IsDefault = isDefault,
                AllowTinyText = allowTinyText,
                BaseHeight = baseHeight,
                WrapIfLong = wrapIfLong,
            };

        public static ShownRow TwoLine(RowKey key, string body, RowPick pick, float height,
            bool enabled = true, bool isCurrent = false, bool isDefault = false) =>
            new(key: key, kind: RowKind.TwoLine, pick: pick)
            {
                Body = body,
                IsEnabled = enabled,
                IsCurrent = isCurrent,
                IsDefault = isDefault,
                BaseHeight = height,
            };

        public static ShownRow ReadyButton(string body) =>
            new(key: RowId.Ready, kind: RowKind.ReadyButton, pick: RowPick.READY)
            {
                Body = body,
            };

        public static ShownRow SittingOut(string body, string reason) =>
            new(key: RowId.SittingOut, kind: RowKind.SittingOut, pick: RowPick.NONE)
            {
                Body = body,
                Reason = reason,
                BodyColor = Color.white,
                IsEnabled = false,
                WrapIfLong = reason != null,
                BaseHeight = reason != null ? CardView.TWO_LINE_ROW_HEIGHT : null,
            };

        public static ShownRow SmallButton(RowKey key, string body, RowPick pick,
            Color? accentColor = null, Color? selectedAccentColor = null) =>
            new(key: key, kind: RowKind.SmallButton, pick: pick)
            {
                Body = body,
                AccentColor = accentColor,
                SelectedAccentColor = selectedAccentColor,
            };

        public static ShownRow InstrumentRow(string body, float height, bool enabled, bool wrapIfLong,
            string header, Color? bodyColor, IReadOnlyList<Instrument> ringInstruments, Instrument ringSelected,
            SongEntry ringSong) =>
            new(
                key: RowKey.LinkTo(ScreenId.Instrument),
                kind: RowKind.Instrument,
                pick: RowPick.OpenScreen(ScreenId.Instrument))
            {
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

        public static ShownRow Profile(YargProfile profile, string body, Color? bodyColor, bool isDefault,
            SeatTagInfo? seatTag = null) =>
            new(key: new RowKey(RowId.Profile, profile), kind: RowKind.Profile, pick: RowPick.ChooseProfile(profile))
            {
                Body = body,
                BodyColor = bodyColor,
                IsDefault = isDefault,
                SeatTag = seatTag,
            };

        public static ShownRow GuestProfile(string body, bool isDefault) =>
            new(key: new RowKey(RowId.GuestProfile), kind: RowKind.Profile, pick: RowPick.ChooseGuestProfile())
            {
                Body = body,
                IsDefault = isDefault,
            };

        public static ShownRow Stepper(RowKey key, string header, StepperKind stepper, string stepperText) =>
            new(key: key, kind: RowKind.Stepper, pick: RowPick.StepStepper(stepper))
            {
                Header = header,
                StepperText = stepperText,
                AllowTinyText = true,
            };

        public static ShownRow Meter(MicDevice mic, string body, Color? bodyColor) =>
            new(key: new RowKey(RowId.Microphone, mic), kind: RowKind.Meter, pick: RowPick.RemoveMic(mic))
            {
                Body = body,
                BodyColor = bodyColor,
                WrapIfLong = true,
            };

        public static ShownRow Toggle(RowKey key, string body, RowPick pick, bool toggleOn) =>
            new(key: key, kind: RowKind.Toggle, pick: pick)
            {
                Body = body,
                ToggleOn = toggleOn,
            };
    }

    /// <summary>
    /// The header of a card screen shows: its heading text or its player's profile and ready state.
    /// </summary>
    internal sealed class ShownHeader
    {
        private ShownHeader(string heading, YargProfile profile, bool isReady)
        {
            Heading = heading;
            Profile = profile;
            IsReady = isReady;
        }

        public string Heading { get; }
        public YargProfile Profile { get; }
        public bool IsReady { get; }

        public static ShownHeader Titled(string heading) => new(heading, profile: null, isReady: false);

        public static ShownHeader ForPlayer(YargProfile profile, bool isReady) =>
            new(heading: null, profile, isReady);
    }

    /// <summary>
    /// Everything one card screen shows: its header and its rows.
    /// </summary>
    internal sealed class ShownScreen
    {
        public ShownScreen(ShownHeader header, IReadOnlyList<ShownRow> rows)
        {
            Header = header;
            Rows = rows;
        }

        public ShownHeader Header { get; }
        public IReadOnlyList<ShownRow> Rows { get; }
    }
}
