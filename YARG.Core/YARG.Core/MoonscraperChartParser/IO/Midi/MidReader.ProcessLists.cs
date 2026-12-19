// Copyright (c) 2016-2020 Alexander Ong
// See LICENSE in project root for license information.

using System;
using System.Collections.Generic;
using System.Linq;
using Melanchall.DryWetMidi.Core;
using YARG.Core.Chart;
using YARG.Core.Extensions;
using YARG.Core.Logging;

namespace MoonscraperChartEditor.Song.IO
{
    internal static partial class MidReader
    {
        private static readonly List<MoonSong.MoonInstrument> LegacyStarPowerFixupWhitelist = new()
        {
            MoonSong.MoonInstrument.Guitar,
            MoonSong.MoonInstrument.GuitarCoop,
            MoonSong.MoonInstrument.Bass,
            MoonSong.MoonInstrument.Rhythm,
        };

        // Delegate for functions that parse something into the chart
        private delegate void EventProcessFn(ref EventProcessParams eventProcessParams);
        // Delegate for functions that modify how the chart should be parsed
        private delegate void ProcessModificationProcessFn(ref EventProcessParams eventProcessParams);

        private struct CommonPhraseSettings
        {
            public int starPowerNote;
            public int soloNote;
            public bool versusPhrases;
            public bool lanePhrases;
        }

        // These dictionaries map the NoteNumber of each midi note event to a specific function of how to process them
        private static readonly Dictionary<int, EventProcessFn> GuitarNoteProcessMap = BuildGuitarNoteProcessDict(enhancedOpens: false);
        private static readonly Dictionary<int, EventProcessFn> GuitarNoteProcessMap_EnhancedOpens = BuildGuitarNoteProcessDict(enhancedOpens: true);
        private static readonly Dictionary<int, EventProcessFn> GhlGuitarNoteProcessMap = BuildGhlGuitarNoteProcessDict();
        private static readonly Dictionary<int, EventProcessFn> ProGuitarNoteProcessMap = BuildProGuitarNoteProcessDict();
        private static readonly Dictionary<int, EventProcessFn> DrumsNoteProcessMap = BuildDrumsNoteProcessDict(enableVelocity: false);
        private static readonly Dictionary<int, EventProcessFn> DrumsNoteProcessMap_Velocity = BuildDrumsNoteProcessDict(enableVelocity: true);
        private static readonly Dictionary<int, EventProcessFn> VocalsNoteProcessMap = BuildVocalsNoteProcessDict(enableCensorship: false);
        private static readonly Dictionary<int, EventProcessFn> VocalsNoteProcessMap_Censorship = BuildVocalsNoteProcessDict(enableCensorship: true);
        private static readonly Dictionary<int, EventProcessFn> ProKeysNoteProcessMap = BuildProKeysNoteProcessDict();
        private static readonly Dictionary<int, EventProcessFn> EliteDrumsNoteProcessMap = BuildEliteDrumsNoteProcessDict(strictHatPedalState: false);
        private static readonly Dictionary<int, EventProcessFn> EliteDrumsNoteProcessMap_Strict = BuildEliteDrumsNoteProcessDict(strictHatPedalState: true);

        private static readonly Dictionary<int, EventProcessFn> GuitarAnimationProcessMap = BuildGuitarAnimationProcessDict();
        private static readonly Dictionary<int, EventProcessFn> DrumsAnimationProcessMap = BuildDrumsAnimationProcessDict();
        private static readonly Dictionary<int, EventProcessFn> DummyAnimationProcessMap = new();

        private static readonly CommonPhraseSettings GuitarPhraseSettings = new()
        {
            soloNote = MidIOHelper.SOLO_NOTE,
            versusPhrases = true,
            lanePhrases = true,
        };

        private static readonly CommonPhraseSettings GhlGuitarPhraseSettings = new()
        {
            soloNote = MidIOHelper.SOLO_NOTE,
            versusPhrases = false,
            lanePhrases = false,
        };

        private static readonly CommonPhraseSettings ProGuitarPhraseSettings = new()
        {
            soloNote = MidIOHelper.SOLO_NOTE_PRO_GUITAR,
            versusPhrases = false,
            lanePhrases = true,
        };

        private static readonly CommonPhraseSettings DrumsPhraseSettings = new()
        {
            soloNote = MidIOHelper.SOLO_NOTE,
            versusPhrases = true,
            lanePhrases = true,
        };

        private static readonly CommonPhraseSettings EliteDrumsPhraseSettings = new()
        {
            soloNote = MidIOHelper.SOLO_NOTE,
            starPowerNote = MidIOHelper.ELITE_DRUMS_STARPOWER_NOTE,
            versusPhrases = true,
            lanePhrases = false, // Handled manually due to per-pad markers
        };

        private static readonly CommonPhraseSettings VocalsPhraseSettings = new()
        {
            soloNote = -1,
            versusPhrases = false,
            lanePhrases = false,
        };

        private static readonly CommonPhraseSettings ProKeysPhraseSettings = new()
        {
            soloNote = MidIOHelper.SOLO_NOTE_PRO_KEYS,
            versusPhrases = false,
            // lanePhrases = true, // Handled manually due to per-difficulty tracks
        };

        // These dictionaries map the text of a MIDI text event to a specific function that processes them
        private static readonly Dictionary<string, ProcessModificationProcessFn> GuitarTextProcessMap = new()
        {
            { MidIOHelper.ENHANCED_OPENS_TEXT, SwitchToGuitarEnhancedOpensProcessMap },
        };

        private static readonly Dictionary<string, ProcessModificationProcessFn> GhlGuitarTextProcessMap = new()
        {
        };

        private static readonly Dictionary<string, ProcessModificationProcessFn> ProGuitarTextProcessMap = new()
        {
        };

        private static readonly Dictionary<string, ProcessModificationProcessFn> DrumsTextProcessMap = new()
        {
            { MidIOHelper.CHART_DYNAMICS_TEXT, SwitchToDrumsVelocityProcessMap },
        };

        private static readonly Dictionary<string, ProcessModificationProcessFn> EliteDrumsTextProcessMap = new()
        {
            {MidIOHelper.STRICT_HAT_PEDAL_STATE, SwitchToEliteDrumsStrictHatPedalStateProcessMap }
        };

        private static readonly Dictionary<string, ProcessModificationProcessFn> VocalsTextProcessMap = new()
        {
            {MidIOHelper.CENSORSHIP_MARKERS_TEXT, SwitchToVocalsCensorshipMarkersProcessMap },
        };

        private static readonly Dictionary<string, ProcessModificationProcessFn> ProKeysTextProcessMap = new()
        {
        };

        private static readonly Dictionary<string, EventProcessFn> GuitarAnimationTextEventProcessMap = new()
        {
        };

        private static readonly Dictionary<string, EventProcessFn> DrumsAnimationTextEventProcessMap = new()
        {
        };

        private static readonly Dictionary<string, EventProcessFn> VocalsAnimationTextEventProcessMap = new()
        {
        };

        // These dictionaries map the phrase code of a SysEx event to a specific function that processes them
        private static readonly Dictionary<PhaseShiftSysEx.PhraseCode, EventProcessFn> GuitarSysExProcessMap = new()
        {
            { PhaseShiftSysEx.PhraseCode.Guitar_Open, ProcessSysExEventPairAsOpenNoteModifier },
            { PhaseShiftSysEx.PhraseCode.Guitar_Tap, (ref EventProcessParams eventProcessParams) => {
                ProcessSysExEventPairAsGuitarForcedType(ref eventProcessParams, MoonNote.MoonNoteType.Tap);
            }},
        };

