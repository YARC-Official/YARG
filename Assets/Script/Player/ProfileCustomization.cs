using System.Collections.Generic;
using YARG.Core;
using YARG.Core.Game;
using YARG.Settings;
using YARG.Venue.Characters;

namespace YARG.Player
{
    /// <summary>
    /// Unity-side helpers for the venue customization stored on <see cref="YargProfile"/>.
    /// Selections are kept as opaque slugs so that YARG.Core never has to know about custom
    /// characters.
    /// </summary>
    public static class ProfileCustomization
    {
        private const string FILE_SLUG = "file";
        private const string ADDRESSABLE_SLUG = "addressable";
        private const string LOCAL_SLUG = "local";
        private const string LAUNCHER_SLUG = "launcher";

        /// <summary>
        /// Whether the assign popups offer per-player targets in addition to the global one.
        /// </summary>
        public static bool EnablePerProfileContent => true;

        /// <summary>
        /// The custom character this profile prefers.
        /// </summary>
        public static CustomCharacterInfo? GetCharacter(YargProfile profile)
        {
            return profile is null ? null : DecodeCharacter(profile.CustomCharacter);
        }

        public static void SetCharacter(YargProfile profile, CustomCharacterInfo? character)
        {
            if (profile is null)
            {
                return;
            }

            profile.CustomCharacter = EncodeCharacter(character);
        }

        /// <summary>
        /// The character this player actually used for the current song, as recorded into replays.
        /// </summary>
        public static CustomCharacterInfo? GetUsedCharacter(YargProfile profile)
        {
            return profile is null ? null : DecodeCharacter(profile.VenueCharacter);
        }

        public static void SetUsedCharacter(YargProfile profile, CustomCharacterInfo? character)
        {
            if (profile is null)
            {
                return;
            }

            profile.VenueCharacter = EncodeCharacter(character);
        }

        /// <summary>
        /// Encodes a character as <c>&lt;source&gt;:&lt;identifier&gt;</c>, or an empty string for none.
        /// </summary>
        public static string EncodeCharacter(CustomCharacterInfo? character)
        {
            if (character is not { } info || info.Source == CustomCharacterSource.None)
            {
                return string.Empty;
            }

            string source = info.Source switch
            {
                CustomCharacterSource.Addressable => ADDRESSABLE_SLUG,
                _                                 => FILE_SLUG,
            };

            return EncodeSlug(source, info.Identifier);
        }

        public static CustomCharacterInfo? DecodeCharacter(string character)
        {
            if (!TryDecodeSlug(character, out string sourceSlug, out string identifier))
            {
                return null;
            }

            var source = sourceSlug switch
            {
                FILE_SLUG        => CustomCharacterSource.File,
                ADDRESSABLE_SLUG => CustomCharacterSource.Addressable,
                _                => CustomCharacterSource.None,
            };

            if (source == CustomCharacterSource.None)
            {
                return null;
            }

            return new CustomCharacterInfo
            {
                Source = source,
                Identifier = identifier,
            };
        }

        /// <summary>
        /// The custom instrument this profile prefers for the given slot.
        /// </summary>
        public static CustomInstrumentInfo? GetInstrument(YargProfile profile, VenueCharacter.CharacterType slot)
        {
            if (profile is null)
            {
                return null;
            }

            if (profile.CustomInstruments is null)
            {
                profile.CustomInstruments = new Dictionary<string, string>();
            }

            return profile.CustomInstruments.TryGetValue(slot.ToString(), out string instrument)
                ? DecodeInstrument(instrument)
                : null;
        }

        public static void SetInstrument(YargProfile profile, VenueCharacter.CharacterType slot,
            CustomInstrumentInfo? instrument)
        {
            if (profile is null)
            {
                return;
            }

            if (profile.CustomInstruments is null)
            {
                profile.CustomInstruments = new Dictionary<string, string>();
            }

            if (EncodeInstrument(instrument) is { Length: > 0 } encoded)
            {
                profile.CustomInstruments[slot.ToString()] = encoded;
            }
            else
            {
                profile.CustomInstruments.Remove(slot.ToString());
            }
        }

        /// <summary>
        /// The instrument this player actually used for the current song, as recorded into replays.
        /// </summary>
        public static CustomInstrumentInfo? GetUsedInstrument(YargProfile profile)
        {
            return profile is null ? null : DecodeInstrument(profile.VenueInstrument);
        }

        public static void SetUsedInstrument(YargProfile profile, CustomInstrumentInfo? instrument)
        {
            if (profile is null)
            {
                return;
            }

            profile.VenueInstrument = EncodeInstrument(instrument);
        }

        /// <summary>
        /// Encodes an instrument as <c>&lt;source&gt;:&lt;identifier&gt;</c>, or an empty string for none.
        /// </summary>
        public static string EncodeInstrument(CustomInstrumentInfo? instrument)
        {
            if (instrument is not { } info || info.Source == CustomInstrumentSource.None)
            {
                return string.Empty;
            }

            string source = info.Source switch
            {
                CustomInstrumentSource.Addressable  => ADDRESSABLE_SLUG,
                CustomInstrumentSource.LauncherFile => LAUNCHER_SLUG,
                _                                   => LOCAL_SLUG,
            };

            return EncodeSlug(source, info.Identifier);
        }

