#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using YARG.Core.Chart;
using YARG.Core.Utility;
using YARG.Core.Extensions;
using System.Linq;
using System.Runtime.Serialization;
using YARG.Core.IO;

namespace YARG.Core.Game
{
    public partial class YargProfile
    {
        /// <summary>
        /// The current version for profile serialization.
        /// Increment this when adding new fields to the profile that may affect deserialization.
        /// </summary>
        internal const int PROFILE_VERSION = 13;

        public int Version;

        public Guid Id;
        public string Name;

        [NonSerialized]
        public YARGImage? Avatar;

        public bool IsBot;

        public GameMode GameMode;

        public PartyVocalsChartPreference PartyVocalsChartPreference;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public VocalBindingOrigin? VocalBindingOrigin { get; internal set; }

        [JsonIgnore]
        internal Instrument? LegacyVocalInstrument { get; set; }

        [JsonIgnore]
        internal bool HasUnifiedVocalInstrument => GameMode == GameMode.Vocals &&
            CurrentInstrument == Instrument.PartyVocals && VocalBindingOrigin.HasValue;

        public float NoteSpeed;
        public float HighwayLength;

        public bool LeftyFlip;

        /// <summary>
        /// Whether this profile's menu inputs can drive the main menus. When false, the player
        /// can still use their own overshell, but their input never reaches the other menus.
        /// </summary>
        public bool CanControlMenus;
        public bool CanControlOvershell;

        public bool RangeEnabled;

        public int FourLaneDrumsHighwayOrderingLength;
        public DrumsHighwayItem[] FourLaneDrumsHighwayOrdering;

        public int ProDrumsHighwayOrderingLength;
        public DrumsHighwayItem[] ProDrumsHighwayOrdering;

        public int FiveLaneDrumsHighwayOrderingLength;
        public DrumsHighwayItem[] FiveLaneDrumsHighwayOrdering;

        public bool UseCymbalModels;

        public OpenLaneDisplayType OpenLaneDisplayType;

        public bool ProKeysChordNames;

        public StarPowerActivationType StarPowerActivationType;

        public int? AutoConnectOrder;

        public long InputCalibrationMilliseconds;
        public double InputCalibrationSeconds
        {
            get => InputCalibrationMilliseconds / 1000.0;
            set => InputCalibrationMilliseconds = (long) (value * 1000);
        }

        public bool HasValidInstrument => HasUnifiedVocalInstrument || GameMode.PossibleInstruments().Contains(CurrentInstrument);

        public Guid EnginePreset;

        /// <summary>
        /// Client-defined, opaque description of the custom venue character this player prefers.
        /// Persisted with the profile; YARG.Core never interprets the value.
        /// </summary>
        public string CustomCharacter;

        /// <summary>
        /// Client-defined, opaque map of the custom venue instruments this player prefers, keyed by
        /// role name. Persisted with the profile; YARG.Core never interprets the keys or the values.
        /// </summary>
        public Dictionary<string, string> CustomInstruments;

        /// <summary>
        /// Client-defined, opaque description of the venue character this player used. Only
        /// carried in replays; YARG.Core never interprets the value.
        /// </summary>
        [JsonIgnore]
        public string VenueCharacter;

        /// <summary>
        /// Client-defined, opaque description of the venue instrument this player used. Only
        /// carried in replays; YARG.Core never interprets the value.
        /// </summary>
        [JsonIgnore]
        public string VenueInstrument;

        public Guid ThemePreset;
        public Guid ColorProfile;
        public Guid CameraPreset;
        public Guid HighwayPreset;
        public Guid RockMeterPreset;

        /// <summary>
        /// The selected instrument.
        /// </summary>
        public Instrument CurrentInstrument;

        /// <summary>
        /// The user's preferred instrument, which may differ from CurrentInstrument when the preferred instrument
        /// is not available for a given chart. This should only be modified when the user explicitly changes their
        /// instrument selection when the previous PreferredInstrument is also available.
        /// </summary>
        public Instrument PreferredInstrument;

        /// <summary>
        /// The selected difficulty.
        /// </summary>
        public Difficulty CurrentDifficulty;

        /// <summary>
        /// The difficulty to be saved in the profile.
        ///
        /// If a song does not contain this difficulty, so long as the player
        /// does not *explicitly* and *manually* change the difficulty, this value
        /// should remain unchanged.
        /// </summary>
        public Difficulty DifficultyFallback;

