using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using YARG.Core.Chart;
using YARG.Core.Input;
using static YARG.Tests.EditMode.ProductionObjects;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Pausing, practice, highway menu and venue seeking rules that span several gameplay objects.
    /// </summary>
    public class GameplayStateTests
    {
        private GameObject _host;
        private TemporarySettings _settings;

        [SetUp]
        public void SetUp()
        {
            _host = new GameObject("Gameplay state test");
            _host.SetActive(false);

            _settings = new TemporarySettings();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var behaviour in _host.GetComponentsInChildren(Find("YARG.Gameplay.GameplayBehaviour"), includeInactive: true))
            {
                SetMember(behaviour, "GameManager", null);
            }

            UnityEngine.Object.DestroyImmediate(_host);
            _settings.Dispose();
        }

        [Test]
        public void SongThatWasPausedStaysPausedWhenAForcedPauseEnds()
        {
            var runner = PausedSongRunner();

            Call(runner, "OverridePause");
            var isPlaying = Call(runner, "OverrideResume");

            Assert.That(isPlaying, Is.False);
            Assert.That(GetMember(runner, "Paused"), Is.True);
        }

        [TestCase("YARG.Gameplay.Player.FiveFretGuitarPlayer", (int) GuitarAction.StarPower)]
        [TestCase("YARG.Assets.Script.Gameplay.Player.FiveLaneKeysPlayer", (int) ProKeysAction.StarPower)]
        [TestCase("YARG.Gameplay.Player.ProKeysPlayer", (int) ProKeysAction.StarPower)]
        public void PracticeStarPowerFollowsItsSetting(string playerType, int starPowerAction)
        {
            var manager = NewComponent("YARG.Gameplay.GameManager");
            SetMember(manager, "IsPractice", true);
            var player = NewComponent(playerType);
            SetMember(player, "GameManager", manager);
            var press = new GameInput(0, starPowerAction, true);

            SetSetting(_settings.Current, "EnablePracticeSP", false);
            Assert.That(Call(player, "InterceptInput", press), Is.True);

            SetSetting(_settings.Current, "EnablePracticeSP", true);
            Assert.That(Call(player, "InterceptInput", press), Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PressThatLeavesHudEditingKeepsTheSongPaused(bool didMenuHandlePressFirst)
        {
            var hud = NewComponent("YARG.Gameplay.HUD.DraggableHudManager");
            SetMember(hud, "EditMode", true);
            SetMember(hud, "_draggableElements",
                Activator.CreateInstance(typeof(List<>).MakeGenericType(Find("YARG.Gameplay.HUD.DraggableHudElement"))));
            var manager = NewComponent("YARG.Gameplay.GameManager");
            var runner = PausedSongRunner();
            SetMember(manager, "_draggableHud", hud);
            SetMember(manager, "_pauseMenu", NewComponent("YARG.Gameplay.HUD.PauseMenuManager"));
            SetMember(manager, "_songRunner", runner);

            if (didMenuHandlePressFirst)
            {
                Call(manager, "SetEditHUD", false);
            }

            Call(manager, "TogglePause");

            Assert.That(GetMember(hud, "EditMode"), Is.False);
            Assert.That(GetMember(runner, "Paused"), Is.True);
        }

        [Test]
        public void ResettingTheTrackEndsTheSoloThatHidNotifications()
        {
            var track = NewComponent("YARG.Gameplay.HUD.TrackView");
            FillEmptyComponents(track);
            foreach (var part in new[] { "_soloBox", "_textNotifications", "_countdownDisplay" })
            {
                FillEmptyComponents((Component) GetMember(track, part));
            }

            SetMember(track, "_isSoloActive", true);
            SetMember(track, "_isUnisonActive", true);
            SetMember(track, "_isCodaActive", true);
            Call(track, "ForceReset");
            Call(track, "UpdateTextNotificationStatus");

            var notifications = GetMember(track, "_textNotifications");
            var container = (Component) GetMember(notifications, "_containerRect");
            Assert.That(container.gameObject.activeSelf, Is.True);
        }

        [TestCase(0, 1f)]
        [TestCase(9, 0f)]
        public void BestPracticeAccuracyOnlyCountsWholeRuns(int notesPassedAtSpeedChange, float expectedBest)
        {
            var hud = NewComponent("YARG.Gameplay.HUD.PracticeHud");
            FillEmptyComponents(hud);
            SetMember(hud, "_sections", Array.Empty<Section>());
            SetMember(hud, "_offsetNotesPassed", notesPassedAtSpeedChange);
            SetMember(hud, "_percentHit", 1f);

            Call(hud, "ResetPractice");
            Assert.That(GetMember(hud, "_bestPercentHit"), Is.EqualTo(expectedBest));

            SetMember(hud, "_percentHit", 1f);
            Call(hud, "ResetPractice");
            Assert.That(GetMember(hud, "_bestPercentHit"), Is.EqualTo(1f));
        }

        [TestCase("HideImmediate")]
        [TestCase("OnDisable")]
        public void HidingAnOpenPlayerMenuStopsCountingIt(string hide)
        {
            var menu = NewComponent("YARG.Gameplay.HUD.TrackPlayerMenu");
            SetMember(menu, "_panel", menu.gameObject.AddComponent<RectTransform>());
            SetMember(menu, "IsOpen", true);
            SetMember(menu.GetType(), "openCount", 1);

            try
            {
                Call(menu, hide);
                Assert.That(GetMember(menu.GetType(), "openCount"), Is.Zero);

                Call(menu, hide);
                Assert.That(GetMember(menu.GetType(), "openCount"), Is.Zero);
            }
            finally
            {
                SetMember(menu.GetType(), "openCount", 0);
            }
        }

        [Test]
        public void SeekingTheVenueRestoresTheLookWithoutReplayingMoments()
        {
            var queue = Activator.CreateInstance(Find("YARG.Venue.AnimatorCommandQueue"));
            var hashes = FormatterServices.GetUninitializedObject(Find("YARG.Venue.VenueHashLibrary"));
            var commandType = Find("YARG.Venue.AnimatorCommand");
            var pendingOffs = Activator.CreateInstance(typeof(List<>).MakeGenericType(commandType));
            var animator = _host.AddComponent<Animator>();
            var played = new List<string>();

            foreach (var time in new[] { 1.0, 5.0, 9.0 })
            {
                Action onLook = () => played.Add($"look {time}");
                Action onMoment = () => played.Add($"moment {time}");
                Call(queue, "Add", commandType.GetMethod("Cue").Invoke(null, new object[] { time, animator, 0, onLook }));
                var trigger = commandType.GetMethod("Trigger",
                    new[] { typeof(double), typeof(Animator), typeof(Action), typeof(int) });
                Call(queue, "Add", trigger.Invoke(null, new object[] { time, animator, onMoment, 0 }));
            }

            Call(queue, "Flush", 10.0, pendingOffs, hashes);
            played.Clear();

            Call(queue, "Seek", 6.0, hashes);
            Assert.That(played, Is.EqualTo(new[] { "look 5" }));

            Call(queue, "Flush", 10.0, pendingOffs, hashes);
            Assert.That(played, Is.EquivalentTo(new[] { "look 5", "look 9", "moment 9" }));
        }

        [TestCase(0.0, 0)]
        [TestCase(5.0, 2)]
        [TestCase(20.0, 3)]
        public void SeekingMovesStageEffectsToThatPointInTheSong(double time, int expectedNextEvent)
        {
            var stage = NewComponent("YARG.Venue.Stage.StageManager");
            SetMember(stage, "_stageEvents", new List<StageEffectEvent>
            {
                new(StageEffect.FogOn, VenueEventFlags.None, 1, 480),
                new(StageEffect.BonusFx, VenueEventFlags.None, 4, 960),
                new(StageEffect.FogOff, VenueEventFlags.None, 9, 1440),
            });
            SetMember(stage, "_stageEventIndex", 3);

            Call(stage, "ResetTime", time);

            Assert.That(GetMember(stage, "_stageEventIndex"), Is.EqualTo(expectedNextEvent));
        }

        private Component NewComponent(string typeName)
        {
            var child = new GameObject(typeName);
            child.SetActive(false);
            child.transform.SetParent(_host.transform);
            return child.AddComponent(Find(typeName));
        }

        private static object PausedSongRunner()
        {
            var runner = FormatterServices.GetUninitializedObject(Find("YARG.Playback.SongRunner"));
            SetMember(runner, "Paused", true);
            GC.SuppressFinalize(runner);
            return runner;
        }
    }
}
