# Native dependencies

PFFFT is an unmodified dependency that YARG's time stretching engine (`src/stretch/YargStretch.h`) uses for its fast Fourier transforms. The engine is derived from Signalsmith Stretch 1.3.2.

| Library | Version | Upstream commit | License | Location |
| --- | --- | --- | --- | --- |
| [PFFFT](https://bitbucket.org/jpommier/pffft) | 2026-10-16 | 67a4a6a113179ab4ac398298f46fce8dd60498dc | [FFTPACK](pffft/pffft.h) | `third_party/pffft/` |
| [Signalsmith Stretch](https://github.com/Signalsmith-Audio/signalsmith-stretch) | 1.3.2 | 57b93f4e9206a089a45387eaa39bdc9f310d3308 | [MIT](signalsmith-stretch-LICENSE.txt) | Integrated in `src/stretch/YargStretch.h` |

The current reconstruction, transient protection, stereo handling, noise processing, and spectral shaping are documented in [Time Stretching in YARG](../../../docs/time-stretch.md). Phase reconstruction is adapted from Průša and Holighaus, *Phase Vocoder Done Right*, EUSIPCO 2017, pp. 976–980.

Both original notices are included in `Assets/StreamingAssets/YargAudio-Licenses.txt`, so Unity includes them alongside the native plugins in player builds.
