using System;
using System.Collections.Generic;
using YARG.Core.Chart;
using YARG.Core.Input;
using YARG.Core.Logging;

namespace YARG.Core.Engine.Guitar.Engines
{
    public class YargFiveFretGuitarEngine : GuitarEngine
    {
        // Special value used to trigger BRE animations for open notes, since most BRE animation is
        // driven by GuitarActions, which don't include an explicit "open strum" value
        public const int OPEN_BRE_INPUT = int.MaxValue;

        // The fret mask of the note the bot last pressed, without any extended sustain bits
        // OR'd in. The bot's held-button mask is rebuilt from this on every update.
        private byte _botBaseMask = OPEN_MASK;

        protected override int WildcardMask => 1 << ((int)FiveFretGuitarFret.Wildcard - 1);

        public YargFiveFretGuitarEngine(InstrumentDifficulty<GuitarNote> chart, SyncTrack syncTrack,
            GuitarEngineParameters engineParameters, bool isBot)
            : base(chart, syncTrack, engineParameters, isBot)
        {
        }

        public override void Reset(bool keepCurrentButtons = false)
        {
            base.Reset(keepCurrentButtons);

            // Match the (possibly kept) button mask so the next mask rebuild does not
            // resurrect frets from a previous run of the engine.
            _botBaseMask = EffectiveButtonMask;
        }

        protected override void UpdateBot(double time)
        {
            if (!IsBot)
            {
                return;
            }

            if (NoteIndex < Notes.Count)
            {
                IsStarPowerInputActive = CanStarPowerActivate && !IsStarPowerInputActive;

                var note = Notes[NoteIndex];

                if (time >= note.Time)
                {
                    LastButtonMask = EffectiveButtonMask;
                    _botBaseMask = (byte) note.NoteMask;
                    EffectiveButtonMask = _botBaseMask;

                    YargLogger.LogFormatTrace("[Bot] Set button mask to: {0}", EffectiveButtonMask);

                    if (IsCodaActive)
                    {
                        HandleCodaFretChange(time);
                    }

                    HasTapped = EffectiveButtonMask != LastButtonMask;
                    IsFretPress = true;
                    HasStrummed = false;
                    StrumLeniencyTimer.Start(time);
                }
            }

            // Rebuild the bot's held frets on every update: the last pressed note, plus the
            // frets of extended sustains that are still active. Previously the mask was only
            // rewritten on a new note press, so the fret of a sustain that ended in between
            // was held down until the bot's next note. That stale fret matches neither a
            // still-held overlapping sustain nor a valid anchor (in six-fret, a fret of the
            // same fret number from the other row never is), which dropped the sustain the
            // moment the previous one ended - exactly where a real player would let go.
            byte mask = _botBaseMask;
            foreach (var sustain in ActiveSustains)
            {
                var sustainNote = sustain.Note;

                if (!sustainNote.IsExtendedSustain)
                {
                    continue;
                }

                if (sustainNote.IsDisjoint)
                {
                    mask |= (byte) sustainNote.DisjointMask;
                }
                else
                {
                    mask |= (byte) sustainNote.NoteMask;
                }
            }

            EffectiveButtonMask = mask;
        }

