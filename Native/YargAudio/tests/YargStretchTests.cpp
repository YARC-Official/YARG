#include "stretch/InputResampler.h"
#include "stretch/YargStretch.h"
#include "Test.h"

#include <algorithm>
#include <cmath>
#include <complex>
#include <functional>
#include <numbers>
#include <vector>

namespace {

using yarg::audio::InputResampler;
using yarg::audio::YargStretch;

constexpr double PI = std::numbers::pi;
constexpr int BLOCK_FRAMES = 256;
constexpr int WARMUP_BLOCKS = 200;

using Source = std::function<double(int)>;

struct Partial {
    double frequency;
    double amplitude;
};

int windowFor(int sampleRate) {
    return static_cast<int>(std::ceil(sampleRate * 0.096 / 512)) * 512;
}

std::vector<float> render(const Source& source, int sampleRate, int channels, double speed, int blocks) {
    YargStretch stretch;
    const int window = windowFor(sampleRate);
    stretch.configure(channels, sampleRate, window, window / 18);
    const int capacity = std::max(window, static_cast<int>(speed * BLOCK_FRAMES) + 2);
    std::vector<std::vector<float>> input(channels, std::vector<float>(capacity));
    std::vector<std::vector<float>> output(channels, std::vector<float>(BLOCK_FRAMES));
    std::vector<const float*> inputs;
    std::vector<float*> outputs;
    for (int channel = 0; channel < channels; ++channel) {
        inputs.push_back(input[channel].data());
        outputs.push_back(output[channel].data());
    }
    int position = 0;
    const auto fill = [&](int frames) {
        for (int i = 0; i < frames; ++i, ++position) {
            const auto value = static_cast<float>(source(position));
            for (int channel = 0; channel < channels; ++channel) {
                input[channel][i] = channel == 0 ? value : -0.5f * value;
            }
        }
    };
    fill(stretch.inputLatency());
    stretch.seek(inputs.data(), stretch.inputLatency(), speed);
    const int discarded = stretch.outputLatency() / BLOCK_FRAMES;
    std::vector<float> samples;
    double remainder = 0;
    for (int block = 0; block < blocks + discarded; ++block) {
        remainder += BLOCK_FRAMES * speed;
        const int frames = static_cast<int>(remainder);
        remainder -= frames;
        fill(frames);
        stretch.process(inputs.data(), frames, outputs.data(), BLOCK_FRAMES);
        for (int i = 0; i < BLOCK_FRAMES; ++i) {
            REQUIRE(std::isfinite(output[0][i]));
            REQUIRE(std::abs(output[0][i]) < 2);
            if (channels == 2) {
                REQUIRE(std::abs(output[1][i] + 0.5f * output[0][i]) < 1e-5f);
            }
        }
        if (block >= discarded) {
            samples.insert(samples.end(), output[0].begin(), output[0].end());
        }
    }
    return samples;
}

Source partialSource(const std::vector<Partial>& partials, int sampleRate) {
    return [partials, sampleRate](int position) {
        double value = 0;
        for (const auto& partial : partials) {
            value += partial.amplitude * std::sin(2 * PI * partial.frequency * position / sampleRate);
        }
        return value;
    };
}

double coherentPower(const std::vector<float>& samples, double frequency, int sampleRate) {
    const auto rotation = std::polar(1.0, -2 * PI * frequency / sampleRate);
    std::complex<double> phase = 1;
    std::complex<double> sum = 0;
    for (float sample : samples) {
        sum += static_cast<double>(sample) * phase;
        phase *= rotation;
    }
    const double amplitude = 2 * std::abs(sum) / samples.size();
    return amplitude * amplitude / 2;
}

double averagePower(const std::vector<float>& samples, int from, int to) {
    double power = 0;
    for (int i = from; i < to; ++i) {
        power += static_cast<double>(samples[i]) * samples[i];
    }
    return power / (to - from);
}

double coherentShare(const std::vector<float>& samples, const std::vector<Partial>& partials, int sampleRate) {
    double coherent = 0;
    double total = 0;
    for (auto start = samples.begin() + WARMUP_BLOCKS * BLOCK_FRAMES; samples.end() - start >= sampleRate;
        start += sampleRate) {
        const std::vector<float> second(start, start + sampleRate);
        for (const auto& partial : partials) {
            coherent += coherentPower(second, partial.frequency, sampleRate);
        }
        total += averagePower(second, 0, sampleRate);
    }
    return coherent / total;
}

void tonesKeepPitchAtEverySpeed() {
    for (int sampleRate : {8000, 44100, 48000, 96000}) {
        for (double frequency : {55.0, 397.0, 997.3, 2510.0}) {
            for (double speed : {0.1, 0.35, 0.5, 1.0, 2.0}) {
                const std::vector<Partial> tone{{frequency, 0.3}};
                const auto samples = render(partialSource(tone, sampleRate), sampleRate, 1, speed, 800);
                REQUIRE(coherentShare(samples, tone, sampleRate) > 0.95);
            }
        }
    }
}

void closeBassNotesStaySeparate() {
    const std::vector<std::vector<Partial>> chords{
        {{55, 0.2}, {82.4, 0.2}, {110, 0.2}, {146.8, 0.2}},
        {{49, 0.2}, {73.4, 0.2}, {98, 0.2}},
        {{82.4, 0.2}, {110, 0.2}, {146.8, 0.2}, {196, 0.2}},
    };
    for (const auto& notes : chords) {
        for (double speed : {0.35, 0.5, 0.7, 1.25}) {
            const auto samples = render(partialSource(notes, 44100), 44100, 2, speed, 1600);
            REQUIRE(coherentShare(samples, notes, 44100) > 0.9);
        }
    }
}

void unitySpeedReproducesTheSource() {
    const Source source = partialSource({{61, 0.2}, {400, 0.2}, {1627, 0.1}, {2500, 0.1}, {9043, 0.1}}, 44100);
    const auto samples = render(source, 44100, 2, 1, 256);
    for (int i = windowFor(44100) / 2; i < static_cast<int>(samples.size()); ++i) {
        REQUIRE(std::abs(samples[i] - source(i)) < 1e-4);
    }
}

void attacksStayFreeOfPreEcho() {
    constexpr int SAMPLE_RATE = 44100;
    constexpr int PERIOD = SAMPLE_RATE / 2;
    const Source source = [](int position) {
        const int time = position % PERIOD - PERIOD / 2;
        return time < 0 ? 0 : 0.5 * std::exp(-time / 1300.0) *
            (std::sin(2 * PI * 190 * time / SAMPLE_RATE) + std::sin(2 * PI * 3400 * time / SAMPLE_RATE));
    };
    for (double speed : {0.35, 0.5, 0.7}) {
        const auto samples = render(source, SAMPLE_RATE, 1, speed, 1200);
        for (int beat = 1; beat < 5; ++beat) {
            const int onset = static_cast<int>((beat + 0.5) * PERIOD / speed);
            const double before = averagePower(samples, onset - 2600, onset - 260);
            const double after = averagePower(samples, onset, onset + 2600);
            REQUIRE(before < after * 0.02);
        }
    }
}

void silenceDrains() {
    const Source source = [](int position) {
        return position < 20000 ? 0.3 * std::sin(2 * PI * 440 * position / 44100) : 0;
    };
    const auto samples = render(source, 44100, 2, 0.5, 400);
    for (int i = 60000; i < static_cast<int>(samples.size()); ++i) {
        REQUIRE(std::abs(samples[i]) < 1e-6f);
    }
}

void resamplerShiftsPitchCleanly() {
    constexpr int SAMPLE_RATE = 44100;
    for (double pitch : {0.1, 0.7, 1.0, 1.5, 7.3, 32.0}) {
        InputResampler resampler;
        resampler.configure(1, static_cast<int>(BLOCK_FRAMES * 32) + InputResampler::lookahead(32), 32);
        resampler.setPitch(pitch);
        const double frequency = 400 / std::max(1.0, pitch);
        std::vector<float> output(BLOCK_FRAMES);
        float* outputs[] = {output.data()};
        std::vector<float> input;
        int written = 0;
        for (int block = 0; block < 60; ++block) {
            const double start = resampler.position();
            input.resize(resampler.framesNeeded(BLOCK_FRAMES));
            for (auto& sample : input) {
                sample = static_cast<float>(std::sin(2 * PI * frequency * written++ / SAMPLE_RATE));
            }
            resampler.write(input.data(), static_cast<int>(input.size()));
            resampler.read(outputs, BLOCK_FRAMES);
            for (int i = 0; i < BLOCK_FRAMES; ++i) {
                const double position = start + i * pitch;
                if (position > 1000) {
                    REQUIRE(std::abs(output[i] - std::sin(2 * PI * frequency * position / SAMPLE_RATE)) < 1e-3);
                }
            }
        }
    }
}

}

void runYargStretchTests() {
    tonesKeepPitchAtEverySpeed();
    closeBassNotesStaySeparate();
    unitySpeedReproducesTheSource();
    attacksStayFreeOfPreEcho();
    silenceDrains();
    resamplerShiftsPitchCleanly();
}
