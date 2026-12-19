using System;
using System.Collections.Generic;

namespace YARG.Core.Engine.Vocals.Engines
{
    /// <summary>
    /// Tracks the best direct credit per tick across overlapping microphone samples for one part.
    /// </summary>
    internal sealed class SharedVocalDirectCredit
    {
        private readonly List<(uint Start, uint End, double Quality)> _coverage = new(4);
        private readonly List<(uint Start, uint End, double Quality)> _replacement = new(4);

        public double Credit(uint start, uint end, double ticks, bool talkie, uint earliestCreditTick)
        {
            if (end <= start || ticks <= 0)
            {
                return 0;
            }

            // Older spans have already contributed their score and can no longer overlap
            // any future input's leniency window.
            uint discardThrough = Math.Min(earliestCreditTick, start);
            int expired = 0;
            while (expired < _coverage.Count && _coverage[expired].End <= discardThrough)
            {
                expired++;
            }
            _coverage.RemoveRange(0, expired);

            double quality = ticks / (end - start);
            if (talkie)
            {
                quality = Math.Min(1, quality);
            }

            // Sample ends arrive in order. Only the suffix overlapping this new span
            // can change, and only uncovered or improved quality earns more credit.
            int firstOverlap = _coverage.Count;
            while (firstOverlap > 0 && _coverage[firstOverlap - 1].End > start)
            {
                firstOverlap--;
            }

            _replacement.Clear();
            double credit = 0;
            uint cursor = start;
            for (int i = firstOverlap; i < _coverage.Count; i++)
            {
                var previous = _coverage[i];
                uint overlapStart = Math.Max(start, previous.Start);
                if (previous.Start < overlapStart)
                {
                    Append(_replacement, previous.Start, overlapStart, previous.Quality);
                }
                if (cursor < overlapStart)
                {
                    Append(_replacement, cursor, overlapStart, quality);
                    credit += (overlapStart - cursor) * quality;
                }
                double best = Math.Max(previous.Quality, quality);
                Append(_replacement, overlapStart, previous.End, best);
                credit += (previous.End - overlapStart) * (best - previous.Quality);
                cursor = previous.End;
            }
            if (cursor < end)
            {
                Append(_replacement, cursor, end, quality);
                credit += (end - cursor) * quality;
            }

            _coverage.RemoveRange(firstOverlap, _coverage.Count - firstOverlap);
            foreach (var (spanStart, spanEnd, spanQuality) in _replacement)
            {
                Append(_coverage, spanStart, spanEnd, spanQuality);
            }
            return credit;
        }

        public void Clear() => _coverage.Clear();

        private static void Append(List<(uint Start, uint End, double Quality)> spans, uint start, uint end,
            double quality)
        {
            if (spans.Count > 0 && spans[^1].End == start && spans[^1].Quality == quality)
            {
                spans[^1] = (spans[^1].Start, end, quality);
            }
            else
            {
                spans.Add((start, end, quality));
            }
        }
    }
}