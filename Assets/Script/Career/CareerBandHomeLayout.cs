using System;
using System.Collections.Generic;

namespace YARG.Career
{
    /// <summary>
    /// Layout math for the band home screen's star row and fan crowd. Pure and deterministic (the jitter
    /// comes from a hash of the icon's index), so the screen looks the same every time it is opened.
    /// </summary>
    public static class CareerBandHomeLayout
    {
        public const int MAX_INITIALS = 3;

        /// <summary>The first letter or digit of each word, upper case ("The Bots" → "TB").</summary>
        public static string BandInitials(string name)
        {
            var initials = new System.Text.StringBuilder();
            foreach (var word in Words(name))
            {
                foreach (var c in word)
                {
                    if (char.IsLetterOrDigit(c))
                    {
                        initials.Append(char.ToUpperInvariant(c));
                        break;
                    }
                }

                if (initials.Length == MAX_INITIALS)
                {
                    break;
                }
            }

            return initials.ToString();
        }

        public const int MAX_LOGO_LINE_CHARS = 9;

        // In font sizes, roughly.
        private const float LOGO_CHAR_WIDTH = 0.6f;
        private const float LOGO_LINE_HEIGHT = 1.1f;

        /// <summary>
        /// The band's name in upper case on one or two lines ("The Bots" → "THE\nBOTS"), or its initials
        /// when a line would be longer than <see cref="MAX_LOGO_LINE_CHARS"/>.
        /// </summary>
        public static string BandLogoText(string name)
        {
            var words = Words(name);
            string best = null;
            var bestSize = 0f;

            // One line, or two split after any word.
            for (var split = words.Count; split >= 1; split--)
            {
                var first = string.Join(" ", words.GetRange(0, split));
                var second = string.Join(" ", words.GetRange(split, words.Count - split));
                var lines = second.Length == 0 ? 1 : 2;
                var longest = Math.Max(first.Length, second.Length);
                if (longest == 0 || longest > MAX_LOGO_LINE_CHARS)
                {
                    continue;
                }

                // The largest font the text fits a square with; one line wins a tie.
                var size = Math.Min(1f / (longest * LOGO_CHAR_WIDTH), 1f / (lines * LOGO_LINE_HEIGHT));
                if (size > bestSize + 1e-6f)
                {
                    best = lines == 1 ? first : first + "\n" + second;
                    bestSize = size;
                }
            }

            return best?.ToUpperInvariant() ?? BandInitials(name);
        }

        private static List<string> Words(string name)
        {
            return new List<string>((name ?? string.Empty).Split((char[]) null,
                StringSplitOptions.RemoveEmptyEntries));
        }

        public const int STARS_PER_GOLD = 100;

        /// <summary>
        /// One icon to draw. The origin and units of X and Y depend on the method that returns it.
        /// </summary>
        public struct Placed
        {
            public float X, Y;
            /// <summary>The icon's height.</summary>
            public float Size;
            /// <summary>Tilt in degrees.</summary>
            public float Rotation;
            /// <summary>Crowd only: which fan picture.</summary>
            public int Variant;
            /// <summary>Crowd only: 0 = front row to 1 = back row.</summary>
            public float Depth;
            /// <summary>
            /// Crowd only: the icon's place in the order the crowd fills up (the front row from its center
            /// outwards, then the rows behind it).
            /// </summary>
            public int Fill;
            public bool Gold;
        }

        // Overlaps are a share of a star's size.
        private const float STAR_BASE_OVERLAP = 0.10f;

        private const float STAR_MAX_OVERLAP = 0.65f;

        private const float GOLD_SCALE = 1.25f;

        // Both zero: a wobbling line was tried and read as untidy.
        private const float STAR_WOBBLE = 0f;
        private const float STAR_TILT = 0f;

        // Past this the crowd reads as a texture and only costs draw calls.
        public const int MAX_CROWD = 240;

        // Spacing and jitter are a share of the icon's width (columns, X) or height (rows, Y).
        private const float COLUMN_SPACING = 0.55f;

        private const float ROW_SPACING = 0.30f;

        private const float BACK_ROW_SCALE = 0.80f;

        private const float CROWD_X_JITTER = 0.12f;

