using ManagedBass;
using ManagedBass.Mix;
using Unity.Profiling;
using UnityEngine;
using YARG.Audio.BASS.Effects;
using YARG.Core.Audio;
using YARG.Core.Logging;
using YARG.Settings;

namespace YARG.Audio.BASS
{
    public sealed class BassStemChannel : StemChannel
    {
#if ENABLE_PROFILER
        private static readonly ProfilerMarker _setupMarker = new("YARG.Reverb.Setup");
        private static readonly ProfilerMarker _dspMarker = new("YARG.Reverb.CreateDSP");
#endif

        private readonly int                        _sourceHandle;
        private          StreamHandle               _streamHandles;
        private          StreamHandle               _reverbHandles;
        private          IBassReverbDsp              _reverbDsp;
        private          float                      _pitchRatio = 1f;

        private          double _volume;
        private          bool   _isReverbing;
        private          bool   _reverbPrimed;
        private readonly long   _length;

        internal BassStemChannel(AudioManager manager, SongStem stem, bool clampStemVolume, int sourceStream, in StreamHandle streamHandles, in StreamHandle reverbHandles)
            : base(manager, stem, clampStemVolume)
        {
            _sourceHandle = sourceStream;
            _streamHandles = streamHandles;
            _reverbHandles = reverbHandles;

            _length = Bass.ChannelGetLength(_streamHandles.Stream);
            if (_length < 0)
            {
                YargLogger.LogFormatError("Failed to get channel length in bytes: {0}!", Bass.LastError);
            }

            double volume = GlobalAudioHandler.GetTrueVolume(stem);
            if (clampStemVolume && volume < MINIMUM_STEM_VOLUME)
            {
                volume = MINIMUM_STEM_VOLUME;
            }
            SetVolume_Internal(volume);
        }

        protected override void SetWhammyPitch_Internal(float percent)
        {
            // If we have pitch effect, pitch
            if (_streamHandles.PitchShift == null)
            {
                return;
            }

            // Calculate shift
            _pitchRatio = Mathf.Pow(2, -(GlobalAudioHandler.WhammyPitchShiftAmount * percent) / 12);
            if (!_streamHandles.PitchShift.SetRatio(_pitchRatio))
            {
                YargLogger.LogError("Failed to set pitch on stream!");
            }
            if (_reverbHandles.PitchShift != null && !_reverbHandles.PitchShift.SetRatio(_pitchRatio))
            {
                YargLogger.LogError("Failed to set pitch on reverb!");
            }
        }

        protected override float GetWhammyPitch_Internal()
        {
            return _streamHandles.PitchShift == null ? 0f : _pitchRatio;
        }

        protected override void SetPosition_Internal(double position)
        {
            if (_sourceHandle != 0)
            {
                BassMix.SplitStreamReset(_sourceHandle);
            }

            long bytes = Bass.ChannelSeconds2Bytes(_streamHandles.Stream, position);
            if (bytes < 0)
            {
                YargLogger.LogFormatError("Failed to get byte position at {0}!", position);
                return;
            }

            // Don't attempt to seek past the end of the stream
            if (_length > 0 && bytes > _length)
            {
                bytes = _length - 1;
            }


            bool success = BassMix.ChannelSetPosition(_streamHandles.Stream, bytes, PositionFlags.Bytes | PositionFlags.MixerReset);
            if (!success)
            {
                YargLogger.LogFormatError("Failed to seek to position {0} (bytes {1}, length {2}: {3}!", position, bytes, _length, Bass.LastError);
            }

            // Publish after the mixer seek so the next DSP callback cannot retain pre-seek tail.
            _streamHandles.PitchShift?.RequestReset();
            _reverbHandles.PitchShift?.RequestReset();
            _reverbDsp?.RequestReset();
        }

