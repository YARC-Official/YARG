using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using YARG.Core.Game;

namespace YARG.Tests.EditMode
{
    // Band, Card and SeatMemory live in the predefined Assembly-CSharp assembly, which this
    // test assembly cannot reference, so they are exercised through reflection like
    // DefaultBindingSetTests does.
    public class OvershellLogicTests
    {
        private static readonly Type PlayerType = Production("YARG.Player.YargPlayer");
        private static readonly Type CardType = Production("YARG.Menu.Overshell.Card");
        private static readonly Type BandType = Production("YARG.Menu.Overshell.Band");
        private static readonly Type OutsideType = Production("YARG.Menu.Overshell.BandOutside");
        private static readonly Type RulesType = Production("YARG.Menu.Overshell.OptionRules");
        private static readonly Type CardPhaseType = Production("YARG.Menu.Overshell.CardPhase");
        private static readonly Type CardReadinessType = Production("YARG.Menu.Overshell.CardReadiness");
        private static readonly Type ScreenIdType = Production("YARG.Menu.Overshell.ScreenId");
        private static readonly Type SongChoiceType = Production("YARG.Menu.Overshell.SongChoice");
        private static readonly Type StripModeType = Production("YARG.Menu.Overshell.StripMode");
        private static readonly Type ShownRowType = Production("YARG.Menu.Overshell.ShownRow");
        private static readonly Type PickKindType = Production("YARG.Menu.Overshell.PickKind");
        private static readonly Type RowKeyType = Production("YARG.Menu.Overshell.RowKey");
        private static readonly Type RowIdType = Production("YARG.Menu.Overshell.RowId");

        private static object NewPlayer(object profile = null)
        {
            var ctor = PlayerType.GetConstructors().Single(c =>
                c.GetParameters().Length == 2 && c.GetParameters()[0].ParameterType.Name == "YargProfile");
            return ctor.Invoke(new object[] { profile, null });
        }

        private static object NewBand()
        {
            var outside = Activator.CreateInstance(OutsideType);
            var rules = Activator.CreateInstance(RulesType, outside);
            return Activator.CreateInstance(BandType, outside, rules);
        }

        private static object AddCard(object band, object player, object joinDevice = null) =>
            Call(band, "AddPlayerCard", player, joinDevice);

        private static object SongChoiceNone() =>
            SongChoiceType.GetField("NONE", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .GetValue(null);

        private static object NewEverywhereBand()
        {
            var band = NewBand();
            Call(band, "Open", SongChoiceNone());
            return band;
        }

        private static object CardList(params object[] cards)
        {
            var listType = typeof(List<>).MakeGenericType(CardType);
            var list = (IList) Activator.CreateInstance(listType);
            foreach (var card in cards)
            {
                list.Add(card);
            }

            return list;
        }

        private static object Call(object target, string method, params object[] args)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static;
            var candidates = target.GetType().GetMethods(flags)
                .Where(candidate => candidate.Name == method &&
                    candidate.GetParameters().Length == args.Length)
                .ToArray();
            return candidates.Single().Invoke(target, args);
        }

        private static object Get(object target, string name)
        {
            var type = target.GetType();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static;
            var property = type.GetProperty(name, flags);
            if (property != null)
            {
                return property.GetValue(target);
            }

            return type.GetField(name, flags).GetValue(target);
        }

        private static void SetField(object target, string name, object value)
        {
            target.GetType()
                .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(target, value);
        }

        private static object ParseEnum(Type type, string name) => Enum.Parse(type, name);

        private static object SeatCardAt(object band, int seatIndex) =>
            Get(((IEnumerable) Get(band, "Seats")).Cast<object>().ElementAt(seatIndex), "Card");

        private static object SeatPlayerAt(object band, int seatIndex)
        {
            var card = SeatCardAt(band, seatIndex);
            return card == null ? null : Get(card, "Player");
        }

        [Test]
        public void SeatAllRestoresSavedSeatsByPlayer()
        {
            var firstPlayer = NewPlayer(new YargProfile());
            var secondPlayer = NewPlayer(new YargProfile());

            var firstBand = NewBand();
            AddCard(firstBand, firstPlayer);
            AddCard(firstBand, secondPlayer);
            Call(firstBand, "SettleSeats");

            var reopenedBand = NewBand();
            var secondCard = AddCard(reopenedBand, secondPlayer);
            var firstCard = AddCard(reopenedBand, firstPlayer);
            Call(reopenedBand, "SeatAll", CardList(secondCard, firstCard));

            Assert.That(SeatPlayerAt(reopenedBand, 0), Is.SameAs(firstPlayer));
            Assert.That(SeatPlayerAt(reopenedBand, 1), Is.SameAs(secondPlayer));
        }