        private const float CROWD_Y_JITTER = 0.04f;

        // Degrees, either way.
        private const float CROWD_TILT = 4f;

        // The least spacing (a share of the normal spacing) tried before the icons shrink below the minimum
        // size.
        private const float MIN_TIGHTNESS = 0.02f;

        private const float DEFAULT_ASPECT = 2f / 3f;

        // Salts so each jittered property uses its own hash stream.
        private const uint SALT_X = 0x68E31DA4;
        private const uint SALT_Y = 0xB5297A4D;
        private const uint SALT_ROTATION = 0x1B56C4E9;
        private const uint SALT_VARIANT = 0x9E3779B9;
        private const uint SALT_VARIANT_BUMP = 0x7FEB352D;

        public static (int gold, int regular) SplitStars(int totalStars)
        {
            if (totalStars <= 0)
            {
                return (0, 0);
            }

            return (totalStars / STARS_PER_GOLD, totalStars % STARS_PER_GOLD);
        }

        /// <summary>
        /// The star icons in draw order, gold first. X is the icon's center measured from the center of the
        /// row; Y is 0. A crowded row overlaps more before its stars shrink, and always fits the width.
        /// </summary>
        public static List<Placed> Stars(int totalStars, float width, float maxSize, float minSize)
        {
            var result = new List<Placed>();
            var (gold, regular) = SplitStars(totalStars);
            int count = gold + regular;
            if (count == 0 || !(width > 0f) || !(maxSize > 0f))
            {
                return result;
            }

            minSize = minSize > 0f ? Math.Min(minSize, maxSize) : 0f;

            var row = new StarRow(gold, count);
            float size = maxSize;
            float overlap = STAR_BASE_OVERLAP;
            if (size * row.Extent(overlap) > width)
            {
                // 1. More overlap at full size.
                overlap = row.OverlapToFit(width / size);
                if (overlap > STAR_MAX_OVERLAP)
                {
                    // 2. Shrink at the most overlap.
                    overlap = STAR_MAX_OVERLAP;
                    size = width / row.Extent(overlap);
                    if (size < minSize)
                    {
                        // 3. Overlap past the limit at the minimum size, and as a last resort, shrink
                        // below the minimum with the stars fully stacked.
                        size = minSize;
                        overlap = row.OverlapToFit(width / size);
                        if (overlap > 1f)
                        {
                            overlap = 1f;
                            size = width / row.Extent(overlap);
                        }
                    }
                }
            }

            float span = size * row.Extent(overlap);
            float x = -span / 2f + size * StarScale(0, gold) / 2f;
            for (int i = 0; i < count; i++)
            {
                float iconSize = size * StarScale(i, gold);
                result.Add(new Placed
                {
                    X = x,
                    Y = Signed(i, SALT_Y) * STAR_WOBBLE * iconSize,
                    Size = iconSize,
                    Rotation = Signed(i, SALT_ROTATION) * STAR_TILT,
                    Variant = 0,
                    Depth = 0f,
                    Gold = i < gold,
                });

                if (i < count - 1)
                {
                    x += (1f - overlap) * size * (StarScale(i, gold) + StarScale(i + 1, gold)) / 2f;
                }
            }

            return result;
        }

        private static float StarScale(int index, int gold)
        {
            return index < gold ? GOLD_SCALE : 1f;
        }