        private static readonly Dictionary<PhaseShiftSysEx.PhraseCode, EventProcessFn> GhlGuitarSysExProcessMap = new()
        {
            { PhaseShiftSysEx.PhraseCode.Guitar_Open, ProcessSysExEventPairAsOpenNoteModifier },
            { PhaseShiftSysEx.PhraseCode.Guitar_Tap, (ref EventProcessParams eventProcessParams) => {
                ProcessSysExEventPairAsGuitarForcedType(ref eventProcessParams, MoonNote.MoonNoteType.Tap);
            }},
        };

        private static readonly Dictionary<PhaseShiftSysEx.PhraseCode, EventProcessFn> ProGuitarSysExProcessMap = new()
        {
        };

        private static readonly Dictionary<PhaseShiftSysEx.PhraseCode, EventProcessFn> DrumsSysExProcessMap = new()
        {
        };

        private static readonly Dictionary<PhaseShiftSysEx.PhraseCode, EventProcessFn> VocalsSysExProcessMap = new()
        {
        };

        private static readonly Dictionary<PhaseShiftSysEx.PhraseCode, EventProcessFn> ProKeysSysExProcessMap = new()
        {
        };

        private static readonly Dictionary<PhaseShiftSysEx.PhraseCode, EventProcessFn> EliteDrumsSysExProcessMap = new()
        {
        };

        // Some post-processing events should always be carried out on certain tracks
        private static readonly List<EventProcessFn> GuitarPostProcessList = new()
        {
            FixupStarPowerIfNeeded,
            SetCodaFlags,
        };

        private static readonly List<EventProcessFn> GhlGuitarPostProcessList = new()
        {
        };

        private static readonly List<EventProcessFn> ProGuitarPostProcessList = new()
        {
        };

        private static readonly List<EventProcessFn> DrumsPostProcessList = new()
        {
            ResolveProDrumsGreenNotes,
            DisambiguateDrumsType,
            ReplaceDrumFillDuringCoda,
            SetCodaFlags,
        };

        private static readonly List<EventProcessFn> VocalsPostProcessList = new()
        {
            CopyDownPhrases,
        };

        private static readonly List<EventProcessFn> ProKeysPostProcessList = new()
        {
            CopyDownBREPhrases,
            SetCodaFlags,
        };

        private static readonly List<EventProcessFn> EliteDrumsPostProcessList = new()
        {
            SuppressNonStrictStompsAndSplashes,
            CreateKickFlams,
            SetCodaFlags,
        };

        private static Dictionary<int, EventProcessFn> GetNoteProcessDict(MoonChart.GameMode gameMode)
        {
            return gameMode switch
            {
                MoonChart.GameMode.Guitar => GuitarNoteProcessMap,
                MoonChart.GameMode.GHLGuitar => GhlGuitarNoteProcessMap,
                MoonChart.GameMode.ProGuitar => ProGuitarNoteProcessMap,
                MoonChart.GameMode.Drums => DrumsNoteProcessMap,
                MoonChart.GameMode.Vocals => VocalsNoteProcessMap,
                MoonChart.GameMode.ProKeys => ProKeysNoteProcessMap,
                MoonChart.GameMode.EliteDrums => EliteDrumsNoteProcessMap,
                _ => throw new NotImplementedException($"No process map for game mode {gameMode}!")
            };
        }

        private static Dictionary<int, EventProcessFn> GetAnimationProcessDict(MoonChart.GameMode gameMode)
        {
            return gameMode switch
            {
                MoonChart.GameMode.Guitar => GuitarAnimationProcessMap,
                MoonChart.GameMode.Drums  => DrumsAnimationProcessMap,
                _ => DummyAnimationProcessMap
            };
        }

        private static Dictionary<int, EventProcessFn> GetPhraseProcessDict(int spNote, MoonChart.GameMode gameMode)
        {
            // Set default if no global override given
            if (spNote < 0)
                spNote = MidIOHelper.STARPOWER_NOTE;

            // Game mode-level overrides
            spNote = gameMode switch
            {
                MoonChart.GameMode.EliteDrums => MidIOHelper.ELITE_DRUMS_STARPOWER_NOTE,
                _ => spNote
            };

            var phraseSettings = gameMode switch
            {
                MoonChart.GameMode.Guitar => GuitarPhraseSettings,
                MoonChart.GameMode.GHLGuitar => GhlGuitarPhraseSettings,
                MoonChart.GameMode.ProGuitar => ProGuitarPhraseSettings,
                MoonChart.GameMode.Drums => DrumsPhraseSettings,
                MoonChart.GameMode.Vocals => VocalsPhraseSettings,
                MoonChart.GameMode.ProKeys => ProKeysPhraseSettings,
                MoonChart.GameMode.EliteDrums => EliteDrumsPhraseSettings,
                _ => throw new NotImplementedException($"No process map for game mode {gameMode}!")
            };
            phraseSettings.starPowerNote = spNote;

            // Don't add solos when SP is overridden to the legacy SP note
            if (phraseSettings.soloNote == spNote)
                phraseSettings.soloNote = -1;

            return BuildCommonPhraseProcessMap(phraseSettings);
        }

        private static Dictionary<string, ProcessModificationProcessFn> GetParsingModificationTextProcessDict(MoonChart.GameMode gameMode)
        {
            return gameMode switch
            {
                MoonChart.GameMode.Guitar => GuitarTextProcessMap,
                MoonChart.GameMode.GHLGuitar => GhlGuitarTextProcessMap,
                MoonChart.GameMode.ProGuitar => ProGuitarTextProcessMap,
                MoonChart.GameMode.Drums => DrumsTextProcessMap,
                MoonChart.GameMode.Vocals => VocalsTextProcessMap,
                MoonChart.GameMode.ProKeys => ProKeysTextProcessMap,
                MoonChart.GameMode.EliteDrums => EliteDrumsTextProcessMap,
                _ => throw new NotImplementedException($"No process map for game mode {gameMode}!")
            };
        }

        private static Dictionary<string, EventProcessFn> GetAnimationTextEventProcessDict(MoonChart.GameMode gameMode)
        {
            Dictionary<string, EventProcessFn> blankDict = new();
            return gameMode switch
            {
                MoonChart.GameMode.Guitar => GuitarAnimationTextEventProcessMap,
                MoonChart.GameMode.GHLGuitar => blankDict,
                MoonChart.GameMode.ProGuitar => blankDict,
                MoonChart.GameMode.Drums => DrumsAnimationTextEventProcessMap,
                MoonChart.GameMode.Vocals => VocalsAnimationTextEventProcessMap,
                MoonChart.GameMode.ProKeys => blankDict,
                MoonChart.GameMode.EliteDrums => blankDict,
                _ => throw new NotImplementedException($"No process map for game mode {gameMode}!")
            };
        }

        private static Dictionary<PhaseShiftSysEx.PhraseCode, EventProcessFn> GetSysExEventProcessDict(MoonChart.GameMode gameMode)
        {
            return gameMode switch
            {
                MoonChart.GameMode.Guitar => GuitarSysExProcessMap,
                MoonChart.GameMode.GHLGuitar => GhlGuitarSysExProcessMap,
                MoonChart.GameMode.ProGuitar => ProGuitarSysExProcessMap,
                MoonChart.GameMode.Drums => DrumsSysExProcessMap,
                MoonChart.GameMode.Vocals => VocalsSysExProcessMap,
                MoonChart.GameMode.ProKeys => ProKeysSysExProcessMap,
                MoonChart.GameMode.EliteDrums => EliteDrumsSysExProcessMap,
                _ => throw new NotImplementedException($"No process map for game mode {gameMode}!")
            };
        }

