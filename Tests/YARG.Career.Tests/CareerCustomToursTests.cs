using System.Linq;
using NUnit.Framework;
using YARG.Scores;

namespace YARG.Career.Tests
{
    public class CareerCustomToursTests
    {
        private static CareerPreset Tour() => CareerCustomTours.NewTour("Test World Tour", "Built by tests", "Show 1");

        private static void PlayAndFinish(CareerTier show, CareerProgressSnapshot snapshot = null)
        {
            var picks = show.Songs.Where(song => song.IsUserPick).Select((song, i) => new CareerCustomTours.PlayedPick
            {
                SlotId = song.Id,
                Checksum = Enumerable.Repeat((byte) (i + 1), 20).ToArray(),
                Description = $"Artist - Song {i}",
            }).ToList();

            foreach (var pick in picks)
            {
                snapshot?.Completions.Add(new CareerSongCompletions { CareerSongId = pick.SlotId, BandStars = 4 });
            }

            Assert.That(CareerCustomTours.Finish(show, picks), Is.True);
        }

        [Test]
        public void IntensityGrowsWithTheShow()
        {
            Assert.That(CareerCustomTours.IntensityRange(1), Is.EqualTo((0, 0)));
            Assert.That(CareerCustomTours.IntensityRange(2), Is.EqualTo((0, 1)));
            Assert.That(CareerCustomTours.IntensityRange(5), Is.EqualTo((2, 3)));
            Assert.That(CareerCustomTours.IntensityRange(9), Is.EqualTo((4, 6)));
            Assert.That(CareerCustomTours.IntensityRange(10), Is.EqualTo((5, 6)));
        }

        [Test]
        public void IntensityRangeNeedsABandPart()
        {
            var theme = new CareerGigTheme { BandIntensityMin = 1, BandIntensityMax = 2 };
            Assert.That(CareerThemes.Matches(theme, new CareerThemes.SongFacts { BandIntensity = 1 }, false), Is.True);
            Assert.That(CareerThemes.Matches(theme, new CareerThemes.SongFacts { BandIntensity = 2 }, false), Is.True);
            Assert.That(CareerThemes.Matches(theme, new CareerThemes.SongFacts { BandIntensity = 3 }, false), Is.False);
            Assert.That(CareerThemes.Matches(theme, new CareerThemes.SongFacts { BandIntensity = 0 }, false), Is.False);
            Assert.That(CareerThemes.Matches(theme, new CareerThemes.SongFacts(), false), Is.False);
            Assert.That(theme.IsEmpty, Is.False);
        }

        [Test]
        public void ANewTourStartsWithFivePicksOfIntensityZero()
        {
            var tour = Tour();
            var show = tour.Tiers.Single();

            Assert.That(tour.CreateYourOwn, Is.True);
            Assert.That(show.Songs.Count(song => song.IsUserPick), Is.EqualTo(CareerCustomTours.SHOW_SONGS));
            Assert.That(show.Theme.BandIntensityMin, Is.EqualTo(0));
            Assert.That(show.Theme.BandIntensityMax, Is.EqualTo(0));
            Assert.That(CareerCustomTours.IsOpen(show), Is.True);
        }

        [Test]
        public void FinishKeepsTheSlotIdsAndNeedsEveryPick()
        {
            var show = Tour().Tiers[0];
            var slots = show.Songs.Select(song => song.Id).ToList();

            var partial = new[]
            {
                new CareerCustomTours.PlayedPick { SlotId = slots[0], Checksum = new byte[20] },
            };
            Assert.That(CareerCustomTours.Finish(show, partial), Is.False);
            Assert.That(CareerCustomTours.IsOpen(show), Is.True);

            PlayAndFinish(show);

            Assert.That(CareerCustomTours.IsOpen(show), Is.False);
            Assert.That(show.Songs.Select(song => song.Id), Is.EqualTo(slots));
            Assert.That(show.Songs.All(song => song.Identifier == CareerSongIdentifier.SongHash && song.SongHash is not null));
            Assert.That(show.Songs[0].Description, Is.EqualTo("Artist - Song 0"));
        }