        /// <summary>
        /// Width of a star row, in regular star sizes, for an overlap. Gold stars come first and are
        /// bigger, so at a high overlap the last gold star can be the right edge.
        /// </summary>
        private readonly struct StarRow
        {
            /// <summary>Sum of neighbour average widths across the whole row.</summary>
            private readonly float _pairs;
            /// <summary>Half of the first plus half of the last star.</summary>
            private readonly float _ends;
            /// <summary>Sum of neighbour average widths across the gold stars only.</summary>
            private readonly float _goldPairs;
            private readonly bool _hasGold;

            public StarRow(int gold, int count)
            {
                _pairs = 0f;
                for (int i = 0; i < count - 1; i++)
                {
                    _pairs += (StarScale(i, gold) + StarScale(i + 1, gold)) / 2f;
                }

                _ends = (StarScale(0, gold) + StarScale(count - 1, gold)) / 2f;
                _goldPairs = Math.Max(0, gold - 1) * GOLD_SCALE;
                _hasGold = gold > 0;
            }

            public float Extent(float overlap)
            {
                float extent = (1f - overlap) * _pairs + _ends;
                if (_hasGold)
                {
                    extent = Math.Max(extent, (1f - overlap) * _goldPairs + GOLD_SCALE);
                }

                return extent;
            }

            /// <summary>Above 1 when even fully stacked stars do not fit.</summary>
            public float OverlapToFit(float widthInSizes)
            {
                float spacing = Spacing(widthInSizes, _pairs, _ends);
                if (_hasGold)
                {
                    spacing = Math.Min(spacing, Spacing(widthInSizes, _goldPairs, GOLD_SCALE));
                }

                return 1f - spacing;
            }

            /// <summary>Largest (1 - overlap) with pairs * spacing + ends within the width.</summary>
            private static float Spacing(float widthInSizes, float pairs, float ends)
            {
                if (pairs > 0f)
                {
                    return (widthInSizes - ends) / pairs;
                }

                // A single star: no overlap helps, it fits or it does not.
                return widthInSizes >= ends ? float.PositiveInfinity : -1f;
            }
        }

        /// <summary>
        /// How many person icons to draw: a power curve up to <see cref="MAX_CROWD"/> at
        /// <see cref="CROWD_FULL_FANS"/>, so every rank still adds people.
        /// </summary>
        public static int CrowdSize(int fans)
        {
            if (fans <= 0)
            {
                return 0;
            }

            var share = Math.Pow(Math.Min(fans, CROWD_FULL_FANS) / (double) CROWD_FULL_FANS, CROWD_CURVE);
            return Math.Max(1, (int) Math.Round(MAX_CROWD * share));
        }

        /// <summary>
        /// The number a count-up shows at <paramref name="progress"/> (0 to 1), exact at both ends.
        /// </summary>
        public static int Counted(int from, int to, float progress)
        {
            if (progress >= 1f)
            {
                return to;
            }

            return progress <= 0f ? from : from + (int) Math.Round(((double) to - from) * progress);
        }

        public const int CROWD_FULL_FANS = 1_000_000_000;

        // The power of the crowd curve: lower draws more of the crowd early.
        private const double CROWD_CURVE = 0.23;