        /// <summary>
        /// The harmony part the player last *explicitly* selected. Mirrors
        /// <see cref="DifficultyFallback"/>: songs with fewer parts never overwrite it,
        /// so the preference survives visiting a song where it isn't available.
        /// Serialized as "HarmonyIndex" for compatibility with existing profiles.
        /// </summary>
        [JsonProperty("HarmonyIndex")]
        private byte _harmonyIndexFallback;

        private byte _harmonyIndex;

        /// <summary>
        /// The harmony index, used for determining what harmony part the player selected.
        /// Does nothing if <see cref="CurrentInstrument"/> is not a harmony.
        /// Setting this counts as an explicit selection and updates the fallback;
        /// use <see cref="ResolveHarmonyIndex"/> for per-song adjustment.
        /// </summary>
        [JsonIgnore]
        public byte HarmonyIndex
        {
            // Only expose harmony index when playing harmonies, ensures consistent behavior
            // while still allowing harmony index to persist between instrument switches
            get => (CurrentInstrument == Instrument.Harmony || CurrentInstrument == Instrument.PartyVocals)
                ? _harmonyIndex : (byte) 0;
            set => _harmonyIndex = _harmonyIndexFallback = value;
        }

        /// <summary>
        /// Recomputes the effective harmony index for a song with
        /// <paramref name="harmonyPartCount"/> parts from the player's last explicit
        /// selection, clamping to the highest available part rather than resetting to
        /// zero. The explicit selection itself is left untouched, so a song with fewer
        /// parts doesn't erase the preference (same behavior as
        /// <see cref="DifficultyFallback"/> for Expert+). Operates on the raw backing
        /// field so it works regardless of <see cref="CurrentInstrument"/>.
        /// </summary>
        public void ResolveHarmonyIndex(int harmonyPartCount)
        {
            if (harmonyPartCount <= 0)
                return;

            _harmonyIndex = _harmonyIndexFallback < harmonyPartCount
                ? _harmonyIndexFallback
                : (byte) (harmonyPartCount - 1);
        }

        /// <summary>
        /// The modifiers the player explicitly selected, as saved in the profile.
        /// Serialized under the same property name as the old combined value so
        /// existing profiles load unchanged.
        /// </summary>
        [JsonProperty("CurrentModifiers")]
        private Modifier _savedModifiers;

        /// <summary>
        /// The modifiers in effect for gameplay, as a flag.
        /// Use <see cref="AddSingleModifier"/> and <see cref="RemoveModifiers"/> to modify;
        /// these also update the saved selection. <see cref="ApplySessionModifiers"/> changes
        /// only this value, leaving the saved selection intact.
        /// </summary>
        [JsonIgnore]
        public Modifier CurrentModifiers { get; private set; }

        /// <summary>
        /// The last time this profile was used.
        /// </summary>
        public DateTime LastUsed;

        public YargProfile()
        {
            Id = Guid.NewGuid();
            Name = "Default";
            GameMode = GameMode.FiveFretGuitar;
            NoteSpeed = 6;
            HighwayLength = 1;
            LeftyFlip = false;
            CanControlMenus = true;
            CanControlOvershell = true;
            RangeEnabled = true;
            FourLaneDrumsHighwayOrderingLength = 4;
            FourLaneDrumsHighwayOrdering = DEFAULT_FOUR_LANE_ORDERING;
            ProDrumsHighwayOrderingLength = 4;
            ProDrumsHighwayOrdering = DEFAULT_FOUR_LANE_ORDERING;
            FiveLaneDrumsHighwayOrderingLength = 5;
            FiveLaneDrumsHighwayOrdering = DEFAULT_FIVE_LANE_ORDERING;
            UseCymbalModels = true;
            StarPowerActivationType = StarPowerActivationType.RightmostNote;
            OpenLaneDisplayType = OpenLaneDisplayType.Never;
            ProKeysChordNames = false;

            // Set preset IDs to default
            ColorProfile = Game.ColorProfile.Default.Id;
            CameraPreset = Game.CameraPreset.Default.Id;
            HighwayPreset = Game.HighwayPreset.Default.Id;
            RockMeterPreset = Game.RockMeterPreset.Normal.Id;

            // Default to easy difficulty
            CurrentDifficulty = Difficulty.Easy;
            CurrentModifiers = Modifier.None;
            _savedModifiers = Modifier.None;
        }

