#pragma once

#include "signalsmith-linear/fft.h"

#include <algorithm>
#include <array>
#include <bit>
#include <cmath>
#include <complex>
#include <numbers>
#include <vector>

namespace yarg::audio {

// Analyses and resynthesizes audio with a different window length per frequency range: long windows
// separate bass notes, short windows keep high-frequency attacks sharp. The long and middle windows share
// one long transform; the middle one is derived from it by smoothing across bins. The short window has its
// own transform, a third as long, whose bins line up with every third long bin. All ranges are exposed as
// one list of bins in frequency order. Crossover masks are corrected for each window's spectral spread, so
// unmodified layers sum back to the input.
class WindowLayers final {
public:
    using Complex = std::complex<float>;
    static constexpr int LAYERS = 3;

    void configure(int channels, double sampleRate, int blockSamples, int hop) {
        channels_ = channels;
        hop_ = hop;
        blockSamples_ = blockSamples;
        const int shortSize = static_cast<int>(
            std::bit_ceil(static_cast<unsigned int>((blockSamples + RATIO - 1) / RATIO)));
        long_.size = shortSize * RATIO;
        short_.size = shortSize;
        configureWindows(sampleRate);
        configureTransform(long_, LONG);
        configureTransform(short_, SHORT);
        configureKernels();
        configureMasks(sampleRate);
        history_.assign(channels, std::vector<float>(2 * static_cast<std::size_t>(historyKept())));
        ready_.assign(channels, std::vector<float>(hop));
        padded_.resize(long_.size / 2 + 2 * PADDING);
        middle_.assign(channels, std::vector<Complex>(long_.size / 2));
        smoothed_.resize(long_.size / 2);
        reset();
    }

    void reset() {
        for (auto& samples : history_) {
            std::fill(samples.begin(), samples.end(), 0.0f);
        }
        historyEnd_ = historyKept();
        for (auto* transform : {&long_, &short_}) {
            resetOutput(*transform);
        }
    }

    int blockSamples() const { return blockSamples_; }
    int hop() const { return hop_; }
    int bins() const { return longBins() + static_cast<int>(short_.size / 2) - firstShortBin_; }
    int inputLatency() const { return blockSamples_ / 2; }
    int outputLatency() const { return blockSamples_ / 2; }
    int fftSamples(int bin) const { return bin < longBins() ? long_.size : short_.size; }
    int layerOf(int bin) const { return bin < firstMiddleBin_ ? LONG : bin < longBins() ? MIDDLE : SHORT; }
    float windowWidth(int bin) const { return static_cast<float>(windowWidths_[layerOf(bin)]); }
    double windowPower(int bin) const { return windowPowers_[layerOf(bin)]; }

    double binToFrequency(int bin) const {
        return bin < longBins() ? (bin + 0.5) / long_.size : (bin - longBins() + firstShortBin_ + 0.5) / short_.size;
    }

    void pushInput(const float* const* inputs, int from, int count) {
        if (historyEnd_ + count > 2 * historyKept()) {
            for (auto& samples : history_) {
                std::copy(samples.begin() + historyEnd_ - historyKept(), samples.begin() + historyEnd_,
                    samples.begin());
            }
            historyEnd_ = historyKept();
        }
        for (int channel = 0; channel < channels_; ++channel) {
            std::copy_n(inputs[channel] + from, count, history_[channel].begin() + historyEnd_);
        }
        historyEnd_ += count;
    }

    void analyse(std::vector<Complex>& result, int samplesInPast) {
        for (int channel = 0; channel < channels_; ++channel) {
            Complex* target = result.data() + static_cast<std::size_t>(channel) * bins();
            const float* centre = history_[channel].data() + historyEnd_ - samplesInPast - blockSamples_ / 2;
            forward(long_, channel, centre);
            forward(short_, channel, centre);
            std::copy_n(long_.spectra[channel].begin(), firstMiddleBin_, target);
            pad(long_.spectra[channel], 0, middleEnd_);
            smooth(middleAnalysis_, middleBegin_, middleEnd_, middle_[channel].data());
            std::copy(middle_[channel].begin() + firstMiddleBin_, middle_[channel].begin() + longBins(),
                target + firstMiddleBin_);
            std::copy(short_.spectra[channel].begin() + firstShortBin_, short_.spectra[channel].end(),
                target + longBins());
        }
    }