        private static IReadOnlyList<EventProcessFn> GetPostProcessList(MoonChart.GameMode gameMode)
        {
            return gameMode switch
            {
                MoonChart.GameMode.Guitar => GuitarPostProcessList,
                MoonChart.GameMode.GHLGuitar => GhlGuitarPostProcessList,
                MoonChart.GameMode.ProGuitar => ProGuitarPostProcessList,
                MoonChart.GameMode.Drums => DrumsPostProcessList,
                MoonChart.GameMode.Vocals => VocalsPostProcessList,
                MoonChart.GameMode.ProKeys => ProKeysPostProcessList,
                MoonChart.GameMode.EliteDrums => EliteDrumsPostProcessList,
                _ => throw new NotImplementedException($"No process map for game mode {gameMode}!")
            };
        }

        private static void FixupStarPowerIfNeeded(ref EventProcessParams processParams)
        {
            // Ignore if SP override is specified
            if (processParams.settings.StarPowerNote >= 0)
                return;

            // Check if instrument is allowed to be fixed up
            if (!LegacyStarPowerFixupWhitelist.Contains(processParams.instrument))
                return;

            // Only need to check one difficulty since phrases get copied to all difficulties
            var chart = processParams.song.GetChart(processParams.instrument, MoonSong.Difficulty.Expert);
            if (chart.specialPhrases.Any((sp) => sp.type == MoonPhrase.Type.Starpower)
                || !chart.specialPhrases.Any((sp) => sp.type == MoonPhrase.Type.Solo))
            {
                return;
            }

            foreach (var diff in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                chart = processParams.song.GetChart(processParams.instrument, diff);
                foreach (var phrase in chart.specialPhrases)
                {
                    if (phrase.type == MoonPhrase.Type.Solo)
                        phrase.type = MoonPhrase.Type.Starpower;
                }
            }
        }

        private static void SetCodaFlags(ref EventProcessParams processParams)
        {
            // Find coda starts and ends
            var song = processParams.song;

            if (song.events.All(e => e.text != MidIOHelper.CODA_START && e.text != MidIOHelper.MIDCODA_START))
            {
                return;
            }

            var codaRanges = GetCodaRanges(song);

            if (codaRanges.Count == 0)
            {
                return;
            }

            // Get all the difficulties that exist in this chart and add the coda start/end flags to the first/last notes in the
            // coda sections we found above
            foreach (var diff in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                var codaIndex = 0;
                var chart = processParams.song.GetChart(processParams.instrument, diff);

                if (chart.notes.Count == 0)
                {
                    continue;
                }

                var lastNoteTick = chart.notes[^1].tick;

                var codaStartFound = false;
                for (int i = 0; i < chart.notes.Count; i++)
                {
                    if (chart.notes[i].tick < codaRanges[codaIndex].start)
                    {
                        continue;
                    }

                    if (chart.notes[i].tick >= codaRanges[codaIndex].start && !codaStartFound)
                    {
                        codaStartFound = true;
                    }

                    if (chart.notes[i].tick >= codaRanges[codaIndex].end && codaStartFound)
                    {
                        // Previous note is the end of the coda unless there is no previous note
                        var endNote = i > 0 ? i - 1 : i;
                        chart.notes[endNote].flags |= MoonNote.Flags.CodaEnd;
                        codaStartFound = false;
                        codaIndex++;
                    }

                    // Handles legacy charts that have no coda_end event
                    if (chart.notes[i].tick == lastNoteTick && codaStartFound)
                    {
                        chart.notes[i].flags |= MoonNote.Flags.CodaEnd;
                        break;
                    }

                    // If there are no more codas, no need to keep processing notes (this can happen if the chart doesn't end with a coda)
                    if (codaIndex >= codaRanges.Count)
                    {
                        break;
                    }
                }
            }

        }

        private static void ReplaceDrumFillDuringCoda(ref EventProcessParams processParams)
        {
            var song = processParams.song;

            if (song.events.All(e => e.text != MidIOHelper.CODA_START && e.text != MidIOHelper.MIDCODA_START))
            {
                return;
            }

            var chart = processParams.song.GetChart(processParams.instrument, MoonSong.Difficulty.Expert);

            if (chart.specialPhrases.Any(sp => sp.type == MoonPhrase.Type.BigRockEnding)
                || chart.specialPhrases.All(sp => sp.type != MoonPhrase.Type.ProDrums_Activation))
            {
                return;
            }

            var codaRanges = GetCodaRanges(song);

            if (codaRanges.Count == 0)
            {
                return;
            }

            foreach (var diff in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                chart = processParams.song.GetChart(processParams.instrument, diff);
                foreach (var phrase in chart.specialPhrases)
                {
                    if (phrase.type == MoonPhrase.Type.ProDrums_Activation
                        && codaRanges.Any(range => phrase.tick >= range.start && phrase.tick <= range.end))
                    {
                        phrase.ConvertedFromDrumFill = true;
                        phrase.type = MoonPhrase.Type.BigRockEnding;
                    }
                }
            }
        }

        public static List<(uint start, uint end)> GetCodaRanges(MoonSong song)
        {
            var codaCount = 0;
            var codaRanges = new List<(uint start, uint end)>();
            foreach (var ev in song.events)
            {
                if (ev.text == MidIOHelper.MIDCODA_START)
                {
                    if (codaRanges.Count > 0 && codaRanges[^1].end == uint.MaxValue)
                    {
                        YargLogger.LogError("Unbalanced midcoda/midcoda_end events, ignoring BREs (missing midcoda_end)");
                        codaRanges.Clear();
                        return codaRanges;
                    }

                    codaCount++;
                    codaRanges.Add((ev.tick, uint.MaxValue));
                }
                else if (ev.text == MidIOHelper.MIDCODA_END)
                {
                    if (codaCount != codaRanges.Count)
                    {
                        YargLogger.LogError("Unbalanced midcoda/midcoda_end events, ignoring BREs (missing midcoda)");
                        codaRanges.Clear();
                        return codaRanges;
                    }

                    var range = codaRanges[^1];
                    range.end = ev.tick;
                    codaRanges[^1] = range;
                }
                else if (ev.text == MidIOHelper.CODA_START)
                {
                    // Validate that any previous coda was closed
                    if (codaRanges.Count > 0 && codaRanges[^1].end == uint.MaxValue)
                    {
                        YargLogger.LogError("Unbalanced coda/coda_end events, ignoring middle BREs (missing midcoda_end)");
                        codaRanges.Clear();
                    }

                    codaRanges.Add((ev.tick, uint.MaxValue));

                    // Don't accept any more codas after this
                    break;
                }
            }

            return codaRanges;
        }

        // In pro drums, 101 (and each difficulty's N 5) on the tick of a 100 becomes a blue tom, or is dropped when the
        // tick has a 99. Runs before DisambiguateDrumsType, after the tom markers have set the cymbal flags.
        private static void ResolveProDrumsGreenNotes(ref EventProcessParams processParams)
        {
            // A tom marker that covers a note makes the drums pro, unless they were given as five lane
            if (processParams.settings.DrumsType is DrumsType.FiveLane || !processParams.tomMarker)
                return;

            foreach (var difficulty in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                processParams.song.GetChart(processParams.instrument, difficulty).ResolveProDrumsGreenNotes();
            }
        }