        public YargProfile(Guid id) : this()
        {
            Id = id;
        }

        public YargProfile(ref FixedArrayStream stream) : this(ref stream, 0) { }

        internal YargProfile(ref FixedArrayStream stream, int replayVersion)
        {
            Version = stream.Read<int>(Endianness.Little);

            Name = stream.ReadString();

            EnginePreset = stream.ReadGuid();

            ThemePreset = stream.ReadGuid();
            ColorProfile = stream.ReadGuid();
            CameraPreset = stream.ReadGuid();

            if (Version >= 2)
            {
                HighwayPreset = stream.ReadGuid();
            }
            // This uses CurrentInstrument instead of PreferredInstrument because in replays we only care
            // what instrument is actually being used for the current chart
            CurrentInstrument = (Instrument) stream.ReadByte();
            CurrentDifficulty = (Difficulty) stream.ReadByte();
            CurrentModifiers = (Modifier) stream.Read<ulong>(Endianness.Little);
            _savedModifiers = CurrentModifiers;
            _harmonyIndex = _harmonyIndexFallback = stream.ReadByte();

            NoteSpeed = stream.Read<float>(Endianness.Little);
            HighwayLength = stream.Read<float>(Endianness.Little);
            LeftyFlip = stream.ReadBoolean();

            if (Version >= 3)
            {
                RangeEnabled = stream.ReadBoolean();
            }

            if (Version >= 4)
            {
                UseCymbalModels = stream.ReadBoolean();
                var splitProTomsAndCymbals = stream.ReadBoolean();
                var swapSnareAndHiHat = stream.ReadBoolean();
                var swapCrashAndRide = stream.ReadBoolean();

                if (Version < 8) // Interpret the old split-all and single-swap settings into highway orderings
                {
                    FourLaneDrumsHighwayOrderingLength = 4;
                    FourLaneDrumsHighwayOrdering = DEFAULT_FOUR_LANE_ORDERING;

                    ProDrumsHighwayOrderingLength = splitProTomsAndCymbals ? 7 : 4;
                    ProDrumsHighwayOrdering = splitProTomsAndCymbals ? new DrumsHighwayItem[]
                    {
                        swapSnareAndHiHat ?  DrumsHighwayItem.YellowCymbal : DrumsHighwayItem.Red,
                        swapSnareAndHiHat ?  DrumsHighwayItem.Red : DrumsHighwayItem.YellowCymbal,
                        DrumsHighwayItem.YellowDrum,
                        swapCrashAndRide ? DrumsHighwayItem.GreenCymbal : DrumsHighwayItem.BlueCymbal,
                        DrumsHighwayItem.BlueDrum,
                        swapCrashAndRide ? DrumsHighwayItem.BlueCymbal : DrumsHighwayItem.GreenCymbal,
                        DrumsHighwayItem.GreenDrum,
                    } : DEFAULT_FOUR_LANE_ORDERING;

                    FiveLaneDrumsHighwayOrderingLength = 5;
                    FiveLaneDrumsHighwayOrdering = new DrumsHighwayItem[]
                    {
                        swapSnareAndHiHat ? DrumsHighwayItem.Yellow : DrumsHighwayItem.Red,
                        swapSnareAndHiHat ? DrumsHighwayItem.Red : DrumsHighwayItem.Yellow,
                        DrumsHighwayItem.Blue,
                        DrumsHighwayItem.Orange,
                        DrumsHighwayItem.Green
                    };
                }
            } else
            {
                FourLaneDrumsHighwayOrderingLength = 4;
                FourLaneDrumsHighwayOrdering = DEFAULT_FOUR_LANE_ORDERING;
                ProDrumsHighwayOrderingLength = 4;
                ProDrumsHighwayOrdering = DEFAULT_FOUR_LANE_ORDERING;
                FiveLaneDrumsHighwayOrderingLength = 5;
                FiveLaneDrumsHighwayOrdering = DEFAULT_FIVE_LANE_ORDERING;
            }

            if (Version >= 5)
            {
                StarPowerActivationType = (StarPowerActivationType) stream.ReadByte();
            }
            else
            {
                StarPowerActivationType = StarPowerActivationType.RightmostNote;
            }

            if (Version >= 6)
            {
                GameMode = (GameMode) stream.ReadByte();
            }
            else
            {
                GameMode = CurrentInstrument.ToNativeGameMode();
            }

            if (Version >= 7)
            {
                OpenLaneDisplayType = (OpenLaneDisplayType) stream.ReadByte();
            }
            else
            {
                OpenLaneDisplayType = OpenLaneDisplayType.Never;
            }

            if (Version >= 8)
            {
                FourLaneDrumsHighwayOrderingLength = stream.ReadByte();
                FourLaneDrumsHighwayOrdering = new DrumsHighwayItem[FourLaneDrumsHighwayOrderingLength];
                for (var i = 0; i < FourLaneDrumsHighwayOrderingLength; i++)
                {
                    FourLaneDrumsHighwayOrdering[i] = (DrumsHighwayItem)stream.ReadByte();
                }

                ProDrumsHighwayOrderingLength = stream.ReadByte();
                ProDrumsHighwayOrdering = new DrumsHighwayItem[ProDrumsHighwayOrderingLength];
                for (var i = 0; i < ProDrumsHighwayOrderingLength; i++)
                {
                    ProDrumsHighwayOrdering[i] = (DrumsHighwayItem) stream.ReadByte();
                }

                FiveLaneDrumsHighwayOrderingLength = stream.ReadByte();
                FiveLaneDrumsHighwayOrdering = new DrumsHighwayItem[FiveLaneDrumsHighwayOrderingLength];
                for (var i = 0; i < FiveLaneDrumsHighwayOrderingLength; i++)
                {
                    FiveLaneDrumsHighwayOrdering[i] = (DrumsHighwayItem) stream.ReadByte();
                }
            }

            if (Version >= 9)
            {
                RockMeterPreset = stream.ReadGuid();
            }

            // Development replay formats 20 and 21 used a single chart-preference byte for
            // profile v10. Upstream replay format 19 used the same profile version for venue strings.
            bool hasLegacyChartPreference = Version == 10 && replayVersion is 20 or 21;
            if (Version >= 10 && !hasLegacyChartPreference)
            {
                VenueCharacter = stream.ReadString();
                VenueInstrument = stream.ReadString();
            }

            CanControlMenus = Version < 11 || stream.ReadBoolean();
            if (Version >= 12 || hasLegacyChartPreference)
            {
                PartyVocalsChartPreference = (PartyVocalsChartPreference) stream.ReadByte();
            }

            if (Version >= 13)
            {
                ProKeysChordNames = stream.ReadBoolean();
            }
        }

