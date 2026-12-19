using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using MoonscraperChartEditor.Song;
using YARG.Core.Extensions;
using YARG.Core.Logging;
using YARG.Core.Parsing;
using YARG.Core.Utility;

namespace YARG.Core.Chart
{
    internal partial class MoonSongLoader : ISongLoader
    {
        public VocalsTrack LoadVocalsTrack(Instrument instrument)
        {
            return instrument switch
            {
                Instrument.Vocals => LoadSoloVocals(instrument),
                Instrument.Harmony or Instrument.PartyVocals => LoadHarmonyVocals(instrument),
                _ => throw new ArgumentException($"Instrument {instrument} is not a drums instrument!", nameof(instrument))
            };
        }

        private VocalsTrack LoadSoloVocals(Instrument instrument)
        {
            var parts = new List<VocalsPart>()
            {
                LoadVocalsPart(MoonSong.MoonInstrument.Vocals),
            };

            var ranges = GetRangeShifts(parts, MoonSong.MoonInstrument.Vocals);
            var anims = GetAnimationTrack(instrument);
            return new VocalsTrack(instrument, parts, ranges, anims);
        }

        private VocalsTrack LoadHarmonyVocals(Instrument instrument)
        {
            var chart = _moonSong.GetChart(MoonSong.MoonInstrument.Harmony1, MoonSong.Difficulty.Expert);
            var phrases = chart.specialPhrases.Where(phrase => phrase.type == MoonPhrase.Type.Vocals_ScoringPhrase)
                .ToArray();
            var phraseStarts = GetHarmonyPhraseStarts(phrases);
            var parts = new List<VocalsPart>()
            {
                LoadVocalsPart(MoonSong.MoonInstrument.Harmony1, phraseStarts),
                LoadVocalsPart(MoonSong.MoonInstrument.Harmony2, phraseStarts),
                LoadVocalsPart(MoonSong.MoonInstrument.Harmony3, phraseStarts),
            };

            var ranges = GetRangeShifts(parts, MoonSong.MoonInstrument.Harmony1);
            var anims = GetAnimationTrack(instrument);
            return new(instrument, parts, ranges, anims);
        }

        private static Dictionary<uint, uint> GetHarmonyPhraseStarts(MoonPhrase[] phrases)
        {
            var starts = new Dictionary<uint, uint>();
            uint previousEnd = 0;
            foreach (var phrase in phrases)
            {
                if (starts.ContainsKey(phrase.tick))
                    continue;

                uint end = phrase.tick + phrase.length;
                starts.Add(phrase.tick, Math.Min(previousEnd, end));
                previousEnd = Math.Max(previousEnd, end);
            }
            return starts;
        }

        private VocalsPart LoadVocalsPart(MoonSong.MoonInstrument moonInstrument,
            Dictionary<uint, uint>? phraseStarts = null)
        {
            int harmonyPart = moonInstrument switch
            {
                MoonSong.MoonInstrument.Vocals or
                MoonSong.MoonInstrument.Harmony1 => 0,
                MoonSong.MoonInstrument.Harmony2 => 1,
                MoonSong.MoonInstrument.Harmony3 => 2,
                _ => throw new ArgumentException($"MoonInstrument {moonInstrument} is not a vocals instrument!", nameof(moonInstrument))
            };
            var moonChart = _moonSong.GetChart(moonInstrument, MoonSong.Difficulty.Expert);

            var isHarmony = moonInstrument != MoonSong.MoonInstrument.Vocals;
            var notePhrases = GetVocalsPhrases(moonChart, harmonyPart, false, phraseStarts);

            var staticLyricPhrases = GetVocalsPhrases(moonChart, harmonyPart, true,
                harmonyPart == 0 ? phraseStarts : null);
            var otherPhrases = GetPhrases(moonChart);
            var textEvents = GetTextEvents(moonChart);
            List<VocalsPhrase> mergedPhrases = new();
            TrimOrphanPhrases(notePhrases, otherPhrases, phraseStarts);
            if (harmonyPart is 1)
            {
                var harm3Phrases =
                    GetVocalsPhrases(_moonSong.GetChart(MoonSong.MoonInstrument.Harmony3, MoonSong.Difficulty.Expert),
                        2, true);
                mergedPhrases = MergePhrases(staticLyricPhrases, harm3Phrases, _moonSong.syncTrack);
                SplitStaticLyricPhrases(ref mergedPhrases, new List<uint>());
            }

            if (harmonyPart is 0)
            {
                var staticShiftPhrases = moonChart.specialPhrases.Where(p => p.type == MoonPhrase.Type.Vocals_LyricShift).Select(p => p.tick).ToList();
                SplitStaticLyricPhrases(ref staticLyricPhrases, staticShiftPhrases);
            }
            else
            {
                SplitStaticLyricPhrases(ref staticLyricPhrases, new List<uint>());
            }

            return new(isHarmony, notePhrases, staticLyricPhrases, mergedPhrases, otherPhrases, textEvents);
        }