        private static void DisambiguateDrumsType(ref EventProcessParams processParams)
        {
            if (processParams.settings.DrumsType is not DrumsType.Unknown)
                return;

            foreach (var difficulty in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                var chart = processParams.song.GetChart(processParams.instrument, difficulty);
                foreach (var note in chart.notes)
                {
                    // 5-lane green indicates 5-lane
                    if (note.drumPad is MoonNote.DrumPad.Green)
                    {
                        processParams.settings.DrumsType = DrumsType.FiveLane;
                        return;
                    }
                    // Tom markers indicate 4-lane
                    if (note.drumPad is not MoonNote.DrumPad.Red && note.drumPad is not MoonNote.DrumPad.Kick &&
                        (note.flags & MoonNote.Flags.ProDrums_Cymbal) == 0)
                    {
                        processParams.settings.DrumsType = DrumsType.FourLane;
                        return;
                    }
                }
            }

            // Assume 4-lane if otherwise undetermined
            processParams.settings.DrumsType = DrumsType.FourLane;
        }

        // ReSharper disable once InconsistentNaming
        private static void CopyDownBREPhrases(ref EventProcessParams processParams)
        {
            var chart = processParams.song.GetChart(processParams.instrument, MoonSong.Difficulty.Expert);
            if (processParams.instrument is not MoonSong.MoonInstrument.ProKeys)
            {
                return;
            }

            var brePhrases = new List<MoonPhrase>();
            foreach (var phrase in chart.specialPhrases)
            {
                if (phrase.type == MoonPhrase.Type.BigRockEnding)
                {
                    brePhrases.Add(phrase);
                }
            }

            foreach (var diff in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                if (diff == MoonSong.Difficulty.Expert)
                {
                    continue;
                }

                var ldChart = processParams.song.GetChart(processParams.instrument, diff);
                foreach (var phrase in brePhrases)
                {
                    MoonObjectHelper.OrderedInsertFromBack(phrase, ldChart.specialPhrases);
                }
            }
        }

        private static void CopyDownPhrases(ref EventProcessParams processParams)
        {
            var chart = processParams.song.GetChart(processParams.instrument, MoonSong.Difficulty.Expert);
            if (processParams.instrument is not (MoonSong.MoonInstrument.Harmony2 or MoonSong.MoonInstrument.Harmony3))
                return;

            // Remove any existing phrases
            // TODO: Determine if there are any phrases that shouldn't be removed/copied down


            List<MoonPhrase> newPhrases = new();
            // In HARM2, we need to preserve the static lyric phrases
            if (processParams.instrument is MoonSong.MoonInstrument.Harmony2)
            {
                foreach (var phrase in chart.specialPhrases)
                {
                    if (phrase.type is MoonPhrase.Type.Vocals_StaticLyricPhrase)
                    {
                        newPhrases.Add(phrase);
                    }
                }
            }

            // In HARM3, we need to clone HARM2's static lyric phrases
            else if (processParams.instrument is MoonSong.MoonInstrument.Harmony3)
            {
                var harm2 = processParams.song.GetChart(MoonSong.MoonInstrument.Harmony2, MoonSong.Difficulty.Expert);
                foreach (var phrase in harm2.specialPhrases)
                {
                    if (phrase.type is MoonPhrase.Type.Vocals_StaticLyricPhrase)
                    {
                        // Make a new copy instead of adding the original reference
                        newPhrases.Add(phrase.Clone());
                    }
                }
            }

            chart.specialPhrases.Clear();
            chart.specialPhrases.AddRange(newPhrases);

            // Add in scoring phrases from HARM1
            var harm1 = processParams.song.GetChart(MoonSong.MoonInstrument.Harmony1, MoonSong.Difficulty.Expert);
            foreach (var phrase in harm1.specialPhrases)
            {
                if (phrase.type is MoonPhrase.Type.Vocals_ScoringPhrase or MoonPhrase.Type.Starpower)
                {
                    // Make a new copy instead of adding the original reference
                    chart.Insert(phrase.Clone());
                }
            }
        }

        private static void SuppressNonStrictStompsAndSplashes(ref EventProcessParams processParams)
        {
            if (processParams.instrument is not MoonSong.MoonInstrument.EliteDrums)
                return;

            foreach (var difficulty in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                var chart = processParams.song.GetChart(processParams.instrument, difficulty);

                // Find and suppress non-strict hat pedal notes that are chorded with non-indifferent hi-hats
                foreach (var nonStrictPedal in chart.notes)
                {
                    if (
                        nonStrictPedal.eliteDrumPad is MoonNote.EliteDrumPad.HatPedal &&
                        ((nonStrictPedal.flags & MoonNote.Flags.EliteDrums_StrictHatState) == 0) &&
                        nonStrictPedal.isChord
                        )
                    {
                        foreach (var nonIndifferentHat in nonStrictPedal.chord)
                        {
                            if (
                                nonIndifferentHat.eliteDrumPad is MoonNote.EliteDrumPad.HiHat &&
                                ((nonIndifferentHat.flags & MoonNote.Flags.EliteDrums_ForcedIndifferent) == 0)
                            )
                            {
                                nonStrictPedal.flags |= MoonNote.Flags.EliteDrums_InvisibleTerminator;
                            }
                        }
                    }
                }
            }
        }

        private static void CreateKickFlams(ref EventProcessParams processParams)
        {
            if (processParams.instrument is not MoonSong.MoonInstrument.EliteDrums)
                return;

            foreach (var difficulty in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                var chart = processParams.song.GetChart(processParams.instrument, difficulty);

                // Find and suppress non-strict hat pedal notes that are chorded with non-indifferent hi-hats
                foreach (var kick in chart.notes)
                {
                    if (
                        kick.eliteDrumPad is MoonNote.EliteDrumPad.Kick &&
                        ((kick.flags & MoonNote.Flags.InstrumentPlus) != 0) &&
                        kick.isChord
                    )
                    {
                        foreach (var otherKick in kick.chord)
                        {
                            if (
                                otherKick.eliteDrumPad is MoonNote.EliteDrumPad.Kick &&
                                ((otherKick.flags & MoonNote.Flags.InstrumentPlus) == 0)
                            )
                            {
                                kick.flags |= MoonNote.Flags.EliteDrums_Flam;
                            }
                        }
                    }
                }
            }
        }

        private static void SwitchToGuitarEnhancedOpensProcessMap(ref EventProcessParams processParams)
        {
            var gameMode = MoonSong.InstrumentToChartGameMode(processParams.instrument);
            if (gameMode != MoonChart.GameMode.Guitar)
            {
                YargLogger.LogFormatWarning("Attempted to apply guitar enhanced opens process map to non-guitar instrument: {0}", processParams.instrument);
                return;
            }

            // Switch process map to guitar enhanced opens process map
            processParams.noteProcessMap = GuitarNoteProcessMap_EnhancedOpens;
        }

        private static void SwitchToDrumsVelocityProcessMap(ref EventProcessParams processParams)
        {
            var gameMode = MoonSong.InstrumentToChartGameMode(processParams.instrument);
            if (gameMode != MoonChart.GameMode.Drums)
            {
                YargLogger.LogFormatWarning("Attempted to apply drums velocity process map to non-drums instrument: {0}", processParams.instrument);
                return;
            }

            // Switch process map to drums velocity process map
            processParams.noteProcessMap = DrumsNoteProcessMap_Velocity;
        }


        private static void SwitchToEliteDrumsStrictHatPedalStateProcessMap(ref EventProcessParams processParams)
        {
            var gameMode = MoonSong.InstrumentToChartGameMode(processParams.instrument);
            if (gameMode != MoonChart.GameMode.EliteDrums)
            {
                YargLogger.LogFormatWarning("Attempted to apply elite drums strict hat pedal state process map to non-ED instrument: {0}", processParams.instrument);
                return;
            }

            // Switch process map to elite drums strict hat pedal state process map
            processParams.noteProcessMap = EliteDrumsNoteProcessMap_Strict;
        }

