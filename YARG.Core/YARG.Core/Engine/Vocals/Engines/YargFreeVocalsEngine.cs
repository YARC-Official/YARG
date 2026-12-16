using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Chart;
using YARG.Core.Input;

namespace YARG.Core.Engine.Vocals.Engines
{
    /// <summary>
    /// Free-match vocals engine that allows a single mic to match notes across ALL HARM
    /// parts simultaneously, not just one. Subclasses <see cref="YargVocalsEngine"/> to
    /// inherit the concrete pitch-matching formula (<see cref="YargVocalsEngine.CanVocalNoteBeHit"/>)
    /// and the solo bot, then overrides the hit-detection orchestration to traverse every
    /// part at the current tick and accumulate per-part fractional hits + a per-tick bitmask.
    ///
    /// Designed as a sub-engine for <see cref="PartyVocalsCoordinatorEngine"/> (one per mic),
    /// but also usable standalone for single-mic free vocals.
    /// TODO: this should probably be how all vocals engines work,
    ///  so that we do not have to maintain two somewhat separate vocals engines.
    /// </summary>
    public class YargFreeVocalsEngine : YargVocalsEngine
    {
        public int CurrentTargetHarmonyIndex { get; private set; }

        // If not a bot, no touchies
        private int _botPhraseIndex;

        public IReadOnlyList<double> LastTickPartDeltas => _lastTickPartDeltas;

        /// <summary>
        /// Chart tick at which the most recent per-part credit accumulation began.
        /// Only meaningful on a tick where a delta was committed (the masks/deltas are zero otherwise).
        /// </summary>
        public uint LastCreditSpanStartTick { get; private set; }

        // Bitmask of the parts above whose CURRENT matched note is pitched
        // A bit set in _singleMicHittingParts but not here means that part was a talkie this tick.
        public uint SingleMicHittingPitchedParts { get; private set; }

        // Bitmask of parts that the single mic is hitting this tick
        public uint SingleMicHittingParts { get; private set; }

        // Store reference to all parts for hit testing
        protected readonly IReadOnlyList<VocalsPart> _allParts;
        private readonly int _botPartIndex;

        // Per-part delta for the current tick. Updated in UpdateHitLogic after
        // per-part credit is committed, for external consumption (e.g., coordinator).
        private readonly double[] _lastTickPartDeltas;

        // Per-part hit accumulator for single-mic free vocals
        private readonly double[] _singleMicPartHits;

        private readonly VocalNote?[] _matchedNotesThisTick;

        public YargFreeVocalsEngine(
            InstrumentDifficulty<VocalNote> primaryChart,
            IReadOnlyList<VocalsPart> allParts,
            SyncTrack syncTrack,
            VocalsEngineParameters engineParameters,
            bool isBot,
            int botPartIndex = 0,
            bool isSubEngine = false,
            bool schedulePhraseEnds = false)
            : base(primaryChart, syncTrack, engineParameters, isBot)
        {
            // The coordinator engine will strip SP on miss, the individual engines should not
            SchedulePhraseEnds = schedulePhraseEnds;
            StripStarPowerOnMiss = !isSubEngine;

            _allParts = allParts;
            _botPartIndex = Math.Max(0, Math.Min(botPartIndex, allParts.Count - 1));

            // Initialize fields for single-mic per-part accumulation
            _lastTickPartDeltas = new double[allParts.Count];
            _singleMicPartHits = new double[allParts.Count];
            _matchedNotesThisTick = new VocalNote?[allParts.Count];
            SingleMicHittingParts = 0u;
            SingleMicHittingPitchedParts = 0u;

            WaitCountdowns = VocalsCountdownNotes.BuildFromParts(allParts, SyncTrack, Codas);
        }

        public override void Reset(bool keepCurrentButtons = false)
        {
            SingleMicHittingParts = 0u;
            SingleMicHittingPitchedParts = 0u;
            _botPhraseIndex = 0;

            base.Reset(keepCurrentButtons);
        }