        private List<VocalsPhrase> GetVocalsPhrases(MoonChart moonChart, int harmonyPart, bool staticLyricPhrases,
            Dictionary<uint, uint>? phraseStarts = null)
        {
            var phrases = new List<VocalsPhrase>();

            // Depending on the values of staticLyricPhrases and harmonyPart, we're either looking at regular phrases or
            // harmony lyric phrases. These two track which one we care about, and which one we don't
            MoonPhrase.Type lyricPhraseType;
            MoonPhrase.Type otherLyricPhraseType;

            if (harmonyPart is 0)
            {
                // For solo vocals and HARM1, we never care about harmony lyric phrases. LoadVocalsPart never calls with harmonyPart=0
                // and staticLyricPhrases=true anyway; it just reuses the result of the first call with staticLyricPhrases=false
                (lyricPhraseType, otherLyricPhraseType) = (MoonPhrase.Type.Vocals_ScoringPhrase, MoonPhrase.Type.Vocals_StaticLyricPhrase);
            } else
            {
                // For HARM2 and 3, it depends on the value of staticLyricPhrases. For each HARM2 and 3, LoadVocalsPart calls this method once
                // with staticLyricPhrases=false, to get the scoring phrases, and again with staticLyricPhrases=true, to get the static lyric
                // phrases.
                (lyricPhraseType, otherLyricPhraseType) = staticLyricPhrases ?
                    (MoonPhrase.Type.Vocals_StaticLyricPhrase, MoonPhrase.Type.Vocals_ScoringPhrase) :
                    (MoonPhrase.Type.Vocals_ScoringPhrase, MoonPhrase.Type.Vocals_StaticLyricPhrase);
            }


            // Prefill with the valid phrases
            var phraseTracker = new Dictionary<MoonPhrase.Type, MoonPhrase?>()
            {
                { MoonPhrase.Type.Starpower , null },
                { MoonPhrase.Type.Versus_Player1 , null },
                { MoonPhrase.Type.Versus_Player2 , null },
                { MoonPhrase.Type.Vocals_PercussionPhrase , null },
                { otherLyricPhraseType, null },
            };

            int moonNoteIndex = 0;
            int moonTextIndex = 0;

            VocalNote? carriedNote = null;
            VocalNote? previousParentLyric = null;
            for (int moonPhraseIndex = 0; moonPhraseIndex < moonChart.specialPhrases.Count;)
            {
                var moonPhrase = moonChart.specialPhrases[moonPhraseIndex++];
                if (moonPhrase.type != lyricPhraseType)
                {
                    phraseTracker[moonPhrase.type] = moonPhrase;
                    continue;
                }

                // Ensure any other phrases on the same tick get tracked
                while (moonPhraseIndex < moonChart.specialPhrases.Count)
                {
                    var moonPhrase2 = moonChart.specialPhrases[moonPhraseIndex];
                    if (moonPhrase2.tick > moonPhrase.tick)
                        break;

                    phraseTracker[moonPhrase2.type] = moonPhrase2;
                    moonPhraseIndex++;
                }

                uint startOfPhrase = GetEffectivePhraseStart(moonPhrase.tick, phraseStarts);
                if (carriedNote != null && carriedNote.TotalTickEnd < startOfPhrase)
                {
                    carriedNote = null;
                }

                // Go through each note and lyric in the phrase
                var notes = new List<VocalNote>();
                var lyrics = new List<LyricEvent>();
                VocalNote? previousNote = null;
                uint endOfPhrase = moonPhrase.tick + moonPhrase.length;
                while (moonNoteIndex < moonChart.notes.Count)
                {
                    var moonNote = moonChart.notes[moonNoteIndex];
                    if (moonNote.tick >= endOfPhrase)
                        break;
                    moonNoteIndex++;

                    // Don't process notes that occur before the phrase
                    if (moonNote.tick < startOfPhrase)
                    {
                        YargLogger.LogFormatDebug("Vocals note at {0} does not exist within a phrase!", moonNote.tick);
                        continue;
                    }

                    // Handle lyric events
                    var lyricFlags = LyricSymbolFlags.None;
                    while (moonTextIndex < moonChart.events.Count)
                    {
                        var moonEvent = moonChart.events[moonTextIndex];
                        if (moonEvent.tick > moonNote.tick)
                            break;
                        moonTextIndex++;

                        string eventText = moonEvent.text;
                        // Non-lyric events
                        if (!eventText.StartsWith(TextEvents.LYRIC_PREFIX_WITH_SPACE))
                            continue;

                        var lyric = eventText.AsSpan()
                            .Slice(TextEvents.LYRIC_PREFIX_WITH_SPACE.Length).TrimStartAscii();
                        // Ignore empty lyrics
                        if (lyric.IsEmpty)
                            continue;

                        ProcessLyric(lyrics, lyric, moonEvent.tick, moonNote.flags.HasFlag(MoonNote.Flags.Vocals_Censorship), out lyricFlags);
                    }

                    // Create new note
                    var note = CreateVocalNote(moonNote, harmonyPart, lyricFlags);
                    if ((lyricFlags & LyricSymbolFlags.PitchSlide) != 0)
                    {
                        if (previousNote is not null)
                        {
                            previousNote.AddChildNote(note);
                            continue;
                        }

                        // Previous note is not in current phrase, add to existing carried note if it exists
                        if (carriedNote is not null)
                        {
                            carriedNote.AddChildNote(note);
                            continue;
                        }

                        // Previous note did not cross phrase boundary, but we are sliding across the boundary
                        if (phrases.Count == 0)
                        {
                            // Must be a charting error, continue
                            continue;
                        }

                        // Add to the previous parent note, making previous parent a carried note
                        if (previousParentLyric is not null)
                        {
                            previousParentLyric.AddChildNote(note);

                            carriedNote ??= previousParentLyric;

                            continue;
                        }
                    }

                    if (moonNote.tick + moonNote.length > endOfPhrase)
                    {
                        carriedNote = note.ParentOrSelf;
                    }

                    notes.Add(note);
                    previousNote = note;
                    previousParentLyric = note.ParentOrSelf.Type == VocalNoteType.Lyric ? note.ParentOrSelf : previousParentLyric;
                }

                if (notes.Count < 1 && carriedNote == null)
                {
                    // This can occur on harmonies, HARM1 must contain phrases for all harmony parts
                    // so, for example, phrases with only HARM2/3 notes will cause this
                    continue;
                }

                var vocalsPhrase = CreateVocalsPhrase(moonPhrase, startOfPhrase, endOfPhrase, phraseTracker, notes, lyrics);
                phrases.Add(vocalsPhrase);
            }

            phrases.TrimExcess();
            // This needs to be done at the end because of carried notes.
            phrases.ForEach(phrase => FixLyricLengths(phrase, staticLyricPhrases));

            return phrases;
        }

