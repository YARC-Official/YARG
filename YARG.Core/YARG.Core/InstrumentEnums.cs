using System;
using System.Runtime.CompilerServices;
using YARG.Core.Chart;
using YARG.Core.Song;

namespace YARG.Core
{
    // !DO NOT MODIFY THE VALUES OR ORDER OF THESE ENUMS!
    // Since they are serialized in replays, they *must* remain the same across changes.
    // Add new values in the gaps between reserved ranges, or reserve a new range at the end of the enum.

    /// <summary>
    /// Available game modes.
    /// </summary>
    public enum GameMode : byte
    {
        // Game modes are reserved in multiples of 5
        // 0-4: Guitar
        FiveFretGuitar = 0,
        SixFretGuitar = 1,

        // 5-9: Drums
        FourLaneDrums = 5,
        FiveLaneDrums = 6,
        EliteDrums = 7,

        // 10-14: Pro instruments
        ProGuitar = 10,
        ProKeys = 11, // Includes Pro and Five-Lane

        // 15-19: Vocals
        Vocals = 15,
        PartyVocals = 16,

        // 20-24: Other
        // Dj = 20,

        Menu = byte.MaxValue, // 255
    }

    /// <summary>
    /// Available instruments.
    /// </summary>
    public enum Instrument : byte
    {
        // Instruments are reserved in multiples of 10
        // 0-9: 5-fret guitar
        FiveFretGuitar = 0,
        FiveFretBass = 1,
        FiveFretRhythm = 2,
        FiveFretCoopGuitar = 3,
        Keys = 4,

        // 10-19: 6-fret guitar
        SixFretGuitar = 10,
        SixFretBass = 11,
        SixFretRhythm = 12,
        SixFretCoopGuitar = 13,
        SixLaneKeys = 14,

        // 20-29: Drums
        FourLaneDrums = 20,
        ProDrums = 21,
        FiveLaneDrums = 22,
        EliteDrums = 23,

        // 30-39: Pro instruments
        ProGuitar_17Fret = 30,
        ProGuitar_22Fret = 31,
        ProBass_17Fret = 32,
        ProBass_22Fret = 33,

        ProKeys = 34,

        // 40-49: Vocals
        Vocals = 40,
        Harmony = 41,
        PartyVocals = 42,

        // 50-59: DJ
        // DjSingle = 50,
        // DjDouble = 51,

        Band = byte.MaxValue
    }

    /// <summary>
    /// Available difficulty levels.
    /// </summary>
    public enum Difficulty : byte
    {
        Beginner = 0,
        Easy = 1,
        Medium = 2,
        Hard = 3,
        Expert = 4,
        ExpertPlus = 5,
    }

    /// <summary>
    /// Available difficulty levels.
    /// <remarks>DO NOT MAKE THIS LARGER THAN A BYTE!</remarks>
    /// </summary>
    [Flags]
    public enum DifficultyMask : byte
    {
        None = 0,

        Beginner   = 1 << Difficulty.Beginner,
        Easy       = 1 << Difficulty.Easy,
        Medium     = 1 << Difficulty.Medium,
        Hard       = 1 << Difficulty.Hard,
        Expert     = 1 << Difficulty.Expert,
        ExpertPlus = 1 << Difficulty.ExpertPlus,

        All = Beginner | Easy | Medium | Hard | Expert | ExpertPlus,
    }

    /// <summary>
    /// Available drum star power activation types.
    /// </summary>
    public enum StarPowerActivationType : byte
    {
        // Ordered chronologically -- DO NOT REORDER!!
        Freestyle     = 0, // Old Rock Band style    // TODO: Implement
        RightmostLane = 1, // Modern Rock Band style // TODO: Implement
        RightmostNote = 2, // Clone Hero style
        AllNotes      = 3, // Old YARG style
    }

    /// <summary>
    /// Options for displaying a dedicated open note lane in non-Pro Keys.
    /// </summary>
    public enum OpenLaneDisplayType : byte
    {
        // Serialized; do not reorder
        Never                   = 0,
        Always                  = 1,
        IfChartContainsOpens    = 2
    }

