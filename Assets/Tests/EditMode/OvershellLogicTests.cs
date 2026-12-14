using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using YARG.Core.Game;

namespace YARG.Tests.EditMode
{
    // OvershellSeats, CardModel and OvershellRules live in the predefined Assembly-CSharp assembly, which this
    // test assembly cannot reference, so they are exercised through reflection like DefaultBindingSetTests does.
    public class OvershellLogicTests
    {
        private static readonly Type PlayerType = Production("YARG.Player.YargPlayer");
        private static readonly Type CardModelType = Production("YARG.Menu.Overshell.CardModel");
        private static readonly Type SeatsType = Production("YARG.Menu.Overshell.OvershellSeats");
        private static readonly Type CardPhaseType = Production("YARG.Menu.Overshell.CardPhase");
        private static readonly Type CardReadinessType = Production("YARG.Menu.Overshell.CardReadiness");
        private static readonly Type CardScreenType = Production("YARG.Menu.Overshell.CardScreen");
        private static readonly Type RulesType = Production("YARG.Menu.Overshell.OvershellRules");
        private static readonly Type SongContextType = Production("YARG.Menu.Overshell.SongContext");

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

        private static object Call(object target, string method, params object[] args) =>
            target.GetType().GetMethod(method).Invoke(target, args);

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
            Call(card, "Push", ParseEnum(CardScreenType, "Settings"), null);

            Assert.That(Get(card, "Screen").ToString(), Is.EqualTo("Settings"));
            Assert.That(Get(card, "IsAtHome"), Is.False);

            var popArgs = new object[] { null };
            var popped = card.GetType().GetMethod("Pop").Invoke(card, popArgs);

            Assert.That(popped, Is.True);
            Assert.That(Get(card, "IsAtHome"), Is.True);
            Assert.That(Get(card, "Screen").ToString(), Is.EqualTo("Main"));
        }

        private static object NewRules(object seats, bool isEverywhere, bool isCareer)
        {
            var songEntryType = Production("YARG.Core.Song.SongEntry");
            var songs = Activator.CreateInstance(typeof(List<>).MakeGenericType(songEntryType));
            var songContext = Activator.CreateInstance(SongContextType, songs, null, isCareer);
            var instrumentType = Production("YARG.Core.Instrument");
            var instruments = Activator.CreateInstance(typeof(List<>).MakeGenericType(instrumentType));
            return Activator.CreateInstance(RulesType, songContext, isEverywhere, instruments, seats);
        }

        private static object SeatedRules(object card, bool isEverywhere, bool isCareer = false)
        {
            var seats = NewSeats();
            Call(seats, "SeatAll", CardModelList(card));
            return NewRules(seats, isEverywhere, isCareer);
        }

        [Test]
        public void GetStatusEmptyBandIsNotReadyAndGreenDisabled()
        {
            var rules = NewRules(NewSeats(), isEverywhere: true, isCareer: false);
            var status = Call(rules, "GetStatus");

            Assert.That(Get(status, "IsEveryoneReady"), Is.False);
            Assert.That(Get(status, "IsGreenDisabled"), Is.True);
        }

        [Test]
        public void GetStatusEverywhereReadyCardStartsSong()
        {
            var card = NewCard(NewPlayer(new YargProfile()));
            Call(card, "ToggleReady", true);
            var rules = SeatedRules(card, isEverywhere: true);
            var status = Call(rules, "GetStatus");

            Assert.That(Get(status, "IsEveryoneReady"), Is.True);
            Assert.That(Get(status, "IsGreenDisabled"), Is.False);
        }

        [Test]
        public void GetStatusEverywhereUnreadyCardBlocksStartButNotGreen()
        {
            var card = NewCard(NewPlayer(new YargProfile()));
            var rules = SeatedRules(card, isEverywhere: true);
            var status = Call(rules, "GetStatus");

            Assert.That(Get(status, "IsEveryoneReady"), Is.False);
            Assert.That(Get(status, "IsGreenDisabled"), Is.False);
        }

        [Test]
        public void SittingOutCardSitsOutButNotLockedKeepsGreen()
        {
            var card = NewCard(NewPlayer(new YargProfile()));
            Call(card, "Reset", ParseEnum(CardReadinessType, "Open"), ParseEnum(CardPhaseType, "SittingOut"));
            var rules = SeatedRules(card, isEverywhere: true);
            var status = Call(rules, "GetStatus");

            Assert.That(Call(rules, "IsSittingOut", card), Is.True);
            Assert.That(Get(status, "IsEveryoneReady"), Is.False);
            Assert.That(Get(status, "IsGreenDisabled"), Is.False);
        }

        [Test]
        public void LockedCareerBotSittingOutDisablesGreen()
        {
            var profile = new YargProfile { IsBot = true };
            var card = NewCard(NewPlayer(profile));
            Call(card, "Reset", ParseEnum(CardReadinessType, "Open"), ParseEnum(CardPhaseType, "SittingOut"));
            var rules = SeatedRules(card, isEverywhere: false, isCareer: true);
            var status = Call(rules, "GetStatus");

            Assert.That(Call(rules, "IsSittingOut", card), Is.True);
            Assert.That(Get(status, "IsGreenDisabled"), Is.True);
        }

        [Test]
        public void CardStuckOnInstrumentScreenSitsOutAndDisablesGreen()
        {
            var card = NewCard(NewPlayer(new YargProfile()));
            Call(card, "Push", ParseEnum(CardScreenType, "Instrument"), null);
            var rules = SeatedRules(card, isEverywhere: true);
            var status = Call(rules, "GetStatus");

            Assert.That(Call(rules, "IsSittingOut", card), Is.True);
            Assert.That(Get(status, "IsGreenDisabled"), Is.True);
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