        /// <summary>
        /// Attempts to provide lengths for lyrics events in a phrase by associating them with vocal notes.
        /// </summary>
        /// <param name="phrase">The phrase containing the lyrics and vocal notes.</param>
        /// <param name="isStaticLyricsPhrase">Whether this phrase is a static lyrics phrase, which decides whether to remove unpaired lyrics.</param>
        private void FixLyricLengths(VocalsPhrase phrase, bool isStaticLyricsPhrase)
        {
            var matchedLyrics = new bool[phrase.Lyrics.Count];
            var unmatchedNoteCount = 0;
            foreach (var note in phrase.PhraseParentNote.ChildNotes)
            {
                if (!TryMatchClosestLyric(note, phrase.Lyrics, matchedLyrics))
                {
                    unmatchedNoteCount++;
                }

                if (!_matchSlideChildrenByExactTick)
                {
                    continue;
                }

                // A pitch-slide chain (e.g. UltraStar's "n~"/"eed") is flattened one level deep
                // under its lead note (see GetVocalsPhrases); each child still carries its own
                // lyric event, but only at its own tick. A bare '~' hold has no lyric there, so
                // it must claim nothing rather than steal the next syllable's lyric by distance.
                // That's expected, so it doesn't count as unmatched.
                foreach (var slideChild in note.ChildNotes)
                {
                    MatchExactTickLyric(slideChild, phrase.Lyrics, matchedLyrics);
                }
            }
            if (unmatchedNoteCount > 0)
            {
                YargLogger.LogFormatInfo(
                    "Could not find an associated lyric for {0}/{1} notes in phrase at time {2}",
                    unmatchedNoteCount, phrase.Lyrics.Count, phrase.Time);
            }

            if (isStaticLyricsPhrase)
            {
                // Compacted in one pass: matchedLyrics is indexed by each lyric's original
                // position, so removing lyrics one at a time while still reading it would check
                // the wrong flags and drop every lyric after the first unmatched one.
                int kept = 0;
                for (int i = 0; i < phrase.Lyrics.Count; i++)
                {
                    var lyric = phrase.Lyrics[i];
                    if (matchedLyrics[i])
                    {
                        phrase.Lyrics[kept++] = lyric;
                    }
                }

                if (kept < phrase.Lyrics.Count)
                {
                    YargLogger.LogFormatInfo(
                        "Could not find an associated note for {0}/{1} lyrics in phrase at time {2}",
                        phrase.Lyrics.Count - kept, phrase.Lyrics.Count, phrase.Time);
                }

                phrase.Lyrics.RemoveRange(kept, phrase.Lyrics.Count - kept);
            }
        }

        // Claims the nearest not-yet-matched lyric by tick distance, assuming lyrics are
        // ordered by tick: once distance starts increasing, every later lyric is farther still.
        private static bool TryMatchClosestLyric(VocalNote note, List<LyricEvent> lyrics, bool[] matchedLyrics)
        {
            double distance = double.MaxValue;
            int? closestLyricIndex = null;
            for (int j = 0; j < lyrics.Count; j++)
            {
                if (matchedLyrics[j])
                {
                    continue;
                }

                double newDistance = Math.Abs(note.Tick - lyrics[j].Tick);
                if (newDistance < distance)
                {
                    distance = newDistance;
                    closestLyricIndex = j;
                }
                else
                {
                    break;
                }
            }

            if (closestLyricIndex is null)
            {
                return false;
            }

            ClaimLyric(note, lyrics, matchedLyrics, closestLyricIndex.Value);
            return true;
        }

        // Claims a not-yet-matched lyric only at the note's own tick -- used for UltraStar
        // slide children, which must not steal a later syllable's lyric by closest distance.
        private static void MatchExactTickLyric(VocalNote note, List<LyricEvent> lyrics, bool[] matchedLyrics)
        {
            for (int j = 0; j < lyrics.Count; j++)
            {
                if (!matchedLyrics[j] && lyrics[j].Tick == note.Tick)
                {
                    ClaimLyric(note, lyrics, matchedLyrics, j);
                    return;
                }
            }
        }

