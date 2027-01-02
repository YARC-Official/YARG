using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace YARG.Tests.EditMode
{
    public class VenueScreenShotListTests
    {
        private static readonly double[] MeasureEveryTwoSeconds = Enumerable.Range(0, 60).Select(i => i * 2.0).ToArray();

        [Test]
        public void FindParts_KeepsAPartThroughARestOfTwoMeasures()
        {
            var parts = FindParts((0, 1), (4.5, 5));

            Assert.That(parts, Is.EqualTo(new[] { (0.0, 5.0) }));
        }

        [Test]
        public void FindParts_EndsAPartAtALongerRest()
        {
            var parts = FindParts((0, 1), (6.5, 7));

            Assert.That(parts, Is.EqualTo(new[] { (0.0, 1.0), (6.5, 7.0) }));
        }

        [Test]
        public void Build_ShowsTheOnlyMemberPlaying()
        {
            var shots = Build(new() { ["Drums"] = new() { (0, 20) }, ["Guitar"] = new() { (10, 20) } }, new());

            Assert.That(shots[0], Is.EqualTo((0.0, "OnlyMemberPlaying", "Drums")));
            Assert.That(shots[1], Is.EqualTo((10.0, "RandomMemberPlaying", "Guitar")));
        }

        [Test]
        public void Build_ShowsNobodyBetweenParts()
        {
            var shots = Build(new() { ["Guitar"] = new() { (0, 10), (30, 40) } }, new());

            Assert.That(shots.Select(shot => (shot.Time, shot.Reason)), Is.EqualTo(new[]
            {
                (0.0, "OnlyMemberPlaying"), (10.0, "NobodyIsPlaying"), (30.0, "OnlyMemberPlaying"),
                (40.0, "NobodyIsPlaying")
            }));
        }

        [Test]
        public void Build_ShowsTheSoloistAndPrefersTheGuitarist()
        {
            var shots = Build(
                new() { ["Guitar"] = new() { (0, 30) }, ["Bass"] = new() { (0, 30) } },
                new() { ["Guitar"] = new() { (10, 20) }, ["Bass"] = new() { (10, 20) }, ["Keys"] = new() { (22, 28) } });

            Assert.That(shots.Single(shot => shot.Reason == "Solo"), Is.EqualTo((10.0, "Solo", "Guitar")));
            Assert.That(shots.First(shot => shot.Time > 10).Time, Is.EqualTo(20.0));
        }

        [Test]
        public void Build_PicksRandomShotsOnlyFromMembersWhoArePlaying([Range(0, 9)] int seed)
        {
            var shots = Build(new()
            {
                ["Vocals"] = new() { (0, 10), (60, 70) },
                ["Guitar"] = new() { (0, 70) },
                ["Bass"] = new() { (0, 70) },
                ["Drums"] = new() { (0, 70) }
            }, new(), seed);

            var shotsWhileTheSingerRests = shots.Where(shot => shot.Time >= 10 && shot.Time < 60).ToArray();
            Assert.That(shotsWhileTheSingerRests.Length, Is.GreaterThan(3));
            Assert.That(shotsWhileTheSingerRests.Select(shot => shot.Subject), Has.None.EqualTo("Vocals"));
            Assert.That(shots.Zip(shots.Skip(1), (shot, next) => next.Time - shot.Time), Has.All.AtLeast(2.0));
            var shotsOfMembers = shots.Where(shot => shot.Reason != "NobodyIsPlaying").ToArray();
            Assert.That(shotsOfMembers.Zip(shotsOfMembers.Skip(1), (shot, next) => shot.Subject != next.Subject),
                Has.All.True);
        }

        private static (double Start, double End)[] FindParts(params (double Start, double End)[] notes)
        {
            var parts = ShotList.GetMethod("FindParts").Invoke(null, new object[] { notes, MeasureEveryTwoSeconds });
            return ((IEnumerable<(double, double)>) parts).ToArray();
        }

        private static (double Time, string Reason, string Subject)[] Build(
            Dictionary<string, List<(double, double)>> parts, Dictionary<string, List<(double, double)>> solos,
            int seed = 0)
        {
            var shots = (IEnumerable) ShotList.GetMethod("Build").Invoke(null,
                new[] { ByMember(parts), ByMember(solos), MeasureEveryTwoSeconds, new Random(seed) });
            return shots.Cast<object>().Select(shot => (
                (double) Field(shot, "Time"), Field(shot, "Reason").ToString(), Field(shot, "Subject").ToString()))
                .ToArray();
        }

        private static object ByMember(Dictionary<string, List<(double, double)>> spansByMemberName)
        {
            var spansByMember = (IDictionary) Activator.CreateInstance(
                typeof(Dictionary<,>).MakeGenericType(Member, typeof(List<(double, double)>)));
            foreach (var spans in spansByMemberName)
            {
                spansByMember.Add(Enum.Parse(Member, spans.Key), spans.Value);
            }

            return spansByMember;
        }

        private static object Field(object shot, string name) => shot.GetType().GetField(name).GetValue(shot);

        private static Type ShotList => Production("YARG.Venue.VenueCamera.VenueScreenShotList");
        private static Type Member => Production("YARG.Venue.Characters.VenueCharacter+CharacterType");

        private static Type Production(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name)).First(type => type != null);
    }
}
