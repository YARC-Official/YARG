using System.Collections.Generic;
using UnityEngine;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Lays the strip's seats out side by side: spare seats get a narrow add tab and the rest share the remaining
    /// width as equal cards, centered in the strip.
    /// </summary>
    internal static class SeatLayout
    {
        private const float MAX_CARD_WIDTH = 460f;
        private const float ADD_TAB_WIDTH = 72f;
        private const float CARD_SPACING = 8f;

        /// <summary>Measures one frame per seat, in seat order, for a strip of the given width.</summary>
        public static List<SeatFrame> Measure(OvershellSession session, float stripWidth)
        {
            var seats = session.Seats;
            int spareCount = 0;
            for (int i = 0; i < seats.Count; i++)
            {
                bool isSpare = session.IsSpareSeat(i);
                if (isSpare)
                {
                    spareCount++;
                }
            }

            int cardCount = seats.Count - spareCount;
            float gaps = CARD_SPACING * (seats.Count - 1);
            float spaceForCards = stripWidth - gaps - ADD_TAB_WIDTH * spareCount;
            float cardWidth = Mathf.Min(MAX_CARD_WIDTH, spaceForCards / cardCount);
            float usedWidth = cardWidth * cardCount + ADD_TAB_WIDTH * spareCount + gaps;

            var frames = new List<SeatFrame>(seats.Count);
            float left = -usedWidth / 2f;
            for (int i = 0; i < seats.Count; i++)
            {
                bool isSpare = session.IsSpareSeat(i);
                float width = isSpare ? ADD_TAB_WIDTH : cardWidth;
                float centerX = left + width / 2f;
                frames.Add(new SeatFrame(centerX, width));
                left += width + CARD_SPACING;
            }

            return frames;
        }
    }

    /// <summary>Where one seat sits in the strip: its center X and its width.</summary>
    internal readonly struct SeatFrame
    {
        public readonly float X;
        public readonly float Width;

        public SeatFrame(float x, float width)
        {
            X = x;
            Width = width;
        }
    }
}
