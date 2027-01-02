using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Game;

namespace YARG.Tests.EditMode
{
    public class DrumStemMutingTests
    {
        private const BindingFlags INSTANCE = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly SongStem[] Stems =
            { SongStem.Drums1, SongStem.Drums2, SongStem.Drums3, SongStem.Drums4 };
        private readonly Dictionary<SongStem, double> _oldVolumes = new();
        private readonly List<IDisposable> _sessions = new();
        private readonly List<Component> _players = new();
        private GameObject _host;
        private Component _manager;
        private IDictionary _states;
        private PropertyInfo _settingsProperty;
        private object _oldSettings;
        private bool _ownsAudio;

        [SetUp]
        public void SetUp()
        {
            _ownsAudio = typeof(GlobalAudioHandler).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)
                .GetValue(null) == null;
            if (_ownsAudio) GlobalAudioHandler.Initialize<NoDeviceAudioManager>();
            foreach (var stem in Stems) _oldVolumes.Add(stem, GlobalAudioHandler.GetVolumeSetting(stem));
            var settingsType = Production("YARG.Settings.SettingsManager");
            _settingsProperty = settingsType.GetProperty("Settings", BindingFlags.Static | BindingFlags.Public);
            _oldSettings = _settingsProperty.GetValue(null);
            var settings = Activator.CreateInstance(_settingsProperty.PropertyType);
            _settingsProperty.SetValue(null, settings);
            SetSetting(settings, "MuteOnMiss", "On");
            SetSetting(settings, "MuteOnlyWhenAllPlayersMiss", false);
            SetSetting(settings, "DrumsVolume", 1f);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var player in _players)
                Production("YARG.Gameplay.GameplayBehaviour").GetField("<GameManager>k__BackingField", INSTANCE)
                    .SetValue(player, null);
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
            foreach (var session in _sessions) session.Dispose();
            _settingsProperty?.SetValue(null, _oldSettings);
            foreach (var pair in _oldVolumes) GlobalAudioHandler.SetVolumeSetting(pair.Key, pair.Value);
            if (_ownsAudio) GlobalAudioHandler.Close();
            _players.Clear();
            _sessions.Clear();
            _oldVolumes.Clear();
        }

        [TestCase(FourLaneDrumPad.YellowDrum)]
        [TestCase(FourLaneDrumPad.BlueDrum)]
        [TestCase(FourLaneDrumPad.GreenDrum)]
        public void StandardColoredNotesMuteAndRestoreBothTomAndCymbalStems(FourLaneDrumPad pad)
        {
            var player = CreatePlayer(Instrument.FourLaneDrums);
            var note = Note(pad, DrumStem.Toms);
            Mute(player, note, true);
            AssertAudible(1, 1, 0, 0);
            Assert.That(GlobalAudioHandler.GetVolumeSetting(SongStem.Drums4), Is.Zero);
            Mute(player, note, false);
            AssertAudible(1, 1, 1, 1);
            Assert.That(GlobalAudioHandler.GetVolumeSetting(SongStem.Drums4), Is.EqualTo(1));
        }

        [TestCase(DrumStem.Toms)]
        [TestCase(DrumStem.Else)]
        public void StandardDisplacedRedPairsTheResolvedNonSnareRole(DrumStem role)
        {
            var player = CreatePlayer(Instrument.FourLaneDrums);
            Mute(player, Note(FourLaneDrumPad.RedDrum, role), true);
            AssertAudible(1, 1, 0, 0);
        }

        [Test]
        public void ColoredSnareRoleOnlyMutesTheSnare()
        {
            var player = CreatePlayer(Instrument.FourLaneDrums);
            Mute(player, Note(FourLaneDrumPad.YellowDrum, DrumStem.Snare), true);
            AssertAudible(1, 0, 1, 1);
        }

        [TestCase(Instrument.ProDrums, DrumStem.Toms, 3)]
        [TestCase(Instrument.ProDrums, DrumStem.Else, 4)]
        [TestCase(Instrument.FiveLaneDrums, DrumStem.Toms, 3)]
        [TestCase(Instrument.FiveLaneDrums, DrumStem.Else, 4)]
        public void ProAndFiveLaneKeepIndependentRoles(Instrument output, DrumStem role, int stem)
        {
            var player = CreatePlayer(output);
            Mute(player, Note(FourLaneDrumPad.BlueDrum, role), true);
            var expected = new[] { 1, 1, 1, 1 };
            expected[stem - 1] = 0;
            AssertAudible(expected);
        }

        [Test]
        public void CombinedTomAndCymbalFallbackChangesStateOnce()
        {
            var player = CreatePlayer(Instrument.FourLaneDrums, SongStem.Drums3);
            var note = Note(FourLaneDrumPad.YellowDrum, DrumStem.Toms);
            Mute(player, note, true);
            Mute(player, note, true);
            AssertAudible(1, 1, 0);
            Mute(player, note, false);
            Mute(player, note, false);
            AssertAudible(1, 1, 1);
        }

        [Test]
        public void PairedTransitionsPreserveAnotherPlayersAudibleShare()
        {
            var first = CreatePlayer(Instrument.FourLaneDrums, total: 2);
            var second = AddPlayer(Instrument.FourLaneDrums);
            var note = Note(FourLaneDrumPad.YellowDrum, DrumStem.Toms);
            Mute(first, note, true);
            Mute(first, note, true);
            AssertAudible(2, 2, 1, 1);
            Assert.That(GlobalAudioHandler.GetVolumeSetting(SongStem.Drums4), Is.EqualTo(.5));
            Mute(second, note, true);
            AssertAudible(2, 2, 0, 0);
            Mute(first, note, false);
            AssertAudible(2, 2, 1, 1);
        }

        [Test]
        public void BeginnerRetainsWholeKitMuting()
        {
            var player = CreatePlayer(Instrument.FourLaneDrums, difficulty: Difficulty.Beginner);
            var note = Note(FourLaneDrumPad.Wildcard, DrumStem.Else);
            Mute(player, note, true);
            AssertAudible(0, 0, 0, 0);
            Mute(player, note, false);
            AssertAudible(1, 1, 1, 1);
        }

        [TestCase("Off")]
        [TestCase("On")]
        public void FreestyleFillMutesAllDrumStemsUntilItEnds(string muteOnMiss)
        {
            SetSetting(_settingsProperty.GetValue(null), "MuteOnMiss", muteOnMiss);
            var player = CreatePlayer(Instrument.ProDrums);
            var note = Note(FourLaneDrumPad.RedDrum, DrumStem.Snare);

            Mute(player, note, true);
            MuteForFill(player, true);
            AssertAudible(0, 0, 0, 0);
            Assert.That(GlobalAudioHandler.GetVolumeSetting(SongStem.Drums1), Is.Zero);

            Mute(player, note, false);
            AssertAudible(0, 0, 0, 0);

            MuteForFill(player, false);
            AssertAudible(1, 1, 1, 1);
            Assert.That(GlobalAudioHandler.GetVolumeSetting(SongStem.Drums1), Is.EqualTo(1));
        }

        private Component CreatePlayer(Instrument output, SongStem lastStem = SongStem.Drums4,
            int total = 1, Difficulty difficulty = Difficulty.Expert)
        {
            // Inactive objects isolate the production audio callbacks from scene/HUD startup.
            _host = new GameObject("Drum stem muting test");
            _host.SetActive(false);
            _manager = _host.AddComponent(Production("YARG.Gameplay.GameManager"));
            _states = (IDictionary)_manager.GetType().GetField("_stemStates", INSTANCE).GetValue(_manager);
            var stateType = _manager.GetType().GetNestedType("StemState");
            foreach (var stem in Stems.Where(stem => stem <= lastStem))
            {
                var state = Activator.CreateInstance(stateType, stem);
                stateType.GetField("Total").SetValue(state, total);
                stateType.GetField("Audible").SetValue(state, total);
                _states.Add(stem, state);
            }
            return AddPlayer(output, lastStem, difficulty);
        }

        private Component AddPlayer(Instrument output, SongStem lastStem = SongStem.Drums4,
            Difficulty difficulty = Difficulty.Expert)
        {
            var profile = new YargProfile { CurrentInstrument = output, CurrentDifficulty = difficulty,
                GameMode = output == Instrument.FiveLaneDrums ? GameMode.FiveLaneDrums : GameMode.FourLaneDrums };
            var session = Activator.CreateInstance(Production("YARG.Player.YargPlayer"), profile, null);
            _sessions.Add((IDisposable)session);
            var player = _host.AddComponent(Production("YARG.Gameplay.Player.DrumsPlayer"));
            _players.Add(player);
            Production("YARG.Gameplay.Player.BasePlayer").GetField("<Player>k__BackingField", INSTANCE)
                .SetValue(player, session);
            Production("YARG.Gameplay.GameplayBehaviour").GetField("<GameManager>k__BackingField", INSTANCE)
                .SetValue(player, _manager);
            player.GetType().GetField("_lastStem", INSTANCE).SetValue(player, lastStem);
            return player;
        }

        private void AssertAudible(params int[] expected) => Assert.That(
            _states.Keys.Cast<SongStem>().OrderBy(stem => stem)
                .Select(stem => (int)_states[stem].GetType().GetField("Audible").GetValue(_states[stem])),
            Is.EqualTo(expected));

        private static DrumNote Note(FourLaneDrumPad pad, DrumStem stem) => new(pad,
            DrumNoteType.Neutral, DrumNoteFlags.None, NoteFlags.None, 1, 480, drumStem: stem);

        private static void Mute(Component player, DrumNote note, bool muted) =>
            player.GetType().GetMethod("UpdateMuteState", INSTANCE).Invoke(player, new object[] { note, muted });

        private static void MuteForFill(Component player, bool muted) =>
            player.GetType().GetMethod("SetFillMuteState", INSTANCE).Invoke(player, new object[] { muted });

        private static Type Production(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name)).First(type => type != null);

        private static void SetSetting(object settings, string name, object value)
        {
            var setting = settings.GetType().GetProperty(name).GetValue(settings);
            var property = setting.GetType().GetProperty("Value");
            property.SetValue(setting, property.PropertyType.IsEnum ? Enum.Parse(property.PropertyType, (string)value) : value);
        }

        public sealed class NoDeviceAudioManager : AudioManager
        {
            public NoDeviceAudioManager() => MaximumBufferLength = 5000;
            protected override ReadOnlySpan<string> SupportedFormats => ReadOnlySpan<string>.Empty;
            protected override StemMixer CreateMixer(string name, float speed, double volume, bool clampStemVolume, bool normalize) => throw new NotSupportedException();
            protected override List<InputDeviceInfo> GetAllInputDevices() => new();
            protected override MicDevice CreateInputDevice(InputDeviceInfo device) => throw new NotSupportedException();
            protected override OutputChannel CreateOutputChannel(int channelId) => throw new NotSupportedException();
            public override PushStream CreatePushStream(int sampleRate, int channelCount) => throw new NotSupportedException();
            protected override List<(int id, string name)> GetAllOutputDevices() => new();
            protected override int GetOutputChannelCount() => 0;
            protected override void SetMasterVolume(double volume) { }
            public override void LoadVenueSample(string name, byte[] sampleData, OutputChannel outputChannel = null) => throw new NotSupportedException();
            public override void ClearVenueSamples() { }
            protected override void PlayMetronomeSoundEffectToChannel(MetronomeSample sample, MetronomePitch pitch, int channelId) => throw new NotSupportedException();
            protected override bool SetOutputDevice(string name) => false;
            protected override void SetBufferLength_Internal(int length) { }
        }
    }
}