        [Test]
        public void SettleKeepsAtLeastFourSeatsWithOneSpare()
        {
            var band = NewBand();
            AddCard(band, NewPlayer(new YargProfile()));
            AddCard(band, NewPlayer(new YargProfile()));
            Call(band, "SettleSeats");

            Assert.That(((ICollection) Get(band, "Seats")).Count, Is.EqualTo(4));
            Assert.That(Get(band, "OccupiedCount"), Is.EqualTo(2));
        }

        [Test]
        public void SettleAddsSpareSeatBeyondFourPlayers()
        {
            var band = NewBand();
            for (int i = 0; i < 4; i++)
            {
                AddCard(band, NewPlayer(new YargProfile()));
            }

            Call(band, "SettleSeats");

            Assert.That(((ICollection) Get(band, "Seats")).Count, Is.EqualTo(5));
            Assert.That(Call(band, "IsSpareSeat", 4), Is.True);
        }

        [Test]
        public void CanMoveRejectsSpareSeatAndOutOfRange()
        {
            var band = NewBand();
            var cards = new object[4];
            for (int i = 0; i < cards.Length; i++)
            {
                cards[i] = AddCard(band, NewPlayer(new YargProfile()));
            }

            Call(band, "SettleSeats");

            Assert.That(Call(band, "CanMoveSeat", cards[3], 1), Is.False);
            Assert.That(Call(band, "CanMoveSeat", cards[3], -1), Is.True);
            Assert.That(Call(band, "CanMoveSeat", cards[0], -1), Is.False);
        }

        [Test]
        public void RemovingFocusedCardMovesFocusToNearest()
        {
            var band = NewBand();
            AddCard(band, NewPlayer(new YargProfile()));
            var second = AddCard(band, NewPlayer(new YargProfile()));
            var third = AddCard(band, NewPlayer(new YargProfile()));
            Call(band, "FocusCard", second);
            Call(band, "RemoveCard", second, false);

            Assert.That(Get(band, "FocusedCard"), Is.SameAs(third));
        }

        [Test]
        public void CardPhaseReadinessProjectsFromState()
        {
            var band = NewBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));

            Assert.That(Get(card, "Phase").ToString(), Is.EqualTo("Playing"));
            Assert.That(Get(card, "Readiness").ToString(), Is.EqualTo("Open"));

            Call(card, "ApplyStart",
                ParseEnum(CardPhaseType, "Playing"),
                ParseEnum(CardReadinessType, "Collapsed"),
                null,
                false);
            Assert.That(Get(card, "IsCollapsed"), Is.True);