        protected override void SetVolume_Internal(double volume)
        {
            _volume = volume;

            // Using ChannelSlideAttribute with a duration of 0 here instead of ChannelSetAttribute
            // This will cancel any slides in progress that were started SetReverb_Internal
            if (!Bass.ChannelSlideAttribute(_streamHandles.Stream, ChannelAttribute.Volume, (float) volume, 0))
            {
                YargLogger.LogFormatError("Failed to set stream volume: {0}!", Bass.LastError);
            }

            float reverbVolume = _isReverbing ? (float) volume * BassHelpers.REVERB_VOLUME_MULTIPLIER : 0;

            if (!Bass.ChannelSlideAttribute(_reverbHandles.Stream, ChannelAttribute.Volume, reverbVolume, 0))
            {
                YargLogger.LogFormatError("Failed to set reverb volume: {0}!", Bass.LastError);
            }
        }

        // Called while loading with the wet stream muted. Keep the lazy path for
        // settings changes, missing stems and retrying a failed initialization.
        internal void PrewarmReverb()
        {
            _reverbPrimed = PrepareReverb();
        }

        private bool PrepareReverb()
        {
            if (_reverbDsp != null)
            {
                return true;
            }

#if ENABLE_PROFILER
            using var setupSample = _setupMarker.Auto();
#endif
            _reverbHandles.LowEQ = BassHelpers.AddEqToChannel(_reverbHandles.Stream, BassHelpers.LowEqParams);
            _reverbHandles.MidEQ = BassHelpers.AddEqToChannel(_reverbHandles.Stream, BassHelpers.MidEqParams);
            _reverbHandles.HighEQ = BassHelpers.AddEqToChannel(_reverbHandles.Stream, BassHelpers.HighEqParams);
            if (_reverbHandles.LowEQ == 0 || _reverbHandles.MidEQ == 0 ||
                _reverbHandles.HighEQ == 0)
            {
                RemoveReverbEq();
                return false;
            }

#if ENABLE_PROFILER
            using var dspSample = _dspMarker.Auto();
#endif
            _reverbDsp = BassHelpers.CreateReverb(SettingsManager.Settings.CurrentReverbMode,
                _reverbHandles.Stream,
                dryMix: 0.0f,
                wetMix: 1.0f,
                roomSize: 0.8f,
                damp: 0.5f,
                width: 1.0f);
            if (_reverbDsp == null)
            {
                RemoveReverbEq();
                return false;
            }
            return true;
        }

        protected override void SetReverb_Internal(bool reverb)
        {
            _isReverbing = reverb;
            if (reverb)
            {
                if (!PrepareReverb())
                {
                    _isReverbing = false;
                    return;
                }

                // Discard any audio processed while muted before the first activation.
                if (_reverbPrimed)
                {
                    _reverbDsp.RequestReset();
                    _reverbPrimed = false;
                }

                float volume = (float) (_volume * BassHelpers.REVERB_VOLUME_MULTIPLIER);
                if (!Bass.ChannelSlideAttribute(_reverbHandles.Stream, ChannelAttribute.Volume, volume, BassHelpers.REVERB_SLIDE_IN_MILLISECONDS))
                {
                    YargLogger.LogFormatError("Failed to set reverb volume: {0}!", Bass.LastError);
                }
            }
            else
            {
                // No reverb is applied, but let the reverb stream slide out/fade out naturally
                if (_reverbDsp == null) return;

                if (!Bass.ChannelSlideAttribute(_reverbHandles.Stream, ChannelAttribute.Volume, 0, BassHelpers.REVERB_SLIDE_OUT_MILLISECONDS))
                {
                    YargLogger.LogFormatError("Failed to set reverb volume: {0}!", Bass.LastError);
                }
            }
        }

        protected override void DisposeUnmanagedResources()
        {
            _reverbDsp?.Dispose();
            _reverbDsp = null;
        }

        private void RemoveReverbEq()
        {
            RemoveFx(ref _reverbHandles.LowEQ);
            RemoveFx(ref _reverbHandles.MidEQ);
            RemoveFx(ref _reverbHandles.HighEQ);
        }

        private void RemoveFx(ref int fxHandle)
        {
            if (fxHandle == 0)
            {
                return;
            }

            if (!Bass.ChannelRemoveFX(_reverbHandles.Stream, fxHandle))
            {
                YargLogger.LogFormatError("Failed to remove reverb EQ effect: {0}!", Bass.LastError);
            }
            fxHandle = 0;
        }
    }
}