        private static void ClaimLyric(VocalNote note, List<LyricEvent> lyrics, bool[] matchedLyrics, int index)
        {
            var lyric = lyrics[index];
            matchedLyrics[index] = true;
            lyric.TimeLength = note.TotalTimeEnd - note.Time;
            lyric.TickLength = note.TotalTickEnd - note.Tick;
        }

        private readonly struct LyricWord
        {
            public          uint   Tick       => Syllables.Count > 0 ? Syllables[0].Tick : 0;
            public          uint   TickEnd    => Syllables.Count > 0 ? Syllables[^1].TickEnd : 0;
            public          double Time       => Syllables.Count > 0 ? Syllables[0].Time : 0;
            public          double TimeEnd    => Syllables.Count > 0 ? Syllables[^1].TimeEnd : 0;
            public readonly string Text;

            public readonly List<LyricEvent> Syllables;

            private LyricWord(List<LyricEvent> events)
            {
                var sb = new StringBuilder();
                foreach (var ev in events)
                {
                    sb.Append(ev.Text);
                }
                Text = sb.ToString();
                Syllables = new List<LyricEvent>();
                Syllables.AddRange(events);
            }

            public static List<LyricWord> FromLyricEvents(List<LyricEvent> events)
            {
                var words = new List<LyricWord>();
                var currentWord = new List<LyricEvent>();
                foreach (var ev in events)
                {
                    currentWord.Add(ev);
                    if (!ev.JoinOrHyphenateWithNext)
                    {
                        words.Add(new LyricWord(currentWord));
                        currentWord.Clear();
                    }
                }

                if (currentWord.Count > 0)
                {
                    words.Add(new LyricWord(currentWord));
                }
                return words;
            }
        }

        private static VocalsPhrase MergePhrasePair(VocalsPhrase mainPhrase, VocalsPhrase otherPhrase,
            SyncTrack syncTrack)
        {
            // 16th note
            var tolerance = (syncTrack.Resolution / 4) - 1;
            var alphanumericRegex = new Regex("[^a-zA-Z0-9]", RegexOptions.Compiled);

            var mergedLyrics = new List<LyricEvent>();
            var otherWordIdx = 0;

            var mainPhraseWords = LyricWord.FromLyricEvents(mainPhrase.Lyrics.Where(lyric => !lyric.HarmonyHidden).ToList());
            var otherPhraseWords = LyricWord.FromLyricEvents(otherPhrase.Lyrics.Where(lyric => !lyric.HarmonyHidden).ToList());

            if (mainPhraseWords.Count == 0 && otherPhraseWords.Count == 0)
            {
                YargLogger.LogFormatWarning("Both phrases at tick {0} have no visible lyrics. Returning main phrase.", mainPhrase.Tick);
                return mainPhrase;
            }

            if (mainPhraseWords.Count == 0)
            {
                return otherPhrase;
            }

            if (otherPhraseWords.Count == 0)
            {
                return mainPhrase;
            }

            bool lastPlacedWasMain = true;

            for (var mainWordIdx = 0; mainWordIdx < mainPhraseWords.Count; mainWordIdx++)
            {
                var mainWord = mainPhraseWords[mainWordIdx];

                // Handle any merged lyrics that happened before the current main lyric
                while (otherWordIdx < otherPhraseWords.Count)
                {
                    if (otherPhraseWords[otherWordIdx].Tick >= mainWord.Tick - tolerance)
                    {
                        break;
                    }

                    lastPlacedWasMain = false;
                    mergedLyrics.AddRange(otherPhraseWords[otherWordIdx++].Syllables);
                }

                // If there's a simultaneous syllable in the merged part...
                if (otherWordIdx < otherPhraseWords.Count &&
                    (otherPhraseWords[otherWordIdx].Tick - mainWord.Tick <= tolerance ||
                        mainWord.Tick - otherPhraseWords[otherWordIdx].Tick <= tolerance))
                {
                    var simultaneousMergedWord = otherPhraseWords[otherWordIdx++];
                    // ...and their texts match...
                    if (string.Equals(alphanumericRegex.Replace(simultaneousMergedWord.Text, ""), alphanumericRegex.Replace(mainWord.Text, ""), StringComparison.OrdinalIgnoreCase))
                    {
                        // ...make a lyric with the earliest start time, and latest end time, and add it to the merged lyrics
                        var selectedWord = mainWord;
                        lastPlacedWasMain = true;
                        if (simultaneousMergedWord.Text[0].IsLatin1LetterLower())
                        {
                            lastPlacedWasMain = false;
                            selectedWord = simultaneousMergedWord;
                        }
                        selectedWord.Syllables[0].Time = Math.Min(simultaneousMergedWord.Time, mainWord.Time);
                        selectedWord.Syllables[0].Tick = Math.Min(simultaneousMergedWord.Tick, mainWord.Tick);
                        selectedWord.Syllables[^1].TimeLength = Math.Max(simultaneousMergedWord.TimeEnd, mainWord.TimeEnd) - selectedWord.Syllables[^1].Time;
                        selectedWord.Syllables[^1].TickLength = Math.Max(simultaneousMergedWord.TickEnd, mainWord.TickEnd) - selectedWord.Syllables[^1].Tick;

                        mergedLyrics.AddRange(selectedWord.Syllables);
                    }
                    // ...otherwise, if its text isn't an exact match to the main syllable...
                    else
                    {
                        // ...add it immediately after the main syllable, in whichever order would be clearest
                        if (lastPlacedWasMain)
                        {
                            mergedLyrics.AddRange(mainWord.Syllables);
                            mergedLyrics.AddRange(simultaneousMergedWord.Syllables);
                            lastPlacedWasMain = false;
                        }
                        else
                        {
                            mergedLyrics.AddRange(simultaneousMergedWord.Syllables);
                            mergedLyrics.AddRange(mainWord.Syllables);
                            lastPlacedWasMain = true;
                        }
                    }
                }
                else
                {
                    // ...if there is not a simultaneous syllable, add the main lyric
                    mergedLyrics.AddRange(mainWord.Syllables);
                    lastPlacedWasMain = true;
                }
            }

            // Handle any remaining merged lyrics after the last main phrase lyric
            while (otherWordIdx < otherPhraseWords.Count)
            {
                mergedLyrics.AddRange(otherPhraseWords[otherWordIdx++].Syllables);
            }

            mainPhrase.PhraseParentNote.AddChildNote(otherPhrase.PhraseParentNote.Clone());

            return new VocalsPhrase(
                mainPhrase.Time,
                mainPhrase.TimeLength,
                mainPhrase.Tick,
                mainPhrase.TickLength,
                mainPhrase.PhraseParentNote.Clone(),
                mergedLyrics
            );
        }
        private static List<VocalsPhrase> MergePhrases(List<VocalsPhrase> mainPhrases, List<VocalsPhrase> otherPhrases, SyncTrack syncTrack)
        {
            var result = new List<VocalsPhrase>();
            var otherIdx = 0;

            foreach (var mainPhrase in mainPhrases)
            {
                // Emit any other-only phrases that come before this main phrase
                while (otherIdx < otherPhrases.Count && otherPhrases[otherIdx].Tick < mainPhrase.Tick)
                {
                    result.Add(otherPhrases[otherIdx++]);
                }

                // Merge phrases at the same tick, otherwise emit main phrase alone
                if (otherIdx < otherPhrases.Count && otherPhrases[otherIdx].Tick == mainPhrase.Tick)
                {
                    result.Add(MergePhrasePair(mainPhrase, otherPhrases[otherIdx++], syncTrack));
                }
                else
                {
                    result.Add(mainPhrase);
                }
            }

            // Emit any remaining other-only phrases
            while (otherIdx < otherPhrases.Count)
            {
                result.Add(otherPhrases[otherIdx++]);
            }

            return result;
        }