    void timeWeightLatest(std::vector<Complex>& result) {
        for (int channel = 0; channel < channels_; ++channel) {
            Complex* target = result.data() + static_cast<std::size_t>(channel) * bins();
            pad(long_.spectra[channel], 0, firstMiddleBin_);
            differentiate(long_.size, 0, firstMiddleBin_, target);
            pad(middle_[channel], firstMiddleBin_, longBins());
            differentiate(long_.size, firstMiddleBin_, longBins(), target);
            pad(short_.spectra[channel], firstShortBin_, short_.size / 2);
            differentiate(short_.size, firstShortBin_, short_.size / 2, target + longBins() - firstShortBin_);
        }
    }

    void synthesise(const std::vector<Complex>& input, const std::vector<Complex>& output) {
        for (int channel = 0; channel < channels_; ++channel) {
            const std::size_t start = static_cast<std::size_t>(channel) * bins();
            applyRotations(channel, input.data() + start, output.data() + start);
            inverse(long_, channel);
            inverse(short_, channel);
        }
        finishHop();
    }

    float readOutput(int channel, int sample) const { return ready_[channel][sample]; }

private:
    using FFT = signalsmith::linear::RealFFT<float, false, true>;

    struct Transform {
        FFT fft;
        int size = 0;
        std::vector<float> window;
        std::vector<float> time;
        std::vector<std::vector<Complex>> spectra;
        std::vector<std::vector<float>> output;
        std::vector<float> windowProducts;
    };

    enum Layer { LONG, MIDDLE, SHORT };

    static constexpr int RATIO = 3;
    static constexpr std::array<double, LAYERS> WINDOW_SECONDS{0.016, 0.010, 0.0045};
    static constexpr std::array<double, LAYERS - 1> CROSSOVER_HZ{400, 2500};
    static constexpr double CROSSOVER_OCTAVES = 0.6;
    static constexpr double MINIMUM_HALF_WIDTHS = 3;
    static constexpr int MASK_CORRECTION_PASSES = 6;
    static constexpr float MINIMUM_MASK = 1e-6f;
    static constexpr float INITIAL_WINDOW_PRODUCT = 0.1f;
    static constexpr float TINY = 1e-30f;
    static constexpr int SMOOTHING_TAPS = 8;
    static constexpr int DERIVATIVE_TAPS = 6;
    static constexpr int PADDING = SMOOTHING_TAPS;

    void configureWindows(double sampleRate) {
        for (int layer = 0; layer < LAYERS; ++layer) {
            const int samples = windowSamples(layer);
            windowWidths_[layer] = std::min(WINDOW_SECONDS[layer] * sampleRate, samples / (2 * MINIMUM_HALF_WIDTHS));
        }
        for (int layer = 0; layer < LAYERS; ++layer) {
            const int samples = windowSamples(layer);
            windowPowers_[layer] = 0;
            for (int i = 0; i < samples; ++i) {
                const double window = windowAt(layer, i - samples / 2);
                windowPowers_[layer] += window * window;
            }
        }
    }

    double windowAt(int layer, double time) const {
        const double width = windowWidths_[layer];
        return std::exp(-0.5 * time * time / (width * width)) * windowWidths_[MIDDLE] / width;
    }

    static int alignedLongBin(int shortBin) { return shortBin * RATIO + RATIO / 2; }

    int longBins() const { return firstShortBin_ * RATIO; }

    int historyKept() const { return blockSamples_ + hop_; }

    int windowSamples(int layer) const { return layer == SHORT ? std::min(short_.size, blockSamples_) : blockSamples_; }

    void configureTransform(Transform& transform, int layer) {
        const int size = transform.size;
        const int samples = windowSamples(layer);
        transform.fft.resize(size);
        transform.window.resize(samples);
        transform.time.resize(size);
        for (int i = 0; i < samples; ++i) {
            transform.window[i] = static_cast<float>(windowAt(layer, i - samples / 2));
        }
        transform.spectra.assign(channels_, std::vector<Complex>(size / 2));
        transform.output.assign(channels_, std::vector<float>(blockSamples_));
        transform.windowProducts.resize(blockSamples_);
    }

