#pragma once

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <numbers>
#include <vector>

namespace yarg::audio {

// Shifts pitch by reading the source faster or slower than real time through a windowed-sinc filter that
// also removes frequencies the new rate cannot represent. At a pitch of 1 it copies samples unchanged.
class InputResampler final {
public:
    void configure(int channels, int maximumFrames, double maximumPitch) {
        channels_ = channels;
        maximumPitch_ = maximumPitch;
        history_.assign(channels, std::vector<float>(maximumFrames + 3 * reach(maximumPitch) + 4, 0.0f));
        weights_.resize(2 * reach(maximumPitch) + 1);
        for (int i = 0; i < static_cast<int>(kernel_.size()); ++i) {
            kernel_[i] = kernelAt(static_cast<double>(i) / KERNEL_STEPS);
        }
        reset();
    }

    void reset() {
        for (auto& samples : history_) {
            std::fill(samples.begin(), samples.end(), 0.0f);
        }
        stored_ = reach(maximumPitch_);
        firstFrame_ = -stored_;
        position_ = 0;
    }

    static int lookahead(double pitch) { return reach(pitch) + 2; }

    double position() const { return position_; }

    void setPitch(double pitch) {
        pitch_ = pitch;
        if (pitch == 1) {
            position_ = std::round(position_);
        }
    }

    int framesNeeded(int outputFrames) const {
        if (outputFrames == 0) {
            return 0;
        }
        const double last = position_ + (outputFrames - 1) * pitch_;
        const auto end = static_cast<std::int64_t>(std::floor(last)) + 1 + (pitch_ == 1 ? 0 : reach(pitch_));
        return static_cast<int>(std::max<std::int64_t>(0, end - firstFrame_ - stored_));
    }

    void write(const float* interleaved, int frames) {
        for (int channel = 0; channel < channels_; ++channel) {
            for (int frame = 0; frame < frames; ++frame) {
                history_[channel][stored_ + frame] = interleaved[frame * channels_ + channel];
            }
        }
        stored_ += frames;
    }

    void read(float* const* outputs, int frames) {
        if (pitch_ == 1) {
            const auto offset = static_cast<std::int64_t>(position_) - firstFrame_;
            for (int channel = 0; channel < channels_; ++channel) {
                std::copy_n(history_[channel].data() + offset, frames, outputs[channel]);
            }
        } else {
            for (int frame = 0; frame < frames; ++frame) {
                interpolate(outputs, frame);
            }
        }
        position_ += frames * pitch_;
        discardConsumed();
    }

private:
    static constexpr int ZERO_CROSSINGS = 24;
    static constexpr int KERNEL_STEPS = 512;
    static constexpr double KERNEL_BETA = 9;
    static constexpr double PASSBAND = 0.94;

    static double kernelAt(double x) {
        if (x >= ZERO_CROSSINGS) {
            return 0;
        }
        const double ratio = x / ZERO_CROSSINGS;
        const double window = std::exp(KERNEL_BETA * (std::sqrt(1 - ratio * ratio) - 1));
        const double angle = std::numbers::pi * x;
        return window * (x == 0 ? 1 : std::sin(angle) / angle);
    }

    static double cutoff(double pitch) { return PASSBAND / std::max(1.0, pitch); }

    static int reach(double pitch) { return static_cast<int>(std::ceil(ZERO_CROSSINGS / cutoff(pitch))); }

    void interpolate(float* const* outputs, int frame) {
        const double source = position_ + frame * pitch_;
        const auto centre = static_cast<std::int64_t>(std::floor(source));
        const int radius = reach(pitch_);
        const int count = 2 * radius;
        const double scale = cutoff(pitch_) * KERNEL_STEPS;
        const double firstDistance = static_cast<double>(centre - radius + 1) - source;
        float total = 0;
        for (int i = 0; i < count; ++i) {
            const auto step = static_cast<float>(std::abs(firstDistance + i) * scale);
            const int index = std::min(static_cast<int>(step), static_cast<int>(kernel_.size()) - 2);
            const float fraction = std::min(step - index, 1.0f);
            weights_[i] = static_cast<float>(kernel_[index] + (kernel_[index + 1] - kernel_[index]) * fraction);
            total += weights_[i];
        }
        const auto start = centre - radius + 1 - firstFrame_;
        for (int channel = 0; channel < channels_; ++channel) {
            const float* samples = history_[channel].data() + start;
            float sum = 0;
            for (int i = 0; i < count; ++i) {
                sum += samples[i] * weights_[i];
            }
            outputs[channel][frame] = sum / total;
        }
    }

    void discardConsumed() {
        const auto keepFrom = static_cast<std::int64_t>(std::floor(position_)) - reach(maximumPitch_);
        const int count = static_cast<int>(std::clamp<std::int64_t>(keepFrom - firstFrame_, 0, stored_));
        for (auto& samples : history_) {
            std::copy(samples.begin() + count, samples.begin() + stored_, samples.begin());
        }
        stored_ -= count;
        firstFrame_ += count;
    }

    int channels_ = 0;
    double maximumPitch_ = 1;
    double pitch_ = 1;
    double position_ = 0;
    std::int64_t firstFrame_ = 0;
    int stored_ = 0;
    std::array<double, ZERO_CROSSINGS * KERNEL_STEPS + 2> kernel_{};
    std::vector<float> weights_;
    std::vector<std::vector<float>> history_;
};

}
