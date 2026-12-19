using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using YARG.Core.Logging;

namespace YARG.Core.Audio
{
    public enum AudioFxMode
    {
        Off,
        MultitrackOnly,
        On
    }

    public static class GlobalAudioHandler
    {
        public const int WHAMMY_FFT_DEFAULT        = 2048;
        public const int WHAMMY_OVERSAMPLE_DEFAULT = 8;
        public static readonly string[] CLAMPED_AUDIO_SOURCES = { "yarg", "yargdlc", "yarn" };
        public static readonly int MAX_THREADS = Environment.ProcessorCount switch
        {
            >= 16 => 16,
            >= 6  => Environment.ProcessorCount / 2,
            _     => 2
        };

        internal static readonly Dictionary<SongStem, StemSettings> StemSettings;

        static GlobalAudioHandler()
        {
            StemSettings = new()
            {
                { SongStem.Song,        new StemSettings() },
                { SongStem.Guitar,      new StemSettings() },
                { SongStem.Bass,        new StemSettings() },
                { SongStem.Rhythm,      new StemSettings() },
                { SongStem.Keys,        new StemSettings() },
                { SongStem.Vocals,      new StemSettings() },
                { SongStem.Drums1,      new StemSettings() },
                { SongStem.Drums2,      new StemSettings() },
                { SongStem.Drums3,      new StemSettings() },
                { SongStem.Drums4,      new StemSettings() },
                { SongStem.Crowd,       new StemSettings() },
                { SongStem.Sfx,         new StemSettings() },
                { SongStem.DrumSfx,     new StemSettings() },
                { SongStem.VoxSample,   new StemSettings() },
                { SongStem.VenueSample, new StemSettings() },
                { SongStem.Metronome,   new StemSettings() },
                { SongStem.Preview,     new StemSettings() },
            };
        }

        public static bool LogMixerStatus { get; internal set; }

        public static bool UseWhammyFx;
        public static bool IsChipmunkSpeedup;

        /// <summary>
        /// The number of semitones to bend the pitch by. Must be at least 1;
        /// </summary>
        public static float WhammyPitchShiftAmount = 1f;

        // Not implemented, as changing the FFT size causes BASS_FX to crash
        // /// <summary>
        // /// The size of the whammy FFT buffer. Must be a power of 2, up to 8192.
        // /// </summary>
        // /// <remarks>
        // /// Changes to this value will not be applied until the next song plays.
        // /// </remarks>
        // public int WhammyFFTSize
        // {
        //     get => (int)Math.Pow(2, _whammyFFTSize);
        //     set => _whammyFFTSize = (int)Math.Log(value, 2);
        // }
        // private int _whammyFFTSize = WHAMMY_FFT_DEFAULT;

        /// <summary>
        /// The oversampling factor of the whammy SFX. Must be at least 4.
        /// </summary>
        /// <remarks>
        /// Changes to this value will not be applied until the next song plays.
        /// </remarks>
        public static int WhammyOversampleFactor = WHAMMY_OVERSAMPLE_DEFAULT;

        public static double GetTrueVolume(SongStem stem)
        {
            return StemSettings[stem].TrueVolume;
        }

        public static double GetVolumeSetting(SongStem stem)
        {
            return StemSettings[stem].VolumeSetting;
        }

        public static double GetVolumeMultiplier(SongStem stem)
        {
            return StemSettings[stem].VolumeMultiplier;
        }

        public static void SetVolumeSetting(SongStem stem, double volume)
        {
            StemSettings[stem].VolumeSetting = volume;
        }

        public static void SetVolumeMultiplier(SongStem stem, double multiplier)
        {
            StemSettings[stem].VolumeMultiplier = multiplier;
        }

        public static bool GetReverbSetting(SongStem stem)
        {
            return StemSettings[stem].Reverb;
        }

        public static void SetReverbSetting(SongStem stem, bool reverb)
        {
            StemSettings[stem].Reverb = reverb;
        }

        public static float GetWhammyPitchSetting(SongStem stem)
        {
            return StemSettings[stem].WhammyPitch;
        }

        public static void SetWhammyPitchSetting(SongStem stem, float percent)
        {
            StemSettings[stem].WhammyPitch = percent;
        }

        private static object _instanceLock = new();
        private static AudioManager? _instance;

        public static void Initialize<TAudioManager>()
            where TAudioManager : AudioManager, new()
        {
            // Two locks to allow other things to happen
            lock (_instanceLock)
            {
                if (_instance == null || _instance is not TAudioManager)
                {
                    _instance?.Dispose();
                    _instance = new TAudioManager();
                }
            }
        }