        /// <summary>
        /// The crowd's icons in draw order (back row first). X is the icon's horizontal center and Y its
        /// bottom edge, from the bottom-left of the area. The front row fills first, from the center
        /// outwards; icons shrink to <paramref name="minSize"/> before the spacing tightens.
        /// </summary>
        public static List<Placed> Crowd(int fans, float width, float height, int variants, float maxSize,
            float minSize, float aspect)
        {
            var result = new List<Placed>();
            int count = CrowdSize(fans);
            if (count == 0 || !(width > 0f) || !(height > 0f))
            {
                return result;
            }

            variants = Math.Max(1, variants);
            aspect = aspect > 0f && !float.IsInfinity(aspect) ? aspect : DEFAULT_ASPECT;
            if (!(maxSize > 0f))
            {
                maxSize = height;
            }

            // Without a usable minimum, a quarter of the maximum keeps people recognisable.
            minSize = minSize > 0f ? Math.Min(minSize, maxSize) : maxSize / 4f;

            // The largest size that can fit at all: one icon (with jitter) within the height and width.
            float largest = Math.Min(maxSize, Math.Min(height / (1f + CROWD_Y_JITTER),
                width / (aspect * (1f + 2f * CROWD_X_JITTER))));
            float smallest = Math.Min(minSize, largest);

            var rows = new List<Row>();
            float size = largest;
            float tightness = 1f;
            if (!PlanRows(count, width, height, size, aspect, tightness, rows))
            {
                if (PlanRows(count, width, height, smallest, aspect, tightness, rows))
                {
                    // Binary search the largest size that fits; lo always fits, hi never does.
                    float lo = smallest;
                    float hi = largest;
                    for (int i = 0; i < 24; i++)
                    {
                        float mid = (lo + hi) / 2f;
                        if (PlanRows(count, width, height, mid, aspect, tightness, rows))
                        {
                            lo = mid;
                        }
                        else
                        {
                            hi = mid;
                        }
                    }

                    size = lo;
                }
                else
                {
                    // Too many even at the minimum size: tighten the spacing, then shrink further.
                    size = smallest;
                    bool fits = false;
                    while (!fits && tightness > MIN_TIGHTNESS)
                    {
                        tightness = Math.Max(MIN_TIGHTNESS, tightness * 0.85f);
                        fits = PlanRows(count, width, height, size, aspect, tightness, rows);
                    }

                    for (int i = 0; !fits && i < 60 && size > 0f; i++)
                    {
                        size *= 0.85f;
                        fits = PlanRows(count, width, height, size, aspect, tightness, rows);
                    }

                    if (!fits)
                    {
                        return Fallback(count, width, variants, smallest, aspect);
                    }
                }
            }

            // PlanRows leaves the last plan it tried in rows, so plan the chosen one again.
            PlanRows(count, width, height, size, aspect, tightness, rows);

            // Fill index (front row center first, outwards, then the next row) drives the jitter, so an
            // icon keeps its look as fans join while the rows keep their shape.
            var offsets = new List<(float offset, int id)>();
            var placedRows = new List<Placed>[rows.Count];
            int firstId = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                var row = rows[r];
                offsets.Clear();
                for (int k = 0; k < row.Count; k++)
                {
                    offsets.Add((FillOffset(k, row.Staggered), firstId + k));
                }

                offsets.Sort((a, b) => a.offset.CompareTo(b.offset));

                float iconWidth = row.Size * aspect;
                var placed = new List<Placed>(row.Count);
                int previousVariant = -1;
                foreach (var (offset, id) in offsets)
                {
                    float x = width / 2f + offset * row.Spacing + Signed(id, SALT_X) * CROWD_X_JITTER * iconWidth;
                    x = Math.Clamp(x, iconWidth / 2f, Math.Max(iconWidth / 2f, width - iconWidth / 2f));

                    float yJitter = Signed(id, SALT_Y);
                    if (r == 0)
                    {
                        // The front row stands on the bottom edge: it may only lift.
                        yJitter = Math.Abs(yJitter);
                    }

                    float y = Math.Max(0f, row.Y + yJitter * CROWD_Y_JITTER * row.Size);

                    // Hashing alone repeats a neighbour's picture one time in `variants`; a repeat reads
                    // as a pattern, so bump it to another picture.
                    int variant = (int) (Hash(id, SALT_VARIANT) % (uint) variants);
                    if (variant == previousVariant && variants > 1)
                    {
                        variant = (int) ((variant + 1 + Hash(id, SALT_VARIANT_BUMP) % (uint) (variants - 1))
                            % (uint) variants);
                    }

                    previousVariant = variant;

                    placed.Add(new Placed
                    {
                        X = x,
                        Y = y,
                        Size = row.Size,
                        Rotation = Signed(id, SALT_ROTATION) * CROWD_TILT,
                        Variant = variant,
                        Depth = row.Depth,
                        Fill = id,
                        Gold = false,
                    });
                }

                placedRows[r] = placed;
                firstId += row.Count;
            }

            for (int r = placedRows.Length - 1; r >= 0; r--)
            {
                result.AddRange(placedRows[r]);
            }

            return result;
        }

        private struct Row
        {
            public int Count;
            public float Size;
            public float Y;
            public float Spacing;
            /// <summary>Columns sit half a column off the center line.</summary>
            public bool Staggered;
            public float Depth;
        }