    void configureKernels() {
        const double powerRatio = windowPowers_[LONG] / windowPowers_[MIDDLE];
        for (int tap = 0; tap <= SMOOTHING_TAPS; ++tap) {
            double sum = 0;
            for (int i = 0; i < long_.size; ++i) {
                const double time = i - long_.size / 2.0;
                sum += windowAt(MIDDLE, time) / windowAt(LONG, time) *
                    std::cos(2 * std::numbers::pi * tap * time / long_.size);
            }
            middleAnalysis_[tap] = static_cast<float>(sum / long_.size);
            middleSynthesis_[tap] = static_cast<float>(sum / long_.size * powerRatio);
        }
        double coefficient = 2;
        for (int tap = 1; tap <= DERIVATIVE_TAPS; ++tap) {
            coefficient *= -static_cast<double>(DERIVATIVE_TAPS - tap + 1) / (DERIVATIVE_TAPS + tap);
            derivative_[tap] = static_cast<float>(-coefficient / tap / (4 * std::numbers::pi));
        }
    }

    void pad(const std::vector<Complex>& spectrum, int from, int to) {
        const int count = static_cast<int>(spectrum.size());
        for (int bin = from - PADDING; bin < to + PADDING; ++bin) {
            padded_[bin + PADDING] = bin < 0 ? std::conj(spectrum[-1 - bin]) :
                bin >= count ? std::conj(spectrum[2 * count - 1 - bin]) : spectrum[bin];
        }
    }

    void smooth(const std::array<float, SMOOTHING_TAPS + 1>& kernel, int from, int to, Complex* result) const {
        const float* source = reinterpret_cast<const float*>(padded_.data() + PADDING);
        float* target = reinterpret_cast<float*>(result);
        for (int i = 2 * from; i < 2 * to; ++i) {
            target[i] = source[i] * kernel[0];
        }
        for (int tap = 1; tap <= SMOOTHING_TAPS; ++tap) {
            const float weight = kernel[tap];
            const float* below = source - 2 * tap;
            const float* above = source + 2 * tap;
            for (int i = 2 * from; i < 2 * to; ++i) {
                target[i] += weight * (below[i] + above[i]);
            }
        }
    }

    void differentiate(int size, int from, int to, Complex* result) const {
        const Complex* source = padded_.data() + PADDING;
        for (int bin = from; bin < to; ++bin) {
            result[bin] = 0;
        }
        for (int tap = 1; tap <= DERIVATIVE_TAPS; ++tap) {
            const float weight = derivative_[tap] * size;
            for (int bin = from; bin < to; ++bin) {
                const float real = source[bin - tap].real() - source[bin + tap].real();
                const float imag = source[bin - tap].imag() - source[bin + tap].imag();
                result[bin] += Complex(imag * weight, -real * weight);
            }
        }
    }

    void forward(Transform& transform, int channel, const float* centre) {
        const int half = static_cast<int>(transform.window.size() / 2);
        const float* window = transform.window.data() + half;
        float* time = transform.time.data();
        std::fill(transform.time.begin() + half, transform.time.end() - half, 0.0f);
        for (int i = 0; i < half; ++i) {
            time[i] = centre[i] * window[i];
        }
        for (int i = -half; i < 0; ++i) {
            time[transform.size + i] = -centre[i] * window[i];
        }
        transform.fft.fft(time, transform.spectra[channel].data());
    }

    void inverse(Transform& transform, int channel) {
        transform.fft.ifft(transform.spectra[channel].data(), transform.time.data());
        const int half = static_cast<int>(transform.window.size() / 2);
        const float* window = transform.window.data() + half;
        const float* time = transform.time.data();
        float* output = transform.output[channel].data() + blockSamples_ / 2;
        for (int i = 0; i < half; ++i) {
            output[i] += time[i] * window[i];
        }
        for (int i = -half; i < 0; ++i) {
            output[i] -= time[transform.size + i] * window[i];
        }
    }

    static Complex rotate(Complex value, Complex from, Complex to) {
        const Complex rotation = to * std::conj(from);
        const float magnitude = std::sqrt(std::norm(rotation));
        return magnitude > 0 ? value * (rotation / magnitude) : value;
    }

