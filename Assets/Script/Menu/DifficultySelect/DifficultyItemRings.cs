using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Song;
using YARG.Helpers.Extensions;
using YARG.Menu.MusicLibrary;

namespace YARG.Menu.DifficultySelect
{
    /// <summary>
    /// Hosts the instrument tier-wheel row on a difficulty item.
    /// </summary>
    [RequireComponent(typeof(DifficultyItem))]
    public class DifficultyItemRings : MonoBehaviour
    {
        public const float INSTRUMENT_RING_SIZE = 40f;

        // Backdrop circle marking the selected instrument's ring — translucent
        // black (a blue tint blended into the row's blue selection highlight).
        private static readonly Color SELECTED_INSTRUMENT_COLOR = new Color(0f, 0f, 0f, 0.5f);

        // Non-selected ring arcs and instrument icons dim while the instrument
        // field is focused (blue row highlight, backdrop visible) and further
        // when another field has focus (black row, where the backdrop is
        // invisible). The intensity number is deliberately left undimmed.
        private const float RING_DIM_FOCUSED = 0.6f;
        private const float RING_DIM_UNFOCUSED = 0.2f;
        private const float ICON_DIM_FOCUSED = 0.45f;
        private const float ICON_DIM_UNFOCUSED = 0.3f;

        private const float RING_ROW_PADDING = 8f;
        private const float ROW_VERTICAL_SPACING = 6f;
        private const int MAX_RINGS_PER_ROW = 6;
        private const float RING_NATIVE_SIZE = 65f;
        private const float RING_SPACING = 10f;
        private const float SELECTION_RIM_SIZE = 8f;

        /// <summary>
        /// Clones the given ring into a centered horizontal group (wrapping into balanced rows when needed)
        /// below the text, and returns the created rings.
        /// </summary>
        private DifficultyRing[] AttachRingRow(DifficultyRing template, int count)
        {
            float rowHeight = RingRowHeight(INSTRUMENT_RING_SIZE, count);

            // A direct child of the item root joins the VerticalLayoutGroup as
            // a real row; the LayoutElement height makes the item grow to fit.
            var row = new GameObject("RingRow", typeof(RectTransform), typeof(LayoutElement));
            row.layer = gameObject.layer;

            var rowRect = (RectTransform) row.transform;
            rowRect.SetParent(transform, false);
            rowRect.sizeDelta = new Vector2(
                ((RectTransform) transform).sizeDelta.x, rowHeight);

            var layout = row.GetComponent<LayoutElement>();
            layout.minHeight = layout.preferredHeight = rowHeight;

            int rows = RowCount(count);
            int perRow = (count + rows - 1) / rows;

            var rings = new DifficultyRing[count];
            for (int i = 0; i < count; i++)
            {
                var ring = Instantiate(template, rowRect);
                var rt = (RectTransform) ring.transform;

                int rowIndex = i / perRow;
                int colIndex = i % perRow;
                int colsInThisRow = rowIndex == rows - 1 ? count - rowIndex * perRow : perRow;

                float x = (colIndex - (colsInThisRow - 1) * 0.5f) * (INSTRUMENT_RING_SIZE + RING_SPACING);
                float y = ((rows - 1) * 0.5f - rowIndex) * (INSTRUMENT_RING_SIZE + ROW_VERTICAL_SPACING);

                // Normalize to the ring prefab's native 65x65 rect and scale
                // uniformly, centered in the row.
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(RING_NATIVE_SIZE, RING_NATIVE_SIZE);
                rt.localScale = Vector3.one * (INSTRUMENT_RING_SIZE / RING_NATIVE_SIZE);
                rt.anchoredPosition = new Vector2(x, y);

                ring.gameObject.SetActive(true);
                rings[i] = ring;
            }

            return rings;
        }

        /// <summary>
        /// Number of visual rows used to display <paramref name="count"/> rings.
        /// </summary>
        private static int RowCount(int count)
        {
            if (count <= MAX_RINGS_PER_ROW)
            {
                return 1;
            }

            return (count + MAX_RINGS_PER_ROW - 1) / MAX_RINGS_PER_ROW;
        }

        /// <summary>
        /// Height of the ring row added by <see cref="AttachRingRow"/> for <paramref name="count"/> rings of the given size.
        /// </summary>
        public static float RingRowHeight(float size, int count = 1)
        {
            int rows = RowCount(count);
            return rows * size + (rows - 1) * ROW_VERTICAL_SPACING + RING_ROW_PADDING;
        }

        /// <summary>
        /// Adds a ring per instrument showing its charted tier, marks the current instrument, and dims the other
        /// rings while the row is not focused.
        /// </summary>
        public void ShowInstrumentTiers(DifficultyRing template, IReadOnlyList<Instrument> instruments,
            Instrument currentInstrument, SongEntry song)
        {
            var item = GetComponent<DifficultyItem>();
            var rings = AttachRingRow(template, instruments.Count);
            DifficultyRing selectedRing = null;

            for (int ringIndex = 0; ringIndex < instruments.Count; ringIndex++)
            {
                var instrument = instruments[ringIndex];
                var ring = rings[ringIndex];
                string iconName = GetInstrumentRingAsset(instrument, song.VocalsCount);
                var tierValues = InstrumentLabels.GetTierValues(song, instrument);
                ring.SetInfo(iconName, instrument, tierValues);

                if (instrument == currentInstrument)
                {
                    // Extra size is in the ring's native units; scale it
                    // so the circle extends four *screen* pixels per
                    // side, giving the ring a prominent rim.
                    float rimSize = SELECTION_RIM_SIZE * RING_NATIVE_SIZE / INSTRUMENT_RING_SIZE;
                    ring.ShowSelectionBackdrop(SELECTED_INSTRUMENT_COLOR, extraSize: rimSize);
                    selectedRing = ring;
                }
            }

            item.Button.SelectionStateChanged += (_, selected, _) =>
                ApplyInstrumentFieldFocus(rings, selectedRing, selected);
            ApplyInstrumentFieldFocus(rings, selectedRing, item.Button.Selected);
        }

        private static void ApplyInstrumentFieldFocus(DifficultyRing[] rings, DifficultyRing selectedRing,
            bool focused)
        {
            selectedRing?.SetBackdropVisible(focused);

            float ringOpacity = focused ? RING_DIM_FOCUSED : RING_DIM_UNFOCUSED;
            float iconAlpha = focused ? ICON_DIM_FOCUSED : ICON_DIM_UNFOCUSED;
            var iconColor = Color.white.WithAlpha(iconAlpha);
            foreach (var ring in rings)
            {
                if (ring == selectedRing)
                {
                    continue;
                }

                ring.SetRingOpacity(ringOpacity);
                ring.SetIconColor(iconColor);
            }
        }

        // Resolve the bare Addressable icon name for the ring. Handles the 22-fret
        // pro-instrument gap (ToResourceName returns null for ProGuitar_22Fret /
        // ProBass_22Fret) and selects the part-count mic icon for harmony and
        // party vocals based on the song's vocal part count.
        private static string GetInstrumentRingAsset(Instrument instrument, int vocalPartCount)
            => instrument switch
        {
            Instrument.ProGuitar_22Fret => "realGuitar",
            Instrument.ProBass_22Fret   => "realBass",
            Instrument.Harmony or Instrument.PartyVocals => vocalPartCount switch
            {
                >= 3 => "harmVocals",
                2    => "twoVocals",
                _    => "vocals",
            },
            _ => instrument.ToResourceName(),
        };
    }
}