        private static void SwitchToVocalsCensorshipMarkersProcessMap(ref EventProcessParams processParams)
        {
            var gameMode = MoonSong.InstrumentToChartGameMode(processParams.instrument);
            if (gameMode != MoonChart.GameMode.Vocals)
            {
                YargLogger.LogFormatWarning("Attempted to apply vocals censorship state process map to non-vocals instrument: {0}", processParams.instrument);
                return;
            }

            processParams.noteProcessMap = VocalsNoteProcessMap_Censorship;
        }

        private static Dictionary<int, EventProcessFn> BuildCommonPhraseProcessMap(CommonPhraseSettings settings)
        {
            var processMap = new Dictionary<int, EventProcessFn>();

            if (settings.starPowerNote >= 0)
            {
                processMap.Add(settings.starPowerNote, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.Starpower);
                });
            }

            if (settings.soloNote >= 0)
            {
                processMap.Add(settings.soloNote, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.Solo);
                });
            }

            if (settings.versusPhrases)
            {
                processMap.Add(MidIOHelper.VERSUS_PHRASE_PLAYER_1, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.Versus_Player1);
                });
                processMap.Add(MidIOHelper.VERSUS_PHRASE_PLAYER_2, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.Versus_Player2);
                });
            }

            if (settings.lanePhrases)
            {
                processMap.Add(MidIOHelper.TREMOLO_LANE_NOTE, (ref EventProcessParams eventProcessParams) => {
                    ProcessLanePhrase(ref eventProcessParams, MoonPhrase.Type.TremoloLane);
                });
                processMap.Add(MidIOHelper.TRILL_LANE_NOTE, (ref EventProcessParams eventProcessParams) => {
                    ProcessLanePhrase(ref eventProcessParams, MoonPhrase.Type.TrillLane);
                });

                // TODO: May need to wrap this in a settings check?
                //  also probably need to handle the fact that there are 4 of these
                processMap.Add(MidIOHelper.BIG_ROCK_ENDING_NOTE_1, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.BigRockEnding);
                });
            }

            return processMap;
        }

        private static Dictionary<int, EventProcessFn> BuildGuitarNoteProcessDict(bool enhancedOpens = false)
        {
            var processFnDict = new Dictionary<int, EventProcessFn>()
            {
                { MidIOHelper.TAP_NOTE_CH, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsGuitarForcedType(ref eventProcessParams, MoonNote.MoonNoteType.Tap);
                }},
            };

            var FretToMidiKey = new Dictionary<MoonNote.GuitarFret, int>()
            {
                { MoonNote.GuitarFret.Green, 0 },
                { MoonNote.GuitarFret.Red, 1 },
                { MoonNote.GuitarFret.Yellow, 2 },
                { MoonNote.GuitarFret.Blue, 3 },
                { MoonNote.GuitarFret.Orange, 4 },
            };

            if (enhancedOpens)
                FretToMidiKey.Add(MoonNote.GuitarFret.Open, -1);

            foreach (var difficulty in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                int difficultyStartRange = MidIOHelper.GUITAR_DIFF_START_LOOKUP[difficulty];
                foreach (var guitarFret in EnumExtensions<MoonNote.GuitarFret>.Values)
                {
                    if (FretToMidiKey.TryGetValue(guitarFret, out int fretOffset))
                    {
                        int key = fretOffset + difficultyStartRange;
                        int fret = (int)guitarFret;

                        processFnDict.Add(key, (ref EventProcessParams eventProcessParams) =>
                        {
                            ProcessNoteOnEventAsNote(ref eventProcessParams, difficulty, fret);
                        });
                    }
                }

                // Process forced hopo or forced strum
                {
                    int flagKey = difficultyStartRange + 5;
                    processFnDict.Add(flagKey, (ref EventProcessParams eventProcessParams) =>
                    {
                        ProcessNoteOnEventAsGuitarForcedType(ref eventProcessParams, difficulty, MoonNote.MoonNoteType.Hopo);
                    });
                }
                {
                    int flagKey = difficultyStartRange + 6;
                    processFnDict.Add(flagKey, (ref EventProcessParams eventProcessParams) =>
                    {
                        ProcessNoteOnEventAsGuitarForcedType(ref eventProcessParams, difficulty, MoonNote.MoonNoteType.Strum);
                    });
                }
            };

            return processFnDict;
        }

        private static Dictionary<int, EventProcessFn> BuildGhlGuitarNoteProcessDict()
        {
            var processFnDict = new Dictionary<int, EventProcessFn>()
            {
                { MidIOHelper.TAP_NOTE_CH, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsGuitarForcedType(ref eventProcessParams, MoonNote.MoonNoteType.Tap);
                }},
            };

            var FretToMidiKey = new Dictionary<MoonNote.GHLiveGuitarFret, int>()
            {
                { MoonNote.GHLiveGuitarFret.Open, 0 },
                { MoonNote.GHLiveGuitarFret.White1, 1 },
                { MoonNote.GHLiveGuitarFret.White2, 2 },
                { MoonNote.GHLiveGuitarFret.White3, 3 },
                { MoonNote.GHLiveGuitarFret.Black1, 4 },
                { MoonNote.GHLiveGuitarFret.Black2, 5 },
                { MoonNote.GHLiveGuitarFret.Black3, 6 },
            };

            foreach (var difficulty in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                int difficultyStartRange = MidIOHelper.GHL_GUITAR_DIFF_START_LOOKUP[difficulty];
                foreach (var guitarFret in EnumExtensions<MoonNote.GHLiveGuitarFret>.Values)
                {
                    if (FretToMidiKey.TryGetValue(guitarFret, out int fretOffset))
                    {
                        int key = fretOffset + difficultyStartRange;
                        int fret = (int)guitarFret;

                        processFnDict.Add(key, (ref EventProcessParams eventProcessParams) =>
                        {
                            ProcessNoteOnEventAsNote(ref eventProcessParams, difficulty, fret);
                        });
                    }
                }

                // Process forced hopo or forced strum
                {
                    int flagKey = difficultyStartRange + 7;
                    processFnDict.Add(flagKey, (ref EventProcessParams eventProcessParams) =>
                    {
                        ProcessNoteOnEventAsGuitarForcedType(ref eventProcessParams, difficulty, MoonNote.MoonNoteType.Hopo);
                    });
                }
                {
                    int flagKey = difficultyStartRange + 8;
                    processFnDict.Add(flagKey, (ref EventProcessParams eventProcessParams) =>
                    {
                        ProcessNoteOnEventAsGuitarForcedType(ref eventProcessParams, difficulty, MoonNote.MoonNoteType.Strum);
                    });
                }
            };

            return processFnDict;
        }

        private static Dictionary<string, ProcessModificationProcessFn> BuildGuitarTextAnimationProcessDict()
        {
            var processFnDict = new Dictionary<string, ProcessModificationProcessFn>();

            // First add anything from the existing process map
            foreach (var (key, value) in GuitarTextProcessMap)
            {
                processFnDict.Add(key, value);
            }

            foreach (var key in AnimationLookup.CHARACTER_STATE_LOOKUP.Keys)
            {
                // processFnDict.Add(key, );
            }

            return processFnDict;
        }

        private static Dictionary<int, EventProcessFn> BuildGuitarAnimationProcessDict()
        {
            var processFnDict = new Dictionary<int, EventProcessFn>();

            // Difficulty doesn't actually matter
            // TODO: It probably does matter when the chart doesn't have an expert diff
            var difficulty = MoonSong.Difficulty.Expert;
            // TODO: Make this go to 59 when enhanced opens isn't enabled
            for (int i = 40; i <= 58; i++)
            {
                var noteNum = i;
                processFnDict.Add(i,
                    (ref EventProcessParams eventProcessParams) =>
                    {
                        ProcessNoteOnEventAsAnimation(ref eventProcessParams, difficulty, noteNum);
                    });

            }

            return processFnDict;
        }

        private static Dictionary<int, EventProcessFn> BuildProGuitarNoteProcessDict()
        {
            var processFnDict = new Dictionary<int, EventProcessFn>()
            {
            };

            foreach (var difficulty in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                int difficultyStartRange = MidIOHelper.PRO_GUITAR_DIFF_START_LOOKUP[difficulty];
                foreach (var proString in EnumExtensions<MoonNote.ProGuitarString>.Values)
                {
                    int key = (int)proString + difficultyStartRange;
                    processFnDict.Add(key, (ref EventProcessParams eventProcessParams) =>
                    {
                        if (eventProcessParams.timedEvent.midiEvent is not NoteEvent noteEvent)
                        {
                            YargLogger.FailFormat("Wrong note event type! Expected: {0}, Actual: {1}",
                                typeof(NoteEvent), eventProcessParams.timedEvent.midiEvent.GetType());
                            return;
                        }

                        if (noteEvent.Velocity < 100)
                        {
                            YargLogger.LogFormatWarning("Encountered Pro Guitar note with invalid fret velocity {0}! Must be at least 100", noteEvent.Velocity);
                            return;
                        }

                        int fret = noteEvent.Velocity - 100;
                        int rawNote = MoonNote.MakeProGuitarRawNote(proString, fret);
                        if (!MidIOHelper.PRO_GUITAR_CHANNEL_FLAG_LOOKUP.TryGetValue(noteEvent.Channel, out var flags))
                            flags = MoonNote.Flags.None;

                        ProcessNoteOnEventAsNote(ref eventProcessParams, difficulty, rawNote, flags);
                    });
                }

                // Process forced hopo
                processFnDict.Add(difficultyStartRange + 6, (ref EventProcessParams eventProcessParams) =>
                {
                    ProcessNoteOnEventAsGuitarForcedType(ref eventProcessParams, difficulty, MoonNote.MoonNoteType.Hopo);
                });
            };

            return processFnDict;
        }

        private static Dictionary<int, EventProcessFn> BuildDrumsNoteProcessDict(bool enableVelocity = false)
        {
            var processFnDict = new Dictionary<int, EventProcessFn>()
            {
                { MidIOHelper.DRUM_FILL_NOTE_0, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.ProDrums_Activation);
                }},
                { MidIOHelper.DRUM_FILL_NOTE_1, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.ProDrums_Activation);
                }},
                { MidIOHelper.DRUM_FILL_NOTE_2, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.ProDrums_Activation);
                }},
                { MidIOHelper.DRUM_FILL_NOTE_3, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.ProDrums_Activation);
                }},
                { MidIOHelper.DRUM_FILL_NOTE_4, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.ProDrums_Activation);
                }},
                { MidIOHelper.DRUMS_KICK_LANE_NOTE, (ref EventProcessParams eventProcessParams) => {
                    ProcessLanePhrase(ref eventProcessParams, MoonPhrase.Type.ProDrums_KickLane);
                }},
                { MidIOHelper.FLAM_MARKER, (ref EventProcessParams eventProcessParams) => {
                    ProcessFlamMarker(ref eventProcessParams);
                }},
            };

            var DrumPadToMidiKey = new Dictionary<MoonNote.DrumPad, int>()
            {
                { MoonNote.DrumPad.Kick, 0 },
                { MoonNote.DrumPad.Red, 1 },
                { MoonNote.DrumPad.Yellow, 2 },
                { MoonNote.DrumPad.Blue, 3 },
                { MoonNote.DrumPad.Orange, 4 },
                { MoonNote.DrumPad.Green, 5 },
            };

            var DrumPadDefaultFlags = new Dictionary<MoonNote.DrumPad, MoonNote.Flags>()
            {
                { MoonNote.DrumPad.Yellow, MoonNote.Flags.ProDrums_Cymbal },
                { MoonNote.DrumPad.Blue, MoonNote.Flags.ProDrums_Cymbal },
                { MoonNote.DrumPad.Orange, MoonNote.Flags.ProDrums_Cymbal },
            };

            foreach (var difficulty in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                int difficultyStartRange = MidIOHelper.DRUMS_DIFF_START_LOOKUP[difficulty];
                foreach (var pad in EnumExtensions<MoonNote.DrumPad>.Values)
                {
                    if (DrumPadToMidiKey.TryGetValue(pad, out int padOffset))
                    {
                        int key = padOffset + difficultyStartRange;
                        int fret = (int)pad;
                        var defaultFlags = MoonNote.Flags.None;
                        DrumPadDefaultFlags.TryGetValue(pad, out defaultFlags);

                        if (enableVelocity && pad != MoonNote.DrumPad.Kick)
                        {
                            processFnDict.Add(key, (ref EventProcessParams eventProcessParams) =>
                            {
                                if (eventProcessParams.timedEvent.midiEvent is not NoteEvent noteEvent)
                                {
                                    YargLogger.FailFormat("Wrong note event type! Expected: {0}, Actual: {1}",
                                        typeof(NoteEvent), eventProcessParams.timedEvent.midiEvent.GetType());
                                    return;
                                }

                                var flags = defaultFlags;
                                switch (noteEvent.Velocity)
                                {
                                    case MidIOHelper.VELOCITY_ACCENT:
                                        flags |= MoonNote.Flags.ProDrums_Accent;
                                        break;
                                    case MidIOHelper.VELOCITY_GHOST:
                                        flags |= MoonNote.Flags.ProDrums_Ghost;
                                        break;
                                    default:
                                        break;
                                }

                                ProcessNoteOnEventAsNote(ref eventProcessParams, difficulty, fret, flags);
                            });
                        }
                        else
                        {
                            processFnDict.Add(key, (ref EventProcessParams eventProcessParams) =>
                            {
                                ProcessNoteOnEventAsNote(ref eventProcessParams, difficulty, fret, defaultFlags);
                            });
                        }

                        // Double-kick
                        if (pad == MoonNote.DrumPad.Kick)
                        {
                            processFnDict.Add(key - 1, (ref EventProcessParams eventProcessParams) => {
                                ProcessNoteOnEventAsNote(ref eventProcessParams, difficulty, fret, MoonNote.Flags.InstrumentPlus);
                            });
                        }
                    }
                }
            };

            foreach (var keyVal in MidIOHelper.PAD_TO_CYMBAL_LOOKUP)
            {
                int pad = (int)keyVal.Key;
                int midiKey = keyVal.Value;

                processFnDict.Add(midiKey, (ref EventProcessParams eventProcessParams) =>
                {
                    ProcessNoteOnEventAsTomMarker(ref eventProcessParams, pad);
                });
            }

            return processFnDict;
        }

        private static Dictionary<int, EventProcessFn> BuildDrumsAnimationProcessDict()
        {
            var processFnDict = new Dictionary<int, EventProcessFn>();

            // Difficulty doesn't actually matter
            var difficulty = MoonSong.Difficulty.Expert;
            for (int i = 24; i <= 51; i++)
            {
                var noteNum = i;
                processFnDict.Add(i,
                    (ref EventProcessParams eventProcessParams) =>
                    {
                        ProcessNoteOnEventAsAnimation(ref eventProcessParams, difficulty, noteNum);
                    });
            }

            return processFnDict;
        }

        private static Dictionary<int, EventProcessFn> BuildVocalsNoteProcessDict(bool enableCensorship)
        {
            var processFnDict = new Dictionary<int, EventProcessFn>()
            {
                { MidIOHelper.RANGE_SHIFT_NOTE, (ref EventProcessParams eventProcessParams) =>
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.Vocals_RangeShift)
                },
                { MidIOHelper.LYRIC_SHIFT_NOTE, (ref EventProcessParams eventProcessParams) =>
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.Vocals_LyricShift)
                },

                { MidIOHelper.LYRICS_PHRASE_1, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.Versus_Player1);
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.Vocals_ScoringPhrase);
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.Vocals_StaticLyricPhrase);
                }},
                { MidIOHelper.LYRICS_PHRASE_2, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.Versus_Player2);
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.Vocals_ScoringPhrase);
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.Vocals_StaticLyricPhrase);
                }},

                { MidIOHelper.PERCUSSION_NOTE, (ref EventProcessParams eventProcessParams) => {
                    foreach (var difficulty in EnumExtensions<MoonSong.Difficulty>.Values)
                    {
                        // Force percussion notes to be 0-length
                        var newParams = eventProcessParams;
                        newParams.timedEvent.endTick = newParams.timedEvent.startTick;
                        ProcessNoteOnEventAsNote(ref newParams, difficulty, 0, MoonNote.Flags.Vocals_Percussion,
                            sustainCutoff: false);
                    };
                }}
            };
            if (enableCensorship)
            {
                processFnDict.Add(
                    MidIOHelper.VOCAL_CENSORSHIP, (ref EventProcessParams eventProcessParams) =>
                    {
                        ProcessNoteOnEventAsFlagToggle(ref eventProcessParams, MoonNote.Flags.Vocals_Censorship, -1);
                    }
                );
            }

            for (int i = MidIOHelper.VOCALS_RANGE_START; i <= MidIOHelper.VOCALS_RANGE_END; i++)
            {
                int rawNote = i; // Capture the note value
                processFnDict.Add(i, (ref EventProcessParams eventProcessParams) => {
                    foreach (var difficulty in EnumExtensions<MoonSong.Difficulty>.Values)
                    {
                        ProcessNoteOnEventAsNote(ref eventProcessParams, difficulty, rawNote, sustainCutoff: false);
                    };
                });
            }

            return processFnDict;
        }

        private static Dictionary<int, EventProcessFn> BuildProKeysNoteProcessDict()
        {
            var processFnDict = new Dictionary<int, EventProcessFn>()
            {
                { MidIOHelper.PRO_KEYS_SHIFT_0, (ref EventProcessParams eventProcessParams) =>
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams,
                        MoonPhrase.Type.ProKeys_RangeShift0, eventProcessParams.trackDifficulty)
                },
                { MidIOHelper.PRO_KEYS_SHIFT_1, (ref EventProcessParams eventProcessParams) =>
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams,
                        MoonPhrase.Type.ProKeys_RangeShift1, eventProcessParams.trackDifficulty)
                },
                { MidIOHelper.PRO_KEYS_SHIFT_2, (ref EventProcessParams eventProcessParams) =>
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams,
                        MoonPhrase.Type.ProKeys_RangeShift2, eventProcessParams.trackDifficulty)
                },
                { MidIOHelper.PRO_KEYS_SHIFT_3, (ref EventProcessParams eventProcessParams) =>
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams,
                        MoonPhrase.Type.ProKeys_RangeShift3, eventProcessParams.trackDifficulty)
                },
                { MidIOHelper.PRO_KEYS_SHIFT_4, (ref EventProcessParams eventProcessParams) =>
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams,
                        MoonPhrase.Type.ProKeys_RangeShift4, eventProcessParams.trackDifficulty)
                },
                { MidIOHelper.PRO_KEYS_SHIFT_5, (ref EventProcessParams eventProcessParams) =>
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams,
                        MoonPhrase.Type.ProKeys_RangeShift5, eventProcessParams.trackDifficulty)
                },

                { MidIOHelper.PRO_KEYS_GLISSANDO, (ref EventProcessParams eventProcessParams) =>
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams,
                        MoonPhrase.Type.ProKeys_Glissando, eventProcessParams.trackDifficulty)
                },
                { MidIOHelper.TRILL_LANE_NOTE, (ref EventProcessParams eventProcessParams) =>
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams,
                        MoonPhrase.Type.TrillLane, eventProcessParams.trackDifficulty)
                },
                {
                    MidIOHelper.PRO_KEYS_BIG_ROCK_ENDING_NOTE, (ref EventProcessParams eventProcessParams) =>
                        ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams,
                            MoonPhrase.Type.BigRockEnding, eventProcessParams.trackDifficulty)
                },
            };

            for (int key = MidIOHelper.PRO_KEYS_RANGE_START; key <= MidIOHelper.PRO_KEYS_RANGE_END; key++)
            {
                int fret = key - MidIOHelper.PRO_KEYS_RANGE_START;

                processFnDict.Add(key, (ref EventProcessParams eventProcessParams) =>
                {
                    if (eventProcessParams.trackDifficulty is null)
                    {
                        YargLogger.Fail("`trackDifficulty` cannot be null when processing Pro Keys!");
                        return;
                    }

                    var diff = eventProcessParams.trackDifficulty.Value;
                    ProcessNoteOnEventAsNote(ref eventProcessParams, diff, fret);
                });
            }

            return processFnDict;
        }

        private static Dictionary<int, EventProcessFn> BuildEliteDrumsNoteProcessDict(bool strictHatPedalState = false)
        {
            var processFnDict = new Dictionary<int, EventProcessFn>()
            {
                { MidIOHelper.ELITE_DRUMS_DRUM_FILL_NOTE, (ref EventProcessParams eventProcessParams) => {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.ProDrums_Activation);
                }},
            };

            var EliteDrumPadToMidiKey = new Dictionary<MoonNote.EliteDrumPad, int>()
            {
                { MoonNote.EliteDrumPad.HatPedal, -2 },
                { MoonNote.EliteDrumPad.Kick, 0 },
                { MoonNote.EliteDrumPad.Snare, 1 },
                { MoonNote.EliteDrumPad.HiHat, 2 },
                { MoonNote.EliteDrumPad.LeftCrash, 3 },
                { MoonNote.EliteDrumPad.Tom1, 4 },
                { MoonNote.EliteDrumPad.Tom2, 5 },
                { MoonNote.EliteDrumPad.Tom3, 6 },
                { MoonNote.EliteDrumPad.Ride, 7 },
                { MoonNote.EliteDrumPad.RightCrash, 8 }
            };

            foreach (var difficulty in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                int difficultyStartRange = MidIOHelper.ELITE_DRUMS_DIFF_START_LOOKUP[difficulty];
                foreach (var pad in EnumExtensions<MoonNote.EliteDrumPad>.Values)
                {
                    if (EliteDrumPadToMidiKey.TryGetValue(pad, out int padOffset))
                    {
                        int key = padOffset + difficultyStartRange;
                        int fret = (int) pad;
                        var defaultFlags = MoonNote.Flags.None;

                        processFnDict.Add(key, (ref EventProcessParams eventProcessParams) =>
                        {
                            if (eventProcessParams.timedEvent.midiEvent is not NoteEvent noteEvent)
                            {
                                YargLogger.FailFormat("Wrong note event type! Expected: {0}, Actual: {1}",
                                    typeof(NoteEvent), eventProcessParams.timedEvent.midiEvent.GetType());
                                return;
                            }

                            var flags = defaultFlags;

                            // Process velocity
                            if (pad == MoonNote.EliteDrumPad.HatPedal)
                            {
                                ProcessNoteOnEventAsFlagToggle(ref eventProcessParams, MoonNote.Flags.EliteDrums_ForcedClosed, (int) MoonNote.EliteDrumPad.HiHat);

                                switch (noteEvent.Velocity)
                                {
                                    case MidIOHelper.VELOCITY_ACCENT:
                                        flags |= MoonNote.Flags.EliteDrums_Splash;
                                        break;
                                    case MidIOHelper.VELOCITY_GHOST:
                                        flags |= MoonNote.Flags.EliteDrums_InvisibleTerminator;
                                        break;
                                    default:
                                        break;
                                }

                                if (strictHatPedalState)
                                {
                                    flags |= MoonNote.Flags.EliteDrums_StrictHatState;
                                }
                            }
                            else
                            {
                                switch (noteEvent.Velocity)
                                {
                                    case MidIOHelper.VELOCITY_ACCENT:
                                        flags |= MoonNote.Flags.ProDrums_Accent;
                                        break;
                                    case MidIOHelper.VELOCITY_GHOST:
                                        flags |= MoonNote.Flags.ProDrums_Ghost;
                                        break;
                                    default:
                                        break;
                                }
                            }

                            // Process channel. Kicks are not affected by channel flags
                            if (pad is not MoonNote.EliteDrumPad.Kick)
                            {
                                switch (noteEvent.Channel)
                                {
                                    case MidIOHelper.ELITE_DRUMS_CHANNEL_FLAG_RED:
                                        if (pad is MoonNote.EliteDrumPad.Snare or MoonNote.EliteDrumPad.Tom1 or MoonNote.EliteDrumPad.Tom2 or MoonNote.EliteDrumPad.Tom3)
                                        {
                                            flags |= MoonNote.Flags.EliteDrums_ChannelFlagRed;
                                        }
                                        break;
                                    case MidIOHelper.ELITE_DRUMS_CHANNEL_FLAG_YELLOW:
                                        flags |= MoonNote.Flags.EliteDrums_ChannelFlagYellow;
                                        break;
                                    case MidIOHelper.ELITE_DRUMS_CHANNEL_FLAG_BLUE:
                                        flags |= MoonNote.Flags.EliteDrums_ChannelFlagBlue;
                                        break;
                                    case MidIOHelper.ELITE_DRUMS_CHANNEL_FLAG_GREEN:
                                        flags |= MoonNote.Flags.EliteDrums_ChannelFlagGreen;
                                        break;
                                    default:
                                        break;
                                }
                            }

                            ProcessNoteOnEventAsNote(ref eventProcessParams, difficulty, fret, flags);
                        });

                        // Double kick
                        if (pad == MoonNote.EliteDrumPad.Kick)
                        {
                            processFnDict.Add(key - 1, (ref EventProcessParams eventProcessParams) =>
                            {
                                ProcessNoteOnEventAsNote(ref eventProcessParams, difficulty, fret, MoonNote.Flags.InstrumentPlus);
                            });
                        }
                    }
                }

                // Process per-difficulty markers
                {
                    // Disco flip
                    int flagKey = difficultyStartRange + 16;
                    processFnDict.Add(flagKey, (ref EventProcessParams eventProcessParams) =>
                    {
                        ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, MoonPhrase.Type.EliteDrums_DiscoFlip, difficulty);
                    });
                }
                {
                    // Indifferent hat
                    int flagKey = difficultyStartRange + 14;
                    processFnDict.Add(flagKey, (ref EventProcessParams eventProcessParams) =>
                    {
                        ProcessNoteOnEventAsFlagToggle(ref eventProcessParams, MoonNote.Flags.EliteDrums_ForcedIndifferent, (int) MoonNote.EliteDrumPad.HiHat);
                    });
                }
                {
                    // Flam
                    int flagKey = difficultyStartRange + 13;
                    processFnDict.Add(flagKey, (ref EventProcessParams eventProcessParams) =>
                    {
                        foreach (var pad in EnumExtensions<MoonNote.EliteDrumPad>.Values)
                        {
                            // Kick flams are marked differently. Stomp and splash flams don't exist at all
                            if (pad is MoonNote.EliteDrumPad.Kick or MoonNote.EliteDrumPad.HatPedal)
                            {
                                continue;
                            }

                            ProcessNoteOnEventAsFlagToggle(ref eventProcessParams, MoonNote.Flags.EliteDrums_Flam, (int) pad);
                        }
                    });
                }
            }

            foreach (var keyVal in MidIOHelper.ELITE_DRUMS_LANE_LOOKUP)
            {
                var lane = keyVal.Key;
                var midiKey = keyVal.Value;

                processFnDict.Add(midiKey, (ref EventProcessParams eventProcessParams) =>
                {
                    ProcessNoteOnEventAsSpecialPhrase(ref eventProcessParams, lane);
                });
            }

            return processFnDict;
        }

        private static void ProcessLanePhrase(ref EventProcessParams processParams, MoonPhrase.Type phraseType)
        {
            if (processParams.timedEvent.midiEvent is not NoteEvent noteEvent)
            {
                YargLogger.FailFormat("Wrong note event type! Expected: {0}, Actual: {1}",
                    typeof(NoteEvent), processParams.timedEvent.midiEvent.GetType());
                return;
            }

            foreach (var difficulty in EnumExtensions<MoonSong.Difficulty>.Values)
            {
                if (VelocityIncludesDifficulty((int) noteEvent.Velocity, difficulty))
                {
                    ProcessNoteOnEventAsSpecialPhrase(ref processParams, phraseType, difficulty);
                }
            }
        }

        private static void ProcessFlamMarker(ref EventProcessParams processParams)
        {
            if (processParams.timedEvent.midiEvent is not NoteEvent noteEvent)
            {
                YargLogger.FailFormat("Wrong note event type! Expected: {0}, Actual: {1}",
                    typeof(NoteEvent), processParams.timedEvent.midiEvent.GetType());
                return;
            }

            int velocity = (int) noteEvent.Velocity;
            uint startTick = (uint) processParams.timedEvent.startTick;
            uint endTick = (uint) processParams.timedEvent.endTick;
            // Exclude the last tick of the marker
            if (endTick > startTick)
                --endTick;

            // Delay the actual processing once all the notes are actually in
            processParams.forcingProcessList.Add((ref EventProcessParams postParams) =>
            {
                foreach (var difficulty in EnumExtensions<MoonSong.Difficulty>.Values)
                {
                    if (!VelocityIncludesDifficulty(velocity, difficulty))
                        continue;

                    // Every note the marker covers is a flam, kicks included
                    var chart = postParams.song.GetChart(postParams.instrument, difficulty);
                    MoonObjectHelper.GetRange(chart.notes, startTick, endTick, out int index, out int length);
                    for (int i = index; i < index + length; ++i)
                    {
                        chart.notes[i].flags |= MoonNote.Flags.ProDrums_Flam;
                    }
                }
            });
        }

        // A lane or flam marker's velocity picks its difficulties:
        // 21-30 every difficulty, 31-40 Medium and up, 41-50 Hard and up, and any other Expert only
        private static bool VelocityIncludesDifficulty(int velocity, MoonSong.Difficulty difficulty)
        {
            if (velocity < 21 || velocity > 50)
                return difficulty == MoonSong.Difficulty.Expert;

            return difficulty switch
            {
                MoonSong.Difficulty.Easy => velocity <= 30,
                MoonSong.Difficulty.Medium => velocity <= 40,
                _ => true,
            };
        }

    }
}