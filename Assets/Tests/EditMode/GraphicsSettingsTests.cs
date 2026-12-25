using System;
using System.Reflection;
using NUnit.Framework;
using YARG.Core.Audio;

namespace YARG.Tests.EditMode
{
    public class GraphicsSettingsTests
    {
        private bool _ownsAudio;
        private object _settings;

        [SetUp]
        public void SetUp()
        {
            // SettingContainer also initializes the audio buffer controls.
            _ownsAudio = typeof(GlobalAudioHandler).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)
                .GetValue(null) == null;
            if (_ownsAudio)
            {
                GlobalAudioHandler.Initialize<DrumStemMutingTests.NoDeviceAudioManager>();
            }

            var type = Type.GetType("YARG.Settings.SettingsManager+SettingContainer, Assembly-CSharp", true);
            _settings = Activator.CreateInstance(type);
            InitializeGraphics();
        }

        [TearDown]
        public void TearDown()
        {
            if (_ownsAudio)
            {
                GlobalAudioHandler.Close();
            }
        }

        [Test]
        public void BloomAndFilmGrainDefaultOnAndBloomControlsQualityAvailability()
        {
            Assert.AreEqual("True", Get("EnableBloom"));
            Assert.AreEqual("True", Get("EnableFilmGrain"));

            var quality = Setting("HighwayBloomQuality");
            var editable = quality.GetType().GetProperty("IsEditable");
            Set("EnableBloom", false);
            Assert.AreEqual(false, editable.GetValue(quality));
            Set("EnableBloom", true);
            Assert.AreEqual(true, editable.GetValue(quality));
        }

        [Test]
        public void PresetsApplyTogetherAndHighwayOverridesLeaveSceneDetailAlone()
        {
            Assert.AreEqual("High", Get("GraphicsPreset"));
            Set("GraphicsPreset", "Low");
            Assert.AreEqual("Low", Get("SceneDetail"));
            Assert.AreEqual("Off", Get("Multisampling"));
            Assert.AreEqual("Near", Get("ShadowRange"));
            Assert.AreEqual("False", Get("SoftShadows"));
            Assert.AreEqual("75", Get("HighwayRenderScale"));
            Assert.AreEqual("False", Get("HighwayAmbientOcclusion"));
            Assert.AreEqual("Low", Get("HighwayBloomQuality"));

            Set("HighwayAntiAliasing", true);
            Assert.AreEqual("Custom", Get("GraphicsPreset"));
            Assert.AreEqual("Low", Get("SceneDetail"));
            Assert.AreEqual("Low", Get("HighwayBloomQuality"));
            Set("HighwayAntiAliasing", false);
            Assert.AreEqual("Low", Get("GraphicsPreset"));

            Set("GraphicsPreset", "High");
            Assert.AreEqual("High", Get("GraphicsPreset"));
            Assert.AreEqual("True", Get("HighwayAntiAliasing"));
            Assert.AreEqual("100", Get("HighwayRenderScale"));
        }

        [Test]
        public void InitializingCustomSettingsDoesNotReapplyPreset()
        {
            Set("HighwayRenderScale", 83f);
            Set("Multisampling", "X2");
            Set("ShadowRange", "Off");
            InitializeGraphics();
            Assert.AreEqual("Custom", Get("GraphicsPreset"));
            Assert.AreEqual("83", Get("HighwayRenderScale"));
            Assert.AreEqual("X2", Get("Multisampling"));
            Assert.AreEqual("Off", Get("ShadowRange"));
            Assert.AreEqual("High", Get("HighwayBloomQuality"));
        }

        private void InitializeGraphics() => _settings.GetType()
            .GetMethod("InitializeGraphics", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(_settings, null);

        private object Setting(string name) => _settings.GetType().GetProperty(name).GetValue(_settings);

        private string Get(string name)
        {
            var setting = Setting(name);
            return setting.GetType().GetProperty("Value").GetValue(setting).ToString();
        }

        private void Set(string name, object value)
        {
            var setting = Setting(name);
            var property = setting.GetType().GetProperty("Value");
            property.SetValue(setting, property.PropertyType.IsEnum ? Enum.Parse(property.PropertyType, (string) value) : value);
        }
    }
}