        private void SplitStaticLyricPhrases(ref List<VocalsPhrase> phrases, List<uint> staticShifts)
        {
            if (staticShifts.Count == 0)
            {
                // I am assuming here that no chart uses both the "/" for shifts, and note shifts.
                foreach (var phrase in phrases)
                {
                    foreach (var lyric in phrase.Lyrics)
                    {
                        if (lyric.StaticShift)
                        {
                            staticShifts.Add(lyric.TickEnd);
                        }
                    }
                }
            }

            var finalPhrases = new List<VocalsPhrase>(phrases.Count * 2);
            int currentShiftIndex = 0;

            foreach (var phrase in phrases)
            {
                if (!TrySplitByStaticShift(phrase, staticShifts, ref currentShiftIndex, out var staticSplits))
                {
                    staticSplits.Add(phrase);
                }

                var timeSplits = new List<VocalsPhrase>(staticSplits.Count);
                foreach (var staticSplitPhrase in staticSplits)
                {
                    timeSplits.AddRange(SplitPhraseByTime(staticSplitPhrase));
                }

                foreach (var timeSplitPhrase in timeSplits)
                {
                    finalPhrases.AddRange(SplitPhraseByCharacterCount(timeSplitPhrase));
                }
            }
            finalPhrases.RemoveAll(phrase => phrase.Lyrics.Count == 0);
            phrases = finalPhrases;
        }

        private bool TrySplitByStaticShift(VocalsPhrase phrase, List<uint> staticShifts,
            ref int currentShiftIndex, out List<VocalsPhrase> splitPhrases)
        {
            splitPhrases = new List<VocalsPhrase>();

            if (staticShifts.Count == 0 || currentShiftIndex >= staticShifts.Count)
            {
                return false;
            }

            var shift = staticShifts[currentShiftIndex];

            while (shift < phrase.Tick)
            {
                currentShiftIndex++;
                if (currentShiftIndex >= staticShifts.Count)
                {
                    return false;
                }

                shift = staticShifts[currentShiftIndex];
            }

            if (shift >= phrase.TickEnd)
            {
                return false;
            }

            var lastTick = phrase.Tick;
            var lastTime = phrase.Time;

            while (currentShiftIndex < staticShifts.Count)
            {
                shift = staticShifts[currentShiftIndex];
                if (shift >= phrase.TickEnd) break;

                splitPhrases.Add(CreateSubPhraseByTick(phrase, lastTime, lastTick, _moonSong.TickToTime(shift), shift));

                lastTick = shift;
                lastTime = _moonSong.TickToTime(shift);
                currentShiftIndex++;
            }

            splitPhrases.Add(CreateSubPhraseByTick(phrase, lastTime, lastTick, phrase.TimeEnd, phrase.TickEnd));
            return true;
        }

