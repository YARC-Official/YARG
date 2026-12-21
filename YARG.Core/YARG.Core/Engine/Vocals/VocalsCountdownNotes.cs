using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Chart;
using YARG.Core.Logging;

namespace YARG.Core.Engine.Vocals
{
    // Vocals is a special case, because (especially for harmonies)
    // there is a bunch of stuff that can affect where we can insert a countdown.
    // All phrases are extended backwards to the end of the previous phrase for badly authored charts' harmonies
    // And we need to consider percussion phrases which are their own can of worms
    internal static class VocalsCountdownNotes
    {
        public static List<WaitCountdown> BuildFromParts(IEnumerable<VocalsPart> allParts,
            SyncTrack syncTrack, IReadOnlyList<CodaSection> codas)
        {
            return Build(allParts.SelectMany(part => part.NotePhrases)
                .Select(phrase => phrase.PhraseParentNote), syncTrack, codas);
        }

        public static List<WaitCountdown> Build(IEnumerable<VocalNote> phrases,
            SyncTrack syncTrack, IReadOnlyList<CodaSection> codas)
        {
            var phraseList = phrases.ToList();
            var notes = phraseList
                .SelectMany(phrase => phrase.ChildNotes
                    .Select(note => (Note: note, PhraseEndTime: phrase.TimeEnd, PhraseEndTick: phrase.TickEnd)))
                .OrderBy(entry => entry.Note.Tick)
                .ToList();

            var emptyPhrases = phraseList.Where(phrase => phrase.ChildNotes.Count == 0 && !phrase.IsPercussionPhrase)
                .OrderBy(phrase => phrase.Tick).ToList();
            int emptyPhraseIndex = 0;

            var countdowns = new List<WaitCountdown>();
            double codaTime = codas.Count > 0 ? codas[0].StartTime : double.MaxValue;

            double latestNoteEndTime = 0;
            uint latestNoteEndTick = 0;
            double anchorTime = 0;
            uint anchorTick = 0;
            bool hasAnchor = false;

            foreach (var entry in notes)
            {
                var note = entry.Note;
                while (emptyPhraseIndex < emptyPhrases.Count && emptyPhrases[emptyPhraseIndex].Tick <= note.Tick)
                {
                    var emptyPhrase = emptyPhrases[emptyPhraseIndex++];
                    if (hasAnchor && latestNoteEndTick > emptyPhrase.Tick)
                    {
                        anchorTime = Math.Max(anchorTime, emptyPhrase.TimeEnd);
                        anchorTick = Math.Max(anchorTick, emptyPhrase.TickEnd);
                    }
                }
                double startTime = hasAnchor ? Math.Max(latestNoteEndTime, anchorTime) : 0;
                uint startTick = hasAnchor ? Math.Max(latestNoteEndTick, anchorTick) : 0;

                if (note.Tick >= startTick &&
                    note.Time - startTime >= WaitCountdown.MIN_SECONDS &&
                    startTime < codaTime)
                {
                    WaitCountdown countdown;
                    if (note.Time > codaTime)
                    {
                        countdown = new WaitCountdown(startTime, codaTime - startTime,
                            startTick, syncTrack.TimeToTick(codaTime) - startTick);
                    }
                    else
                    {
                        countdown = new WaitCountdown(startTime, note.Time - startTime,
                            startTick, note.Tick - startTick);
                    }

                    countdowns.Add(countdown);
                    YargLogger.LogFormatTrace("Created a WaitCountdown at time {0} of {1} seconds in length", countdown.Time, countdown.TimeLength);
                }

                foreach (var child in note.AllNotes)
                {
                    latestNoteEndTime = Math.Max(latestNoteEndTime, child.TimeEnd);
                    latestNoteEndTick = Math.Max(latestNoteEndTick, child.TickEnd);
                }
                anchorTime = Math.Max(anchorTime, entry.PhraseEndTime);
                anchorTick = Math.Max(anchorTick, entry.PhraseEndTick);
                hasAnchor = true;
            }

            return countdowns;
        }
    }
}