        public static void Close()
        {
            lock (_instanceLock)
            {
                _instance?.Dispose();
                _instance = null;
            }
        }

        public static void Update()
        {
            lock (_instanceLock)
            {
                _instance?.Update();
            }
        }

        private class NotInitializedException : Exception
        {
            public NotInitializedException()
                : base("Audio manager not initialized") { }
        }

        public static ReadOnlySpan<string> SupportedFormats
        {
            get
            {
                lock ( _instanceLock)
                {
                    if (_instance == null)
                    {
                        throw new NotInitializedException();
                    }
                    return _instance.SupportedFormats;
                }
            }
        }

        public static int PlaybackLatency
        {
            get
            {
                lock (_instanceLock)
                {
                    if (_instance == null)
                    {
                        throw new NotInitializedException();
                    }
                    return _instance.PlaybackLatency;
                }
            }
        }

        public static int MinimumBufferLength
        {
            get
            {
                lock (_instanceLock)
                {
                    if (_instance == null)
                    {
                        throw new NotInitializedException();
                    }
                    return _instance.MinimumBufferLength;
                }
            }
        }

        public static int MaximumBufferLength
        {
            get
            {
                lock (_instanceLock)
                {
                    if (_instance == null)
                    {
                        throw new NotInitializedException();
                    }
                    return _instance.MaximumBufferLength;
                }
            }
        }

        public static float GlobalSpeed
        {
            get
            {
                lock (_instanceLock)
                {
                    if (_instance == null)
                    {
                        throw new NotInitializedException();
                    }
                    return _instance.GlobalSpeed;
                }
            }
            set
            {
                lock (_instanceLock)
                {
                    if (_instance == null)
                    {
                        throw new NotInitializedException();
                    }
                    _instance.GlobalSpeed = value;
                }
            }
        }

