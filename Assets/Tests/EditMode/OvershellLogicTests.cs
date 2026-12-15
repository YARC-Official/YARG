using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using YARG.Core.Game;

namespace YARG.Tests.EditMode
{
    // Seating, CardState and ReadyRules live in the predefined Assembly-CSharp assembly, which this
    // test assembly cannot reference, so they are exercised through reflection like DefaultBindingSetTests does.
    public class OvershellLogicTests
    {
        private static readonly Type PlayerType = Production("YARG.Player.YargPlayer");
        private static readonly Type CardModelType = Production("YARG.Menu.Overshell.CardState");
        private static readonly Type SeatsType = Production("YARG.Menu.Overshell.Seating");
        private static readonly Type CardPhaseType = Production("YARG.Menu.Overshell.Phase");
        private static readonly Type CardReadinessType = Production("YARG.Menu.Overshell.Readiness");
        private static readonly Type CardScreenType = Production("YARG.Menu.Overshell.Screen");
        private static readonly Type ReadyRulesType = Production("YARG.Menu.Overshell.ReadyRules");
        private static readonly Type CardInfoType = Production("YARG.Menu.Overshell.CardInfo");
        private static readonly Type SongContextType = Production("YARG.Menu.Overshell.SongChoice");

        private static object NewPlayer(object profile = null)
        {
            var ctor = PlayerType.GetConstructors().Single(c =>
                c.GetParameters().Length == 2 && c.GetParameters()[0].ParameterType.Name == "YargProfile");
            return ctor.Invoke(new object[] { profile, null });
        }

        private static object NewCard(object player) => Activator.CreateInstance(CardModelType, player);

        private static object NewSeats() => Activator.CreateInstance(SeatsType);

        private static object CardModelList(params object[] cards)
        {
            var listType = typeof(List<>).MakeGenericType(CardModelType);
            var list = (IList) Activator.CreateInstance(listType);
            foreach (var card in cards)
            {
                list.Add(card);
            }

            return list;
        }

        private static object Call(object target, string method, params object[] args)
        {
            var candidates = target.GetType().GetMethods()
                .Where(candidate => candidate.Name == method &&
                    candidate.GetParameters().Length == args.Length)
                .ToArray();
            return candidates.Single().Invoke(target, args);
        }

        private static object Get(object target, string name)
        {
            var type = target.GetType();
            var property = type.GetProperty(name);
            return property != null ? property.GetValue(target) : type.GetField(name).GetValue(target);
        }

        private static IList SeatsOf(object seats) => (IList) Get(seats, "All");

        private static object ParseEnum(Type type, string name) => Enum.Parse(type, name);

        [Test]
        public void SeatAllRestoresSavedSeatsByPlayer()
        {
            var firstPlayer = NewPlayer();
            var secondPlayer = NewPlayer();
            var firstCard = NewCard(firstPlayer);
            var secondCard = NewCard(secondPlayer);

            var seats = NewSeats();
            Call(seats, "SeatAll", CardModelList(firstCard, secondCard));
            Call(seats, "Settle");

            var reopened = NewSeats();
            Call(reopened, "SeatAll", CardModelList(secondCard, firstCard));

            var all = SeatsOf(reopened);
            Assert.That(all[0], Is.SameAs(firstCard));
            Assert.That(all[1], Is.SameAs(secondCard));
        }

        [Test]
        public void SettleKeepsAtLeastFourSeatsWithOneSpare()
        {
            var seats = NewSeats();
            Call(seats, "SeatAll", CardModelList(NewCard(NewPlayer()), NewCard(NewPlayer())));
            Call(seats, "Settle");

            Assert.That(Get(seats, "Count"), Is.EqualTo(4));
            Assert.That(Get(seats, "OccupiedCount"), Is.EqualTo(2));
        }

        [Test]
        public void SettleAddsSpareSeatBeyondFourPlayers()
        {
            var cards = new object[4];
            for (int i = 0; i < cards.Length; i++)
            {
                cards[i] = NewCard(NewPlayer());
            }

            var seats = NewSeats();
            Call(seats, "SeatAll", CardModelList(cards));
            Call(seats, "Settle");

            Assert.That(Get(seats, "Count"), Is.EqualTo(5));
            Assert.That(Get(seats, "OccupiedCount"), Is.EqualTo(4));
            Assert.That(Call(seats, "IsSpareSeat", 4), Is.True);
        }

        [Test]
        public void CanMoveRejectsSpareSeatAndOutOfRange()
        {
            var cards = new object[4];
            for (int i = 0; i < cards.Length; i++)
            {
                cards[i] = NewCard(NewPlayer());
            }

            var seats = NewSeats();
            Call(seats, "SeatAll", CardModelList(cards));
            Call(seats, "Settle");

            Assert.That(Call(seats, "CanMove", cards[3], 1), Is.False);
            Assert.That(Call(seats, "CanMove", cards[3], -1), Is.True);
            Assert.That(Call(seats, "CanMove", cards[0], -1), Is.False);
        }