    /// <summary>
    /// Potential entries in a drums highway ordering
    /// </summary>
    public enum DrumsHighwayItem : byte
    {
        // Serialized; do not reorder
        Kick                    = 0,
        Kick1x                  = 1,
        Kick2x                  = 2,
        Kick2xConditional       = 3,

        Red             = 4,
        Yellow          = 5,
        Blue            = 6,
        Green           = 7,

        YellowCymbal    = 8,
        BlueCymbal      = 9,
        GreenCymbal     = 10,

        YellowDrum      = 11,
        BlueDrum        = 12,
        GreenDrum       = 13,

        Orange          = 14
    }

    public enum PartyVocalsChartPreference : byte
    {
        Harmony = 0,
        Solo = 1
    }

    public static class ChartEnumExtensions
    {
        /// <summary>
        /// Maps a 6-fret instrument to its 5-fret equivalent for chart fallback.
        /// When a 6-fret chart is not available, the corresponding 5-fret chart
        /// can be used instead since fret values map 1:1 (Green=1→Black1=1, etc.).
        /// </summary>
        public static Instrument ToFiveFretEquivalent(this Instrument instrument)
        {
            return instrument switch
            {
                Instrument.SixFretGuitar     => Instrument.FiveFretGuitar,
                Instrument.SixFretBass       => Instrument.FiveFretBass,
                Instrument.SixFretRhythm     => Instrument.FiveFretRhythm,
                Instrument.SixFretCoopGuitar => Instrument.FiveFretCoopGuitar,
                Instrument.SixLaneKeys       => Instrument.Keys,
                _ => instrument
            };
        }

        /// <summary>
        /// Checks if an instrument is a 6-fret guitar variant.
        /// </summary>
        public static bool IsSixFret(this Instrument instrument)
        {
            return instrument is Instrument.SixFretGuitar or Instrument.SixFretBass
                or Instrument.SixFretRhythm or Instrument.SixFretCoopGuitar or Instrument.SixLaneKeys;
        }

        public static GameMode ToNativeGameMode(this Instrument instrument)
        {
            return instrument switch
            {
                Instrument.FiveFretGuitar or
                Instrument.FiveFretBass or
                Instrument.FiveFretRhythm or
                Instrument.FiveFretCoopGuitar or
                Instrument.Keys => GameMode.FiveFretGuitar,

                Instrument.SixFretGuitar or
                Instrument.SixFretBass or
                Instrument.SixFretRhythm or
                Instrument.SixFretCoopGuitar or
                // TODO: When 6L keys is implemented, move it to its own game mode
                Instrument.SixLaneKeys => GameMode.SixFretGuitar,

                Instrument.FourLaneDrums or
                Instrument.ProDrums => GameMode.FourLaneDrums,

                Instrument.FiveLaneDrums => GameMode.FiveLaneDrums,

                Instrument.EliteDrums => GameMode.EliteDrums,

                Instrument.ProGuitar_17Fret or
                Instrument.ProGuitar_22Fret or
                Instrument.ProBass_17Fret or
                Instrument.ProBass_22Fret => GameMode.ProGuitar,

                Instrument.ProKeys => GameMode.ProKeys,

                Instrument.Vocals or
                Instrument.Harmony => GameMode.Vocals,
                Instrument.PartyVocals => GameMode.PartyVocals,

                // Instrument.DjSingle => GameMode.Dj,
                // Instrument.DjDouble => GameMode.Dj,

                _ => throw new NotImplementedException($"Unhandled instrument {instrument}!")
            };
        }