            Assert.That(Call(card, "TryToggleReady", true), Is.True);
            Assert.That(Get(card, "IsReady"), Is.True);
        }

        [Test]
        public void CardPickingPhaseHomesOnInstrumentScreen()
        {
            var band = NewBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));
            Call(card, "ApplyStart",
                ParseEnum(CardPhaseType, "PickingInstrument"),
                ParseEnum(CardReadinessType, "Open"),
                null,
                false);

            Assert.That(Get(card, "Phase").ToString(), Is.EqualTo("PickingInstrument"));
            Assert.That(Get(card, "HomeScreen").ToString(), Is.EqualTo("Instrument"));
            Assert.That(Get(card, "Screen").ToString(), Is.EqualTo("Instrument"));
        }

        [Test]
        public void CardScreenStackPushPopReturnsHome()
        {
            var band = NewBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));
            Call(card, "ShowScreen", ParseEnum(ScreenIdType, "Settings"), null);

            Assert.That(Get(card, "Screen").ToString(), Is.EqualTo("Settings"));
            Assert.That(Get(card, "IsAtHome"), Is.False);

            Call(card, "PopScreen");

            Assert.That(Get(card, "IsAtHome"), Is.True);
            Assert.That(Get(card, "Screen").ToString(), Is.EqualTo("Main"));
        }

        [Test]
        public void CardScreenStackProjectsTopScreenAndOpener()
        {
            var band = NewBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));
            Call(card, "ShowScreen", ParseEnum(ScreenIdType, "Settings"), null);

            Assert.That(Get(card, "Screen").ToString(), Is.EqualTo("Settings"));
            Assert.That(Get(card, "OpenerRow"), Is.Null);
        }

        [Test]
        public void NearestCardSkipsEmptySeats()
        {
            var band = NewBand();
            AddCard(band, NewPlayer(new YargProfile()));
            var second = AddCard(band, NewPlayer(new YargProfile()));
            var third = AddCard(band, NewPlayer(new YargProfile()));
            Call(band, "RemoveCard", second, false);

            var nearest = Call(band, "NearestCard", 1, 1);
            Assert.That(nearest, Is.SameAs(third));
        }

        private static object EverywhereBandWithCard(bool ready)
        {
            var band = NewEverywhereBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));
            if (ready)
            {
                Call(card, "TryToggleReady", true);
            }

            return card;
        }

        private static object BandOf(object card) => Get(card, "Band");

        [Test]
        public void CanStartReadyCardStartsSong()
        {
            var card = EverywhereBandWithCard(ready: true);
            var band = BandOf(card);

            Assert.That(Get(band, "CanStart"), Is.True);
            Assert.That(Get(band, "ConfirmEnabled"), Is.True);
        }

        [Test]
        public void CanStartEmptyBandIsFalseAndConfirmDisabled()
        {
            var band = NewBand();

            Assert.That(Get(band, "CanStart"), Is.False);
            Assert.That(Get(band, "ConfirmEnabled"), Is.False);
        }

        [Test]
        public void CanStartEverywhereReadyCardStartsSong()
        {
            var card = EverywhereBandWithCard(ready: true);
            var band = BandOf(card);

            Assert.That(Get(band, "CanStart"), Is.True);
            Assert.That(Get(band, "ConfirmEnabled"), Is.True);
        }

        [Test]
        public void CanStartEverywhereUnreadyCardBlocksStartButNotGreen()
        {
            var card = EverywhereBandWithCard(ready: false);
            var band = BandOf(card);

            Assert.That(Get(band, "CanStart"), Is.False);
            Assert.That(Get(band, "ConfirmEnabled"), Is.True);
        }

        [Test]
        public void SittingOutCardSitsOutButNotLockedKeepsConfirm()
        {
            var band = NewEverywhereBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));
            Call(card, "ApplyStart",
                ParseEnum(CardPhaseType, "SittingOut"),
                ParseEnum(CardReadinessType, "Open"),
                null,
                false);

            Assert.That(Call(band, "IsSittingOut", card), Is.True);
            Assert.That(Get(band, "CanStart"), Is.False);
            Assert.That(Get(band, "ConfirmEnabled"), Is.True);
        }

        [Test]
        public void LockedCareerBotSittingOutDisablesConfirm()
        {
            var band = NewEverywhereBand();
            var songsType = SongChoiceType;
            var songListType = typeof(List<>).MakeGenericType(Production("YARG.Core.Song.SongEntry"));
            var careerChoice = Activator.CreateInstance(
                songsType,
                Activator.CreateInstance(songListType),
                null,
                true);
            SetField(band, "_state", Enum.Parse(StripModeType, "Song"));
            SetField(band, "_songs", careerChoice);

            var botProfile = new YargProfile { IsBot = true };
            var card = AddCard(band, NewPlayer(botProfile));
            Call(card, "ApplyStart",
                ParseEnum(CardPhaseType, "SittingOut"),
                ParseEnum(CardReadinessType, "Open"),
                null,
                true);

            Assert.That(Call(band, "IsSittingOut", card), Is.True);
            Assert.That(Get(band, "ConfirmEnabled"), Is.False);
        }

        [Test]
        public void CardStuckOnInstrumentScreenSitsOutAndDisablesConfirm()
        {
            var band = NewEverywhereBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));
            Call(card, "ShowScreen", ParseEnum(ScreenIdType, "Instrument"), null);

            Assert.That(Call(band, "IsSittingOut", card), Is.True);
            Assert.That(Get(band, "ConfirmEnabled"), Is.False);
        }

        [Test]
        public void CardToggleReadyRefusesWhenBlocked()
        {
            var band = NewEverywhereBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));

            Assert.That(Call(card, "TryToggleReady", false), Is.False);
            Assert.That(Get(card, "IsReady"), Is.False);
        }

        [Test]
        public void MoveSeatRowCarriesBuiltDirectionThroughPick()
        {
            // A successful move saves profiles, so this covers the blocked paths only: the
            // built -1 direction is carried by the row, and an explicit pick direction of -1
            // also refuses to move off the left end.
            var band = NewEverywhereBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));
            AddCard(band, NewPlayer(new YargProfile()));

            var rowKey = Activator.CreateInstance(
                RowKeyType,
                Enum.Parse(RowIdType, "MoveLeft"),
                null);
            var button = ShownRowType.GetMethod("Button");
            var moveLeft = button.Invoke(null, new object[]
            {
                rowKey,
                "Move Left",
                Enum.Parse(PickKindType, "MoveSeat"),
                true,
                null,
                null,
                null,
                false,
                false,
                false,
                false,
                false,
                -1,
            });
            Assert.That(Get(moveLeft, "BuiltDirection"), Is.EqualTo(-1));
            Assert.That(Get(moveLeft, "Pick").ToString(), Is.EqualTo("MoveSeat"));

            Call(card, "HandleRowPick", moveLeft, 0, false);
            Assert.That(SeatPlayerAt(band, 0), Is.SameAs(Get(card, "Player")));

            Call(card, "HandleRowPick", moveLeft, -1, false);
            Assert.That(SeatPlayerAt(band, 0), Is.SameAs(Get(card, "Player")));
        }

        // The game's scripts are in the predefined assembly, which a test assembly cannot reference
        private static Type Production(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name)).First(type => type != null);
    }
}