    void applyRotations(int channel, const Complex* input, const Complex* output) {
        auto& longSpectrum = long_.spectra[channel];
        auto& middle = middle_[channel];
        auto& shortSpectrum = short_.spectra[channel];
        for (int bin = 0; bin < middleEnd_; ++bin) {
            const int owner = bin < longBins() ? bin : longBins() + (bin - longBins()) / RATIO;
            longSpectrum[bin] = bin < firstMiddleBin_ ? output[bin] * masks_[LONG][bin] :
                masks_[LONG][bin] < MINIMUM_MASK ? Complex() :
                rotate(longSpectrum[bin], input[owner], output[owner]) * masks_[LONG][bin];
            if (bin >= middleBegin_) {
                middle[bin] = (bin >= firstMiddleBin_ && bin < longBins() ? output[bin] :
                    rotate(middle[bin], input[owner], output[owner])) * masks_[MIDDLE][bin];
            }
        }
        std::fill(longSpectrum.begin() + middleEnd_, longSpectrum.end(), Complex());
        std::fill(middle.begin(), middle.begin() + middleBegin_, Complex());
        addMiddle(middle, longSpectrum);
        for (int bin = 0; bin < static_cast<int>(shortSpectrum.size()); ++bin) {
            const float mask = masks_[SHORT][alignedLongBin(bin)];
            if (bin >= firstShortBin_) {
                shortSpectrum[bin] = output[longBins() + bin - firstShortBin_] * mask;
            } else {
                const int owner = alignedLongBin(bin);
                shortSpectrum[bin] = mask < MINIMUM_MASK ? Complex() :
                    rotate(shortSpectrum[bin], input[owner], output[owner]) * mask;
            }
        }
    }

    void addMiddle(const std::vector<Complex>& middle, std::vector<Complex>& target) {
        const int end = middleEnd_ + SMOOTHING_TAPS;
        pad(middle, 0, end);
        smooth(middleSynthesis_, 0, end, smoothed_.data());
        for (int bin = 0; bin < end; ++bin) {
            target[bin] += smoothed_[bin];
        }
    }

    void addWindowProducts(Transform& transform) const {
        const int samples = static_cast<int>(transform.window.size());
        const int offset = (blockSamples_ - samples) / 2;
        for (int i = 0; i < samples; ++i) {
            transform.windowProducts[offset + i] += transform.window[i] * transform.window[i] * transform.size;
        }
    }

    void shift(std::vector<float>& samples) const {
        std::copy(samples.begin() + hop_, samples.end(), samples.begin());
        std::fill(samples.end() - hop_, samples.end(), 0.0f);
    }

    void resetOutput(Transform& transform) const {
        for (auto& output : transform.output) {
            std::fill(output.begin(), output.end(), 0.0f);
        }
        auto& products = transform.windowProducts;
        std::fill(products.begin(), products.end(), 0.0f);
        addWindowProducts(transform);
        for (int i = blockSamples_ - hop_ - 1; i >= 0; --i) {
            products[i] += products[i + hop_];
        }
        for (auto& product : products) {
            product *= INITIAL_WINDOW_PRODUCT;
        }
        shift(products);
    }

    void finishHop() {
        for (auto& samples : ready_) {
            std::fill(samples.begin(), samples.end(), 0.0f);
        }
        for (auto* transform : {&long_, &short_}) {
            addWindowProducts(*transform);
            for (int channel = 0; channel < channels_; ++channel) {
                auto& output = transform->output[channel];
                for (int i = 0; i < hop_; ++i) {
                    ready_[channel][i] += output[i] / (transform->windowProducts[i] + TINY);
                }
                shift(output);
            }
            shift(transform->windowProducts);
        }
    }

