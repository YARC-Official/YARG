# Vocal replay compatibility fixtures

`scoring.json` contains results from Core `adc3888a0268afc6c0e15f6891f611f0bdc7637b`. The chart is synthetic. `VocalReplayGoldenTests` defines the notes, exact inputs and fixed updates. Each case records the baseline commit, replay/engine/profile versions, and SHA-256 fingerprints of the chart, inputs and update times. Input times and payloads are hashed as their original binary values in order.

The twelve cases cover regular Solo, fixed HARM1/2/3, old Free Harmonies and its HARM1-dependent fallback, and cooperative Solo and Harmony including silent microphone slots. Fixed HARM2/3 record the analyzer index 0 and the recorded Unity index separately. A phrase authored only on HARM2 distinguishes the historical primary registration track from cooperative merged registration. The mixed band run combines old Free Harmony, a cooperative singer and a fixed part in separate engine slots. A carry-only phrase makes the regular Solo fixture detect a one-part coordinator substitution.

Unity gameplay owns the displayed band combo. The Core fixture captures each vocalist’s combo and the EngineManager band score, multiplier and stars. The event columns are engine slot, current tick, event name and event payload. The driver uses the real engines, queues each input at the first update that reaches its timestamp and keeps equal-time order. Phrase percentages and elapsed star-power time are rounded to nine fractional digits to make the traces readable. These are baseline compatibility records for the synthetic cases, not an assertion that every older engine revision reproduces its original score.

## One-shot capture

Run this from the pre-factory Core test revision to reproduce the baseline in a scratch directory. The test suite reads the repository fixtures and fails on missing or changed expectations. Never regenerate expected values against the implementation under test.

```bash
vocal_capture_dir=$(mktemp -d)
git archive adc3888a0268afc6c0e15f6891f611f0bdc7637b | tar -xf - -C "$vocal_capture_dir"
vocal_capture_tests="$vocal_capture_dir/YARG.Core.UnitTests/Replays"
mkdir -p "$vocal_capture_tests"
cp YARG.Core.UnitTests/Replays/VocalGoldenTestSupport.cs \
   YARG.Core.UnitTests/Replays/VocalReplayGoldenTests.cs "$vocal_capture_tests/"

cat > "$vocal_capture_tests/VocalFixtureCapture.cs" <<'CS'
using System.Text.Json;
using NUnit.Framework;

namespace YARG.Core.UnitTests.Replays;

public sealed class VocalFixtureCapture
{
    [Test]
    public void WriteScoringBaseline()
    {
        var results = VocalReplayGoldenTests.ScenarioNames.ToDictionary(name => name, name =>
        {
            var result = VocalReplayGoldenTests.Capture(name);
            Assert.That(JsonElement.DeepEquals(result, VocalReplayGoldenTests.Capture(name)), Is.True, name);
            return result;
        });
        File.WriteAllText(Environment.GetEnvironmentVariable("YARG_VOCAL_CAPTURE_OUTPUT")!,
            JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
    }
}
CS

YARG_VOCAL_CAPTURE_OUTPUT="$vocal_capture_dir/scoring.json" \
  dotnet test "$vocal_capture_dir/YARG.Core.UnitTests/YARG.Core.UnitTests.csproj" \
  --filter FullyQualifiedName~VocalFixtureCapture
```

Compare the scratch output as JSON with the checked-in reference. Keep each fixture's commit, input and schedule fingerprints intact after the refactor. If the capture helper's engine construction changes, use the original fixture revision of the helper with the pinned production snapshot.

## Replay files and profile bytes

`manifest.json` lists the historical writer revision and SHA-256 for each
fixture. Each gameplay replay was written with the production frame, data and
metadata serializers from its listed Git revision. The metadata-only examples
were assembled directly from the two historical header layouts. The synthetic
frames contain equal-time pitch and percussion inputs, a signed-zero pitch
payload, fixed stored stats and exact update times. The six-frame format-20
fixture covers the three original mode-15 instrument identities and mode-16
cooperative Solo and Harmony with up to seven declared slots. The version-5
profile is a standalone fixture for pre-explicit-mode instrument inference.

The two version-10 profile fixtures come from different writers. Upstream
stored venue fields in format-19 replays, while the multi-mic branch stored
the vocal chart preference in format-20 replays. The enclosing replay version
distinguishes those layouts. The version-11 fixture adds the menu-control flag.

The format-9 replay comes from `29928a1a`, which wrote a carry-note byte
without changing the replay or engine version. An earlier 9/4 archive at
`13da9b4c` writes no carry byte. On the pinned baseline, its three-input
fixture decodes as Valid but with zero inputs and update times. This existing
decoder defect is outside the replay formats that already play back correctly.