        private static List<VocalsPhrase> SplitPhraseByTime(VocalsPhrase phrase)
        {

            if (phrase.Lyrics.Count == 0)
            {
                return new List<VocalsPhrase>
                {
                    phrase
                };
            }

            var resultPhrases = new List<VocalsPhrase>();
            var sliceStartTime = phrase.Time;
            var sliceStartTick = phrase.Tick;
            int sliceStartIndex = 0;

            var previousLyric = phrase.Lyrics[0];
            for (int i = 1; i < phrase.Lyrics.Count; i++)
            {
                var lyric = phrase.Lyrics[i];

                if (lyric.Time >= previousLyric.TimeEnd + StaticLyricConstants.SMALL_GAP_THRESHOLD && !previousLyric.JoinOrHyphenateWithNext)
                {
                    int count = i - sliceStartIndex;
                    resultPhrases.Add(CreateSubPhraseByIndex(phrase, sliceStartIndex, count, sliceStartTime,
                        sliceStartTick, previousLyric.TimeEnd, previousLyric.TickEnd));
                    sliceStartTime = lyric.Time;
                    sliceStartTick = lyric.Tick;
                    sliceStartIndex = i;
                }

                previousLyric = lyric;
            }

            if (sliceStartIndex == 0)
            {
                return new List<VocalsPhrase>
                {
                    phrase
                };
            }

            int finalCount = phrase.Lyrics.Count - sliceStartIndex;
            resultPhrases.Add(CreateSubPhraseByIndex(phrase, sliceStartIndex, finalCount, sliceStartTime,
                sliceStartTick, phrase.Lyrics[^1].TimeEnd, phrase.Lyrics[^1].TickEnd));

            return resultPhrases;
        }

        private static List<VocalsPhrase> SplitPhraseByCharacterCount(VocalsPhrase phrase, int maxCharCap = 50)
        {
            if (phrase.Lyrics.Count == 0)
            {
                return new List<VocalsPhrase>
                {
                    phrase
                };
            }

            int totalCharacters = 0;
            foreach (var lyric in phrase.Lyrics)
            {
                totalCharacters += lyric.Text?.Length ?? 0;
            }

            if (totalCharacters <= maxCharCap)
            {
                return new List<VocalsPhrase>
                {
                    phrase
                };
            }

            int numChunks = (int) Math.Ceiling(totalCharacters / (maxCharCap * 0.75));
            int targetChunkSize = (int) Math.Ceiling((double) totalCharacters / numChunks);

            var resultPhrases = new List<VocalsPhrase>();
            int currentChunkLength = 0;

            var sliceStartTime = phrase.Time;
            var sliceStartTick = phrase.Tick;
            int sliceStartIndex = 0;

            for (int i = 0; i < phrase.Lyrics.Count; i++)
            {
                var lyric = phrase.Lyrics[i];
                currentChunkLength += lyric.Text?.Length ?? 0;

                bool isLastLyric = (i == phrase.Lyrics.Count - 1);
                bool canSplitHere = !lyric.JoinOrHyphenateWithNext;

                if (!isLastLyric && canSplitHere && currentChunkLength >= targetChunkSize)
                {
                    var nextLyric = phrase.Lyrics[i + 1];
                    int count = (i + 1) - sliceStartIndex;

                    resultPhrases.Add(CreateSubPhraseByIndex(phrase, sliceStartIndex, count, sliceStartTime,
                        sliceStartTick, lyric.TimeEnd, lyric.TickEnd));

                    sliceStartTime = lyric.TimeEnd;
                    sliceStartTick = lyric.TickEnd;
                    sliceStartIndex = i + 1;
                    currentChunkLength = 0;
                }
            }

            int finalCount = phrase.Lyrics.Count - sliceStartIndex;
            resultPhrases.Add(CreateSubPhraseByIndex(phrase, sliceStartIndex, finalCount, sliceStartTime,
                sliceStartTick, phrase.TimeEnd, phrase.TickEnd));

            return resultPhrases;
        }

        private static VocalsPhrase CreateSubPhraseByTick(VocalsPhrase source, double startTime, uint startTick,
            double endTime, uint endTick)
        {
            int startIndex = -1;
            int count = 0;
            for (int i = 0; i < source.Lyrics.Count; i++)
            {
                var lyric = source.Lyrics[i];
                if (lyric.Tick >= startTick && lyric.Tick < endTick)
                {
                    if (startIndex == -1) startIndex = i;
                    count++;
                }
                else if (lyric.Tick >= endTick)
                {
                    break;
                }
            }

            if (startIndex == -1)
            {
                YargLogger.LogFormatWarning("No lyrics found in split of phrase at tick {0} between ticks {1} and {2}.",
                    source.Tick, startTick, endTick);
            }

            return CreateSubPhraseByIndex(source, Math.Max(0, startIndex), count, startTime, startTick, endTime,
                endTick);
        }

        private static VocalsPhrase CreateSubPhraseByIndex(VocalsPhrase source, int startIndex, int count,
            double startTime, uint startTick, double endTime, uint endTick)
        {
            var lyricsSubset = count == 0 ? new List<LyricEvent>() : source.Lyrics.GetRange(startIndex, count);
            return new VocalsPhrase(
                startTime, endTime - startTime,
                startTick, endTick - startTick,
                source.PhraseParentNote,
                lyricsSubset);
        }