    void configureMasks(double sampleRate) {
        const int count = long_.size / 2;
        std::array<std::vector<double>, LAYERS> masks;
        for (auto& mask : masks) {
            mask.assign(count, 1);
        }
        for (int bin = 0; bin < count; ++bin) {
            const double hz = (bin + 0.5) / long_.size * sampleRate;
            for (int crossover = 0; crossover < LAYERS - 1; ++crossover) {
                const double position = std::clamp(
                    std::log2(hz / CROSSOVER_HZ[crossover]) / CROSSOVER_OCTAVES + 0.5, 0.0, 1.0);
                const double upper = 0.5 - 0.5 * std::cos(std::numbers::pi * position);
                for (int layer = 0; layer < LAYERS; ++layer) {
                    masks[layer][bin] *= layer > crossover ? upper : 1 - upper;
                }
            }
        }
        for (int pass = 0; pass < MASK_CORRECTION_PASSES; ++pass) {
            std::vector<double> total(count, 0);
            for (int layer = 0; layer < LAYERS; ++layer) {
                addSpread(masks[layer], windowWidths_[layer], total);
            }
            for (auto& mask : masks) {
                for (int bin = 0; bin < count; ++bin) {
                    mask[bin] /= total[bin];
                }
            }
        }
        firstMiddleBin_ = 0;
        while (masks[LONG][firstMiddleBin_] >= masks[MIDDLE][firstMiddleBin_]) {
            ++firstMiddleBin_;
        }
        firstShortBin_ = 0;
        while (masks[MIDDLE][alignedLongBin(firstShortBin_)] >= masks[SHORT][alignedLongBin(firstShortBin_)] ||
            firstShortBin_ * RATIO <= firstMiddleBin_) {
            ++firstShortBin_;
        }
        middleBegin_ = std::max(0, firstMiddleBin_ - DERIVATIVE_TAPS);
        while (middleBegin_ > 0 && masks[MIDDLE][middleBegin_ - 1] >= MINIMUM_MASK) {
            --middleBegin_;
        }
        middleEnd_ = std::min(longBins() + DERIVATIVE_TAPS, count - SMOOTHING_TAPS);
        while (middleEnd_ < count - SMOOTHING_TAPS && masks[MIDDLE][middleEnd_] >= MINIMUM_MASK) {
            ++middleEnd_;
        }
        for (int layer = 0; layer < LAYERS; ++layer) {
            masks_[layer].resize(count);
            for (int bin = 0; bin < count; ++bin) {
                masks_[layer][bin] = static_cast<float>(masks[layer][bin]);
            }
        }
    }

    void addSpread(const std::vector<double>& mask, double width, std::vector<double>& total) const {
        const int count = static_cast<int>(mask.size());
        const double deviation = long_.size / (2 * std::numbers::pi * std::numbers::sqrt2 * width);
        const int radius = static_cast<int>(std::ceil(deviation * 6));
        std::vector<double> kernel(2 * radius + 1);
        double kernelSum = 0;
        for (int offset = -radius; offset <= radius; ++offset) {
            const double value = std::exp(-0.5 * offset * offset / (deviation * deviation));
            kernel[offset + radius] = value;
            kernelSum += value;
        }
        for (int bin = 0; bin < count; ++bin) {
            double sum = 0;
            for (int offset = -radius; offset <= radius; ++offset) {
                int source = bin + offset;
                source = source < 0 ? -1 - source : source;
                source = source >= count ? 2 * count - 1 - source : source;
                sum += mask[std::clamp(source, 0, count - 1)] * kernel[offset + radius];
            }
            total[bin] += sum / kernelSum;
        }
    }

    int channels_ = 0;
    int hop_ = 0;
    int blockSamples_ = 0;
    int firstMiddleBin_ = 0;
    int firstShortBin_ = 0;
    int middleBegin_ = 0;
    int middleEnd_ = 0;
    int historyEnd_ = 0;
    Transform long_;
    Transform short_;
    std::array<double, LAYERS> windowWidths_{};
    std::array<double, LAYERS> windowPowers_{};
    std::array<std::vector<float>, LAYERS> masks_;
    std::array<float, SMOOTHING_TAPS + 1> middleAnalysis_{};
    std::array<float, SMOOTHING_TAPS + 1> middleSynthesis_{};
    std::array<float, DERIVATIVE_TAPS + 1> derivative_{};
    std::vector<std::vector<float>> history_;
    std::vector<std::vector<float>> ready_;
    std::vector<std::vector<Complex>> middle_;
    std::vector<Complex> padded_;
    std::vector<Complex> smoothed_;
};

}