        public static void PlaySoundEffect(SfxSample sample, double duration = 0)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                _instance.SfxSamples[(int) sample]?.Play(duration);
            }
        }

        public static int CreateSoundEffectStream(SfxSample sample)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }

                return _instance.SfxSamples[(int) sample]?.CreateStream() ?? 0;
            }
        }

        public static void StopSoundEffect(SfxSample sample, double duration = 0)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    return;
                }
                _instance.SfxSamples[(int) sample]?.Stop(duration);
            }
        }

        public static void PauseSoundEffect(SfxSample sample)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                _instance.SfxSamples[(int) sample]?.Pause();
            }
        }

        public static void ResumeSoundEffect(SfxSample sample)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                _instance.SfxSamples[(int) sample]?.Resume();
            }
        }

        public static void PauseAllSfx()
        {
            foreach (var sample in AudioHelpers.SfxSamples)
            {
                if (sample.IsPlaying)
                {
                    PauseSoundEffect(sample.Kind);
                }
            }

            lock (_instanceLock)
            {
                if (_instance == null) { throw new NotInitializedException(); }

                foreach (var sample in _instance.VenueSamples.Values)
                {
                    sample.Pause();
                }
            }
        }

        public static void ResumeAllSfx()
        {
            foreach (var sample in AudioHelpers.SfxSamples)
            {
                if (sample.IsPlaying)
                {
                    ResumeSoundEffect(sample.Kind);
                }
            }

            lock (_instanceLock)
            {
                if (_instance == null) { throw new NotInitializedException(); }

                foreach (var sample in _instance.VenueSamples.Values)
                {
                    sample.Resume();
                }
            }
        }

        public static void PlayDrumSoundEffect(DrumSfxSample sample, double volume)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                _instance.DrumSfxSamples[(int) sample]?.Play(volume);
            }
        }

        public static void PlayVoxSample(VoxSample sample)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }

                _instance.VoxSamples[(int) sample]?.Play();
            }
        }

        public static void PlayVenueSample(string sampleName)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }

                if (_instance.VenueSamples.ContainsKey(sampleName))
                {
                    _instance.VenueSamples[sampleName]?.Play();
                }
            }
        }

        public static void AddVenueSample(string sampleName, byte[] sampleData)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }

                _instance.LoadVenueSample(sampleName, sampleData);
            }
        }

        public static void ClearVenueSamples()
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }

                _instance.ClearVenueSamples();
            }
        }

        public static void PlayMetronomeSoundEffect(MetronomeSample sample, MetronomePitch pitch)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }

                if (pitch == MetronomePitch.Hi)
                {
                    _instance.MetronomeSamples[(int) sample]?.PlayHi();

                    return;
                }

                _instance.MetronomeSamples[(int) sample]?.PlayLo();
            }
        }

        public static void PlayMetronomeSoundEffectToChannel(MetronomeSample sample, MetronomePitch pitch,
            int channelId)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }

                _instance.PlayMetronomeSoundEffectToChannel(sample, pitch, channelId);
            }
        }

        public static int CreateMetronomeStream(MetronomeSample sample, MetronomePitch pitch)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }

                return _instance.MetronomeSamples[(int) sample]?.CreateStream(pitch) ?? 0;
            }
        }

        public static StemMixer? LoadCustomFile(string name, Stream stream, float speed, double volume, bool normalize = false, SongStem stem = SongStem.Song)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.LoadCustomFile(name, stream, speed, volume, normalize, stem);
            }
        }

        public static StemMixer? LoadCustomFile(string file, float speed, double volume, bool normalize = false, SongStem stem = SongStem.Song)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.LoadCustomFile(file, speed, volume, normalize, stem);
            }
        }

        public static StemMixer? CreateMixer(string name, float speed, double mixerVolume, bool clampStemVolume, bool normalize)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.CreateMixer(name, speed, mixerVolume, clampStemVolume: clampStemVolume, normalize: normalize);
            }
        }

        public static MicDevice? GetInputDevice(string name)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.GetInputDevice(name);
            }
        }

        public static MicDevice? GetInputDevice(string baseName, int channel)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.GetInputDevice(baseName, channel);
            }
        }

        public static MicDevice? GetInputDevice(MicId id)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return id.EndpointId == null
                    ? _instance.GetInputDevice(id.BaseName, id.Channel)
                    : _instance.GetInputDevice(id);
            }
        }

        public static List<InputDeviceInfo> GetAllInputDevices()
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.GetAllInputDevices();
            }
        }

        public static MicDevice? CreateInputDevice(InputDeviceInfo device)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.CreateInputDevice(device);
            }
        }

        public static Task<MicDevice?> CreateInputDeviceAsync(InputDeviceInfo device)
        {
            AudioManager instance;
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }

                if (!_instance.CanCreateInputDeviceOffThread)
                {
                    return Task.FromResult(_instance.CreateInputDevice(device));
                }

                instance = _instance;
            }

            return Task.Run(() => instance.CreateInputDevice(device));
        }

        public static void SetMasterVolume(double volume)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                _instance.SetMasterVolume(volume);
            }
        }


        public static void SetBufferLength(int length)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                _instance.SetBufferLength(length);
            }
        }
        public static List<(int id, string name)> GetAllOutputDevices()
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.GetAllOutputDevices();
            }
        }

        public static int GetOutputChannelCount()
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.GetOutputChannelCount();
            }
        }

        public static OutputChannel? CreateOutputChannel(int channelId)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }

                return _instance.CreateOutputChannel(channelId);
            }
        }

        public static OutputBufferInfo? GetOutputBufferInfo()
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.GetOutputBufferInfo();
            }
        }

        public static bool OpenOutputControlPanel()
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.OpenOutputControlPanel();
            }
        }

        public static AudioOutputMode GetOutputMode(string name)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.GetOutputMode(name);
            }
        }

        public static void SetOutputChannel(SongStem stem, int channelId)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }

                OutputChannel? channel = _instance.CreateOutputChannel(channelId);
                if (channel == null)
                {
                    return;
                }

                switch (stem)
                {
                    case SongStem.DrumSfx:
                        foreach (DrumSampleChannel sample in _instance.DrumSfxSamples)
                        {
                            sample?.SetOutputChannel(channel);
                        }
                        break;

                    case SongStem.Metronome:
                        foreach (MetronomeSampleChannel sample in _instance.MetronomeSamples)
                        {
                            sample?.SetOutputChannel(channel);
                        }
                        break;

                    case SongStem.Sfx:
                        foreach (SampleChannel sample in _instance.SfxSamples)
                        {
                            sample?.SetOutputChannel(channel);
                        }
                        break;

                    case SongStem.VoxSample:
                        foreach (VoxSampleChannel sample in _instance.VoxSamples)
                        {
                            sample?.SetOutputChannel(channel);
                        }
                        break;

                    default:
                        _instance?.SetOutputChannel(channel);
                        break;
                }
            }
        }

        public static void StopAllSfxChannels()
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                foreach (SampleChannel sample in _instance.SfxSamples)
                {
                    sample?.Stop();
                }
            }
        }

        public static bool SetOutputDevice(string name)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.SetOutputDevice(name);
            }
        }

        public static bool ReinitializeOutput()
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.ReinitializeOutput();
            }
        }

        public static PushStream CreatePushStream(int sampleRate, int channelCount)
        {
            lock (_instanceLock)
            {
                if (_instance == null)
                {
                    throw new NotInitializedException();
                }
                return _instance.CreatePushStream(sampleRate, channelCount);
            }
        }
    }
}