        public static CustomInstrumentInfo? DecodeInstrument(string instrument)
        {
            if (!TryDecodeSlug(instrument, out string sourceSlug, out string identifier))
            {
                return null;
            }

            var source = sourceSlug switch
            {
                LOCAL_SLUG       => CustomInstrumentSource.LocalFile,
                LAUNCHER_SLUG    => CustomInstrumentSource.LauncherFile,
                ADDRESSABLE_SLUG => CustomInstrumentSource.Addressable,
                _                => CustomInstrumentSource.None,
            };

            if (source == CustomInstrumentSource.None)
            {
                return null;
            }

            return new CustomInstrumentInfo
            {
                Source = source,
                Identifier = identifier,
            };
        }

        /// <summary>
        /// Builds <c>&lt;source&gt;:&lt;identifier&gt;</c>; everything after the first separator is the identifier,
        /// verbatim.
        /// </summary>
        private static string EncodeSlug(string sourceSlug, string identifier)
        {
            return string.IsNullOrEmpty(identifier) ? string.Empty : sourceSlug + ':' + identifier;
        }

        private static bool TryDecodeSlug(string slug, out string sourceSlug, out string identifier)
        {
            sourceSlug = null;
            identifier = null;

            if (string.IsNullOrEmpty(slug))
            {
                return false;
            }

            int separator = slug.IndexOf(':');
            if (separator <= 0)
            {
                return false;
            }

            identifier = slug[(separator + 1)..];
            if (string.IsNullOrEmpty(identifier))
            {
                return false;
            }

            sourceSlug = slug[..separator];
            return true;
        }

        /// <summary>
        /// The players whose customization applies right now.
        /// </summary>
        public static List<YargPlayer> GetAssignablePlayers()
        {
            return GetAssignablePlayers(PlayerContainer.Players);
        }

        public static List<YargPlayer> GetAssignablePlayers(IReadOnlyList<YargPlayer> players)
        {
            var assignable = new List<YargPlayer>();

            foreach (var player in players)
            {
                if (!player.SittingOut)
                {
                    assignable.Add(player);
                }
            }

            return assignable;
        }

        public static VenueCharacter.CharacterType? GetSlotForInstrument(Instrument instrument)
        {
            switch (instrument)
            {
                case Instrument.FiveFretGuitar:
                case Instrument.SixFretGuitar:
                case Instrument.FiveFretRhythm:
                case Instrument.SixFretRhythm:
                case Instrument.FiveFretCoopGuitar:
                case Instrument.SixFretCoopGuitar:
                case Instrument.ProGuitar_17Fret:
                case Instrument.ProGuitar_22Fret:
                    return VenueCharacter.CharacterType.Guitar;
                case Instrument.FiveFretBass:
                case Instrument.SixFretBass:
                case Instrument.ProBass_17Fret:
                case Instrument.ProBass_22Fret:
                    return VenueCharacter.CharacterType.Bass;
                case Instrument.FourLaneDrums:
                case Instrument.ProDrums:
                case Instrument.FiveLaneDrums:
                case Instrument.EliteDrums:
                    return VenueCharacter.CharacterType.Drums;
                case Instrument.Keys:
                case Instrument.ProKeys:
                    return VenueCharacter.CharacterType.Keys;
                case Instrument.Vocals:
                case Instrument.Harmony:
                case Instrument.PartyVocals:
                    return VenueCharacter.CharacterType.Vocals;
                default:
                    return null;
            }
        }

        public static YargPlayer GetPlayerForSlot(VenueCharacter.CharacterType slot)
        {
            return GetPlayerForSlot(PlayerContainer.Players, slot);
        }

        public static YargPlayer GetPlayerForSlot(IReadOnlyList<YargPlayer> players, VenueCharacter.CharacterType slot)
        {
            foreach (var player in players)
            {
                if (!player.SittingOut && GetSlotForInstrument(player.Profile.CurrentInstrument) == slot)
                {
                    return player;
                }
            }

            return null;
        }

        public static CustomCharacterInfo? GetCharacterForSlot(VenueCharacter.CharacterType slot)
        {
            return GetCharacterForSlot(PlayerContainer.Players, slot);
        }

        public static CustomCharacterInfo? GetCharacterForSlot(IReadOnlyList<YargPlayer> players,
            VenueCharacter.CharacterType slot)
        {
            var player = GetPlayerForSlot(players, slot);
            return player is null ? null : GetCharacter(player.Profile);
        }

        public static CustomInstrumentInfo? GetInstrumentForSlot(VenueCharacter.CharacterType slot)
        {
            return GetInstrumentForSlot(PlayerContainer.Players, slot);
        }

        public static CustomInstrumentInfo? GetInstrumentForSlot(IReadOnlyList<YargPlayer> players,
            VenueCharacter.CharacterType slot)
        {
            var player = GetPlayerForSlot(players, slot);
            return player is null ? null : GetInstrument(player.Profile, slot);
        }
    }
}