        public YargProfile CloneForPlayback()
        {
            var copy = (YargProfile) MemberwiseClone();
            copy.FourLaneDrumsHighwayOrdering = FourLaneDrumsHighwayOrdering == null
                ? null! : (DrumsHighwayItem[]) FourLaneDrumsHighwayOrdering.Clone();
            copy.ProDrumsHighwayOrdering = ProDrumsHighwayOrdering == null
                ? null! : (DrumsHighwayItem[]) ProDrumsHighwayOrdering.Clone();
            copy.FiveLaneDrumsHighwayOrdering = FiveLaneDrumsHighwayOrdering == null
                ? null! : (DrumsHighwayItem[]) FiveLaneDrumsHighwayOrdering.Clone();
            if (CustomInstruments != null)
            {
                copy.CustomInstruments = new Dictionary<string, string>(CustomInstruments, CustomInstruments.Comparer);
            }
            return copy;
        }

        public void AddSingleModifier(Modifier modifier)
        {
            // Remove conflicting modifiers first
            RemoveModifiers(ModifierConflicts.FromSingleModifier(modifier));
            CurrentModifiers |= modifier;
            _savedModifiers = CurrentModifiers;
        }

        public void RemoveModifiers(Modifier modifier)
        {
            CurrentModifiers &= ~modifier;
            _savedModifiers = CurrentModifiers;
        }

        public bool IsModifierActive(Modifier modifier)
        {
            return (CurrentModifiers & modifier) == modifier;
        }

        public void CopyModifiers(YargProfile profile)
        {
            // The modifiers of the other profile are guaranteed to be correct
            CurrentModifiers = profile.CurrentModifiers;
            _savedModifiers = CurrentModifiers;
        }