        protected override void MutateStateWithInput(GameInput gameInput)
        {
            var action = gameInput.GetAction<GuitarAction>();

            bool newNoteInput = false;

            // Star power
            if (action is GuitarAction.StarPower)
            {
                IsStarPowerInputActive = gameInput.Button;
            }
            else if (action is GuitarAction.Whammy)
            {
                StartWhammyTimer(gameInput.Time);
            }
            else if (action is GuitarAction.StrumDown or GuitarAction.StrumUp && gameInput.Button)
            {
                HasStrummed = true;
                newNoteInput = true;
            }
            else if (IsFretInput(gameInput))
            {
                LastButtonMask = EffectiveButtonMask;
                HasFretted = true;
                IsFretPress = gameInput.Button;

                ToggleFret(gameInput.Action, gameInput.Button);

                // No other frets are held, enable the "open fret"
                if ((EffectiveButtonMask & ~OPEN_MASK) == 0)
                {
                    EffectiveButtonMask |= OPEN_MASK;
                }
                else
                {
                    // Some frets are held, disable the "open fret"
                    EffectiveButtonMask &= unchecked((byte) ~OPEN_MASK);
                }

                newNoteInput = true;
            }

            if (newNoteInput && IsLaneActive)
            {
                var laneMask = GetLaneMask();
                if (MaskIsMultiFret(RequiredLaneNote))
                {
                    // Submit entire button mask to active chord lane
                    SubmitLaneNote(laneMask);
                }
                else
                {
                    // Submit right-most fret to active single lane
                    int singleFretMask = laneMask == OPEN_MASK ? OPEN_MASK : 1 << (GetMostSignificantBit(laneMask) - 1);
                    SubmitLaneNote(singleFretMask);
                }
            }

            YargLogger.LogFormatTrace("Mutated input state: Button Mask: {0}, HasFretted: {1}, HasStrummed: {2}",
                EffectiveButtonMask, HasFretted, HasStrummed);
        }

        protected override void UpdateHitLogic(double time)
        {
            UpdateTimers();

            bool strumEatenByHopo = false;

            // This is up here so overstrumming still works when there are no notes left
            if (HasStrummed)
            {
                // Hopo was hit recently, eat strum input
                if (HopoLeniencyTimer.IsActive)
                {
                    StrumLeniencyTimer.Disable(time, early: true);

                    // Disable hopo leniency as hopos can only eat one strum
                    HopoLeniencyTimer.Disable(time, early: true);

                    strumEatenByHopo = true;
                    ReRunHitLogic = true;
                }
                else
                {
                    // Strummed while strum leniency is active (double strum)
                    if (StrumLeniencyTimer.IsActive)
                    {
                        Overstrum();
                    }
                }

                if (!strumEatenByHopo)
                {
                    double offset = 0;

                    if (NoteIndex >= Notes.Count || !IsNoteInWindow(Notes[NoteIndex]))
                    {
                        offset = EngineParameters.StrumLeniencySmall;
                    }

                    StartTimer(ref StrumLeniencyTimer, CurrentTime, offset);

                    ReRunHitLogic = true;
                }
            }

            // Update bot (will return if not enabled)
            UpdateBot(time);

            if (IsCodaActive)
            {
                HandleCodaFretChange(time);
            }

            // Quit early if there are no notes left
            if (NoteIndex >= Notes.Count)
            {
                HasStrummed = false;
                HasFretted = false;
                IsFretPress = false;
                UpdateSustains();
                return;
            }

            var note = Notes[NoteIndex];

            var hitWindow = EngineParameters.HitWindow.CalculateHitWindow(GetAverageNoteDistance(note));
            var frontEnd = EngineParameters.HitWindow.GetFrontEnd(hitWindow);

            if (HasFretted)
            {
                HasTapped = true;

                // This is the time the front end will expire. Used for hit logic with infinite front end
                FrontEndExpireTime = CurrentTime + Math.Abs(frontEnd);

                // Check for fret ghosting
                // We want to run ghost logic regardless of the setting for the ghost counter
                bool ghosted = CheckForGhostInput(note);

                // This variable controls hit logic for ghosting
                WasNoteGhosted = EngineParameters.AntiGhosting && (ghosted || WasNoteGhosted);

                // Add ghost inputs to stats regardless of the setting for anti ghosting
                if (ghosted && !IsCodaActive)
                {
                    EngineStats.GhostInputs++;
                }
            }

            CheckForNoteHit();
            UpdateSustains();

            HasStrummed = false;
            HasFretted = false;
            IsFretPress = false;
        }

