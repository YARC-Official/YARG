using System.Collections.Generic;
using NUnit.Framework;

namespace YARG.Career.Tests
{
    public class CareerFanPalettesTests
    {
        private const int FANS = 20000;

        [Test]
        public void Pick_IsTheSameForTheSameSeed()
        {
            for (var seed = 0; seed < 100; seed++)
            {
                var hash = CareerFanPalettes.Hash(seed, 5);
                Assert.That(CareerFanPalettes.Hash(seed, 5), Is.EqualTo(hash));
                Assert.That(CareerFanPalettes.Pick(CareerFanPalettes.Palette.Skin, hash),
                    Is.EqualTo(CareerFanPalettes.Pick(CareerFanPalettes.Palette.Skin, hash)));
            }
        }

        [Test]
        public void Pick_None_IsUntinted()
        {
            Assert.That(CareerFanPalettes.Pick(CareerFanPalettes.Palette.None, 12345), Is.Null);
        }

        [Test]
        public void Skin_AliensAreRare_AndEveryToneShows()
        {
            var aliens = 0;
            var tones = new HashSet<uint>();
            for (var seed = 0; seed < FANS; seed++)
            {
                var color = CareerFanPalettes.Pick(CareerFanPalettes.Palette.Skin, CareerFanPalettes.Hash(seed, 7))!.Value;
                tones.Add(color);
                if (CareerFanPalettes.IsAlien(color))
                {
                    aliens++;
                }
            }

            var expected = FANS * CareerFanPalettes.ALIENS_PER_THOUSAND / 1000;
            Assert.That(aliens, Is.InRange(expected * 0.8, expected * 1.2));
            // 24 human tones and 4 alien ones.
            Assert.That(tones, Has.Count.EqualTo(28));
        }

        [Test]
        public void Hash_NeighbouringSeedsDiffer()
        {
            var seen = new HashSet<uint>();
            for (var seed = 0; seed < 1000; seed++)
            {
                seen.Add(CareerFanPalettes.Hash(seed, 3));
            }

            Assert.That(seen, Has.Count.EqualTo(1000));
        }
    }
}