        private static uint GetEffectivePhraseStart(uint authoredStart, Dictionary<uint, uint>? phraseStarts)
        {
            return phraseStarts != null && phraseStarts.TryGetValue(authoredStart, out uint start)
                ? start : authoredStart;
        }

        private static void TrimOrphanPhrases(List<VocalsPhrase> vocalPhrases, List<Phrase> otherPhrases,
            Dictionary<uint, uint>? phraseStarts)
        {
            // Match markers at their authored ticks even if the scoring window starts earlier.
            var scoringStarts = new HashSet<uint>(vocalPhrases.Select(phrase => phrase.Tick));
            if (phraseStarts != null)
                scoringStarts = new HashSet<uint>(phraseStarts.Where(pair => scoringStarts.Contains(pair.Value))
                    .Select(pair => pair.Key));
            otherPhrases.RemoveAll(phrase => !scoringStarts.Contains(phrase.Tick));
        }

        private void ProcessLyric(List<LyricEvent> lyrics, ReadOnlySpan<char> lyric, uint lyricTick, bool isCensorable,
            out LyricSymbolFlags lyricFlags)
        {
            LyricSymbols.DeferredLyricJoinWorkaround(lyrics, ref lyric, addHyphen: true);

            // Handle lyric modifiers
            lyricFlags = LyricSymbols.GetLyricFlags(lyric);

            const LyricSymbolFlags noteTypeMask = LyricSymbolFlags.NonPitched | LyricSymbolFlags.PitchSlide;
            if ((lyricFlags & noteTypeMask) == noteTypeMask)
            {
                YargLogger.LogFormatDebug("Lyric '{0}' at tick {1} specifies multiple lyric types! Flags: {2}", lyric.ToString(), lyricTick, lyricFlags);

                // TODO: Should we prefer one over the other?
                // lyricFlags &= ~LyricFlags.NonPitched;
                // lyricFlags &= ~LyricFlags.PitchSlide;
            }

            // Strip special symbols from lyrics
            string strippedLyric = LyricSymbols.StripForVocals(lyric.ToString());
            if (string.IsNullOrWhiteSpace(strippedLyric))
                return;

            double time = _moonSong.TickToTime(lyricTick);
            lyrics.Add(new(lyricFlags, strippedLyric, time, lyricTick, isCensorable));
        }

        private List<VocalsRangeShift> GetRangeShifts(List<VocalsPart> parts, MoonSong.MoonInstrument sourceInstrument)
        {
            var ranges = new List<VocalsRangeShift>();

            if (parts.All((part) => part.NotePhrases.Count < 1))
            {
                // No phrases; add a dummy default range
                ranges.Add(new(48, 72, 0, 0, 0, 0));
                return ranges;
            }

            double shiftLength = 0;
            uint shiftStartTick = 0;

            int phraseIndex = 0;
            var indexes = new List<(int phraseIndex, int noteIndex)>(parts.Select((_) => (0, 0)));
            var chart = _moonSong.GetChart(sourceInstrument, MoonSong.Difficulty.Expert);
            foreach (var moonEvent in chart.events)
            {
                for (; phraseIndex < chart.specialPhrases.Count; phraseIndex++)
                {
                    var phrase = chart.specialPhrases[phraseIndex];
                    if (phrase.tick >= moonEvent.tick)
                        break;

                    if (phrase.type == MoonPhrase.Type.Vocals_RangeShift)
                    {
                        // Commit active shift
                        AddPitchRange(shiftStartTick, phrase.tick, shiftLength);

                        // Start new shift
                        shiftStartTick = phrase.tick;
                        double shiftStart = _moonSong.TickToTime(phrase.tick);
                        double shiftEnd = _moonSong.TickToTime(phrase.tick + phrase.length);
                        shiftLength = shiftEnd - shiftStart;
                    }
                }

                var eventText = moonEvent.text;
                if (eventText.StartsWith("range_shift"))
                {
                    // Commit active shift
                    AddPitchRange(shiftStartTick, moonEvent.tick, shiftLength);

                    // Start new shift
                    shiftStartTick = moonEvent.tick;

                    // Two forms: [range_shift] and [range_shift 0.5]
                    // The latter specifies the time of the shift in seconds
                    eventText.SplitOnce(' ', out var time);
                    if (time.IsEmpty || !double.TryParse(time, out shiftLength))
                        shiftLength = 0;
                }
                else if (eventText.StartsWith(TextEvents.LYRIC_PREFIX_WITH_SPACE))
                {
                    var lyric = eventText.AsSpan()
                        .Slice(TextEvents.LYRIC_PREFIX_WITH_SPACE.Length).TrimStartAscii();
                    // Ignore empty lyrics
                    if (lyric.IsEmpty)
                        continue;

                    // Check for the range shift symbol
                    var flags = LyricSymbols.GetLyricFlags(lyric);
                    if ((flags & LyricSymbolFlags.RangeShift) != 0)
                    {
                        // Commit active shift
                        AddPitchRange(shiftStartTick, moonEvent.tick, shiftLength);

                        // Start new shift
                        shiftStartTick = moonEvent.tick;
                        shiftLength = 0;
                    }
                }
            }

            // Finish off last range
            AddPitchRange(shiftStartTick, uint.MaxValue, shiftLength);

            // If a song is all talkies, there will be no ranges added
            // so we add a dummy range here
            if (ranges.Count < 1)
                ranges.Add(new(48, 72, 0, 0, 0, 0));

            return ranges;

            void AddPitchRange(uint startTick, uint endTick, double shiftLength)
            {
                // Determine pitch bounds for this range shift
                float minPitch = float.MaxValue;
                float maxPitch = float.MinValue;

                for (int i = 0; i < parts.Count; i++)
                {
                    var part = parts[i];
                    var (phraseIndex, noteIndex) = indexes[i];

                    for (; phraseIndex < part.NotePhrases.Count; phraseIndex++)
                    {
                        var phrase = part.NotePhrases[phraseIndex];
                        if (phrase.Tick >= endTick)
                            break;

                        if (phrase.TickEnd < startTick || phrase.IsPercussion)
                            // TODO: Percussion phrases should probably stop the range and start a new one afterwards
                            continue;

                        for (; noteIndex < phrase.PhraseParentNote.ChildNotes.Count; noteIndex++)
                        {
                            var note = phrase.PhraseParentNote.ChildNotes[noteIndex];
                            if (note.Tick >= endTick || note.TickEnd < startTick)
                                break;

                            foreach (var child in note.AllNotes)
                            {
                                if (child.Tick >= endTick || child.TickEnd < startTick || child.IsNonPitched)
                                    continue;

                                minPitch = Math.Min(minPitch, child.Pitch);
                                maxPitch = Math.Max(maxPitch, child.Pitch);
                            }
                        }

                        // Manual end due to reaching the last note in the range
                        if (noteIndex < phrase.PhraseParentNote.ChildNotes.Count)
                            break;

                        noteIndex = 0;
                    }

                    indexes[i] = (phraseIndex, noteIndex);
                }

                if (minPitch == float.MaxValue || maxPitch == float.MinValue)
                    return;

                double startTime = _moonSong.TickToTime(startTick);
                endTick = _moonSong.TimeToTick(startTime + shiftLength);
                ranges.Add(new(minPitch, maxPitch, startTime, shiftLength, startTick, endTick - startTick));
            }
        }