        public static Instrument[] PossibleInstruments(this GameMode gameMode)
        {
            return gameMode switch
            {
                GameMode.FiveFretGuitar => new[]
                {
                    Instrument.FiveFretGuitar,
                    Instrument.FiveFretBass,
                    Instrument.FiveFretRhythm,
                    Instrument.FiveFretCoopGuitar,
                    Instrument.Keys,
                },
                GameMode.SixFretGuitar => new[]
                {
                    Instrument.SixFretGuitar,
                    Instrument.SixFretBass,
                    Instrument.SixFretRhythm,
                    Instrument.SixFretCoopGuitar,
                    Instrument.SixLaneKeys,
                    // 5F is playable on 6F through the magical power of conversions
                    Instrument.FiveFretGuitar,
                    Instrument.FiveFretBass,
                    Instrument.FiveFretRhythm,
                    Instrument.FiveFretCoopGuitar,
                    Instrument.Keys,
                },
                GameMode.FourLaneDrums => new[]
                {
                    Instrument.FourLaneDrums,
                    Instrument.ProDrums,
                },
                GameMode.FiveLaneDrums => new[]
                {
                    Instrument.FiveLaneDrums
                },
                GameMode.EliteDrums => new[]
                {
                    Instrument.FourLaneDrums,
                    Instrument.ProDrums,
                    Instrument.EliteDrums,
                    Instrument.FiveLaneDrums,
                },
                GameMode.ProGuitar => new[]
                {
                    Instrument.ProGuitar_17Fret,
                    Instrument.ProGuitar_22Fret,
                    Instrument.ProBass_17Fret,
                    Instrument.ProBass_22Fret,
                },
                GameMode.ProKeys => new[]
                {
                    Instrument.ProKeys,
                    Instrument.Keys,
                    // Instrument.SixLaneKeys, TODO: Not yet implemented; needs 6L Keys player support
                    Instrument.FiveFretGuitar,
                    Instrument.FiveFretBass,
                    Instrument.FiveFretRhythm,
                    Instrument.FiveFretCoopGuitar
                },
                GameMode.PartyVocals => new[] { Instrument.PartyVocals },
                GameMode.Vocals => new[]
                {
                    Instrument.Vocals,
                    Instrument.Harmony,
                    Instrument.PartyVocals
                },
                // GameMode.Dj             => new[]
                // {
                //     Instrument.DjSingle,
                //     Instrument.DjDouble,
                // },
                _ => throw new NotImplementedException($"Unhandled game mode {gameMode}!")
            };
        }

        public static Instrument[] PossibleInstrumentsForSong(this GameMode gameMode, SongEntry entry)
        {
            return gameMode switch
            {
                GameMode.EliteDrums     => entry.HasInstrument(Instrument.FiveLaneDrums) ?
                    new[]
                    {
                        Instrument.FiveLaneDrums,
                        //Instrument.EliteDrums,
                    } :
                    new[] {
                        Instrument.FourLaneDrums,
                        Instrument.ProDrums,
                        //Instrument.EliteDrums,
                    },
                GameMode.SixFretGuitar => new[]
                {
                    Instrument.SixFretGuitar,
                    Instrument.SixFretBass,
                    Instrument.SixFretRhythm,
                    Instrument.SixFretCoopGuitar,
                    Instrument.SixLaneKeys,
                    // Allow selecting 5-fret tracks in 6-fret mode (pro keys pattern)
                    Instrument.FiveFretGuitar,
                    Instrument.FiveFretBass,
                    Instrument.FiveFretRhythm,
                    Instrument.FiveFretCoopGuitar,
                    Instrument.Keys
                },
                _  => PossibleInstruments(gameMode)
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static DifficultyMask ToDifficultyMask(this Difficulty difficulty)
        {
            return (DifficultyMask) (1 << (int) difficulty);
        }

        public static Difficulty ToDifficulty(this DifficultyMask difficulty)
        {
            return difficulty switch
            {
                DifficultyMask.Beginner   => Difficulty.Beginner,
                DifficultyMask.Easy       => Difficulty.Easy,
                DifficultyMask.Medium     => Difficulty.Medium,
                DifficultyMask.Hard       => Difficulty.Hard,
                DifficultyMask.Expert     => Difficulty.Expert,
                DifficultyMask.ExpertPlus => Difficulty.ExpertPlus,
                _ => throw new ArgumentException($"Cannot convert difficulty mask {difficulty} into a single difficulty!")
            };
        }
    }
}