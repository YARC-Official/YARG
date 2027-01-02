#pragma once

#include "stretch/EnvelopeEq.h"
#include "stretch/PhaseSolver.h"
#include "stretch/WindowLayers.h"

#include <algorithm>
#include <cmath>
#include <complex>
#include <numbers>
#include <vector>

namespace yarg::audio {

// Changes playback speed without changing pitch. Each output frame analyses the source around its mapped
// position, solves for phases that continue the previous frame, and overlap-adds the result. When input and
// output advance equally the source spectrum passes through unchanged.
//
// Derived from Signalsmith Stretch 1.3.2 by Geraint Luff (Signalsmith Audio), MIT License:
//   https://github.com/Signalsmith-Audio/signalsmith-stretch
//   See third_party/signalsmith-stretch-LICENSE.txt.
// Phase integration follows Prusa and Holighaus, "Phase vocoder done right", EUSIPCO 2017.
class YargStretch final {
public:
    using Complex = std::complex<float>;

    void configure(int channels, double sampleRate, int blockSamples, int hop) {
        channels_ = channels;
        layers_.configure(channels, sampleRate, blockSamples, hop);
        const int bins = layers_.bins();
        solver_.configure(channels, bins);
        envelopeEq_.configure(layers_, channels, sampleRate);
        const auto count = static_cast<std::size_t>(bins) * channels;
        for (auto* spectrum : {&input_, &previousInput_, &timeWeighted_, &output_}) {
            spectrum->assign(count, Complex());
        }
        for (auto* values : {&energy_, &frequencyOffset_, &phaseAdvance_, &timeOffset_}) {
            values->assign(count, 0);
        }
        advance_.resize(bins);
        for (int bin = 0; bin < bins; ++bin) {
            advance_[bin] = Complex(std::polar(1.0, 2 * std::numbers::pi * layers_.binToFrequency(bin) * layers_.hop()));
        }
        reset();
    }

    int inputLatency() const { return layers_.inputLatency(); }
    int outputLatency() const { return layers_.outputLatency(); }

    void reset() {
        layers_.reset();
        solver_.reset();
        clearHistory();
        inputPosition_ = 0;
        samplesUntilFrame_ = 0;
        silentSamples_ = 0;
        repositioned_ = true;
        startStretch_ = 1;
    }

    void seek(const float* const* inputs, int samples, double speed) {
        reset();
        pushInput(inputs, 0, samples);
        startStretch_ = static_cast<float>(1 / std::max(speed, 1.0 / layers_.hop()));
    }

    void process(const float* const* inputs, int inputSamples, float* const* outputs, int outputSamples) {
        if (skipSilence(inputs, inputSamples, outputs, outputSamples)) {
            return;
        }
        int copied = 0;
        for (int i = 0; i < outputSamples; ++i) {
            if (samplesUntilFrame_ == 0) {
                const int offset = static_cast<int>(
                    std::lround(static_cast<double>(i) * inputSamples / outputSamples));
                pushInput(inputs, copied, offset);
                copied = offset;
                renderFrame(offset - inputPosition_, inputSamples == outputSamples);
                inputPosition_ = offset;
                samplesUntilFrame_ = layers_.hop();
            }
            const int sample = layers_.hop() - samplesUntilFrame_;
            for (int channel = 0; channel < channels_; ++channel) {
                outputs[channel][i] = envelopeEq_.filter(channel, layers_.readOutput(channel, sample), sourceWeight_);
            }
            envelopeEq_.advance();
            --samplesUntilFrame_;
        }
        pushInput(inputs, copied, inputSamples);
        inputPosition_ -= inputSamples;
    }

private:
    static constexpr float PI = std::numbers::pi_v<float>;
    static constexpr float TINY = 1e-30f;
    static constexpr float SILENCE_ENERGY = 1e-15f;
    static constexpr float EQ_MINIMUM_STRETCH = 1.01f;
    static constexpr float STRETCH_SMOOTHING = 0.05f;
    static constexpr float STRETCH_SNAP_RATIO = 0.1f;
    static constexpr float MAX_PHASE_ADVANCE = 3 * PI;
    static constexpr float MAX_REACH = 2;
    static constexpr float REACH_FADE = 1;
    static constexpr float MINIMUM_REACH_GAIN = 1e-4f;

    void clearHistory() {
        std::fill(output_.begin(), output_.end(), Complex());
        std::fill(input_.begin(), input_.end(), Complex());
        std::fill(frequencyOffset_.begin(), frequencyOffset_.end(), 0.0f);
        envelopeEq_.reset();
        sourceWeight_ = 1;
        smoothStretch_ = 1;
    }

    void pushInput(const float* const* inputs, int from, int to) {
        const int count = std::min(to - from, layers_.blockSamples() + layers_.hop());
        if (count <= 0) {
            return;
        }
        layers_.pushInput(inputs, to - count, count);
    }

