namespace YARG.Career
{
    /// <summary>
    /// The colours the crowd's fans are dressed in (sRGB, 0xRRGGBB), and the seeded picks from them.
    /// A fan's grayscale layers are blended with these the way the artist's Overlay layer does it.
    /// </summary>
    public static class CareerFanPalettes
    {
        public enum Palette
        {
            /// <summary>Drawn as painted (mouths, glasses).</summary>
            None,
            Skin,
            Hair,
            Shirt,
            Jacket,
            Pants,
            Metal,
        }

        // The artist's skin tone groups. A group is picked first so each is as common as the others.
        private static readonly uint[][] SkinGroups =
        {
            // Fair
            new uint[] { 0xFAD5C2, 0xFAD6BE, 0xFBD6BC, 0xFED4BC },
            // Olive
            new uint[] { 0xF1C3A1, 0xE8B393, 0xDFA387, 0xD59780, 0xCD8B75 },
            // Light brown
            new uint[] { 0xA76A54, 0xA7664A, 0xA65F41, 0x9E5A39, 0x9F5331 },
            // Brown
            new uint[] { 0x7E4220, 0x7A4324, 0x754328, 0x6F462A, 0x69432C },
            // Black brown
            new uint[] { 0x4B301F, 0x442A1B, 0x3C2619, 0x342015, 0x2D1912 },
        };

        // Alien skin tones, kept for special fans later; no random fan gets one.
        // private static readonly uint[] Alien = { 0x83B65A, 0x4091C6, 0xEE4E77, 0xD9CAEB };
        //
        // /// <summary>Out of 1000 fans, how many are aliens.</summary>
        // public const int ALIENS_PER_THOUSAND = 40;

        private static readonly uint[] NaturalHair =
        {
            0x1C1A1A, 0x3B2A20, 0x6A4A32, 0x7A3A22, 0xB5592B, 0xA88B5C, 0xD8B878, 0xE6DCC4, 0x9A9A9A,
        };

        private static readonly uint[] DyedHair = { 0xC0283A, 0x2F5FD0, 0x3FAE4A, 0xE05A9A, 0x7A3FC0 };

        /// <summary>Out of 1000 fans, how many have dyed hair.</summary>
        public const int DYED_PER_THOUSAND = 150;

        private static readonly uint[] Shirts =
        {
            0x1E1E22, 0x1E1E22, 0x3A3A40, 0xE8E8E8, 0xA82828, 0x22305A, 0x2C5AA8, 0x2E5A36, 0x5E1E2A,
            0xC89A2A, 0x4E2E6E, 0x8A8A90,
        };

        private static readonly uint[] Jackets = { 0x1A1A1C, 0x1A1A1C, 0x5A3A24, 0x3E5A84, 0x4E5434, 0x7A1E1E };

        private static readonly uint[] Pants = { 0x34507A, 0x24304A, 0x1C1C20, 0x55555A, 0x8A7A5A };

        private static readonly uint[] Metal = { 0xC0C0C8, 0xD4AF37, 0x5A5A60, 0x2A2A2A };

        /// <summary>
        /// The colour for one layer of a fan from one of its hashes, or null for
        /// <see cref="Palette.None"/>.
        /// </summary>
        public static uint? Pick(Palette palette, uint hash)
        {
            switch (palette)
            {
                case Palette.Skin:
                    // if (hash % 1000 < ALIENS_PER_THOUSAND)
                    // {
                    //     return From(Alien, hash / 1000);
                    // }

                    return From(SkinGroups[hash / 1000 % (uint) SkinGroups.Length], hash / 1000 / (uint) SkinGroups.Length);
                case Palette.Hair:
                    return From(hash % 1000 < DYED_PER_THOUSAND ? DyedHair : NaturalHair, hash / 1000);
                case Palette.Shirt:
                    return From(Shirts, hash);
                case Palette.Jacket:
                    return From(Jackets, hash);
                case Palette.Pants:
                    return From(Pants, hash);
                case Palette.Metal:
                    return From(Metal, hash);
                default:
                    return null;
            }
        }

        // /// <summary>Whether a skin colour is one of the alien ones.</summary>
        // public static bool IsAlien(uint color)
        // {
        //     return System.Array.IndexOf(Alien, color) >= 0;
        // }

        private static uint From(uint[] colors, uint hash)
        {
            return colors[hash % (uint) colors.Length];
        }

        /// <summary>
        /// A well-mixed hash of a fan's seed and a salt (the "lowbias32" finalizer), so every choice for a
        /// fan is unrelated to the others and to its neighbours'.
        /// </summary>
        public static uint Hash(int seed, int salt)
        {
            uint x = unchecked((uint) seed * 0x9E3779B9u + (uint) salt * 0x85EBCA6Bu);
            x ^= x >> 16;
            x *= 0x7FEB352D;
            x ^= x >> 15;
            x *= 0x846CA68B;
            x ^= x >> 16;
            return x;
        }
    }
}
