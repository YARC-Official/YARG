# Time Stretching in YARG

YARG changes playback speed in Practice Mode and makes temporary speed corrections to synchronize audio with gameplay. Choose **Quality** in the **Effects** dropdown under **Sound** settings to use YargStretch. **Performance** uses BASS_FX. This setting also chooses the corresponding reverb implementation.

All stems are mixed before one tempo stream processes the combined audio. The custom engine does not maintain separate playback clocks for individual stems. Its frequency processing can still affect different instruments differently because several sources can overlap within a frequency bin.

## Processing and Timing

YargStretch is derived from Signalsmith Stretch 1.3.2 and uses the bundled `signalsmith-linear` FFT code. It analyzes overlapping windows, modifies their frequency spectra, and reconstructs the waveform through normalized overlap-add.

The native adapter targets a 96 ms analysis frame, rounded up to a multiple of 512 samples, with a minimum of 1024 samples. The synthesis hop is one eighteenth of that frame. At 44.1 kHz, the frame is 4608 samples (104.5 ms) and the hop is 256 samples (5.8 ms). The adapter serves BASS requests from 256-frame processing blocks, carrying fractional input-frame counts between blocks.

At 50% playback speed, input advances half as far as output. At 200%, it advances twice as far. Practice Mode exposes 10% through 200%; the native adapter accepts a wider range for other callers, including temporary synchronization corrections.

Startup and seeks reset and prime the engine. Priming supplies the analysis latency and discards the synthesis warm-up output. The adapter records each processed block's input-frame mapping; playback-position queries interpolate that history. Read-ahead and endpoint delay are handled by the surrounding song pipeline. Processing does not add independent stem offsets or insert local transient speed changes.

The custom engine reports a conservative command-response estimate: its synthesis latency rounded up to whole 256-frame processing blocks, plus one block for output already processed when the request arrives. At 44.1 kHz this is 2560 frames, about 58 ms; measured position feedback begins reflecting a speed change after 2304–2559 frames, depending on where the request falls within a block. This bounds the timing-map response rather than measuring the first perceptible change in the overlapping audio windows. Read-ahead and endpoint queues add their own transport delay separately. See [song synchronization](song_sync.md) and [the audio pipeline](audio_pipeline.md) for buffering and control behavior.

## Window Lengths

A long window separates closely spaced bass notes but smears sharp attacks. A short window does the opposite. YargStretch uses three Gaussian windows, each covering the range it suits:

| Range | Gaussian width (standard deviation) |
| --- | --- |
| Below 400 Hz | 16 ms |
| 400–2500 Hz | 10 ms |
| Above 2500 Hz | 4.5 ms |

To limit processor use, the ranges share work. The bass and middle ranges use one long transform, 6144 points at 44.1 kHz. The middle range's shorter window is applied to that transform's result by blending neighbouring bins, which has the same effect as windowing the audio again. The treble uses a transform a third as long. Its bins line up with every third long bin, so the ranges join into one list of bins and only one set of output phases is solved. The transform sizes are three times a power of two and a power of two, which the FFT code handles fastest.

All ranges share one frame position and hop. Around a crossover, where two windows contribute, the second window receives the same phase rotation as the first, so the two stay aligned. The crossover weights are corrected for each window's spectral spread so that unmodified audio adds back up to the source.

## Preserving Audio at 100%

When the current processing call consumes and produces the same number of samples, and the analysis and synthesis hops match, the engine keeps the source spectrum instead of reconstructing its phase. Startup and seeks at 100% also use this path. Buffering and overlap-add remain in place, so the result is very close to the source but not bit-identical. In tests on music the difference was at least 70 dB below the source.

After a speed change, a shared weight increases over one analysis frame. The engine rotates reconstructed phase toward source phase while preserving spectral magnitude, then copies the source spectrum once the weight reaches one. This avoids an abrupt phase reset that could make overlapping windows partially cancel. The envelope EQ correction fades out with the same weight.

Gameplay can temporarily request a different effective speed even when the selected song speed is 100%. Those hops use phase reconstruction, and the return to source phase begins when the input and output hops match again.

## Pitch

Pitch changes are made by resampling the source before it reaches the stretcher. The stretcher then only makes up the difference between the requested speed and the pitch. When pitch follows song speed, nothing is left to stretch, so the result is a plain resample apart from temporary synchronization corrections.

The resampler is a windowed-sinc filter, which also removes frequencies the new rate cannot represent. The position history accounts for the resampler, and stays continuous when the pitch changes during playback.

## Phase Reconstruction

A phase vocoder estimates how a sound's phase progresses so that changing window spacing does not simply change its pitch. YargStretch reads each bin's exact frequency from the imaginary part of a time-weighted analysis relative to the source spectrum. The time-weighted analysis is also derived by combining neighbouring bins, not by another transform. The real part gives the energy's position within the window.

Two kinds of prediction are combined:

- **Over time**: each bin continues from its phase in the previous output frame. This carries more weight when the measured source phase agrees with the estimated frequency.
- **Between neighbours**: adjacent bins keep the phase relation they have in the source, which holds attacks together. This applies only when that relation is stable between two source frames.

Together they form a tridiagonal system, solved once per frame with a forward and a backward pass. The stability requirement is strict in the bass and looser in the treble. Bins between two close bass notes drift relative to each other, and tying them together makes the notes cancel.

Each bin uses its strongest channel as the reference. Other channels keep their source phase relation to it, which preserves the stereo image.

## Attacks

Slowing down moves energy that sits away from the window's centre further out, by the stretch factor. Past the window's edge it can no longer be placed correctly and is heard as a smear or an echo before the hit. The engine fades out energy whose stretched position would fall more than two window widths from the centre, reaching minimum level at three. The neighbouring frames, where the same attack sits closer to the centre, still render it. There is no separate attack detector or phase reset.

## Broad-Band Volume Matching

The envelope EQ compares broad source-band power with the reconstructed audio. The nominal crossovers are 2000 and 6000 Hz, scaled down at low sample rates. Source references are aligned to the synthesis delay.

Power estimates use a 250 ms time constant and gain changes use 150 ms. Gains are limited to approximately -2 dB through +1 dB. Adaptation requires slowdown above a 1.01 stretch factor and a warm-up interval. At other speeds the gains relax toward unity. Seeks, resets, and sustained silence clear the state.

## Limitations

Bass notes closer than about 20 Hz, such as a low semitone, still beat unevenly. Dense mixtures and very slow playback can still produce metallic texture or softened attacks. The settings were chosen from measurements on synthetic and recorded material, not from formal listening tests.

## Source and Licensing

- [Native adapter](../Native/YargAudio/src/stretch/StretchTempoStream.cpp)
- [Stretch engine](../Native/YargAudio/src/stretch/YargStretch.h)
- [Window layers](../Native/YargAudio/src/stretch/WindowLayers.h)
- [Phase solver](../Native/YargAudio/src/stretch/PhaseSolver.h)
- [Pitch resampler](../Native/YargAudio/src/stretch/InputResampler.h)
- [Envelope EQ](../Native/YargAudio/src/stretch/EnvelopeEq.h)
- [Signalsmith Stretch licence](../Native/YargAudio/third_party/signalsmith-stretch-LICENSE.txt)
- [Signalsmith Linear licence](../Native/YargAudio/third_party/signalsmith-linear/LICENSE.txt)

The distribution includes these notices in [YargAudio-Licenses.txt](../Assets/StreamingAssets/YargAudio-Licenses.txt).