    bool skipSilence(const float* const* inputs, int inputSamples, float* const* outputs, int outputSamples) {
        float energy = 0;
        for (int channel = 0; channel < channels_; ++channel) {
            for (int i = 0; i < inputSamples; ++i) {
                energy += inputs[channel][i] * inputs[channel][i];
            }
        }
        if (energy >= SILENCE_ENERGY) {
            silentSamples_ = 0;
            return false;
        }
        if (silentSamples_ < 2 * layers_.blockSamples()) {
            silentSamples_ += std::max(inputSamples, 1);
            return false;
        }
        clearHistory();
        repositioned_ = true;
        startStretch_ = static_cast<float>(outputSamples) / std::max(inputSamples, 1);
        samplesUntilFrame_ = 0;
        inputPosition_ = 0;
        pushInput(inputs, 0, inputSamples);
        for (int channel = 0; channel < channels_; ++channel) {
            std::fill_n(outputs[channel], outputSamples, 0.0f);
        }
        return true;
    }

    void renderFrame(int inputInterval, bool unitySpeed) {
        const int hop = layers_.hop();
        const bool copySource = unitySpeed && (repositioned_ ? startStretch_ == 1 : inputInterval == hop);
        const float stretch = copySource ? 1 :
            repositioned_ ? startStretch_ : static_cast<float>(hop) / std::max(1, inputInterval);
        trackStretch(stretch);
        sourceWeight_ = copySource ?
            std::min(1.0f, sourceWeight_ + static_cast<float>(hop) / layers_.blockSamples()) : 0;
        if (sourceWeight_ == 1) {
            layers_.analyse(input_, 0);
            output_ = input_;
            std::fill(frequencyOffset_.begin(), frequencyOffset_.end(), 0.0f);
        } else {
            layers_.analyse(previousInput_, hop);
            layers_.analyse(input_, 0);
            layers_.timeWeightLatest(timeWeighted_);
            predict();
            solver_.solve(layers_, {input_, previousInput_, energy_, phaseAdvance_, timeOffset_, stretch}, output_);
            if (copySource) {
                blendTowardSource();
            }
        }
        repositioned_ = false;
        layers_.synthesise(input_, output_);
        envelopeEq_.setReference(input_, !copySource && smoothStretch_ > EQ_MINIMUM_STRETCH);
    }

    void trackStretch(float stretch) {
        const float difference = stretch - smoothStretch_;
        const bool snap = std::abs(difference) > smoothStretch_ * STRETCH_SNAP_RATIO;
        smoothStretch_ += difference * (snap ? 1 : STRETCH_SMOOTHING);
    }

    void predict() {
        const int bins = layers_.bins();
        const int hop = layers_.hop();
        for (int bin = 0; bin < bins; ++bin) {
            const float width = layers_.windowWidth(bin);
            const Complex advance = advance_[bin];
            for (int channel = 0; channel < channels_; ++channel) {
                const int i = channel * bins + bin;
                const float power = std::norm(input_[i]);
                const Complex ratio = timeWeighted_[i] * std::conj(input_[i]) / (power + TINY);
                const float frequencyOffset = std::clamp(ratio.imag() / (width * width) * hop,
                    -MAX_PHASE_ADVANCE, MAX_PHASE_ADVANCE);
                timeOffset_[i] = ratio.real();
                energy_[i] = power * reachGain(ratio.real(), width);
                phaseAdvance_[i] = 0.5f * (frequencyOffset_[i] + frequencyOffset);
                frequencyOffset_[i] = frequencyOffset;
                output_[i] *= advance * std::polar(1.0f, phaseAdvance_[i]);
            }
        }
    }

    float reachGain(float timeOffset, float width) const {
        const float reach = std::abs(timeOffset) * smoothStretch_ / width;
        const float gain = std::clamp((MAX_REACH + REACH_FADE - reach) / REACH_FADE, 0.0f, 1.0f);
        return std::max(gain * gain, MINIMUM_REACH_GAIN);
    }

    void blendTowardSource() {
        const int bins = layers_.bins();
        for (int bin = 0; bin < bins; ++bin) {
            Complex difference = 0;
            for (int channel = 0; channel < channels_; ++channel) {
                const int i = channel * bins + bin;
                difference += input_[i] * std::conj(output_[i]);
            }
            const Complex rotation = std::polar(1.0f, std::arg(difference) * sourceWeight_);
            for (int channel = 0; channel < channels_; ++channel) {
                output_[channel * bins + bin] *= rotation;
            }
        }
    }

    int channels_ = 0;
    WindowLayers layers_;
    PhaseSolver solver_;
    EnvelopeEq envelopeEq_;
    std::vector<Complex> advance_;
    std::vector<Complex> input_;
    std::vector<Complex> previousInput_;
    std::vector<Complex> timeWeighted_;
    std::vector<Complex> output_;
    std::vector<float> energy_;
    std::vector<float> frequencyOffset_;
    std::vector<float> phaseAdvance_;
    std::vector<float> timeOffset_;
    int inputPosition_ = 0;
    int samplesUntilFrame_ = 0;
    int silentSamples_ = 0;
    bool repositioned_ = true;
    float startStretch_ = 1;
    float smoothStretch_ = 1;
    float sourceWeight_ = 1;
};

}