        [Test]
        public void RemovingFocusedCardMovesFocusToNearest()
        {
            var first = NewCard(NewPlayer());
            var second = NewCard(NewPlayer());
            var third = NewCard(NewPlayer());

            var seats = NewSeats();
            Call(seats, "SeatAll", CardModelList(first, second, third));
            Call(seats, "Focus", second);
            Call(seats, "Remove", second);

            Assert.That(Get(seats, "Focused"), Is.SameAs(third));
        }

        [Test]
        public void CardModelPhaseStatusProjectsFromState()
        {
            var card = NewCard(NewPlayer());

            Assert.That(Get(card, "Phase").ToString(), Is.EqualTo("Playing"));
            Assert.That(Get(card, "Readiness").ToString(), Is.EqualTo("Open"));

            Call(card, "Reset", ParseEnum(CardReadinessType, "Collapsed"), ParseEnum(CardPhaseType, "Playing"));
            Assert.That(Get(card, "IsCollapsed"), Is.True);

            Assert.That(Call(card, "ToggleReady", true), Is.True);
            Assert.That(Get(card, "IsReady"), Is.True);
        }

        [Test]
        public void CardModelPickingPhaseHomesOnInstrumentScreen()
        {
            var card = NewCard(NewPlayer());
            Call(card, "Reset", ParseEnum(CardReadinessType, "Open"), ParseEnum(CardPhaseType, "PickingInstrument"));

            Assert.That(Get(card, "Phase").ToString(), Is.EqualTo("PickingInstrument"));
            Assert.That(Get(card, "Home").ToString(), Is.EqualTo("Instrument"));
            Assert.That(Get(card, "Screen").ToString(), Is.EqualTo("Instrument"));
        }

        [Test]
        public void CardModelScreenStackPushPopReturnsHome()
        {
            var card = NewCard(NewPlayer());
            Call(card, "PushScreen", ParseEnum(CardScreenType, "Settings"), null);

            Assert.That(Get(card, "Screen").ToString(), Is.EqualTo("Settings"));
            Assert.That(Get(card, "IsAtHome"), Is.False);

            var popArgs = new object[] { null };
            var popped = card.GetType().GetMethod("PopScreen").Invoke(card, popArgs);

            Assert.That(popped, Is.True);
            Assert.That(Get(card, "IsAtHome"), Is.True);
            Assert.That(Get(card, "Screen").ToString(), Is.EqualTo("Main"));
        }

        [Test]
        public void CardModelScreenStackProjectsFramesAndTopScreen()
        {
            var card = NewCard(NewPlayer());
            Call(card, "PushScreen", ParseEnum(CardScreenType, "Settings"), null);

            Assert.That(Get(card, "TopScreen").ToString(), Is.EqualTo("Settings"));

            var stack = (IEnumerable) Get(card, "ScreenStack");
            var frames = new List<object>();
            foreach (var frame in stack)
            {
                frames.Add(frame);
            }

            Assert.That(frames.Count, Is.EqualTo(1));
            Assert.That(Get(frames[0], "Kind").ToString(), Is.EqualTo("Settings"));
            Assert.That(Get(frames[0], "OpenerRowId"), Is.Null);
        }

        [Test]
        public void SeatingArrangementHelpersFindNearestAndGuardSpareSeat()
        {
            var firstCard = NewCard(NewPlayer());
            var secondCard = NewCard(NewPlayer());
            var arrangementType = Production("YARG.Menu.Overshell.SeatArrangement");
            var assignmentType = Production("YARG.Menu.Overshell.SeatAssignment");
            var assignments = Array.CreateInstance(assignmentType, 2);
            assignments.SetValue(Activator.CreateInstance(assignmentType, firstCard, 0), 0);
            assignments.SetValue(Activator.CreateInstance(assignmentType, secondCard, 2), 1);
            var timingType = Production("YARG.Menu.Overshell.SeatTiming");
            var timing = Activator.CreateInstance(timingType, 0f, null, false);
            var changeType = Production("YARG.Menu.Overshell.SeatChange");
            var arrangement = Activator.CreateInstance(
                arrangementType,
                assignments,
                new int[0],
                new[] { 4 },
                5,
                null,
                timing,
                Enum.Parse(changeType, "Opened"));

            var nearest = SeatsType.GetMethod("NearestOccupiedSeat")
                .Invoke(null, new object[] { arrangement, 0, 1 });
            Assert.That(nearest, Is.SameAs(secondCard));

            var canMove = SeatsType.GetMethod("CanMoveSeat");
            Assert.That(canMove.Invoke(null, new object[] { arrangement, 3, 1 }), Is.False);
            Assert.That(canMove.Invoke(null, new object[] { arrangement, 3, -1 }), Is.True);
            Assert.That(canMove.Invoke(null, new object[] { arrangement, 0, -1 }), Is.False);
        }

