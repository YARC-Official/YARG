# Time Stretching in YARG

Time stretching changes how fast a song plays without changing its pitch. YARG uses it in two places:

- **Changing the song speed**, for example slowing a song to 50% to practise it.
- **Keeping the music in sync.** If the audio drifts slightly from the notes, YARG briefly speeds it up or slows it down to catch up.

## Choosing a Mode

The **Effects** option under **Sound** settings picks which time stretcher is used:

- **Quality** uses YargStretch, YARG's own time stretcher. This page explains how it works.
- **Performance** uses the one built into BASS_FX, the audio effects library YARG ships with.

The same option also picks which reverb is used.

## The Basic Idea

You can't just play a recording slower, because that lowers the pitch too. Instead, YargStretch does this:

1. It cuts the song into short, overlapping slices, each about a tenth of a second long.
2. It breaks each slice into the separate frequencies it contains, from low to high.
3. It puts the slices back together with different spacing: further apart to slow down, closer together to speed up.

The hard part is step 3. Once the slices have moved, their sound waves no longer line up. If nothing is done about that, notes wobble or cancel out and drums turn to mush. Most of YargStretch is about lining the waves back up.

All the instruments are mixed together before this happens, so they can't drift apart from each other.

## Keeping Bass Clear and Drums Sharp

The length of a slice is a trade-off. Long slices can tell close bass notes apart, but they blur drum hits. Short slices keep drum hits sharp, but muddle bass notes.

YargStretch avoids choosing by using three lengths at once: long for bass (below 400 Hz), medium for the middle (400 to 2500 Hz), and short for treble (above 2500 Hz). The three share as much of the work as they can, to save CPU.

## Lining the Waves Back Up

For each frequency, YargStretch weighs two things:

- **What came just before.** A steady note should carry on smoothly from the last slice.
- **What its neighbours are doing.** Nearby frequencies in a drum hit start together, and should stay together.

It then finds the best balance between the two. In the bass it is careful about tying neighbours together, because two close bass notes would cancel each other out. In the treble it does so more freely.

Left and right are moved together, so instruments stay where they were in the stereo image.

## Avoiding Echoes Before Drum Hits

Slowing a song down can smear a drum hit so that you hear a faint echo just before it. This comes from slices that only catch the hit near their edge. YargStretch fades the hit out of those slices and lets the slices that caught it near the middle play it instead.

## Playing at Normal Speed

At 100% there is nothing to stretch, so YargStretch passes the sound through almost untouched. When you go back to 100% from another speed, it blends into the original sound over about a tenth of a second, so there is no click or dip in volume.

## When Pitch Follows Speed

With **Chipmunk Speed** turned on, the pitch rises and falls with the speed, like a tape played faster or slower. In that case the song really is just played faster or slower, and there is nothing left to stretch. This gives the cleanest result. Only the brief sync corrections still use stretching.

Whammy is separate. It has its own pitch shifter and does not use YargStretch.

## Keeping the Volume Even

Slowing a song down can make some parts slightly louder or quieter than they should be. YargStretch slowly compares the bass, middle and treble with the original and nudges them back. The changes are small, between about -2 and +1 decibels, and only happen when a song is slowed down.

## Delay

YargStretch needs to hear a little of what comes next before it can produce sound. It works about 52 ms ahead on the way in and holds sound for about 52 ms on the way out. YARG knows about this delay and allows for it, so it does not put the music out of sync with the notes.

A change of speed takes up to about 58 ms to come through. [Song synchronization](song_sync.md) and [the audio pipeline](audio_pipeline.md) explain how YARG handles this and the other delays in playback.

## What Still Doesn't Sound Perfect

- Very low bass chords, around the lowest notes of a bass guitar, can still wobble.
- Very slow speeds and busy mixes can sound a little metallic, and drum hits can be softer than in the original.
- The settings were chosen by measuring test clips, not by a proper listening test.

## For Developers

Delays and sizes on this page are for 44.1 kHz audio. The exact values are in the code:

| Part | File |
| --- | --- |
| Connects YargStretch to the rest of the audio code, and tracks the song position | [StretchTempoStream.cpp](../Native/YargAudio/src/stretch/StretchTempoStream.cpp) |
| Main time stretcher | [YargStretch.h](../Native/YargAudio/src/stretch/YargStretch.h) |
| The three slice lengths | [WindowLayers.h](../Native/YargAudio/src/stretch/WindowLayers.h) |
| Splitting sound into frequencies and back | [HalfBinTransform.h](../Native/YargAudio/src/stretch/HalfBinTransform.h) |
| Lining the waves back up | [PhaseSolver.h](../Native/YargAudio/src/stretch/PhaseSolver.h) |
| Changing pitch along with speed | [InputResampler.h](../Native/YargAudio/src/stretch/InputResampler.h) |
| Keeping the volume even | [EnvelopeEq.h](../Native/YargAudio/src/stretch/EnvelopeEq.h) |

This kind of time stretcher is called a phase vocoder, which is the term to search for if you want to read more.

## Credits and Licences

YargStretch started from [Signalsmith Stretch](https://github.com/Signalsmith-Audio/signalsmith-stretch) ([licence](../Native/YargAudio/third_party/signalsmith-stretch-LICENSE.txt)). It uses [PFFFT](https://bitbucket.org/jpommier/pffft) to split sound into frequencies ([licence](../Native/YargAudio/third_party/pffft/pffft.h)). The game includes both licences in [YargAudio-Licenses.txt](../Assets/StreamingAssets/YargAudio-Licenses.txt).