        private VocalNote? FindBotTargetInPart()
        {
            while (_botPhraseIndex < _allParts[_botPartIndex].NotePhrases.Count)
            {
                var partPhrase = _allParts[_botPartIndex].NotePhrases[_botPhraseIndex];

                // Phrase is in the future
                if (partPhrase.Tick > CurrentTick)
                {
                    break;
                }

                // TODO: really the best way to handle carried notes?
                foreach (var note in partPhrase.PhraseParentNote.ChildNotes)
                {
                    if (note.Tick > CurrentTick)
                    {
                        return null;
                    }

                    if (!note.IsPercussion && CurrentTick <= note.TotalTickEnd)
                    {
                        return note;
                    }
                }
                _botPhraseIndex++;
            }

            return null;
        }

        protected override void UpdateBot(double songTime)
        {
            if (!IsBot)
            {
                return;
            }

            IsStarPowerInputActive = CanStarPowerActivate && !IsStarPowerInputActive;

            var phrase = Notes[NoteIndex];

            var singNote = FindBotTargetInPart();
            if (singNote is not null)
            {
                // Bots are queued extra updates to account for in-between "inputs"
                PitchSang = singNote.PitchAtSongTime(songTime);
                HasSang = true;

                OnSing?.Invoke(true);

                OnTargetNoteChanged?.Invoke(singNote);
                OnHit?.Invoke(true);
            }
            else
            {
                // Stop hitting to prevent the hit particles from showing up too much
                OnHit?.Invoke(false);
            }

            // Handle percussion notes
            var percussion = GetNextPercussionNote(phrase, CurrentTick);
            if (percussion is not null && songTime >= percussion.Time)
            {
                HasHit = true;
            }
        }

        protected override void UpdateHitLogic(double time)
        {
            // Quit early if there are no notes left
            if (NoteIndex >= Notes.Count)
            {
                HasSang = false;
                SingleMicHittingParts = 0u;
                SingleMicHittingPitchedParts = 0u;
                return;
            }

            UpdateBot(time);

            var phrase = Notes[NoteIndex];
            PhraseTicksTotal ??= GetTicksInPhrase(phrase);

            // Save singing state
            bool wasSinging = HasSang;
            uint savedLastSingTick = LastSingTick;

            CheckForNoteHit();

            // Snapshot per-part hits before accumulation to compute per-tick delta
            // (coordinator reads LastTickPartDeltas every tick for ambiguity scoring)
            Span<double> prevHits = stackalloc double[_allParts.Count];
            for (int j = 0; j < _allParts.Count; j++)
                prevHits[j] = _singleMicPartHits[j];

            // Per-part hit accumulation using pre-consumption singing state
            AccumulateMicPartHits(wasSinging, savedLastSingTick, out _);

            // Compute per-tick delta for external consumption (coordinator reads these every tick)
            for (int j = 0; j < _allParts.Count; j++)
                _lastTickPartDeltas[j] = _singleMicPartHits[j] - prevHits[j];

            // Check for the end of a phrase
            if (HasPhraseEnded(phrase))
            {
                bool hasNotes = PhraseTicksTotal.Value != 0;
                bool isLastPhrase = NoteIndex == Notes.Count - 1;

                // For single-mic free vocals, reset per-phrase state and run the standard phrase-end flow
                // Note: _singleMicPartHits is maintained for single-mic HUD display
                var percentHit = PhraseTicksHit / PhraseTicksTotal.Value;
                if (!hasNotes)
                {
                    percentHit = 1.0;
                }

                bool hit = percentHit >= EngineParameters.PhraseHitPercent;
                if (hit)
                {
                    EngineStats.TicksHit += PhraseTicksTotal.Value;
                    HitNote(phrase);
                }
                else
                {
                    var ticksHit = (uint) Math.Round(PhraseTicksHit);

                    EngineStats.TicksHit += ticksHit;
                    EngineStats.TicksMissed += PhraseTicksTotal.Value - ticksHit;

                    MissNote(phrase, percentHit);
                }

                PhraseTicksHit = 0;
                PhraseTicksTotal = null;

                if (hasNotes)
                {
                    OnPhraseHit?.Invoke(percentHit / EngineParameters.PhraseHitPercent, hit, isLastPhrase);
                }

                UpdateCarriedNote(phrase);
            }
        }