        private VocalNote CreateVocalNote(MoonNote moonNote, int harmonyPart, LyricSymbolFlags lyricFlags)
        {
            var vocalType = GetVocalNoteType(moonNote);
            float pitch = GetVocalNotePitch(moonNote, lyricFlags);
            bool isCensorable = moonNote.flags.HasFlag(MoonNote.Flags.Vocals_Censorship);
            double time = _moonSong.TickToTime(moonNote.tick);
            return new VocalNote(pitch, harmonyPart, vocalType, time, GetLengthInTime(moonNote), moonNote.tick, moonNote.length, isCensorable);
        }

        private float GetVocalNotePitch(MoonNote moonNote, LyricSymbolFlags lyricFlags)
        {
            float pitch = moonNote.vocalsPitch + (0.01f * _settings.TuningOffsetCents);

            // Unpitched/percussion notes
            if ((lyricFlags & LyricSymbolFlags.NonPitched) != 0 || (moonNote.flags & MoonNote.Flags.Vocals_Percussion) != 0)
                pitch = -1f;

            return pitch;
        }

        private VocalNoteType GetVocalNoteType(MoonNote moonNote)
        {
            var flags = VocalNoteType.Lyric;

            // Percussion notes
            if ((moonNote.flags & MoonNote.Flags.Vocals_Percussion) != 0)
            {
                flags = VocalNoteType.Percussion;
            }

            return flags;
        }

        private VocalsPhrase CreateVocalsPhrase(MoonPhrase moonPhrase, uint tick, uint endTick,
            Dictionary<MoonPhrase.Type, MoonPhrase?> phrasetracker, List<VocalNote> notes, List<LyricEvent> lyrics)
        {
            double time = _moonSong.TickToTime(tick);
            uint tickLength = endTick - tick;
            double timeLength = GetLengthInTime(time, tick, tickLength);

            var phraseFlags = GetVocalsPhraseFlags(moonPhrase, phrasetracker);
            var isPercussionPhrase = IsPhrasePercussion(notes);

            // Convert to MoonPhrase into a vocal note phrase
            var phraseNote = new VocalNote(phraseFlags, isPercussionPhrase, time, timeLength, tick, tickLength);
            foreach (var note in notes)
            {
                phraseNote.AddChildNote(note);
            }

            return new VocalsPhrase(time, timeLength, tick, tickLength, phraseNote, lyrics);
        }

        private NoteFlags GetVocalsPhraseFlags(MoonPhrase moonPhrase, Dictionary<MoonPhrase.Type, MoonPhrase?> phrasetracker)
        {
            var phraseFlags = NoteFlags.None;

            // No need to check the start of the phrase, as entering the function
            // already guarantees that condition *if* the below is true
            var starPower = phrasetracker[MoonPhrase.Type.Starpower];
            if (starPower != null && moonPhrase.tick < starPower.tick + starPower.length)
            {
                phraseFlags |= NoteFlags.StarPower;
            }

            return phraseFlags;
        }

        private bool IsPhrasePercussion(List<VocalNote> notes)
        {
            // Empty phrases can still be treated as vocal phrases; it doesn't really matter
            // Mixing percussion and non-percussion in a single phrase is garbage data, so we only need to check the first note
            if (notes.Count == 0 || !notes[0].IsPercussion)
            {
                return false;
            }

            return true;
        }
    }
}
