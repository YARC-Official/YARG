using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Chart;
using YARG.Core.Logging;

namespace YARG.Core.Engine.Vocals
{
    public abstract class VocalsEngine :
        BaseEngine<VocalNote, VocalsEngineParameters, VocalsStats>
    {
        protected const int POINTS_PER_PERCUSSION = 100;

        protected VocalNote? CarriedVocalNote;

        public delegate void TargetNoteChangeEvent(VocalNote targetNote);

        public delegate void PhraseHitEvent(double hitPercentAfterParams, bool fullPoints, bool isLastPhrase);

        public TargetNoteChangeEvent? OnTargetNoteChanged;

        public Action<bool>? OnSing;
        public Action<bool>? OnHit;

        public PhraseHitEvent? OnPhraseHit;

        /// <summary>
        /// Whether or not the player/bot has hit their mic in the current update.
        /// </summary>
        protected bool HasHit;

        /// <summary>
        /// Whether or not the player/bot sang in the current update.
        /// </summary>
        protected bool HasSang;

        /// <summary>
        /// The float value for the last pitch sang (as a MIDI note).
        /// </summary>
        public float PitchSang { get; protected set; }

        /// <summary>
        /// The amount of ticks in the current phrase.
        /// </summary>
        public uint? PhraseTicksTotal { get; protected set; }

        /// <summary>
        /// The amount of ticks hit in the current phrase.
        /// This is a decimal since you can get fractions of a point for singing slightly off.
        /// </summary>
        public double PhraseTicksHit { get; protected set; }

        /// <summary>
        /// The last tick where there was a successful sing input.
        /// </summary>
        public uint LastSingTick { get; protected set; }

        protected bool SchedulePhraseEnds { get; set; }

        protected VocalsEngine(InstrumentDifficulty<VocalNote> chart, SyncTrack syncTrack,
            VocalsEngineParameters engineParameters, bool isBot)
            : base(chart, syncTrack, engineParameters, false, isBot)
        {
            foreach (var note in Notes)
            {
                // Percussion phrases do not count as phrases, they cannot be hit and do not increment combo.
                if (note.IsPercussionPhrase)
                {
                    BaseStats.TotalNotes--;
                }
            }
        }

        public override void Reset(bool keepCurrentButtons = false)
        {
            HasSang = false;
            PitchSang = 0f;

            PhraseTicksTotal = null;
            PhraseTicksHit = 0;

            LastSingTick = 0;

            base.Reset(keepCurrentButtons);
        }

        public void BuildCountdownsFromSelectedPart()
        {
            // Vocals selected, build countdowns from solo vocals line only
            WaitCountdowns = VocalsCountdownNotes.Build(Notes, SyncTrack, Codas);
        }

        public void BuildCountdownsFromAllParts(List<VocalsPart> allParts)
        {
            WaitCountdowns = VocalsCountdownNotes.BuildFromParts(allParts, SyncTrack, Codas);
        }

        // The first whole tick past the phrase belongs to the next phrase. Use the
        // same instant for scheduling and scoring: TimeToTick rounds between ticks.
        private double PhraseTransitionTime(VocalNote phrase) => phrase.TickEnd == uint.MaxValue
            ? double.PositiveInfinity : SyncTrack.TickToTime(phrase.TickEnd + 1);

        protected bool HasPhraseEnded(VocalNote phrase) => SchedulePhraseEnds
            ? CurrentTime >= PhraseTransitionTime(phrase) : CurrentTick > phrase.TickEnd;

        protected override void GenerateQueuedUpdates(double nextTime)
        {
            base.GenerateQueuedUpdates(nextTime);
            var previousTime = CurrentTime;
            if (SchedulePhraseEnds && NoteIndex < Notes.Count)
            {
                double transition = PhraseTransitionTime(Notes[NoteIndex]);
                if (IsTimeBetween(transition, previousTime, nextTime))
                {
                    QueueUpdateTime(transition, "Vocal phrase end");
                }
            }


            // For bots, queue up updates every approximate vocal input frame to simulate
            // a stream of inputs. Make sure that the previous time has been properly set.
            if (IsBot && previousTime > 0.0)
            {
                double timeForFrame = 1.0 / EngineParameters.ApproximateVocalFps;
                int nextUpdateIndex = (int) Math.Floor(previousTime / timeForFrame) + 1;
                double nextUpdateTime = nextUpdateIndex * EngineParameters.ApproximateVocalFps;

                for (double time = nextUpdateTime; time < nextTime; time += timeForFrame)
                {
                    QueueUpdateTime(time, "Bot Input");
                }
            }
        }

        protected override void HitNote(VocalNote note)
        {
            HitNote(note, null);
        }

        protected void HitNote(VocalNote note, uint? phraseTicks)
        {
            note.SetHitState(true, false);

            if (note.IsPercussion)
            {
                AddScore(note);
                OnNoteHit?.Invoke(NoteIndex, note);
            }
            else
            {
                if (note.IsStarPower)
                {
                    AwardStarPower(note);
                    EngineStats.StarPowerPhrasesHit++;
                }

                HandleSoloNote(note);

                // If there aren't any ticks in the phrase, then don't add
                // any score or update the multiplier.
                var ticks = phraseTicks ?? GetTicksInPhrase(note);
                if (ticks != 0)
                {
                    IncrementCombo();

                    AddScore(note);

                    UpdateMultiplier();
                }

                if (!note.IsPercussionPhrase)
                {
                    EngineStats.IncrementNotesHit(note, CurrentTime);
                    OnNoteHit?.Invoke(NoteIndex, note);
                }

                // I want to call base.HitNote here, but I have no idea how vocals handles hit state so I'm scared to
                NoteIndex++;
            }
        }

        protected override void MissNote(VocalNote note)
        {
            if (note.IsPercussion)
            {
                note.SetMissState(true, false);
                OnNoteMissed?.Invoke(NoteIndex, note);
            }
            else
            {
                MissNote(note, 0);
            }
        }

        /// <summary>
        /// When false, <see cref="MissNote(VocalNote, double)"/> will not strip the
        /// StarPower flag off the (shared) note on a miss. Coordinator sub-engines set
        /// this so an individual mic's miss can't clear SP from notes that the
        /// authoritative coordinator still needs to score — the sub-engines and the
        /// coordinator share the same VocalNote objects. Standalone engines (solo,
        /// single-mic free vocals) keep the default.
        /// </summary>
        protected bool StripStarPowerOnMiss { get; set; } = true;

        protected void MissNote(VocalNote note, double hitPercent)
        {
            note.SetMissState(true, false);

            if (note.IsStarPower && StripStarPowerOnMiss)
            {
                StripStarPower(note);
            }

            HandleSoloNote(note);

            ResetCombo();

            AddPartialScore(hitPercent);

            UpdateMultiplier();

            OnNoteMissed?.Invoke(NoteIndex, note);

            // I want to call base.MissNote here, but I have no idea how vocals handles miss state so I'm scared to
            NoteIndex++;
        }

        /// <summary>
        /// Checks if the given vocal note can be hit with the current input
        /// </summary>
        /// <param name="note">The note to attempt to hit.</param>
        /// <param name="hitPercent">The hit percent of the note (0 to 1).</param>
        protected abstract bool CanVocalNoteBeHit(VocalNote note, out float hitPercent);

        /// <returns>
        /// Gets the amount of ticks in the phrase.
        /// </returns>
        protected uint GetTicksInPhrase(VocalNote phrase)
        {
            uint totalTime = 0;
            foreach (var noteInPhrase in phrase.ChildNotes)
            {
                if (noteInPhrase.IsPercussion)
                {
                    continue;
                }

                // If the note continues past the end of the current phrase, clamp it to the end of the phrase instead.
                totalTime += phrase.GetTicksForNote(noteInPhrase);
            }

            if (CarriedVocalNote != null)
            {
                totalTime += phrase.GetTicksForNote(CarriedVocalNote);
            }
            return totalTime;
        }

        /// <returns>
        /// The note in the specified <paramref name="phrase"/> at the specified song <paramref name="tick"/>.
        /// </returns>
        protected VocalNote? GetNoteInPhraseAtSongTick(VocalNote phrase, uint tick)
        {
            if (CarriedVocalNote != null && tick >= CarriedVocalNote.Tick && tick <= CarriedVocalNote.TotalTickEnd)
            {
                return CarriedVocalNote;
            }

            var childNotes = phrase.ChildNotes;
            for (int i = 0; i < childNotes.Count; i++)
            {
                var phraseNote = childNotes[i];
                if (!phraseNote.IsPercussion &&
                    tick >= phraseNote.Tick &&
                    tick <= phraseNote.TotalTickEnd)
                {
                    return phraseNote;
                }
            }

            return null;
        }

        // <paramref name="isResolved"/> lets a caller decide which percussion notes are
        // already done WITHOUT relying on the note's own WasHit/WasMissed flags. The
        // PartyVocalsCoordinatorEngine scores percussion off shared VocalNote objects, so
        // it must not mutate hit-state (that leaks across engines — see the SP-earning
        // bug); it tracks consumed notes locally and passes that lookup here instead.
        // The default (null) preserves the original WasHit/WasMissed behavior for solo.
        protected static VocalNote? GetNextPercussionNote(VocalNote phrase, uint tick,
            Func<VocalNote, bool>? isResolved = null)
        {
            foreach (var note in phrase.ChildNotes)
            {
                // Skip sang vocal notes
                if (!note.IsPercussion && note.Tick < tick)
                {
                    continue;
                }

                // Skip already-resolved (hit/missed) percussion notes
                bool resolved = isResolved is not null
                    ? isResolved(note)
                    : note.WasHit || note.WasMissed;
                if (note.IsPercussion && resolved)
                {
                    continue;
                }

                // If the next note in the phrase is not a percussion note, then
                // we can't hit the note until the note before it is done.
                if (!note.IsPercussion)
                {
                    return null;
                }

                // Otherwise, we found it!
                return note;
            }

            return null;
        }

        protected override void AddScore(VocalNote note)
        {
            if (note.IsPercussion)
            {
                AddScore(POINTS_PER_PERCUSSION);
                EngineStats.NoteScore += POINTS_PER_PERCUSSION;
            }
            else
            {
                AddScore(EngineParameters.PointsPerPhrase);
                EngineStats.NoteScore += EngineParameters.PointsPerPhrase;
            }
        }

        protected void AddPartialScore(double hitPercent)
        {
            int score = (int) Math.Round(EngineParameters.PointsPerPhrase * hitPercent);
            AddScore(score);
        }

        protected override void UpdateMultiplier()
        {
            EngineStats.ScoreMultiplier = Math.Min(EngineStats.Combo + 1, 4);

            if (EngineStats.IsStarPowerActive)
            {
                EngineStats.ScoreMultiplier *= 2;
            }
        }

        protected sealed override (int baseScore, int noteScore) CalculateChartScores() =>
            CalculateVocalChartScores(i => Notes[i].ChildNotes.Count > 0);

        protected (int baseScore, int noteScore) CalculateVocalChartScores(Func<int, bool> hasVocalContent)
        {
            double baseScore = 0;
            double noteScore = 0;
            int combo = 0;
            int multiplier;
            for (int i = 0; i < Notes.Count; i++)
            {
                if (!hasVocalContent(i))
                {
                    continue;
                }
                multiplier = Math.Min(combo + 1, BaseParameters.MaxMultiplier);
                if (Notes[i].IsPercussionPhrase)
                {
                    // Intentionally not counting percussion notes for base score so they don't affect star calculations
                    // baseScore += POINTS_PER_PERCUSSION * note.ChildNotes.Count * multiplier;
                    // noteScore += POINTS_PER_PERCUSSION * note.ChildNotes.Count;
                    continue;
                }
                baseScore += multiplier * EngineParameters.PointsPerPhrase;
                noteScore += EngineParameters.PointsPerPhrase;
                combo++;
            }

            YargLogger.LogDebug($"[Vocals] Base score: {baseScore}, Max Combo: {combo}");
            return ((int) Math.Round(baseScore), (int) Math.Round(noteScore));
        }

        protected override bool CanSustainHold(VocalNote note) => throw new InvalidOperationException();

        protected virtual void UpdateCarriedNote(VocalNote phrase)
        {
            if (CarriedVocalNote != null && CarriedVocalNote.TotalTickEnd > phrase.TickEnd)
            {
                // Keep the current Carried Vocal Note if it continues past the end of the current phrase.
                // This can happen for notes that span across 3 or more phrases.
                return;
            }

            CarriedVocalNote = null;
            foreach (var note in phrase.ChildNotes)
            {
                if (!note.IsPercussion && note.TotalTickEnd > phrase.TickEnd)
                {
                    CarriedVocalNote = note;
                    break;
                }
            }

            EngineStats.HasCarryNote = CarriedVocalNote != null;
        }
    }
}