        protected override void CheckForNoteHit()
        {
            CheckSingingHit();
            CheckPercussionHit();
        }

        private bool AccumulateMicPartHits(bool wasSinging, uint savedLastSingTick, out VocalNote? representativeHitNote)
        {
            var maxLeniency = 1.0 / EngineParameters.ApproximateVocalFps;
            bool anyMicHit = false;
            representativeHitNote = null;

            // Reset the "currently hitting parts" bitmasks for single-mic
            SingleMicHittingParts = 0u;
            SingleMicHittingPitchedParts = 0u;

            if (!wasSinging)
                return false;

            var lastTick = Math.Max(
                SyncTrack.TimeToTick(CurrentTime - maxLeniency),
                savedLastSingTick);
            if (CurrentTick <= lastTick)
                return false;

            // A note can stay active between phrases, but only its overlap with the current
            // scoring window contributes to the meter or talkie coverage.
            var phrase = Notes[NoteIndex];
            uint scoringStart = Math.Max(lastTick, phrase.Tick);
            uint scoringEnd = Math.Min(CurrentTick, phrase.TickEnd);
            uint scoringTicks = scoringEnd > scoringStart ? scoringEnd - scoringStart : 0;
            LastCreditSpanStartTick = scoringStart;

            // Accumulate hits for all parts to feed the HUD's HARM1/2/3 %
            for (int partIndex = 0; partIndex < _allParts.Count; partIndex++)
            {
                foreach (var partPhrase in _allParts[partIndex].NotePhrases)
                {
                    foreach (var note in partPhrase.PhraseParentNote.ChildNotes)
                    {
                        if (note.IsPercussion) continue;
                        if (CurrentTick < note.Tick || CurrentTick > note.TotalTickEnd) continue;

                        if (CanVocalNoteBeHit(note, out float hitPercent))
                        {
                            _singleMicPartHits[partIndex] += scoringTicks * hitPercent;
                            if (hitPercent > 0f)
                            {
                                anyMicHit = true;
                                representativeHitNote ??= note;
                                _matchedNotesThisTick[partIndex] = note;
                                SingleMicHittingParts |= 1u << partIndex;
                                if (!note.IsNonPitched)
                                {
                                    SingleMicHittingPitchedParts |= 1u << partIndex;
                                }
                            }
                        }
                    }
                }
            }

            return anyMicHit;
        }