        /// <summary>
        /// Plans the icons into as few rows as fit the width, front to back. Returns whether the rows fit
        /// the height.
        /// </summary>
        private static bool PlanRows(int count, float width, float height, float size, float aspect,
            float tightness, List<Row> rows)
        {
            rows.Clear();
            if (!(size > 0f))
            {
                return false;
            }

            // The row count decides the perspective, which decides how many fit per row, so try each.
            for (int rowCount = 1; rowCount <= count; rowCount++)
            {
                int capacity = 0;
                for (int r = 0; r < rowCount && capacity < count; r++)
                {
                    capacity += RowCapacity(r, rowCount, count, width, size, aspect, tightness, out _, out _);
                }

                if (capacity < count)
                {
                    continue;
                }

                float y = 0f;
                int remaining = count;
                for (int r = 0; r < rowCount && remaining > 0; r++)
                {
                    float depth = Depth(r, rowCount);
                    float rowSize = RowSize(size, depth);
                    int rowCapacity = RowCapacity(r, rowCount, count, width, size, aspect, tightness,
                        out bool staggered, out float spacing);
                    if (y + rowSize * (1f + CROWD_Y_JITTER) > height)
                    {
                        return false;
                    }

                    int rowIcons = Math.Min(rowCapacity, remaining);
                    rows.Add(new Row
                    {
                        Count = rowIcons,
                        Size = rowSize,
                        Y = y,
                        Spacing = spacing,
                        Staggered = staggered,
                        Depth = depth,
                    });

                    remaining -= rowIcons;
                    y += ROW_SPACING * tightness * rowSize;
                }

                return true;
            }

            return false;
        }

        /// <summary>
        /// How many icons fit across a row, jitter included. Odd rows are staggered half a column, unless
        /// only a centered icon fits.
        /// </summary>
        private static int RowCapacity(int row, int rowCount, int count, float width, float size, float aspect,
            float tightness, out bool staggered, out float spacing)
        {
            float iconWidth = RowSize(size, Depth(row, rowCount)) * aspect;
            spacing = COLUMN_SPACING * tightness * iconWidth;
            staggered = false;

            // Farthest a column center may sit from the middle.
            float reach = width / 2f - iconWidth * (0.5f + CROWD_X_JITTER);
            if (reach < 0f || !(spacing > 0f))
            {
                return 0;
            }

            if (row % 2 == 1 && reach >= spacing / 2f)
            {
                staggered = true;
                return (int) Math.Min(count, 2.0 * (Math.Floor(reach / spacing - 0.5) + 1.0));
            }

            return (int) Math.Min(count, 1.0 + 2.0 * Math.Floor(reach / spacing));
        }

        private static float Depth(int row, int rowCount)
        {
            return rowCount > 1 ? (float) row / (rowCount - 1) : 0f;
        }

        private static float RowSize(float size, float depth)
        {
            return size * (1f + (BACK_ROW_SCALE - 1f) * depth);
        }

        /// <summary>
        /// Column of the <paramref name="k"/>th icon to join a row, in columns from the middle: 0, +1, -1,
        /// +2, ... or, staggered, -0.5, +0.5, -1.5, ...
        /// </summary>
        private static float FillOffset(int k, bool staggered)
        {
            if (staggered)
            {
                return (k / 2 + 0.5f) * (k % 2 == 0 ? -1f : 1f);
            }

            return k == 0 ? 0f : (k + 1) / 2 * (k % 2 == 1 ? 1f : -1f);
        }

        /// <summary>
        /// Last resort for degenerate areas: one row spread evenly across the width, without jitter.
        /// </summary>
        private static List<Placed> Fallback(int count, float width, int variants, float size, float aspect)
        {
            var result = new List<Placed>(count);
            size = Math.Min(size, width / aspect);
            float iconWidth = size * aspect;
            float reach = Math.Max(0f, width / 2f - iconWidth / 2f);
            for (int i = 0; i < count; i++)
            {
                float t = count > 1 ? (float) i / (count - 1) : 0.5f;
                result.Add(new Placed
                {
                    X = width / 2f - reach + 2f * reach * t,
                    Y = 0f,
                    Size = size,
                    Variant = (int) (Hash(i, SALT_VARIANT) % (uint) variants),
                    Fill = i,
                });
            }

            return result;
        }

        /// <summary>The "lowbias32" integer hash.</summary>
        private static uint Hash(int index, uint salt)
        {
            unchecked
            {
                uint x = (uint) index * 0x9E3779B1u + salt;
                x ^= x >> 16;
                x *= 0x7FEB352Du;
                x ^= x >> 15;
                x *= 0x846CA68Bu;
                x ^= x >> 16;
                return x;
            }
        }

        /// <summary>A deterministic value in [-1, 1] for <paramref name="index"/>.</summary>
        private static float Signed(int index, uint salt)
        {
            return (Hash(index, salt) & 0xFFFFFF) / (float) 0xFFFFFF * 2f - 1f;
        }
    }
}
