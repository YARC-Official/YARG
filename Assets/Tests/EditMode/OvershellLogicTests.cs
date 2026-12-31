using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Song;
using RangeAttribute = NUnit.Framework.RangeAttribute;

namespace YARG.Tests.EditMode
{
    // Band, Card and SeatMemory live in the predefined Assembly-CSharp assembly, which this
    // test assembly cannot reference, so they are exercised through reflection like
    // DefaultBindingSetTests does.
    public class OvershellLogicTests
    {
        private const BindingFlags INSTANCE = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private static readonly Type PlayerType = Production("YARG.Player.YargPlayer");
        private static readonly Type DeviceInfoType = Production("YARG.Input.PlayerDeviceInfo");
        private static readonly Type InputSystemType = Production("UnityEngine.InputSystem.InputSystem");
        private static readonly Type SeatMemoryType = Production("YARG.Menu.Overshell.SeatMemory");
        private static readonly Type CardType = Production("YARG.Menu.Overshell.Card");
        private static readonly Type BandType = Production("YARG.Menu.Overshell.Band");
        private static readonly Type GameType = Production("YARG.Menu.Overshell.Game");
        private static readonly Type RulesType = Production("YARG.Menu.Overshell.OptionRules");
        private static readonly Type CardStartType = Production("YARG.Menu.Overshell.CardStart");
        private static readonly Type ScreenIdType = Production("YARG.Menu.Overshell.ScreenId");
        private static readonly Type SongChoiceType = Production("YARG.Menu.Overshell.SongChoice");
        private static readonly Type StripModeType = Production("YARG.Menu.Overshell.StripMode");
        private static readonly Type RowPickType = Production("YARG.Menu.Overshell.RowPick");
        private static readonly Type StripType = Production("YARG.Menu.Overshell.OvershellStrip");
        private static readonly Type SongOptionsType = Production("YARG.Menu.Overshell.SongOptions");
        private static readonly Type SongInfoChipType = Production("YARG.Menu.DifficultySelect.SongInfoChip");
        private static readonly Type SongOptionRowType = Production("YARG.Menu.DifficultySelect.SongOptionRow");
        private static readonly Type DifficultyMenuType =
            Production("YARG.Menu.DifficultySelect.DifficultySelectMenu");
        private static readonly Type StripKeyType = Production("YARG.Menu.Overshell.StripKey");
        private static readonly Type KeyActionType = Production("YARG.Menu.Overshell.KeyAction");
        private static readonly Type MicDeviceType = Production("YARG.Audio.BASS.BassMicDevice");
        private static readonly Type MicLevelType = Production("YARG.Menu.Overshell.MicLevel");
        private static readonly Type MicTapType = Production("YARG.Menu.Overshell.MicTap");
        private static readonly Type MicReadyTapsType = Production("YARG.Menu.Overshell.MicReadyTaps");
        private static readonly Type InputManagerType = Production("YARG.Input.InputManager");
        private static readonly FieldInfo GuitarLayout =
            Production("YARG.Input.Bindings.ReusableBindingSetDefaults").GetField("DefaultGamepadFiveFretGuitarGameplay");
        private static readonly Type NavigatorType = Production("YARG.Menu.Navigation.Navigator");
        private static readonly Type NavigationContextType = Production("YARG.Menu.Navigation.NavigationContext");

        private static object NewPlayer(object profile = null)
        {
            var ctor = PlayerType.GetConstructors().Single(c =>
                c.GetParameters().Length == 2 && c.GetParameters()[0].ParameterType.Name == "YargProfile");
            var deviceInfo = Activator.CreateInstance(DeviceInfoType, profile ?? new YargProfile());
            return ctor.Invoke(new[] { profile, deviceInfo });
        }

        private static object NewBand()
        {
            var game = Activator.CreateInstance(GameType);
            var rules = Activator.CreateInstance(RulesType, game);
            return Activator.CreateInstance(BandType, game, rules);
        }

        private static object AddCard(object band, object player, object joinDevice = null) =>
            Call(band, "AddPlayerCard", player, joinDevice);

        private static object AddHuman(object band) => AddCard(band, NewPlayer(new YargProfile()));

        private static object AddBot(object band) => AddCard(band, NewPlayer(new YargProfile { IsBot = true }));

        private static object SongChoiceNone() =>
            SongChoiceType.GetField("NONE", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .GetValue(null);

        private static object NewEverywhereBand()
        {
            var band = NewBand();
            Call(band, "Open", SongChoiceNone(), false);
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

        private static object SeatingOf(object band) => Get(band, "Seating");

        private static void Settle(object band) => Call(SeatingOf(band), "Settle", false);

        private static void StartCard(object card, string start, params object[] args)
        {
            var cardStart = CardStartType.GetMethod(start).Invoke(null, args);
            Call(card, "Start", cardStart);
        }

        private static object SeatCardAt(object band, int seatIndex) =>
            Get(((IEnumerable) Get(SeatingOf(band), "Seats")).Cast<object>().ElementAt(seatIndex), "Card");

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
            Settle(firstBand);

            var reopenedBand = NewBand();
            var secondCard = AddCard(reopenedBand, secondPlayer);
            var firstCard = AddCard(reopenedBand, firstPlayer);
            Call(SeatingOf(reopenedBand), "SeatAll", CardList(secondCard, firstCard));

            Assert.That(SeatPlayerAt(reopenedBand, 0), Is.SameAs(firstPlayer));
            Assert.That(SeatPlayerAt(reopenedBand, 1), Is.SameAs(secondPlayer));
        }

        [Test]
        public void SettleKeepsAtLeastFourSeatsWithOneSpare()
        {
            var band = NewBand();
            AddCard(band, NewPlayer(new YargProfile()));
            AddCard(band, NewPlayer(new YargProfile()));
            Settle(band);

            Assert.That(((ICollection) Get(SeatingOf(band), "Seats")).Count, Is.EqualTo(4));
            Assert.That(Get(SeatingOf(band), "OccupiedCount"), Is.EqualTo(2));
        }

        [Test]
        public void SettleAddsSpareSeatBeyondFourPlayers()
        {
            var band = NewBand();
            for (int i = 0; i < 4; i++)
            {
                AddCard(band, NewPlayer(new YargProfile()));
            }

            Settle(band);

            Assert.That(((ICollection) Get(SeatingOf(band), "Seats")).Count, Is.EqualTo(5));
            Assert.That(Call(SeatingOf(band), "IsSpareSeat", 4), Is.True);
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

            Settle(band);

            Assert.That(Call(SeatingOf(band), "CanMove", cards[3], 1), Is.False);
            Assert.That(Call(SeatingOf(band), "CanMove", cards[3], -1), Is.True);
            Assert.That(Call(SeatingOf(band), "CanMove", cards[0], -1), Is.False);
        }

        [Test]
        public void RemovingFocusedCardMovesFocusToNearest()
        {
            var band = NewBand();
            AddCard(band, NewPlayer(new YargProfile()));
            var second = AddCard(band, NewPlayer(new YargProfile()));
            var third = AddCard(band, NewPlayer(new YargProfile()));
            Call(SeatingOf(band), "Focus", second);
            Call(band, "RemoveCard", second);

            Assert.That(Get(SeatingOf(band), "FocusedCard"), Is.SameAs(third));
        }

        [Test]
        public void CardPhaseReadinessProjectsFromState()
        {
            var band = NewBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));