        private void CheckSingingHit()
        {
            if (!HasSang)
            {
                return;
            }

            HasSang = false;
            var lastSingTick = LastSingTick;
            LastSingTick = CurrentTick;

            // If the last sing detected was on the same tick (or less), skip it
            // since we've already handled that tick.
            if (lastSingTick >= CurrentTick)
            {
                return;
            }

            // Find the current phrase
            if (NoteIndex >= Notes.Count)
            {
                return;
            }

            var phrase = Notes[NoteIndex];

            // Check for singing hits against all parts
            bool hitAnyNote = false;
            float bestHitPercent = 0f;
            int bestPartIndex = CurrentTargetHarmonyIndex;
            VocalNote? bestNote = null;

            // If any note in the current part is hit, it will be retained as the target
            // unless a strictly better candidate is found.
            bool currentPartMatched = false;
            float currentPartPercent = 0f;
            VocalNote? currentPartNote = null;

            // Check each part for active notes
            for (int partIndex = 0; partIndex < _allParts.Count; partIndex++)
            {
                var part = _allParts[partIndex];

                // Get notes from this part's phrases
                foreach (var partPhrase in part.NotePhrases)
                {
                    foreach (var note in partPhrase.PhraseParentNote.ChildNotes)
                    {
                        if (!note.IsPercussion &&
                            CurrentTick >= note.Tick &&
                            CurrentTick <= note.TotalTickEnd)
                        {
                            if (CanVocalNoteBeHit(note, out float hitPercent))
                            {
                                hitAnyNote = true;

                                if (partIndex == CurrentTargetHarmonyIndex)
                                {
                                    // ANY match on the current part marks it matched.
                                    // This is used to retain the current part unless a strictly better candidate is found.
                                    currentPartMatched = true;
                                    if (hitPercent > currentPartPercent)
                                    {
                                        currentPartPercent = hitPercent;
                                        currentPartNote = note;
                                    }
                                    else if (currentPartNote is null)
                                    {
                                        currentPartNote = note;
                                    }
                                }

                                // For free vocals, we take the best hit percent from any note
                                if (hitPercent > bestHitPercent)
                                {
                                    bestHitPercent = hitPercent;
                                    bestPartIndex = partIndex;
                                    bestNote = note;
                                }
                            }
                        }
                    }
                }
            }

            if (hitAnyNote)
            {
                // Retain the current part unless a strictly better candidate was found
                if (currentPartMatched && bestHitPercent <= currentPartPercent)
                {
                    bestPartIndex = CurrentTargetHarmonyIndex;
                    bestNote = currentPartNote ?? bestNote;
                }

                // Update target harmony index only if it changed (retains last value when no match)
                if (bestPartIndex != CurrentTargetHarmonyIndex)
                {
                    CurrentTargetHarmonyIndex = bestPartIndex;
                }

                if (!IsBot)
                {
                    OnTargetNoteChanged?.Invoke(bestNote!);
                }

                var maxLeniency = 1.0 / EngineParameters.ApproximateVocalFps;
                var lastTick = Math.Max(
                    SyncTrack.TimeToTick(CurrentTime - maxLeniency),
                    lastSingTick);
                var ticksSinceLast = CurrentTick - lastTick;
                PhraseTicksHit += ticksSinceLast * bestHitPercent;

                OnHit?.Invoke(true);

                // Trigger hit event
                if (HasHit)
                {
                    if (IsSoloActive)
                    {
                        Solos[CurrentSoloIndex].NotesHit++;
                    }

                    // Singing (or any noise) can result in a call to CheckPercussionHit() as well, so we need to check SingToActivateStarPower here.
                    if (CanStarPowerActivate && EngineParameters.SingToActivateStarPower)
                    {
                        ActivateStarPower();
                    }
                }
            }
            else
            {
                OnHit?.Invoke(false);

                // Singing (or any noise) can result in a call to CheckPercussionHit() as well, so we need to check SingToActivateStarPower here.
                if (HasHit && CanStarPowerActivate && EngineParameters.SingToActivateStarPower)
                {
                    ActivateStarPower();
                }
            }

            HasHit = false;
        }

        private void CheckPercussionHit()
        {
            if (!HasHit)
            {
                return;
            }

            HasHit = false;

            // Find the current phrase
            if (NoteIndex >= Notes.Count)
            {
                return;
            }

            var phrase = Notes[NoteIndex];

            // Handle percussion notes
            var percussion = GetNextPercussionNote(phrase, CurrentTick);
            if (percussion is not null && CurrentTime >= percussion.Time)
            {
                AddScore(percussion);
                OnNoteHit?.Invoke(NoteIndex, percussion);
            }
        }

        // The mask gates stale array entries when no credit was accumulated this tick.
        internal VocalNote? GetMatchedNote(int partIndex) =>
            partIndex >= 0 && partIndex < _matchedNotesThisTick.Length &&
            (SingleMicHittingParts & (1u << partIndex)) != 0
                ? _matchedNotesThisTick[partIndex] : null;

        public void SetMicPitch(float pitch)
        {
            PitchSang = pitch;
            HasSang = true;
            OnSing?.Invoke(true);
        }

    }
}