        [Test]
        public void AShowLeadsToOneRegularAndOneBonusShowOnceFinished()
        {
            var tour = Tour();
            var first = tour.Tiers[0];

            Assert.That(CareerCustomTours.CanAdd(tour, first, false), Is.False, "not finished yet");
            PlayAndFinish(first);

            var bonus = CareerCustomTours.Add(tour, first, true, "Bonus Show 1", new CareerGigTheme { Genres = new[] { "Rock" } });
            var second = CareerCustomTours.Add(tour, first, false, "Show 2");

            Assert.That(bonus, Is.Not.Null);
            Assert.That(second, Is.Not.Null);
            Assert.That(CareerCustomTours.Add(tour, first, false, "Again"), Is.Null);
            Assert.That(CareerCustomTours.Add(tour, first, true, "Again"), Is.Null);

            // The regular show comes before the bonus show it forks with.
            Assert.That(tour.Tiers, Is.EqualTo(new[] { first, second, bonus }));
            Assert.That(second.UnlockCriteria, Is.EqualTo(bonus.UnlockCriteria));
            Assert.That(CareerCustomTours.ShowNumber(tour, second), Is.EqualTo(2));
            Assert.That(second.Theme.BandIntensityMax, Is.EqualTo(1));
            Assert.That(bonus.Theme.HasIntensity, Is.False);

            PlayAndFinish(bonus);
            Assert.That(CareerCustomTours.CanAdd(tour, bonus, false), Is.False, "bonus shows lead nowhere");
            Assert.That(CareerCustomTours.CanAdd(tour, bonus, true), Is.False);
        }

        [Test]
        public void TheTenthShowIsTheLast()
        {
            var tour = Tour();
            var show = tour.Tiers[0];
            for (var number = 2; number <= CareerCustomTours.MAX_SHOWS; number++)
            {
                PlayAndFinish(show);
                show = CareerCustomTours.Add(tour, show, false, $"Show {number}");
                Assert.That(show, Is.Not.Null);
            }

            PlayAndFinish(show);
            Assert.That(CareerCustomTours.ShowNumber(tour, show), Is.EqualTo(CareerCustomTours.MAX_SHOWS));
            Assert.That(CareerCustomTours.CanAdd(tour, show, false), Is.False);
            Assert.That(CareerCustomTours.CanAdd(tour, show, true), Is.False);
            Assert.That(show.Theme.BandIntensityMin, Is.EqualTo(5));
        }

        [Test]
        public void ShowsOpenOnceThePreviousShowIsPlayed()
        {
            var tour = Tour();
            var first = tour.Tiers[0];
            var snapshot = new CareerProgressSnapshot { CareerSaveId = 1 };
            PlayAndFinish(first, snapshot);
            var second = CareerCustomTours.Add(tour, first, false, "Show 2");
            var bonus = CareerCustomTours.Add(tour, first, true, "Bonus Show 1");

            var evaluation = CareerEvaluation.Evaluate(tour, snapshot);
            Assert.That(evaluation.Tiers.All(tier => tier.Unlocked));
            Assert.That(evaluation.Tiers[0].CompletedSongs, Is.EqualTo(CareerCustomTours.SHOW_SONGS));

            PlayAndFinish(second, snapshot);
            var third = CareerCustomTours.Add(tour, second, false, "Show 3");
            Assert.That(tour.Tiers, Is.EqualTo(new[] { first, second, bonus, third }));
            Assert.That(CareerEvaluation.Evaluate(tour, snapshot).Tiers[3].Unlocked, Is.True);
        }

        [Test]
        public void ACopyKeepsTheShowsLinked()
        {
            var tour = Tour();
            PlayAndFinish(tour.Tiers[0]);
            CareerCustomTours.Add(tour, tour.Tiers[0], false, "Show 2");

            var copy = (CareerPreset) tour.CopyWithNewName("Copy");

            Assert.That(copy.CreateYourOwn, Is.True);
            Assert.That(copy.Tiers[1].ParentId, Is.EqualTo(copy.Tiers[0].Id));
            Assert.That(copy.Tiers[0].Id, Is.Not.EqualTo(tour.Tiers[0].Id));
        }
    }
}