            Assert.That(Get(card, "Phase").ToString(), Is.EqualTo("Playing"));
            Assert.That(Get(card, "Readiness").ToString(), Is.EqualTo("Open"));

            StartCard(card, "Collapsed");
            Assert.That(Get(card, "IsCollapsed"), Is.True);

            Assert.That(Call(card, "TryToggleReady", true), Is.True);
            Assert.That(Get(card, "IsReady"), Is.True);
        }

        [Test]
        public void CardPickingPhaseHomesOnInstrumentScreen()
        {
            var band = NewBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));
            StartCard(card, "PickingInstrument");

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
            Call(band, "RemoveCard", second);

            var nearest = Call(SeatingOf(band), "NearestCard", 1, 1);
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
        public void BotsAloneWaitForReadyAll()
        {
            var band = NewEverywhereBand();
            AddBot(band);

            Assert.That(Get(band, "CanStart"), Is.False);
            Assert.That(Get(band, "CanStartAll"), Is.True);
        }

        [Test]
        public void SongStartsOnceHumanIsReadyWithoutReadyingBot()
        {
            var band = NewEverywhereBand();
            AddBot(band);
            var human = AddHuman(band);

            Assert.That(Get(band, "CanStart"), Is.False);

            Call(human, "TryToggleReady", true);

            Assert.That(Get(band, "CanStart"), Is.True);
        }

        [Test]
        public void ReadyAllDoesNotWaitForUnreadyHuman()
        {
            var band = NewEverywhereBand();
            AddBot(band);
            AddHuman(band);

            Assert.That(Get(band, "CanStartAll"), Is.True);
        }

        [Test]
        public void BandWaitsOnlyForLastUnreadyHuman()
        {
            var band = NewEverywhereBand();
            AddBot(band);
            var first = AddHuman(band);
            var last = AddHuman(band);

            Assert.That(Call(band, "WaitsOnlyFor", last), Is.False);

            Call(first, "TryToggleReady", true);

            Assert.That(Call(band, "WaitsOnlyFor", last), Is.True);
        }

        [Test]
        public void BandDoesNotWaitForLoneHuman()
        {
            var band = NewEverywhereBand();
            var human = AddHuman(band);

            Assert.That(Call(band, "WaitsOnlyFor", human), Is.False);

            AddBot(band);

            Assert.That(Call(band, "WaitsOnlyFor", human), Is.False);
        }

        [Test]
        public void MicTapTogglesReadyButIgnoresAQuickSecondTap()
        {
            var band = NewBand();
            OpenSong(band, SongWith(("LeadVocals", DifficultyMask.All)));
            var (singer, mic) = AddSinger(band, new MicId("Mic", 0));
            var readyTaps = Activator.CreateInstance(MicReadyTapsType, band);

            Tap(mic, decibelsAboveNoise: 25f);
            Listen(readyTaps, seconds: 0.1f, decibelsAfterTap: 0f, mic);
            Assert.That(Get(singer, "IsReady"), Is.True);

            Tap(mic, decibelsAboveNoise: 25f);
            Listen(readyTaps, seconds: 0.5f, decibelsAfterTap: 0f, mic);
            Assert.That(Get(singer, "IsReady"), Is.True);

            Tap(mic, decibelsAboveNoise: 25f);
            Listen(readyTaps, seconds: 0.1f, decibelsAfterTap: 0f, mic);
            Assert.That(Get(singer, "IsReady"), Is.False);
        }

        [TestCase(19f, false)]
        [TestCase(20f, true)]
        public void MicTapMustBeWellAboveNoiseToReady(float decibelsAboveNoise, bool ready)
        {
            var band = NewBand();
            OpenSong(band, SongWith(("LeadVocals", DifficultyMask.All)));
            var (singer, mic) = AddSinger(band, new MicId("Mic", 0));
            var readyTaps = Activator.CreateInstance(MicReadyTapsType, band);

            Tap(mic, decibelsAboveNoise);
            Listen(readyTaps, seconds: 0.1f, decibelsAfterTap: 0f, mic);

            Assert.That(Get(singer, "IsReady"), Is.EqualTo(ready));
        }

        [Test]
        public void LongSoundDoesNotReadyButATapAfterItDoes()
        {
            var band = NewBand();
            OpenSong(band, SongWith(("LeadVocals", DifficultyMask.All)));
            var (singer, mic) = AddSinger(band, new MicId("Mic", 0));
            var readyTaps = Activator.CreateInstance(MicReadyTapsType, band);

            Tap(mic, decibelsAboveNoise: 25f);
            Listen(readyTaps, seconds: 0.2f, decibelsAfterTap: 25f, mic);
            Listen(readyTaps, seconds: 0.1f, decibelsAfterTap: 0f, mic);
            Assert.That(Get(singer, "IsReady"), Is.False);

            Tap(mic, decibelsAboveNoise: 25f);
            Listen(readyTaps, seconds: 0.1f, decibelsAfterTap: 0f, mic);
            Assert.That(Get(singer, "IsReady"), Is.True);
        }

        [Test]
        public void MicTapReadiesOnlyTheLoudestSingerOnASharedAdapter()
        {
            var band = NewBand();
            OpenSong(band, SongWith(("LeadVocals", DifficultyMask.All)));
            var (other, otherMic) = AddSinger(band, new MicId("Adapter", 0));
            var (singer, mic) = AddSinger(band, new MicId("Adapter", 1));
            var readyTaps = Activator.CreateInstance(MicReadyTapsType, band);

            Tap(otherMic, decibelsAboveNoise: 25f);
            Listen(readyTaps, seconds: 0.03f, decibelsAfterTap: 0f, otherMic, mic);
            Tap(mic, decibelsAboveNoise: 35f);
            Listen(readyTaps, seconds: 0.1f, decibelsAfterTap: 0f, otherMic, mic);

            Assert.That(Get(singer, "IsReady"), Is.True);
            Assert.That(Get(other, "IsReady"), Is.False);
        }

        [Test]
        public void SongOptionsOpenOnFirstRowAfterLeavingFromALaterOne()
        {
            WithDifficultyMenu(menu =>
            {
                var rows = menu.GetComponentsInChildren(SongOptionRowType, includeInactive: true);
                var card = AddHuman(NewEverywhereBand());
                var options = Activator.CreateInstance(SongOptionsType);
                Call(options, "SetRows", OptionRows(rows[0], rows[1]));
                Call(options, "Toggle", card);
                PressOption(options, "Down");
                Call(options, "Release");

                Call(options, "SetRows", OptionRows(rows[0]));
                Call(options, "Toggle", card);

                Assert.That(Get(options, "SelectedRow"), Is.SameAs(rows[0]));
            });
        }

        [Test]
        public void SongOptionsStayWithTheirOwnerUntilTheOwnerLeaves()
        {
            WithDifficultyMenu(menu =>
            {
                var rows = menu.GetComponentsInChildren(SongOptionRowType, includeInactive: true);
                var band = NewEverywhereBand();
                var owner = AddHuman(band);
                var other = AddHuman(band);
                var options = Activator.CreateInstance(SongOptionsType);
                Call(options, "SetRows", OptionRows(rows[0]));

                Call(options, "Toggle", owner);
                Call(options, "Toggle", other);
                Assert.That(Get(options, "Owner"), Is.SameAs(owner));

                Call(options, "Toggle", owner);
                Assert.That(Get(options, "IsTaken"), Is.False);

                Call(options, "Toggle", other);
                Assert.That(Get(options, "Owner"), Is.SameAs(other));
            });
        }

        [Test]
        public void SongOptionsOnlyCloseOnPurpose()
        {
            WithDifficultyMenu(menu =>
            {
                var rows = menu.GetComponentsInChildren(SongOptionRowType, includeInactive: true);
                var card = AddHuman(NewEverywhereBand());
                var options = Activator.CreateInstance(SongOptionsType);
                Call(options, "SetRows", OptionRows(rows[0], rows[1]));
                Call(options, "Toggle", card);

                for (int press = 0; press < 3; press++)
                {
                    PressOption(options, "Down");
                }

                Assert.That(Get(options, "SelectedRow"), Is.SameAs(rows[1]));
                Assert.That(Get(options, "IsInUse"), Is.True);

                PressOption(options, "Back");
                Assert.That(Get(options, "IsInUse"), Is.False);
            });
        }

        [Test]
        public void SongOptionsAreInUseWhileTypingASpeed()
        {
            WithDifficultyMenu(menu =>
            {
                var speedRow = (Component) Get(menu.GetComponent(DifficultyMenuType), "_speedRow");
                var options = Activator.CreateInstance(SongOptionsType);
                Call(options, "SetRows", OptionRows(speedRow));
                Assert.That(Get(options, "IsInUse"), Is.False);

                SetField(Get(speedRow, "_input"), "m_AllowInput", true);

                Assert.That(Get(options, "IsInUse"), Is.True);
            });
        }

        [TestCase("1998", true)]
        [TestCase("####", false)]
        [TestCase("", false)]
        public void SongInfoChipShowsOnlyKnownDetails(string text, bool visible)
        {
            WithDifficultyMenu(menu =>
            {
                var chip = menu.GetComponentInChildren(SongInfoChipType, includeInactive: true);
                Call(chip, "Show", text, "####");

                Assert.That(chip.gameObject.activeSelf, Is.EqualTo(visible));
            });
        }

        private static void WithDifficultyMenu(Action<GameObject> test)
        {
            var menu = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/Menu/DifficultySelect/DifficultySelectMenu.prefab"));
            try
            {
                test(menu);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(menu);
            }
        }

        private static void PressOption(object options, string key) =>
            Call(options, "Press", Activator.CreateInstance(StripKeyType, ParseEnum(KeyActionType, key), null, false));

        private static object OptionRows(params Component[] rows)
        {
            var optionRows = Array.CreateInstance(SongOptionRowType, rows.Length);
            Array.Copy(rows, optionRows, rows.Length);
            return optionRows;
        }

        [Test]
        public void ReadyAllIsUnavailableWhenEveryoneSitsOut()
        {
            var band = NewEverywhereBand();
            var human = AddHuman(band);
            StartCard(human, "Locked");

            Assert.That(Call(band, "IsSittingOut", human), Is.True);
            Assert.That(Get(band, "CanStartAll"), Is.False);
        }

        [Test]
        public void ReadyAllIsUnavailableWhileCardIsInSettings()
        {
            var band = NewEverywhereBand();
            var bot = AddBot(band);
            Call(bot, "ShowScreen", ParseEnum(ScreenIdType, "Settings"), null);

            Assert.That(Get(band, "CanStartAll"), Is.False);
        }

        [Test]
        public void SittingOutCardSitsOutButNotLockedKeepsConfirm()
        {
            var band = NewEverywhereBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));
            StartCard(card, "Locked");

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
            StartCard(card, "Locked");

            Assert.That(Call(band, "IsSittingOut", card), Is.True);
            Assert.That(Get(band, "ConfirmEnabled"), Is.False);
        }

        [Test]
        public void ReadyPlayerWhoCannotPlayLosesReadyWhenControllersChange()
        {
            var card = EverywhereBandWithCard(ready: true);
            var band = BandOf(card);
            SetField(band, "_state", ParseEnum(StripModeType, "Song"));

            Call(band, "RefreshControllers");

            Assert.That(Get(card, "IsReady"), Is.False);
            Assert.That(Get(band, "IsAnyonePlaying"), Is.False);
        }

        [Test]
        public void ReadyPlayerKeepsReadyInMenusWhenControllersChange()
        {
            var card = EverywhereBandWithCard(ready: true);
            var band = BandOf(card);

            Call(band, "RefreshControllers");

            Assert.That(Get(card, "IsReady"), Is.True);
            Assert.That(Get(band, "IsAnyonePlaying"), Is.True);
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
        public void HideCollapsesExpandedCard()
        {
            var band = NewEverywhereBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));
            StartCard(card, "Playing", new object[] { null });

            Call(band, "Hide");

            Assert.That(Get(card, "IsCollapsed"), Is.True);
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
        public void MoveSeatPickCarriesItsDirection()
        {
            // A successful move saves profiles, so this covers the blocked paths only: the
            // pick's own -1 direction is used when the row gives none, and an explicit step
            // direction of -1 also refuses to move off the left end.
            var band = NewEverywhereBand();
            var card = AddCard(band, NewPlayer(new YargProfile()));
            AddCard(band, NewPlayer(new YargProfile()));

            var moveLeft = RowPickType.GetMethod("MoveSeat").Invoke(null, new object[] { -1 });
            Assert.That(Get(moveLeft, "Direction"), Is.EqualTo(-1));
            Assert.That(Get(moveLeft, "Kind").ToString(), Is.EqualTo("MoveSeat"));

            Call(card, "Pick", moveLeft, 0, false);
            Assert.That(SeatPlayerAt(band, 0), Is.SameAs(Get(card, "Player")));

            Call(card, "Pick", moveLeft, -1, false);
            Assert.That(SeatPlayerAt(band, 0), Is.SameAs(Get(card, "Player")));
        }

        [Test]
        public void MoveRejectsCardThatIsNoLongerSeated()
        {
            var band = NewBand();
            var cards = new object[4];
            for (int i = 0; i < cards.Length; i++)
            {
                cards[i] = AddCard(band, NewPlayer(new YargProfile()));
            }

            Settle(band);
            Call(band, "RemoveCard", cards[3]);

            Assert.That(Call(SeatingOf(band), "CanMove", cards[3], 1), Is.False);
            Assert.That(Call(SeatingOf(band), "Move", cards[3], 1), Is.False);
        }

        [Test]
        public void JoiningPlayersControllerIsTakenUntilUnplugged()
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            var containerType = Production("YARG.Player.PlayerContainer");
            var inputSystemType = Production("UnityEngine.InputSystem.InputSystem");
            object InContainer(string method, object argument) =>
                containerType.GetMethod(method, flags).Invoke(null, new[] { argument });

            var controller = inputSystemType
                .GetMethod("AddDevice", new[] { typeof(string), typeof(string), typeof(string) })
                .Invoke(null, new object[] { "Gamepad", "JoiningTestPad", null });
            var player = InContainer("CreatePlaceholderPlayer", new YargProfile());
            try
            {
                var deviceInfo = Get(player, "DeviceInfo");
                Call(deviceInfo, "AddSessionController", controller);
                Assert.That(InContainer("IsControllerTaken", controller), Is.True);
                Assert.That(InContainer("GetControllerUser", controller), Is.SameAs(player));

                InContainer("OnDeviceRemoved", controller);
                Assert.That(InContainer("IsControllerTaken", controller), Is.False);

                InContainer("OnDeviceAdded", controller);
                Assert.That(InContainer("GetControllerUser", controller), Is.SameAs(player));
            }
            finally
            {
                InContainer("UntrackPlaceholderPlayer", player);
                Call(player, "Dispose");
                inputSystemType.GetMethod("RemoveDevice", flags).Invoke(null, new[] { controller });
            }
        }

        private static object[] AddControllers(int count) => Enumerable.Range(0, count)
            .Select(_ => InputSystemType
                .GetMethod("AddDevice", new[] { typeof(string), typeof(string), typeof(string) })
                .Invoke(null, new object[] { "Gamepad", null, null }))
            .ToArray();

        private static void RemoveController(object controller) =>
            InputSystemType.GetMethod("RemoveDevice").Invoke(null, new[] { controller });

        private static void ForgetSeats() => SeatMemoryType
            .GetMethod("ResetStatics", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);

        private static object JoinWith(object band, object controller)
        {
            var player = NewPlayer(new YargProfile());
            ((IList) Get(Get(player, "DeviceInfo"), "Controllers")).Add(controller);
            var card = AddCard(band, player);
            Settle(band);
            return card;
        }

        private static object ClickJoin(object band, int seatIndex, object controller = null)
        {
            var player = NewPlayer(new YargProfile());
            if (controller != null)
            {
                ((IList) Get(Get(player, "DeviceInfo"), "Controllers")).Add(controller);
            }

            var card = Activator.CreateInstance(CardType, band, player, null);
            Assert.That(Call(SeatingOf(band), "SeatAt", seatIndex, card), Is.True);
            Settle(band);
            return card;
        }

        private static void Leave(object band, params object[] cards)
        {
            foreach (var card in cards)
            {
                Call(band, "RemoveCard", card);
                Settle(band);
            }
        }

        private static string Row(object band, object[] controllers)
        {
            var row = "";
            foreach (var seat in (IEnumerable) Get(SeatingOf(band), "Seats"))
            {
                var card = Get(seat, "Card");
                if (card == null)
                {
                    row += "_";
                    continue;
                }

                var held = ((IList) Get(Get(Get(card, "Player"), "DeviceInfo"), "Controllers"))
                    .Cast<object>().FirstOrDefault();
                row += held == null ? "m" : ((char) ('A' + Array.IndexOf(controllers, held))).ToString();
            }

            return row;
        }

        private static void WithControllers(int count, Action<object, object[]> test)
        {
            var controllers = AddControllers(count);
            ForgetSeats();
            try
            {
                test(NewBand(), controllers);
            }
            finally
            {
                ForgetSeats();
                foreach (var controller in controllers)
                {
                    RemoveController(controller);
                }
            }
        }

        [Test]
        public void ControllersReturnHomeInAnyJoinOrder() => WithControllers(4, (band, pads) =>
        {
            var cards = pads.Select(pad => JoinWith(band, pad)).ToArray();
            Leave(band, cards[0], cards[2]);
            Assert.That(Row(band, pads), Is.EqualTo("_B_D"));
            JoinWith(band, pads[2]);
            Assert.That(Row(band, pads), Is.EqualTo("_BCD"));
            JoinWith(band, pads[0]);
            Assert.That(Row(band, pads), Is.EqualTo("ABCD_"));
        });

        [Test]
        public void EveryPairReturnsInOrderFromAnyBandSize()
        {
            for (int count = 2; count <= 7; count++)
            {
                WithControllers(count, (unused, pads) =>
                {
                    string full = new string(Enumerable.Range(0, count).Select(i => (char) ('A' + i)).ToArray());
                    for (int first = 0; first < pads.Length; first++)
                    {
                        for (int second = 0; second < pads.Length; second++)
                        {
                            if (first == second)
                            {
                                continue;
                            }

                            foreach (bool sameOrder in new[] { true, false })
                            {
                                ForgetSeats();
                                var band = NewBand();
                                var cards = pads.Select(pad => JoinWith(band, pad)).ToArray();
                                Leave(band, cards[first], cards[second]);
                                JoinWith(band, pads[sameOrder ? first : second]);
                                JoinWith(band, pads[sameOrder ? second : first]);
                                Assert.That(Row(band, pads).TrimEnd('_'), Is.EqualTo(full),
                                    $"{first} and {second} left, same order: {sameOrder}");
                            }
                        }
                    }
                });
            }
        }

        [Test]
        public void EveryPairReturnsInOrderAroundASinger([Range(0, 4)] int singerSeat, [Values(4, 5)] int padCount) =>
            WithControllers(padCount, (unused, pads) =>
            {
                for (int first = 0; first < padCount; first++)
                {
                    for (int second = 0; second < padCount; second++)
                    {
                        if (first == second)
                        {
                            continue;
                        }

                        ForgetSeats();
                        var band = NewBand();
                        var cards = new List<object>();
                        for (int i = 0; i <= padCount; i++)
                        {
                            if (i == singerSeat)
                            {
                                AddHuman(band);
                                Settle(band);
                            }

                            if (i < padCount)
                            {
                                cards.Add(JoinWith(band, pads[i]));
                            }
                        }

                        string full = Row(band, pads);
                        Leave(band, cards[first], cards[second]);
                        JoinWith(band, pads[first]);
                        JoinWith(band, pads[second]);
                        Assert.That(Row(band, pads), Is.EqualTo(full), $"{first} then {second}");
                    }
                }
            });

        [Test]
        public void MouseJoinKeepsClickedSeatWithoutChangingTheControllersHome() => WithControllers(4, (band, pads) =>
        {
            var cards = pads.Select(pad => JoinWith(band, pad)).ToArray();
            Leave(band, cards[0], cards[2]);
            var mouse = ClickJoin(band, 2);
            var displaced = JoinWith(band, pads[2]);
            Assert.That(Row(band, pads), Is.EqualTo("CBmD_"));
            Leave(band, mouse, displaced);
            var clicked = ClickJoin(band, 0, pads[2]);
            Assert.That(Row(band, pads), Is.EqualTo("CB_D"));
            Leave(band, clicked);
            JoinWith(band, pads[2]);
            Assert.That(Row(band, pads), Is.EqualTo("_BCD"));
        });

        [Test]
        public void NewControllerAvoidsAnotherControllersHome() => WithControllers(4, (band, pads) =>
        {
            var cards = pads.Take(3).Select(pad => JoinWith(band, pad)).ToArray();
            Leave(band, cards[0]);
            JoinWith(band, pads[3]);
            Assert.That(Row(band, pads), Is.EqualTo("_BCD"));
        });

        [Test]
        public void MovingCardsMovesTheirHomes() => WithControllers(4, (band, pads) =>
        {
            var cards = pads.Select(pad => JoinWith(band, pad)).ToArray();
            Assert.That(Call(SeatingOf(band), "Move", cards[0], 1), Is.True);
            Leave(band, cards[0], cards[1]);
            JoinWith(band, pads[0]);
            JoinWith(band, pads[1]);
            Assert.That(Row(band, pads), Is.EqualTo("BACD_"));
        });

        [Test]
        public void MovingCardsInAShiftedRowKeepsTheAbsentPlayersPlace() => WithControllers(5, (band, pads) =>
        {
            var cards = pads.Select(pad => JoinWith(band, pad)).ToArray();
            Leave(band, cards[1]);
            Assert.That(Call(SeatingOf(band), "Move", cards[4], -1), Is.True);
            JoinWith(band, pads[1]);
            Assert.That(Row(band, pads), Is.EqualTo("ABCED_"));
        });

        [Test]
        public void MovingIntoAGapInAShiftedRowKeepsTheOrder() => WithControllers(6, (band, pads) =>
        {
            var cards = pads.Select(pad => JoinWith(band, pad)).ToArray();
            Leave(band, cards[0], cards[1], cards[5]);
            Assert.That(Row(band, pads), Is.EqualTo("CDE_"));
            Assert.That(Call(SeatingOf(band), "Move", cards[4], 1), Is.True);
            Settle(band);
            Assert.That(Row(band, pads), Is.EqualTo("CD_E"));
            Leave(band, cards[4]);
            JoinWith(band, pads[4]);
            Assert.That(Row(band, pads), Is.EqualTo("CDE_"));
        });

        [Test]
        public void ControllerReturnsToTheSameSideOfANewcomer() => WithControllers(6, (band, pads) =>
        {
            var cards = pads.Take(5).Select(pad => JoinWith(band, pad)).ToArray();
            Leave(band, cards[1], cards[3]);
            JoinWith(band, pads[5]);
            Assert.That(Row(band, pads), Is.EqualTo("ACFE_"));
            Leave(band, cards[4]);
            JoinWith(band, pads[4]);
            Assert.That(Row(band, pads), Is.EqualTo("ACFE_"));
            JoinWith(band, pads[3]);
            JoinWith(band, pads[1]);
            Assert.That(Row(band, pads), Is.EqualTo("ABCDFE_"));
        });

        [Test]
        public void ControllerReturnsToTheSameSideOfAMouseJoin() => WithControllers(5, (band, pads) =>
        {
            var cards = pads.Select(pad => JoinWith(band, pad)).ToArray();
            Leave(band, cards[1], cards[3]);
            ClickJoin(band, 2);
            Assert.That(Row(band, pads), Is.EqualTo("ACmE_"));
            Leave(band, cards[4]);
            JoinWith(band, pads[4]);
            Assert.That(Row(band, pads), Is.EqualTo("ACmE_"));
        });

        private static object NewPlayerWith(object controller)
        {
            var player = NewPlayer(new YargProfile());
            ((IList) Get(Get(player, "DeviceInfo"), "Controllers")).Add(controller);
            return player;
        }

        private static object Reopen(params object[] players)
        {
            var band = NewBand();
            var cards = players.Select(player => Activator.CreateInstance(CardType, band, player, null)).ToArray();
            Call(SeatingOf(band), "SeatAll", CardList(cards));
            Settle(band);
            return band;
        }

        [Test]
        public void ControllerThatRejoinsWhileClosedReturnsHomeOnReopen([Values(4, 5)] int count) =>
            WithControllers(count, (band, pads) =>
            {
                var cards = pads.Select(pad => JoinWith(band, pad)).ToArray();
                Leave(band, cards[0], cards[2]);
                var stayed = new[] { 1, 3, 4 }.Where(i => i < count).Select(i => Get(cards[i], "Player"));
                var reopened = Reopen(stayed.Append(NewPlayerWith(pads[2])).ToArray());
                Assert.That(Row(reopened, pads).Trim('_'), Is.EqualTo("ABCDE".Substring(1, count - 1)));
                JoinWith(reopened, pads[0]);
                Assert.That(Row(reopened, pads).TrimEnd('_'), Is.EqualTo("ABCDE".Substring(0, count)));
            });

        [Test]
        public void ReorderingWhileClosedIsKeptOnReopen([Values(3, 5)] int count) =>
            WithControllers(count, (band, pads) =>
            {
                var cards = pads.Select(pad => JoinWith(band, pad)).ToArray();
                var reversed = cards.Select(card => Get(card, "Player")).Reverse().ToArray();
                var players = Array.CreateInstance(PlayerType, count);
                Array.Copy(reversed, players, count);
                var flags = BindingFlags.Public | BindingFlags.Static;
                SeatMemoryType.GetMethod("ClearSeats", flags).Invoke(null, null);
                SeatMemoryType.GetMethod("ReorderHomes", flags).Invoke(null, new object[] { players });
                var reopened = Reopen(reversed);
                Assert.That(Row(reopened, pads).TrimEnd('_'), Is.EqualTo("EDCBA".Substring(5 - count)));
            });

        [Test]
        public void ReconnectedControllerKeepsItsHome() => WithControllers(3, (band, pads) =>
        {
            var cards = pads.Take(2).Select(pad => JoinWith(band, pad)).ToArray();
            Leave(band, cards[0], cards[1]);
            RemoveController(pads[1]);
            JoinWith(band, pads[2]);
            Assert.That(Row(band, pads), Is.EqualTo("_C__"));
        });

        private static object SongWith(params (string Part, DifficultyMask Difficulties)[] charts)
        {
            object parts = AvailableParts.Default;
            foreach (var (part, difficulties) in charts)
            {
                typeof(AvailableParts).GetField(part)
                    .SetValue(parts, new PartValues { Difficulties = difficulties });
            }

            var song = FormatterServices.GetUninitializedObject(Production("YARG.Core.Song.UnpackedIniEntry"));
            typeof(SongEntry).GetField("_parts", INSTANCE).SetValue(song, parts);
            return song;
        }

        private static void OpenSong(object band, object song)
        {
            var songs = new List<SongEntry> { (SongEntry) song };
            var choice = Activator.CreateInstance(SongChoiceType, songs, song, false);
            SetField(band, "_state", ParseEnum(StripModeType, "Song"));
            SetField(band, "_songs", choice);
            SetField(band, "_songInstruments", Call(Get(band, "Rules"), "SongInstruments", choice));
        }

        private static object AddGuitarist(object band, Instrument instrument, object controller)
        {
            var player = NewPlayer(new YargProfile
            {
                GameMode = GameMode.FiveFretGuitar,
                CurrentInstrument = instrument,
                PreferredInstrument = instrument,
            });
            var buttonLayouts = (IDictionary) Get(Get(player, "DeviceInfo"), "_preferredBindsByContext");
            var context = Activator.CreateInstance(
                buttonLayouts.GetType().GetGenericArguments()[0],
                GameMode.FiveFretGuitar,
                ParseEnum(Production("YARG.Menu.ProfileList.ControllerFamily"), "Gamepad"));
            buttonLayouts[context] = GuitarLayout.GetValue(null);
            if (controller != null)
            {
                ControllersOf(player).Add(controller);
            }

            return AddCard(band, player);
        }

        private static (object Card, object Mic) AddSinger(object band, MicId micId)
        {
            var device = FormatterServices.GetUninitializedObject(MicDeviceType);
            GC.SuppressFinalize(device);
            SetField(device, "<Id>k__BackingField", micId);
            var player = NewPlayer(new YargProfile
            {
                GameMode = GameMode.Vocals,
                CurrentInstrument = Instrument.Vocals,
                PreferredInstrument = Instrument.Vocals,
            });
            ((IList) Get(Get(player, "DeviceInfo"), "Microphones")).Add(device);
            var mic = MicLevelType.GetConstructors().Single().Invoke(new[] { null, device });
            return (AddCard(band, player), mic);
        }

        private static void Tap(object mic, float decibelsAboveNoise)
        {
            SetField(mic, "_noiseFloor", 0f);
            SetField(mic, "<Decibels>k__BackingField", decibelsAboveNoise);
            SetField(mic, "<RecentPeak>k__BackingField", decibelsAboveNoise);
            SetField(mic, "<LastTap>k__BackingField", ParseEnum(MicTapType, "Tap"));
        }

        private static void Listen(object readyTaps, float seconds, float decibelsAfterTap, params object[] mics)
        {
            var levels = Array.CreateInstance(MicLevelType, mics.Length);
            Array.Copy(mics, levels, mics.Length);
            Call(readyTaps, "Update", levels, 0f, 0f);
            foreach (var mic in mics)
            {
                SetField(mic, "<LastTap>k__BackingField", ParseEnum(MicTapType, "None"));
                SetField(mic, "<Decibels>k__BackingField", decibelsAfterTap);
            }

            Call(readyTaps, "Update", levels, 0f, seconds);
        }

        private static IList ControllersOf(object player) => (IList) Get(Get(player, "DeviceInfo"), "Controllers");

        private static void WithStrip(Action<object, object> test)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Menu/Overshell/Overshell.prefab");
            var overshell = UnityEngine.Object.Instantiate(prefab);
            var strip = overshell.GetComponentInChildren(StripType, includeInactive: true);
            var view = Get(strip, "_strip");
            Call(view, "Awake");
            Call(strip, "Awake");
            Call(view, "UnsubscribeBand");
            SetField(Get(strip, "_band"), "CardsChanged", null);
            try
            {
                test(strip, Get(strip, "_band"));
            }
            finally
            {
                Call(strip, "OnDestroy");
                UnityEngine.Object.DestroyImmediate(overshell);
            }
        }

        private static void AnnounceController(object strip, string deviceEvent, object controller)
        {
            var listeners = InputManagerType.GetField(deviceEvent, BindingFlags.NonPublic | BindingFlags.Static);
            var otherListeners = listeners.GetValue(null);
            listeners.SetValue(null, null);
            Call(strip, "Subscribe");
            try
            {
                ((Delegate) listeners.GetValue(null))?.DynamicInvoke(controller);
            }
            finally
            {
                Call(strip, "Unsubscribe");
                listeners.SetValue(null, otherListeners);
            }
        }

        [Test]
        public void PluggingBackInOnlyOffersPartsTheSongHas() => WithControllers(1, (_, pads) =>
            WithStrip((strip, band) =>
            {
                OpenSong(band, SongWith(("FiveFretGuitar", DifficultyMask.All)));
                var card = AddGuitarist(band, Instrument.FiveFretRhythm, controller: null);
                Assert.That(Call(band, "IsSittingOut", card), Is.True);

                ControllersOf(Get(card, "Player")).Add(pads[0]);
                AnnounceController(strip, "DeviceAdded", pads[0]);

                Assert.That(Get(card, "Phase").ToString(), Is.EqualTo("PickingInstrument"));
                Assert.That(Call(Get(band, "Rules"), "PickerOptions", card),
                    Is.EqualTo(new[] { Instrument.FiveFretGuitar }));
            }));

        [TestCase(true)]
        [TestCase(false)]
        public void ReadyPlayerSitsOutOnlyWhenTheirOwnControllerIsUnplugged(bool ownController) =>
            WithControllers(2, (_, pads) => WithStrip((strip, band) =>
            {
                OpenSong(band, SongWith(("FiveFretGuitar", DifficultyMask.All)));
                var card = AddGuitarist(band, Instrument.FiveFretGuitar, pads[0]);
                Call(card, "TryToggleReady", true);

                var unplugged = ownController ? pads[0] : pads[1];
                ControllersOf(Get(card, "Player")).Remove(unplugged);
                AnnounceController(strip, "DeviceRemoved", unplugged);

                Assert.That(Get(card, "IsReady"), Is.EqualTo(!ownController));
                Assert.That(Call(band, "IsSittingOut", card), Is.EqualTo(ownController));
            }));

        [TestCase(true)]
        [TestCase(false)]
        public void SongOnlyStartsIfSomeoneIsStillPlayingWhenTheCardsHaveSlidAway(bool unplugged) =>
            WithControllers(1, (_, pads) => WithStrip((strip, band) =>
            {
                bool songStarted = false;
                Action startSong = () => songStarted = true;
                var openSongType = StripType.GetNestedType("OpenSongActions", BindingFlags.NonPublic);
                SetField(strip, "_openSong", Activator.CreateInstance(openSongType, startSong, null));
                OpenSong(band, SongWith(("FiveFretGuitar", DifficultyMask.All)));
                var card = AddGuitarist(band, Instrument.FiveFretGuitar, pads[0]);
                Call(card, "TryToggleReady", true);
                Call(band, "BeginSongStart");

                if (unplugged)
                {
                    ControllersOf(Get(card, "Player")).Clear();
                }

                Call(strip, "OnStripSlidOut");

                Assert.That(songStarted, Is.EqualTo(!unplugged));
                Assert.That(Get(band, "IsSongStarting"), Is.EqualTo(!unplugged));
                Assert.That(Get(card, "IsReady"), Is.EqualTo(!unplugged));
            }));

        [Test]
        public void OpenCardKeepsItsPlayersButtonsFromTheMenuBehindIt(
            [Values(MenuAction.Left, MenuAction.Right, MenuAction.Yellow, MenuAction.Blue, MenuAction.Orange)]
            MenuAction button,
            [Values] bool cardOpen) => WithStrip((strip, band) =>
        {
            Call(band, "Open", SongChoiceNone(), false);
            var card = AddHuman(band);
            StartCard(card, cardOpen ? "Playing" : "Collapsed", cardOpen ? new object[] { null } : new object[0]);

            var player = Get(card, "Player");
            Assert.That(PressInMenu(strip, button, player), Is.EqualTo(cardOpen));
            Assert.That(PressInMenu(strip, button, NewPlayer(new YargProfile())), Is.False);
        });

        private static object PressInMenu(object strip, MenuAction button, object player)
        {
            var instance = NavigatorType.BaseType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
            var oldNavigator = instance.GetValue(null);
            var host = new GameObject("TestNavigator");
            host.SetActive(false);
            var navigator = host.AddComponent(NavigatorType);
            instance.SetValue(null, navigator);
            var input = Get(strip, "_input");
            try
            {
                var handler = Delegate.CreateDelegate(
                    input.GetType().GetMethod("InstallMenuInterceptor").GetParameters()[0].ParameterType,
                    strip,
                    StripType.GetMethod("HandleMenuKey", INSTANCE));
                Call(input, "InstallMenuInterceptor", handler);
                var press = Activator.CreateInstance(NavigationContextType, button, player, false);
                return Call(navigator, "TryIntercept", press);
            }
            finally
            {
                Call(input, "Remove");
                instance.SetValue(null, oldNavigator);
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void SetlistOnlyOffersInstrumentsWithADifficultyEverySongHas()
        {
            var expertGuitar = SongWith(
                ("FiveFretGuitar", DifficultyMask.Expert),
                ("FiveFretBass", DifficultyMask.Expert | DifficultyMask.Hard));
            var easyGuitar = SongWith(
                ("FiveFretGuitar", DifficultyMask.Easy),
                ("FiveFretBass", DifficultyMask.Hard | DifficultyMask.Easy));
            var setlist = new List<SongEntry> { (SongEntry) expertGuitar, (SongEntry) easyGuitar };
            var choice = Activator.CreateInstance(SongChoiceType, setlist, expertGuitar, false);

            var offered = Call(Get(NewBand(), "Rules"), "SongInstruments", choice);

            Assert.That(offered, Is.EqualTo(new[] { Instrument.FiveFretBass }));
        }

        [Test]
        public void OpenInputModeListUpdatesWhenAMicrophoneIsPluggedIn()
        {
            var band = NewEverywhereBand();
            var card = AddGuitarist(band, Instrument.FiveFretGuitar, controller: null);
            Call(card, "ShowScreen", ParseEnum(ScreenIdType, "InputMode"), null);
            int updates = 0;
            OnChanged(card, () => updates++);

            Call(band, "RefreshMicrophones");

            Assert.That(updates, Is.EqualTo(1));
        }

        private static object CardChangingProfile(object band)
        {
            var card = AddHuman(band);
            Call(card, "ShowScreen", ParseEnum(ScreenIdType, "Settings"), null);
            Call(card, "ShowScreen", ParseEnum(ScreenIdType, "ProfilePicker"), null);
            return card;
        }

        [Test]
        public void BackingOutOfChangeProfileReturnsToSettings()
        {
            var band = NewEverywhereBand();
            var card = CardChangingProfile(band);
            var player = Get(card, "Player");

            Call(card, "Back");

            Assert.That(Get(card, "Screen").ToString(), Is.EqualTo("Settings"));
            Assert.That(Call(band, "CardFor", player), Is.SameAs(card));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ChangingToTheSameProfileReturnsToSettings(bool fromBotList)
        {
            var band = NewEverywhereBand();
            var card = CardChangingProfile(band);
            var player = Get(card, "Player");
            if (fromBotList)
            {
                Call(card, "ShowScreen", ParseEnum(ScreenIdType, "BotPicker"), null);
            }

            Call(card, "PickProfile", Get(player, "Profile"));

            Assert.That(Get(card, "Screen").ToString(), Is.EqualTo("Settings"));
            Assert.That(Get(card, "Player"), Is.SameAs(player));
        }

        [Test]
        public void SongWaitsWhileAPlayerIsChangingProfile()
        {
            var band = NewEverywhereBand();
            Call(AddHuman(band), "TryToggleReady", true);
            Assert.That(Get(band, "CanStart"), Is.True);

            CardChangingProfile(band);

            Assert.That(Get(band, "CanStart"), Is.False);
        }

        [Test]
        public void SittingOutASongEndsWhenTheMenusReopen()
        {
            var playersField = Production("YARG.Player.PlayerContainer")
                .GetField("_players", BindingFlags.NonPublic | BindingFlags.Static);
            var players = (IList) playersField.GetValue(null);
            var player = NewPlayer(new YargProfile());
            var sittingOut = PlayerType.GetField("SittingOut");
            sittingOut.SetValue(player, true);
            players.Add(player);
            try
            {
                NewEverywhereBand();

                Assert.That(sittingOut.GetValue(player), Is.False);
            }
            finally
            {
                players.Remove(player);
                ForgetSeats();
            }
        }

        private static void OnChanged(object card, Action action)
        {
            var changed = CardType.GetEvent("Changed");
            var parameters = changed.EventHandlerType.GetGenericArguments().Select(Expression.Parameter).ToArray();
            var body = Expression.Invoke(Expression.Constant(action));
            changed.AddEventHandler(card, Expression.Lambda(changed.EventHandlerType, body, parameters).Compile());
        }

        // The game's scripts are in the predefined assembly, which a test assembly cannot reference
        private static Type Production(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name)).First(type => type != null);
    }
}