        protected override void CheckForNoteHit()
        {
            for (int i = NoteIndex; i < Notes.Count; i++)
            {
                bool isFirstNoteInWindow = i == NoteIndex;
                var note = Notes[i];

                if (note.WasFullyHitOrMissed())
                {
                    break;
                }

                if (!IsNoteInWindow(note, out bool missed))
                {
                    if (isFirstNoteInWindow && missed)
                    {
                        // Intercept missed note while lane phrase is active
                        if (AutohitNoteFromLane(note))
                        {
                            break;
                        }

                        MissNote(note);

                        YargLogger.LogFormatTrace("Missed note (Index: {0}, Mask: {1}) at {2}", i,
                            note.NoteMask, CurrentTime);
                    }

                    break;
                }

                // Cannot hit the note
                if (!CanNoteBeHit(note))
                {
                    YargLogger.LogFormatTrace("Cant hit note (Index: {0}, Mask {1}) at {2}. Buttons: {3}", i,
                        note.NoteMask, CurrentTime, EffectiveButtonMask);
                    // This does nothing special, it's just logging strum leniency
                    if (isFirstNoteInWindow && HasStrummed && StrumLeniencyTimer.IsActive)
                    {
                        YargLogger.LogFormatTrace("Starting strum leniency at {0}, will end at {1}", CurrentTime,
                            StrumLeniencyTimer.EndTime);
                    }

                    // Note skipping not allowed on the first note if hopo/tap
                    if ((note.IsHopo || note.IsTap) && NoteIndex == 0)
                    {
                        break;
                    }

                    // Continue to the next note (skipping the current one)
                    continue;
                }

                // Defines whether solo tapping is allowed
                // Only if SoloTaps engine parameter is set, solo is active, and no non-solo buttons are pressed
                // Also allow tap if the note is a solo start note, since IsSoloActive isn't set until after this point
                bool SoloTapAllowed = EngineParameters.SoloTaps && (IsSoloActive || note.IsSoloStart) && !StandardButtonHeld;

                // Handles hitting a hopo notes
                // If first note is a hopo then it can be hit without combo (for practice mode)
                bool hopoCondition = note.IsHopo && isFirstNoteInWindow &&
                    (EngineStats.Combo > 0 || NoteIndex == 0);

                // If a note is a tap then it can be hit only if it is the closest note, unless
                // the combo is 0 then it can be hit regardless of the distance (note skipping)
                bool tapCondition = (note.IsTap || SoloTapAllowed) && (isFirstNoteInWindow || EngineStats.Combo == 0);

                bool frontEndIsExpired = note.Time > FrontEndExpireTime;
                bool canUseInfFrontEnd =
                    EngineParameters.InfiniteFrontEnd || !frontEndIsExpired || NoteIndex == 0;

                // Attempt to hit with hopo/tap rules
                if (HasTapped && (hopoCondition || tapCondition) && canUseInfFrontEnd && !WasNoteGhosted)
                {
                    HitNote(note);
                    YargLogger.LogFormatTrace("Hit note (Index: {0}, Mask: {1}) at {2} with hopo rules",
                        i, note.NoteMask, CurrentTime);
                    break;
                }

                // If hopo/tap checks failed then the note can be hit if it was strummed
                if ((HasStrummed || StrumLeniencyTimer.IsActive) &&
                    (isFirstNoteInWindow || (NoteIndex > 0 && EngineStats.Combo == 0)))
                {
                    HitNote(note);
                    if (HasStrummed)
                    {
                        YargLogger.LogFormatTrace("Hit note (Index: {0}, Mask: {1}) at {2} with strum input",
                            i, note.NoteMask, CurrentTime);
                    }
                    else
                    {
                        YargLogger.LogFormatTrace("Hit note (Index: {0}, Mask: {1}) at {2} with strum leniency",
                            i, note.NoteMask, CurrentTime);
                    }

                    break;
                }
            }
        }