        [Test]
        public void CanStartFromCardInfosMatchesSeatedBand()
        {
            var card = NewCard(NewPlayer(new YargProfile()));
            Call(card, "ToggleReady", true);
            var rules = SeatedRules(card, isEverywhere: true);

            var infos = Activator.CreateInstance(typeof(List<>).MakeGenericType(CardInfoType));
            ((IList) infos).Add(InfoFor(card));

            Assert.That(Call(rules, "CanStart", infos), Is.True);
            Assert.That(Call(rules, "ConfirmEnabled", infos), Is.True);
        }

        private static object NewRules(object seats, bool isEverywhere, bool isCareer)
        {
            var songEntryType = Production("YARG.Core.Song.SongEntry");
            var songs = Activator.CreateInstance(typeof(List<>).MakeGenericType(songEntryType));
            var songContext = Activator.CreateInstance(SongContextType, songs, null, isCareer);
            var instrumentType = Production("YARG.Core.Instrument");
            var instruments = Activator.CreateInstance(typeof(List<>).MakeGenericType(instrumentType));
            return Activator.CreateInstance(ReadyRulesType, songContext, isEverywhere, instruments, seats);
        }

        private static object InfoFor(object card) =>
            CardInfoType.GetMethod("For", BindingFlags.Public | BindingFlags.Static).Invoke(null, new[] { card });

        private static object SeatedRules(object card, bool isEverywhere, bool isCareer = false)
        {
            var seats = NewSeats();
            Call(seats, "SeatAll", CardModelList(card));
            return NewRules(seats, isEverywhere, isCareer);
        }

        [Test]
        public void CanStartEmptyBandIsFalseAndConfirmDisabled()
        {
            var rules = NewRules(NewSeats(), isEverywhere: true, isCareer: false);

            Assert.That(Call(rules, "CanStart"), Is.False);
            Assert.That(Call(rules, "ConfirmEnabled"), Is.False);
        }

        [Test]
        public void CanStartEverywhereReadyCardStartsSong()
        {
            var card = NewCard(NewPlayer(new YargProfile()));
            Call(card, "ToggleReady", true);
            var rules = SeatedRules(card, isEverywhere: true);

            Assert.That(Call(rules, "CanStart"), Is.True);
            Assert.That(Call(rules, "ConfirmEnabled"), Is.True);
        }

        [Test]
        public void CanStartEverywhereUnreadyCardBlocksStartButNotGreen()
        {
            var card = NewCard(NewPlayer(new YargProfile()));
            var rules = SeatedRules(card, isEverywhere: true);

            Assert.That(Call(rules, "CanStart"), Is.False);
            Assert.That(Call(rules, "ConfirmEnabled"), Is.True);
        }

        [Test]
        public void SittingOutCardSitsOutButNotLockedKeepsConfirm()
        {
            var card = NewCard(NewPlayer(new YargProfile()));
            Call(card, "Reset", ParseEnum(CardReadinessType, "Open"), ParseEnum(CardPhaseType, "SittingOut"));
            var rules = SeatedRules(card, isEverywhere: true);

            Assert.That(Call(rules, "IsSittingOut", InfoFor(card)), Is.True);
            Assert.That(Call(rules, "CanStart"), Is.False);
            Assert.That(Call(rules, "ConfirmEnabled"), Is.True);
        }

        [Test]
        public void LockedCareerBotSittingOutDisablesConfirm()
        {
            var profile = new YargProfile { IsBot = true };
            var card = NewCard(NewPlayer(profile));
            Call(card, "Reset", ParseEnum(CardReadinessType, "Open"), ParseEnum(CardPhaseType, "SittingOut"));
            var rules = SeatedRules(card, isEverywhere: false, isCareer: true);

            Assert.That(Call(rules, "IsSittingOut", InfoFor(card)), Is.True);
            Assert.That(Call(rules, "ConfirmEnabled"), Is.False);
        }

        [Test]
        public void CardStuckOnInstrumentScreenSitsOutAndDisablesConfirm()
        {
            var card = NewCard(NewPlayer(new YargProfile()));
            Call(card, "PushScreen", ParseEnum(CardScreenType, "Instrument"), null);
            var rules = SeatedRules(card, isEverywhere: true);

            Assert.That(Call(rules, "IsSittingOut", InfoFor(card)), Is.True);
            Assert.That(Call(rules, "ConfirmEnabled"), Is.False);
        }

        [Test]
        public void CardModelToggleReadyRefusesWhenBlocked()
        {
            var card = NewCard(NewPlayer());

            Assert.That(Call(card, "ToggleReady", false), Is.False);
            Assert.That(Get(card, "IsReady"), Is.False);
        }

        // The game's scripts are in the predefined assembly, which a test assembly cannot reference
        private static Type Production(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name)).First(type => type != null);
    }
}
