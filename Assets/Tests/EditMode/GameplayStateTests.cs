using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Input;
using YARG.Core.Replays;
using static YARG.Tests.EditMode.ProductionObjects;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Pausing, practice, highway menu and venue seeking rules that span several gameplay objects.
    /// </summary>
    public class GameplayStateTests
    {
        private const string DIALOG_MANAGER = "YARG.Menu.Persistent.DialogManager";

        private GameObject _host;
        private TemporarySettings _settings;
        private object _previousDialogManager;

        [SetUp]
        public void SetUp()
        {
            _host = new GameObject("Gameplay state test");
            _host.SetActive(false);

            _settings = new TemporarySettings();

            _previousDialogManager = GetMember(Find(DIALOG_MANAGER), "Instance");
            SetMember(Find(DIALOG_MANAGER), "Instance", NewComponent(DIALOG_MANAGER));
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var behaviour in _host.GetComponentsInChildren(Find("YARG.Gameplay.GameplayBehaviour"), includeInactive: true))
            {
                SetMember(behaviour, "GameManager", null);
            }

            SetMember(Find(DIALOG_MANAGER), "Instance", _previousDialogManager);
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
            var (manager, hud, runner) = PausedHudEditing();

            if (didMenuHandlePressFirst)
            {
                Call(manager, "SetEditHUD", false);
            }

            Call(manager, "TogglePause");

            Assert.That(GetMember(hud, "EditMode"), Is.False);
            Assert.That(GetMember(runner, "Paused"), Is.True);
        }

        [Test]
        public void OpenDialogKeepsHudEditingOpenWhenPauseIsPressed()
        {
            var (manager, hud, runner) = PausedHudEditing();
            var dialogs = GetMember(Find(DIALOG_MANAGER), "Instance");
            SetMember(dialogs, "_currentDialog", NewComponent("YARG.Menu.Dialogs.MessageDialog"));

            Call(manager, "TogglePause");

            Assert.That(GetMember(hud, "EditMode"), Is.True);
            Assert.That(GetMember(runner, "Paused"), Is.True);
        }

        [Test]
        public void ElementCountsAsMovedDuringItsFirstDrag()
        {
            var hud = NewComponent("YARG.Gameplay.HUD.DraggableHudManager");
            var element = NewComponent("YARG.Gameplay.HUD.DraggableHudElement");
            SetMember(element, "_manager", hud);
            SetMember(element, "_draggableElementName", "highwayTrack");
            Assert.That(GetMember(element, "HasCustomPosition"), Is.False);

            Call(element, "BeginDrag", new object[] { null });

            Assert.That(GetMember(element, "HasCustomPosition"), Is.True);
        }

        [Test]
        public void OpeningSettingsInThePauseMenuHighlightsTheFirstRow()
        {
            var menu = NewComponent("YARG.Gameplay.HUD.QuickSettings");
            FillEmptyComponents(menu);
            var panel = new GameObject("Settings panel");
            panel.transform.SetParent(menu.transform);
            panel.SetActive(false);
            SetMember(menu, "_subSettingsObject", panel);

            var backButton = (Transform) GetMember(menu, "_subSettingsBackButton");
            var row = backButton.gameObject.AddComponent(Find("YARG.Menu.Navigation.NavigatableButton"));
            var highlight = new GameObject("Highlight");
            highlight.transform.SetParent(backButton);
            SetMember(row, "_selectedVisual", highlight);
            backButton.SetParent(panel.transform);
            backButton.gameObject.SetActive(true);
            menu.gameObject.SetActive(true);
            _host.SetActive(true);

            Call(menu, "OpenSubSettings", new List<string>(), null);

            Assert.That(GetMember(row, "Selected"), Is.True);
        }

        [TestCase(false, false, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        public void PauseMenuOffersNoFailOnlyWhereItWorks(bool isPractice, bool isReplay, bool isOffered)
        {
            var manager = NewComponent("YARG.Gameplay.GameManager");
            SetMember(manager, "_players",
                Activator.CreateInstance(typeof(List<>).MakeGenericType(Find("YARG.Gameplay.Player.BasePlayer"))));
            SetMember(manager, "IsPractice", isPractice);
            SetMember(manager, "ReplayInfo",
                isReplay ? FormatterServices.GetUninitializedObject(typeof(ReplayInfo)) : null);
            var menu = NewComponent("YARG.Gameplay.HUD.QuickSettings");
            FillEmptyComponents(menu);
            SetMember(menu, "GameManager", manager);
            var noFail = NewComponent("TMPro.TextMeshProUGUI").gameObject;
            var venue = NewComponent("TMPro.TextMeshProUGUI").gameObject;
            SetMember(menu, "_editHudButton", NewComponent("UnityEngine.CanvasGroup").gameObject);
            SetMember(menu, "_noFailButton", noFail);
            SetMember(menu, "_venuePostProcessingButton", venue);
            noFail.SetActive(true);
            venue.SetActive(true);
            _host.SetActive(true);

            Call(menu, "OnSongStarted");

            Assert.That(noFail.activeSelf, Is.EqualTo(isOffered));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ChangingNoFailShowsTheFailMeterOnlyOutsidePractice(bool isPractice)
        {
            var manager = NewComponent("YARG.Gameplay.GameManager");
            SetMember(manager, "IsPractice", isPractice);
            var meter = InitializedFailMeter(manager);
            SetMember(manager, "_failMeter", meter);
            meter.gameObject.SetActive(false);

            Call(manager, "OnNoFailModeChanged", Enum.Parse(Find("YARG.Gameplay.HUD.NoFailMode"), "On"));

            Assert.That(meter.gameObject.activeSelf, Is.EqualTo(!isPractice));
        }

        [Test]
        public void HiddenFailMeterReturnsToWhereThePlayerMovedIt()
        {
            SetSetting(_settings.Current, "NoFail", "NoMeter");
            var manager = NewComponent("YARG.Gameplay.GameManager");
            var meter = InitializedFailMeter(manager);
            SetMember(manager, "_failMeter", meter);
            Assert.That(meter.gameObject.activeSelf, Is.False);

            Call(meter, "SetOffset", new Vector2(2f, -1.5f));
            var movedPosition = meter.transform.position;

            Call(manager, "OnNoFailModeChanged", Enum.Parse(Find("YARG.Gameplay.HUD.NoFailMode"), "On"));

            Assert.That(meter.gameObject.activeSelf, Is.True);
            Assert.That(meter.transform.position, Is.EqualTo(movedPosition));
        }

        [Test]
        public void EnablingFailMeterWhilePausedBringsEditTargetOnscreen()
        {
            SetSetting(_settings.Current, "NoFail", "NoMeter");
            var (manager, _, meter, draggable, editTarget, targetRect) = CreateFailMeterEditSetup();

            Call(draggable, "OnSongStarted");
            Call(editTarget, "OnSongStarted");
            Assert.That(targetRect.anchoredPosition, Is.EqualTo(new Vector2(-10000f, -10000f)));

            Call(manager, "OnNoFailModeChanged", Enum.Parse(Find("YARG.Gameplay.HUD.NoFailMode"), "On"));
            Call(draggable, "OnEditModeChanged", true);

            Assert.That(targetRect.anchoredPosition, Is.Not.EqualTo(new Vector2(-10000f, -10000f)));
        }

        [Test]
        public void FailMeterEditTargetAppliesSavedTransformWithoutTrackView()
        {
            var (_, hud, meter, draggable, editTarget, _) = CreateFailMeterEditSetup();
            var profile = GetMember(hud, "PositionProfile");
            Call(profile, "SaveElementPosition", "failMeter", new Vector2(120f, -60f));
            Call(profile, "SaveElementScale", "failMeter", 1.35f);
            var defaultPosition = meter.transform.position;

            Call(draggable, "OnSongStarted");
            Call(editTarget, "OnSongStarted");

            Assert.That(meter.transform.localScale, Is.EqualTo(Vector3.one * 1.35f));
            Assert.That(meter.transform.position, Is.Not.EqualTo(defaultPosition));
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

        private (Component manager, Component hud, object runner) PausedHudEditing()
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
            return (manager, hud, runner);
        }

        private Component InitializedFailMeter(Component manager)
        {
            var engines = new EngineManager();
            SetMember(manager, "EngineManager", engines);
            SetMember(manager, "_players",
                Activator.CreateInstance(typeof(List<>).MakeGenericType(Find("YARG.Gameplay.Player.BasePlayer"))));
            var meter = NewComponent("YARG.Gameplay.HUD.FailMeter");
            Call(meter, "Initialize", engines, manager);
            return meter;
        }

        private (Component manager, Component hud, Component meter, Component draggable, Component editTarget, RectTransform targetRect)
            CreateFailMeterEditSetup()
        {
            var manager = NewComponent("YARG.Gameplay.GameManager");
            var meter = InitializedFailMeter(manager);
            SetMember(manager, "_failMeter", meter);

            var hud = NewComponent("YARG.Gameplay.HUD.DraggableHudManager");

            var canvasGo = new GameObject("Canvas");
            canvasGo.transform.SetParent(_host.transform);
            canvasGo.AddComponent<Canvas>();

            var parentGo = new GameObject("Tracks View Manager", typeof(RectTransform));
            parentGo.transform.SetParent(canvasGo.transform, false);
            var parentRect = parentGo.GetComponent<RectTransform>();
            parentRect.sizeDelta = new Vector2(1920f, 1080f);

            var displayPrefabGo = new GameObject("DraggingDisplay");
            displayPrefabGo.transform.SetParent(_host.transform, false);
            displayPrefabGo.SetActive(false);
            var displayPrefab = displayPrefabGo.AddComponent(Find("YARG.Gameplay.HUD.DraggingDisplay"));
            FillEmptyComponents(displayPrefab);
            var buttonsGo = new GameObject("Buttons");
            buttonsGo.transform.SetParent(displayPrefabGo.transform, false);
            SetMember(displayPrefab, "_buttonContainer", buttonsGo);

            var targetGo = new GameObject("Fail Meter Edit Target", typeof(RectTransform));
            targetGo.SetActive(false);
            targetGo.transform.SetParent(parentGo.transform, false);
            var targetRect = targetGo.GetComponent<RectTransform>();
            targetRect.anchoredPosition = new Vector2(-10000f, -10000f);
            var draggable = targetGo.AddComponent(Find("YARG.Gameplay.HUD.DraggableHudElement"));
            SetMember(draggable, "GameManager", manager);
            SetMember(draggable, "_draggableElementName", "failMeter");
            SetMember(draggable, "_allowScaling", true);
            SetMember(draggable, "_onEditModeChanged", new UnityEngine.Events.UnityEvent<bool>());
            SetMember(draggable, "_draggingDisplayPrefab", displayPrefab);

            var editTarget = targetGo.AddComponent(Find("YARG.Gameplay.HUD.FailMeterEditTarget"));
            SetMember(editTarget, "GameManager", manager);
            SetMember(editTarget, "_failMeter", meter);

            // Activate host so meter.gameObject.activeInHierarchy reflects activeSelf and Canvas is active.
            _host.SetActive(true);
            Call(draggable, "GameplayAwake");
            SetMember(draggable, "_manager", hud);
            Call(editTarget, "GameplayAwake");

            return (manager, hud, meter, draggable, editTarget, targetRect);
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