        protected override bool CanNoteBeHit(GuitarNote note)
        {
            ushort buttonsMasked = EffectiveButtonMask;
            if (ActiveSustains.Count > 0)
            {
                foreach (var sustain in ActiveSustains)
                {
                    var sustainNote = sustain.Note;

                    if (sustainNote.IsExtendedSustain)
                    {
                        // Remove the note mask if its an extended sustain
                        // Difference between NoteMask and DisjointMask is that DisjointMask is only a single fret
                        // while NoteMask is the entire chord

                        // TODO Notes cannot be hit if a sustain of the same fret is being held e.g H-ELL Solo 3C5

                        //byte sameFretsHeld = (byte) ((byte) (sustain.Note.NoteMask & note.NoteMask) & ButtonMask);

                        var maskToRemove = sustainNote.IsDisjoint ? sustainNote.DisjointMask : sustainNote.NoteMask;
                        buttonsMasked &= unchecked((byte) ~maskToRemove);
                        //buttonsMasked |= sameFretsHeld;
                    }
                }

                // If the resulting masked buttons are 0, we need to apply the Open Mask so open notes can be hit
                // Need to make a copy of the button mask to prevent modifying the original
                ushort buttonMaskCopy = EffectiveButtonMask;
                if (buttonsMasked == 0)
                {
                    buttonsMasked |= OPEN_MASK;
                    buttonMaskCopy |= OPEN_MASK;
                }

                // We dont want to use masked buttons for hit logic if the buttons are identical
                if (buttonsMasked != buttonMaskCopy && IsNoteHittable(note, buttonsMasked))
                {
                    return true;
                }
            }

            // If masked/extended sustain logic didn't work, try original ButtonMask
            return IsNoteHittable(note, EffectiveButtonMask);

            bool IsNoteHittable(GuitarNote note, ushort buttonsMasked)
            {
                // Wildcard notes are always hittable regardless of what frets are held
                if (note.Fret == (int) FiveFretGuitarFret.Wildcard)
                {
                    return true;
                }

                // Only used for sustain logic
                bool useDisjointSustainMask = note is { IsDisjoint: true, WasHit: true };

                // Use the DisjointMask for comparison if disjointed and was hit (for sustain logic)
                int noteMask = useDisjointSustainMask ? note.DisjointMask : note.NoteMask;

                // If disjointed and is sustain logic (was hit), can hit if disjoint mask matches
                if (useDisjointSustainMask && (note.DisjointMask & buttonsMasked) != 0)
                {
                    if ((note.DisjointMask & buttonsMasked) != 0)
                    {
                        return true;
                    }

                    if ((note.NoteMask & OPEN_MASK) != 0)
                    {
                        return true;
                    }
                }

                // Open chords
                // Contains open fret but the note mask is not strictly the open mask
                if ((noteMask & OPEN_MASK) != 0 && noteMask != OPEN_MASK)
                {
                    // Open chords are basically normal chords except no anchoring in any circumstances
                    // Prevents HOPO/Tap chords from being anchored

                    var buttonsMaskedWithOpen = buttonsMasked | OPEN_MASK;

                    if (buttonsMaskedWithOpen == noteMask)
                    {
                        return true;
                    }
                }

                // If holding exact note mask, can hit
                if (buttonsMasked == noteMask)
                {
                    return true;
                }

                // Anchoring

                // XORing the two masks will give the anchor (held frets) around the note.
                int anchorButtons = buttonsMasked ^ noteMask;

                // Chord logic
                if (note.IsChord)
                {
                    if (note.IsStrum)
                    {
                        // Buttons must match note mask exactly for strum chords
                        return buttonsMasked == noteMask;
                    }

                    // Anchoring hopo/tap chords

                    // Get the lowest fret of the chord.
                    int chordMask = GetChordLowestFretMask(note);

                    // Anchor part:
                    // Lowest fret of chord must be bigger or equal to anchor buttons
                    // (can't hold note higher than the highest fret of chord)

                    // Button mask subtract the anchor must equal chord mask (all frets of chord held)
                    return IsAnchoringValid(anchorButtons, chordMask) && buttonsMasked - anchorButtons == note.NoteMask;
                }

                // Anchoring single notes
                // Anchors are buttons held lower than the note mask

                // Remove the open mask from note otherwise this will always pass (as its higher than all notes)
                // This is only used for single notes, open chords are handled above
                return IsAnchoringValid(anchorButtons, noteMask & unchecked((byte) ~OPEN_MASK));
            }
        }