        /// <summary>
        /// Takes on another profile's modifiers for the current session only:
        /// gameplay (and anything else reading <see cref="CurrentModifiers"/>) sees
        /// the source profile's modifiers, while this profile's saved selection is
        /// left untouched and will be restored on the next load.
        /// </summary>
        public void ApplySessionModifiers(YargProfile profile)
        {
            CurrentModifiers = profile.CurrentModifiers;
        }

        /// <summary>
        /// Discards any session-scoped modifiers (see <see cref="ApplySessionModifiers"/>)
        /// and puts the player's saved selection back in effect. Call when starting a
        /// fresh modifier-selection session so a previous song's imposed modifiers don't
        /// linger on the in-memory profile.
        /// </summary>
        public void RestoreSavedModifiers()
        {
            CurrentModifiers = _savedModifiers;
        }

        public void ApplyModifiers<TNote>(InstrumentDifficulty<TNote> track, SyncTrack syncTrack) where TNote : Note<TNote>
        {
            switch (GameMode)
            {
                case GameMode.FiveFretGuitar:
                case GameMode.SixFretGuitar:
                    if (track is not InstrumentDifficulty<GuitarNote> guitarTrack)
                    {
                        throw new InvalidOperationException("Cannot apply guitar modifiers to non-guitar track " +
                            $"with notes of {typeof(TNote)}!");
                    }

                    if (IsModifierActive(Modifier.OpensToGreens))
                    {
                        guitarTrack.ConvertFromOpenToGreen(syncTrack);
                    }
                    if (IsModifierActive(Modifier.AllStrums))
                    {
                        guitarTrack.ConvertToGuitarType(GuitarNoteType.Strum);
                    }
                    else if (IsModifierActive(Modifier.AllHopos))
                    {
                        guitarTrack.ConvertToGuitarType(GuitarNoteType.Hopo);
                    }
                    else if (IsModifierActive(Modifier.AllTaps))
                    {
                        guitarTrack.ConvertToGuitarType(GuitarNoteType.Tap);
                    }
                    else if (IsModifierActive(Modifier.HoposToTaps))
                    {
                        guitarTrack.ConvertFromTypeToType(GuitarNoteType.Hopo, GuitarNoteType.Tap);
                    }
                    else if (IsModifierActive(Modifier.TapsToHopos))
                    {
                        guitarTrack.ConvertFromTypeToType(GuitarNoteType.Tap, GuitarNoteType.Hopo);
                    }
                    else if (IsModifierActive(Modifier.RangeCompress))
                    {
                        guitarTrack.CompressGuitarRange();
                    }

                    break;
                case GameMode.FourLaneDrums:
                case GameMode.FiveLaneDrums:
                case GameMode.EliteDrums:
                    if (track is not InstrumentDifficulty<DrumNote> drumsTrack)
                    {
                        throw new InvalidOperationException("Cannot apply drum modifiers to non-drums track " +
                            $"with notes of {typeof(TNote)}!");
                    }

                    if (IsModifierActive(Modifier.NoKicks))
                    {
                        drumsTrack.RemoveKickDrumNotes();
                    }

                    if (IsModifierActive(Modifier.NoDynamics))
                    {
                        drumsTrack.RemoveDynamics();
                    }

                    break;
                case GameMode.ProKeys:
                    if (track is InstrumentDifficulty<ProKeysNote> proKeysTrack)
                    {
                        // Apply Pro Keys modifiers (none exist currently)
                        break;
                    }

                    if (track is InstrumentDifficulty<GuitarNote> fiveLaneKeysTrack)
                    {
                        // Apply Five-Lane Keys modifiers
                        if (IsModifierActive(Modifier.RangeCompress))
                        {
                            fiveLaneKeysTrack.CompressGuitarRange();
                        }
                        if (IsModifierActive(Modifier.OpensToGreens))
                        {
                            fiveLaneKeysTrack.ConvertFromOpenToGreen(syncTrack);
                        }
                        break;
                    }

                    else
                    {
                        throw new InvalidOperationException("Cannot apply keys modifiers to non-keys and non-guitar " +
                            $"track with notes of {typeof(TNote)}!");
                    }
                case GameMode.Vocals:
                case GameMode.PartyVocals:
                            throw new InvalidOperationException("For vocals, use ApplyVocalModifiers instead!");
                        }
        }

