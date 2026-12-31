using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Song;
using static YARG.Tests.EditMode.ProductionObjects;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Menu labels, saved presets, cached scores and settings that must stay valid after a change.
    /// </summary>
    public class MenuAndSettingsTests
    {
        [Serializable]
        private class Language
        {
            public MenuTexts Menu;
        }

        [Serializable]
        private class MenuTexts
        {
            public MainMenuTexts Main;
        }

        [Serializable]
        private class MainMenuTexts
        {
            public ModeNames Options;
        }

        [Serializable]
        private class ModeNames
        {
            public string Quickplay;
            public string Practice;
        }

        [Serializable]
        private class SavedPreset
        {
            public string Name;
        }

        private GameObject _host;
        private TemporarySettings _settings;

        [SetUp]
        public void SetUp()
        {
            _host = new GameObject("Menu and settings test");
            _host.SetActive(false);

            _settings = new TemporarySettings();
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_host);
            _settings.Dispose();
        }

        [Test]
        public void EveryDifficultySelectHeaderHasEnglishText()
        {
            var english = JsonUtility.FromJson<Language>(File.ReadAllText(
                Path.Combine(Application.streamingAssetsPath, "lang", "en-US.json")));

            Assert.That(english.Menu.Main.Options.Quickplay, Is.Not.Empty);
            Assert.That(english.Menu.Main.Options.Practice, Is.EqualTo("Practice"));
        }

        [TestCase(MenuAction.Up, 512)]
        [TestCase(MenuAction.Down, 1)]
        public void DmxChannelStopsAtItsLimits(MenuAction direction, int limit)
        {
            var visual = _host.AddComponent(Find("YARG.Menu.Settings.Visuals.DMXChannelsSettingVisual"));
            var setting = Activator.CreateInstance(
                Find("YARG.Settings.Types.DMXChannelsSetting"), new[] { limit }, null);
            SetMember(visual, "Setting", setting);
            Assert.That(GetMember(setting, direction == MenuAction.Up ? "Max" : "Min"), Is.EqualTo(limit));

            var inputFieldType = Find("TMPro.TMP_InputField");
            var inputFields = Array.CreateInstance(inputFieldType, 1);
            inputFields.SetValue(_host.AddComponent(inputFieldType), 0);
            SetMember(visual, "_inputField", inputFields);

            var scheme = Call(visual, "GetNavigationScheme");
            var entry = ((IEnumerable) GetMember(scheme, "Entries")).Cast<object>()
                .Single(candidate => (MenuAction) GetMember(candidate, "Action") == direction);
            ((Delegate) GetMember(entry, "_handler")).DynamicInvoke(new object[] { null });

            Assert.That(((int[]) GetMember(setting, "Value"))[0], Is.EqualTo(limit));
        }

        [TestCase(GameMode.FourLaneDrums)]
        [TestCase(GameMode.FiveLaneDrums)]
        [TestCase(GameMode.EliteDrums)]
        [TestCase(GameMode.ProKeys)]
        public void StarPowerOverlapIconFollowsTheInstrumentPlayed(GameMode mode)
        {
            var preset = new EnginePreset("Test");
            preset.Drums.HitWindow.IsDynamic = false;
            preset.FiveFretGuitar.NoStarPowerOverlap = true;
            Assert.That(CountEngineIcons(preset, mode), Is.Zero);

            preset.FiveFretGuitar.NoStarPowerOverlap = false;
            preset.Drums.NoStarPowerOverlap = true;
            preset.ProKeys.NoStarPowerOverlap = true;
            Assert.That(CountEngineIcons(preset, mode), Is.EqualTo(1));
        }

        [Test]
        public void FirstFontScaleChangeTurnsScalingOn()
        {
            var scaler = (Behaviour) _host.AddComponent(Find("YARG.Menu.Persistent.MenuFontScaler"));
            scaler.enabled = false;
            SetMember(scaler, "_fontScaleFactor", 0f);

            Call(scaler, "SetFontScalePercent", 50f);
            Assert.That(scaler.enabled, Is.True);

            Call(scaler, "SetFontScalePercent", 0f);
            Assert.That(scaler.enabled, Is.False);
        }

        [Test]
        public void QuickSettingsTogglesKeepTranslatedLabels()
        {
            var quickSettings = _host.AddComponent(Find("YARG.Gameplay.HUD.QuickSettings"));
            FillEmptyComponents(quickSettings);

            Call(quickSettings, "ToggleVenuePostProcessing");
            Call(quickSettings, "ToggleNoFail");

            AssertLabel(quickSettings, "_venuePostProcessingText", "VenuePP", "Enable");
            AssertLabel(quickSettings, "_noFailText", "NoFail", "Disable");
        }

        [Test]
        public void ScoresCachedForAnotherDifficultyAreNotReused()
        {
            var scores = Find("YARG.Scores.ScoreContainer");
            var cachedFields = new[]
            {
                "_db", "_currentPlayerId", "_currentInstrumentSetKey", "_currentDifficulty",
                "_currentHighScoreHistoryMode", "_scoresWereFetched",
            };
            var oldValues = cachedFields.ToDictionary(field => field, field => GetMember(scores, field));
            var playerId = Guid.NewGuid();
            var song = HashWrapper.Hash(playerId.ToByteArray());
            var cache = (IDictionary) GetMember(scores, "PlayerHighScores");
            var key = Activator.CreateInstance(cache.GetType().GetGenericArguments()[0], song, null);
            var record = Activator.CreateInstance(Find("YARG.Scores.PlayerScoreRecord"));

            try
            {
                cache[key] = record;
                SetMember(scores, "_db", null);
                SetMember(scores, "_currentPlayerId", playerId);
                SetMember(scores, "_currentInstrumentSetKey", ((int) Instrument.FiveFretGuitar).ToString());
                SetMember(scores, "_currentHighScoreHistoryMode", GetMember(_settings.Current, "HighScoreHistory"));
                SetMember(scores, "_scoresWereFetched", true);

                SetMember(scores, "_currentDifficulty", Difficulty.Expert);
                Assert.That(CachedHighScore(scores, song, playerId), Is.SameAs(record));

                LogAssert.ignoreFailingMessages = true;
                SetMember(scores, "_currentDifficulty", Difficulty.Easy);
                Assert.That(CachedHighScore(scores, song, playerId), Is.Null);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
                cache.Remove(key);
                foreach (var pair in oldValues)
                {
                    SetMember(scores, pair.Key, pair.Value);
                }
            }
        }

        [Test]
        public void PresetSurvivesARenameThatCannotBeSaved()
        {
            WithPresetFolder((container, folder) =>
            {
                var preset = new ColorProfile("Before");
                var savedPath = (string) Call(container, "SavePresetFile", preset);
                var saved = File.ReadAllText(savedPath);
                Directory.CreateDirectory(savedPath.Replace("Before", "After"));

                LogAssert.ignoreFailingMessages = true;
                Assert.That(() => Call(container, "RenamePreset", preset, "After"), Throws.Exception);

                Assert.That(File.ReadAllText(savedPath), Is.EqualTo(saved));
            });
        }

        [Test]
        public void InterruptedPresetSaveKeepsThePreviousFile()
        {
            WithPresetFolder((container, folder) =>
            {
                var preset = new ColorProfile("Kept");
                var savedPath = (string) Call(container, "SavePresetFile", preset);
                var saved = File.ReadAllText(savedPath);
                var writer = Find("YARG.Helpers.AtomicDataFile");
                var checkpointField = writer.GetField("OnCheckpoint",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                Action interrupt = () => throw new IOException("Interrupted");
                checkpointField.SetValue(null, InterruptingCallback(checkpointField.FieldType, interrupt));

                try
                {
                    LogAssert.ignoreFailingMessages = true;
                    preset.FiveFretGuitar.OpenNote = System.Drawing.Color.Red;
                    Assert.That(() => Call(container, "SavePresetFile", preset), Throws.Exception);
                }
                finally
                {
                    checkpointField.SetValue(null, null);
                }

                Assert.That(File.ReadAllText(savedPath), Is.EqualTo(saved));
                Assert.That(Directory.GetFiles(folder), Has.Length.EqualTo(1));
            });
        }

        [TestCase("Renamed")]
        [TestCase("ORIGINAL")]
        [TestCase("Original")]
        public void RenamedPresetIsLeftInExactlyOneFile(string newName)
        {
            WithPresetFolder((container, folder) =>
            {
                var preset = new ColorProfile("Original");
                Call(container, "SavePresetFile", preset);

                Call(container, "RenamePreset", preset, newName);

                var file = Directory.GetFiles(folder).Single();
                Assert.That(JsonUtility.FromJson<SavedPreset>(File.ReadAllText(file)).Name, Is.EqualTo(newName));
                Assert.That(File.Exists(preset.Path), Is.True);
            });
        }

        private static Delegate InterruptingCallback(Type delegateType, Action interrupt)
        {
            var parameters = delegateType.GetGenericArguments()
                .Select(type => System.Linq.Expressions.Expression.Parameter(type))
                .ToArray();
            var body = System.Linq.Expressions.Expression.Invoke(
                System.Linq.Expressions.Expression.Constant(interrupt));
            return System.Linq.Expressions.Expression.Lambda(delegateType, body, parameters).Compile();
        }

        private static void WithPresetFolder(Action<object, string> test)
        {
            var paths = Find("YARG.Helpers.PathHelper");
            var oldPath = GetMember(paths, "PersistentDataPath");
            var temporaryPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

            try
            {
                SetMember(paths, "PersistentDataPath", temporaryPath);
                var container = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(
                    Find("YARG.Settings.Customization.ColorProfileContainer"));
                var folder = (string) GetMember(container, "FullContentDirectory");
                Directory.CreateDirectory(folder);
                test(container, folder);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
                SetMember(paths, "PersistentDataPath", oldPath);
                Directory.Delete(temporaryPath, recursive: true);
            }
        }

        private static object CachedHighScore(Type scores, HashWrapper song, Guid playerId) =>
            Call(scores, "GetHighScoreForSelection", song, playerId, Instrument.FiveFretGuitar, null, false);

        private static void AssertLabel(object quickSettings, string label, string setting, string state)
        {
            var localize = Find("YARG.Localization.Localize");
            var key = localize.GetMethod("Key", new[] { typeof(string) });
            var expected = key.Invoke(null, new object[] { $"Menu.Pause.QuickSettings.{setting}.{state}" });
            Assert.That(GetMember(GetMember(quickSettings, label), "text"), Is.EqualTo(expected));
        }

        private int CountEngineIcons(EnginePreset preset, GameMode mode)
        {
            var iconType = Find("YARG.Menu.ScoreScreen.ModifierIcon");
            var prefab = new GameObject("Icon").AddComponent(iconType);
            prefab.transform.SetParent(_host.transform);
            FillEmptyComponents(prefab);
            var parent = new GameObject("Icons").transform;
            parent.SetParent(_host.transform);

            Call(iconType, "SpawnEnginePresetIcons", prefab, parent, preset, mode);
            return parent.childCount;
        }
    }
}