        protected override void HitNote(GuitarNote note)
        {
            if (note.WasHit || note.WasMissed)
            {
                base.HitNote(note);
                return;
            }

            // Defines whether solo tapping is allowed
            // Only if SoloTaps engine parameter is set, solo is active, and no non-solo buttons are pressed
            bool SoloTapAllowed = EngineParameters.SoloTaps && (IsSoloActive || note.IsSoloStart) && !StandardButtonHeld;

            if (note.IsHopo || note.IsTap || SoloTapAllowed)
            {
                HasTapped = false;
                StartTimer(ref HopoLeniencyTimer, CurrentTime);
            }
            else
            {
                // This line allows for hopos/taps to be hit using infinite front end after strumming
                HasTapped = true;

                // Does the same thing but ensures it still works when infinite front end is disabled
                EngineTimer.Reset(ref FrontEndExpireTime);
            }

            StrumLeniencyTimer.Disable(CurrentTime, early: true);

            // Do this to prevent star updates from double-counting these sustain points
            // Sustains will be unconditionally updated immediately after this anyway, which will replace this value
            EngineStats.PendingScore = 0;

            for (int i = 0; i < ActiveSustains.Count; i++)
            {
                ref var sustain = ref ActiveSustains[i];
                var sustainNote = sustain.Note;

                var sustainMask = sustainNote.IsDisjoint ? sustainNote.DisjointMask : sustainNote.NoteMask;
                if ((sustainMask & note.NoteMask) != 0)
                {
                    bool isBurst = IsSustainBursted(sustainNote);
                    bool isEndOfSustain = CurrentTick >= sustainNote.TickEnd;

                    if (!sustain.HasFinishedScoring)
                    {
                        if (isBurst || isEndOfSustain)
                        {
                            sustain.HasFinishedScoring = true;
                        }

                        CommitSustainPoints(ref sustain, isBurst || isEndOfSustain ? sustainNote.TickEnd : CurrentTick);
                    }

                    EndSustain(i, true, isEndOfSustain);
                    i--;
                }
            }

            base.HitNote(note);
        }

        protected override void MissNote(GuitarNote note)
        {
            HasTapped = false;
            base.MissNote(note);
        }

        protected void UpdateTimers()
        {
            if (HopoLeniencyTimer.IsActive && HopoLeniencyTimer.IsExpired(CurrentTime))
            {
                HopoLeniencyTimer.Disable(CurrentTime);

                ReRunHitLogic = true;
            }

            if (StrumLeniencyTimer.IsActive)
            {
                //YargTrace.LogInfo("Strum Leniency: Enabled");
                if (StrumLeniencyTimer.IsExpired(CurrentTime))
                {
                    //YargTrace.LogInfo("Strum Leniency: Expired. Overstrumming");
                    Overstrum();
                    StrumLeniencyTimer.Disable(CurrentTime);

                    ReRunHitLogic = true;
                }
            }
        }

