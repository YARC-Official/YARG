using System;
using System.Reflection;
using YARG.Core.Audio;
using static YARG.Tests.EditMode.ProductionObjects;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Default game settings that replace the current ones until disposed, with silent audio when
    /// no audio manager is running.
    /// </summary>
    internal sealed class TemporarySettings : IDisposable
    {
        private readonly bool _ownsAudio;
        private readonly object _previous;

        public object Current { get; }

        public TemporarySettings()
        {
            _ownsAudio = typeof(GlobalAudioHandler)
                .GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)
                .GetValue(null) == null;
            if (_ownsAudio)
            {
                GlobalAudioHandler.Initialize<DrumStemMutingTests.NoDeviceAudioManager>();
            }

            var settingsManager = Find("YARG.Settings.SettingsManager");
            _previous = GetMember(settingsManager, "Settings");
            Current = Activator.CreateInstance(settingsManager.GetProperty("Settings").PropertyType);
            SetMember(settingsManager, "Settings", Current);
        }

        public void Dispose()
        {
            SetMember(Find("YARG.Settings.SettingsManager"), "Settings", _previous);
            if (_ownsAudio)
            {
                GlobalAudioHandler.Close();
            }
        }
    }
}
