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
        public static List<SeatFrame> Measure(SeatArrangement arrangement, float stripWidth)
        {
            int seatCount = arrangement.SeatCount;
            var isSpare = new bool[seatCount];
            foreach (int spareSeat in arrangement.SpareSeats)
            {
                isSpare[spareSeat] = true;
            }

            int cardCount = seatCount - arrangement.SpareSeats.Length;
            Debug.Assert(cardCount > 0, "SeatLayout needs at least one non-spare seat to share the strip width.");
            float gaps = CARD_SPACING * (seatCount - 1);
            float spaceForCards = stripWidth - gaps - ADD_TAB_WIDTH * arrangement.SpareSeats.Length;
            float cardWidth = Mathf.Min(MAX_CARD_WIDTH, spaceForCards / cardCount);
            float usedWidth = cardWidth * cardCount + ADD_TAB_WIDTH * arrangement.SpareSeats.Length + gaps;

            var frames = new List<SeatFrame>(seatCount);
            float left = -usedWidth / 2f;

            for (int i = 0; i < seatCount; i++)
            {
                float width = isSpare[i] ? ADD_TAB_WIDTH : cardWidth;
                float centerX = left + width / 2f;
                frames.Add(new SeatFrame(centerX, width, height: 0f));
                left += width + CARD_SPACING;
            }

            return frames;
        }
    }

    /// <summary>
    /// Where one seat sits in the strip: its center X and its width. Heights are owned by the card
    /// presenters' fitting, so measured frames carry no height.
    /// </summary>
    internal readonly struct SeatFrame
    {
        public readonly float CenterX;
        public readonly float Width;
        public readonly float Height;

        public SeatFrame(float centerX, float width, float height)
        {
            CenterX = centerX;
            Width = width;
            Height = height;
        }

        public void PlaceOn(RectTransform root)
        {
            root.anchoredPosition = new Vector2(CenterX, root.anchoredPosition.y);
            root.sizeDelta = new Vector2(Width, root.sizeDelta.y);
        }
    }
}