        protected virtual bool CheckForGhostInput(GuitarNote note)
        {
            // First note cannot be ghosted, nor can a note be ghosted if a button is unpressed (pulloff)
            if (note.PreviousNote is null || !IsFretPress)
            {
                return false;
            }

            // Note can only be ghosted if it's in timing window
            if (!IsNoteInWindow(note))
            {
                return false;
            }

            var highestHeldFret = GetMostSignificantBit(EffectiveButtonMask);

            // Input is a hammer-on if the highest fret held is higher than the highest fret of the previous mask
            bool isHammerOn = highestHeldFret > GetMostSignificantBit(LastButtonMask);

            // Input is a hammer-on and the button pressed is neither part of the note mask (incorrect fret) nor forgiven by
            // a nearby trill lane
            if (isHammerOn && (EffectiveButtonMask & note.NoteMask) == 0 && !IsGhostInTrillLeniencyWindow(highestHeldFret - 1))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Checks if anchor buttons are valid for the given target fret value.
        /// Anchor frets must be strictly lower than the target fret.
        /// For 5-fret, fret number equals bit position, so direct comparison works.
        /// </summary>
        protected virtual bool IsAnchoringValid(int anchorButtons, int targetFretValue)
        {
            if (anchorButtons == 0)
            {
                return true;
            }

            // For 5-fret, bit position == fret number, MSB gives highest anchor fret.
            // Compare bit positions on both sides: targetFretValue is a mask, so compare
            // against its MSB index rather than the raw mask value.
            return GetMostSignificantBit(anchorButtons) < GetMostSignificantBit(targetFretValue);
        }

        private void HandleCodaFretChange(double time)
        {
            // We shouldn't be called if a coda isn't active, but let's check just in case
            if (!IsCodaActive)
            {
                return;
            }

            var coda = Codas[CurrentCodaIndex];

            // This creates a button mask for each fret, indexed by fret number
            byte[] fretMask = CreateCodaFretMask();
            byte changed = (byte) 0;
            byte pressed = (byte) 0;

            for (int i = 0; i < fretMask.Length; i++)
            {
                fretMask[i] = (byte) (1 << i);
            }

            // If there was a strum, hit held frets
            if (HasStrummed && !IsBot)
            {
                pressed = EffectiveButtonMask;
            }
            else if (IsBot || !StandardButtonHeld)
            {
                // If there was a fret press this update, we have to tell the CodaSection about it
                if (IsFretPress)
                {
                    // Figure out which button was pressed
                    changed = (byte) (EffectiveButtonMask ^ LastButtonMask);
                    pressed = (byte) (changed & EffectiveButtonMask);
                }
            }

            if (pressed == OPEN_MASK)
            {
                coda.HitLane(time, OPEN_BRE_INPUT);
            }
            else
            {
                // Hit the corresponding coda lanes
                for (int i = 0; i < fretMask.Length; i++)
                {
                    if ((fretMask[i] & pressed) > 0)
                    {
                        coda.HitLane(time, i);
                    }
                }
            }
        }

        protected override List<CodaSection> GetCodaSections()
        {
            var codaSections = new List<CodaSection>();

            foreach (var phrase in Chart.Phrases)
            {
                if (phrase.Type != PhraseType.BigRockEnding)
                {
                    continue;
                }

                codaSections.Add(new CodaSection(GetCodaFretCount(), phrase.Time, phrase.TimeEnd));
            }

            return codaSections;
        }

        protected virtual int GetChordLowestFretMask(GuitarNote note)
        {
            var chordMask = 0;
            for (var fret = GuitarAction.GreenFret; fret <= GuitarAction.OrangeFret; fret++)
            {
                chordMask = 1 << (int) fret;

                // If the current fret mask is part of the chord, break
                if ((chordMask & note.NoteMask) == chordMask)
                {
                    break;
                }
            }

            return chordMask;
        }

        protected virtual byte[] CreateCodaFretMask() => new byte[5];

        protected virtual int GetCodaFretCount() => 5;

        protected bool IsGhostInTrillLeniencyWindow(int inputNote)
        {
            if (IsLaneActive)
            {
                return false;
            }

            if (
                NoteIndex < Notes.Count && // There is a next note
                Notes[NoteIndex].IsLaneStart && // That note is a lane start
                Notes[NoteIndex].IsTrill && // That lane is a trill
                Notes[NoteIndex].Time - CurrentTime < EngineParameters.HitWindow.LaneProximityProtectionWindow && // That trill is starting soon
                LaneIncludesInputNote(inputNote, Notes[NoteIndex]) // That trill includes the fretted note
            )
            {
                return true;
            }

            return (
                NoteIndex > 0 && // There is a previous note
                Notes[NoteIndex - 1].IsLaneEnd && // That note was a lane end
                Notes[NoteIndex - 1].IsTrill && // That lane was a trill
                CurrentTime - Notes[NoteIndex - 1].Time < EngineParameters.HitWindow.LaneProximityProtectionWindow && // That trill ended recently
                LaneIncludesInputNote(inputNote, Notes[NoteIndex - 1]) // That trill included the fretted note
            );
        }

    }
}