        public void ApplyVocalModifiers(VocalsPart vocalsPart)
        {
            if (IsModifierActive(Modifier.UnpitchedOnly))
            {
                vocalsPart.ConvertAllToUnpitched();
            }

            if (IsModifierActive(Modifier.NoVocalPercussion))
            {
                vocalsPart.RemovePercussion();
            }
        }

        public void EnsureValidInstrument()
        {
            if (!HasValidInstrument)
            {
                CurrentInstrument = GameMode.PossibleInstruments()[0];
            }

            ValidatePreferredInstrument();
        }

        [OnDeserializing]
        private void ResetVocalOriginBeforeJsonLoad(StreamingContext context)
        {
            VocalBindingOrigin = null;
            LegacyVocalInstrument = null;
        }

        [OnDeserialized]
        public void ValidateJsonDeserialization(StreamingContext context)
        {
            // Seed the effective harmony index from the saved preference; it is
            // re-resolved against each song's part count in difficulty select.
            _harmonyIndex = _harmonyIndexFallback;

            VocalProfileMigration.CaptureLegacyOrigin(this);
            ValidatePreferredInstrument();

            // The saved modifier selection is the serialized source of truth;
            // a freshly loaded profile starts with it in effect.
            CurrentModifiers = _savedModifiers;
        }

        private void ValidatePreferredInstrument()
        {
            if (HasUnifiedVocalInstrument && PreferredInstrument == Instrument.PartyVocals)
                return;

            if (!GameMode.PossibleInstruments().Contains(PreferredInstrument))
            {
                PreferredInstrument = HasValidInstrument ? CurrentInstrument : GameMode.PossibleInstruments()[0];
            }
        }

        public void ClaimProfile()
        {
            LastUsed = DateTime.Now;
        }

        // For replay serialization
        public void Serialize(BinaryWriter writer)
        {
            writer.Write(PROFILE_VERSION);

            writer.Write(Name);

            writer.Write(EnginePreset);

            writer.Write(ThemePreset);
            writer.Write(ColorProfile);
            writer.Write(CameraPreset);
            writer.Write(HighwayPreset);

            // This uses CurrentInstrument instead of PreferredInstrument because in replays we only care
            // what instrument is actually being used for the current chart
            writer.Write((byte) CurrentInstrument);
            writer.Write((byte) CurrentDifficulty);
            writer.Write((ulong) CurrentModifiers);
            writer.Write(_harmonyIndex);

            writer.Write(NoteSpeed);
            writer.Write(HighwayLength);
            writer.Write(LeftyFlip);

            writer.Write(RangeEnabled);

            writer.Write(UseCymbalModels);
            writer.Write((byte)0); // Superseded by highway orderings
            writer.Write((byte)0); // Superseded by highway orderings
            writer.Write((byte)0); // Superseded by highway orderings

            writer.Write((byte) StarPowerActivationType);

            writer.Write((byte) GameMode);

            writer.Write((byte) OpenLaneDisplayType);

            writer.Write((byte) FourLaneDrumsHighwayOrdering.Length);
            foreach (var item in FourLaneDrumsHighwayOrdering)
            {
                writer.Write((byte) item);
            }

            writer.Write((byte) ProDrumsHighwayOrdering.Length);
            foreach (var item in ProDrumsHighwayOrdering)
            {
                writer.Write((byte) item);
            }

            writer.Write((byte) FiveLaneDrumsHighwayOrdering.Length);
            foreach (var item in FiveLaneDrumsHighwayOrdering)
            {
                writer.Write((byte) item);
            }

            writer.Write(RockMeterPreset);

            writer.Write(VenueCharacter ?? string.Empty);
            writer.Write(VenueInstrument ?? string.Empty);
            writer.Write(CanControlMenus);
            writer.Write((byte) PartyVocalsChartPreference);

            writer.Write(ProKeysChordNames);
        }

        private static DrumsHighwayItem[] DEFAULT_FOUR_LANE_ORDERING = new DrumsHighwayItem[] {
            DrumsHighwayItem.Red,
            DrumsHighwayItem.Yellow,
            DrumsHighwayItem.Blue,
            DrumsHighwayItem.Green
        };

        private static DrumsHighwayItem[] DEFAULT_FIVE_LANE_ORDERING = new DrumsHighwayItem[] {
            DrumsHighwayItem.Red,
            DrumsHighwayItem.Yellow,
            DrumsHighwayItem.Blue,
            DrumsHighwayItem.Orange,
            DrumsHighwayItem.Green
        };
    }
}