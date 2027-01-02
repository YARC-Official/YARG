#pragma once

#include "stretch/WindowLayers.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <complex>
#include <numbers>
#include <random>
#include <vector>

namespace yarg::audio {

// Chooses output phases for one stretched frame. Each bin has a temporal target, the phase expected from
// the previous output frame, and a relation to its neighbour measured in the source frame. Weighting both
// by confidence gives a tridiagonal system whose solution keeps tones steady and attacks aligned.
class PhaseSolver final {
public:
    using Complex = std::complex<float>;

    struct Frame {
        const std::vector<Complex>& input;
        const std::vector<Complex>& previousInput;
        const std::vector<float>& energy;
        const std::vector<float>& phaseAdvance;
        const std::vector<float>& timeOffset;
        float stretch;
    };

    void configure(int channels, int bins) {
        channels_ = channels;
        bins_ = bins;
        strongest_.assign(bins, 0);
        significant_.assign(bins, 0);
        diagonal_.assign(bins, 0);
        upper_.assign(bins, WideComplex());
        solution_.assign(bins, WideComplex());
    }

    void reset() { random_.seed(); }

    void solve(const WindowLayers& layers, const Frame& frame, std::vector<Complex>& output) {
        anchorToPreviousFrame(layers, frame, output);
        coupleNeighbours(layers, frame);
        eliminate();
        writeOutput(frame, output);
    }

private:
    using WideComplex = std::complex<double>;

    static constexpr double TINY = 1e-30;
    static constexpr double PI = std::numbers::pi;
    static constexpr float SIGNIFICANT_ENERGY_RATIO = 1e-12f;
    static constexpr double PHASE_ERROR_RANGE = 0.25;
    static constexpr double MAX_NEIGHBOUR_TWIST = 2;
    static constexpr std::array<double, WindowLayers::LAYERS> COUPLING{64, 64, 200};
    static constexpr std::array<double, WindowLayers::LAYERS> MINIMUM_AGREEMENT{0.95, 0.75, 0.5};

    static double wrap(double angle) { return angle - 2 * PI * std::round(angle / (2 * PI)); }

    static WideComplex unit(WideComplex value) {
        const double magnitude = std::sqrt(std::norm(value));
        return magnitude > TINY ? value / magnitude : WideComplex();
    }

    static WideComplex withEnergy(WideComplex phase, Complex fallback, double energy) {
        double power = std::norm(phase);
        if (power <= 0) {
            phase = fallback;
            power = std::norm(phase) + TINY;
        }
        return phase * std::sqrt(energy / power);
    }

    int index(int channel, int bin) const { return channel * bins_ + bin; }
    int strongestIndex(int bin) const { return index(strongest_[bin], bin); }

    void anchorToPreviousFrame(const WindowLayers& layers, const Frame& frame,
        const std::vector<Complex>& output) {
        float maximum = 0;
        for (int bin = 0; bin < bins_; ++bin) {
            strongest_[bin] = 0;
            for (int channel = 1; channel < channels_; ++channel) {
                if (frame.energy[index(channel, bin)] > frame.energy[strongestIndex(bin)]) {
                    strongest_[bin] = channel;
                }
            }
            maximum = std::max(maximum, frame.energy[strongestIndex(bin)]);
        }
        std::uniform_real_distribution<double> randomPhase(-PI, PI);
        for (int bin = 0; bin < bins_; ++bin) {
            const int i = strongestIndex(bin);
            const Complex input = frame.input[i];
            significant_[bin] = frame.energy[i] > maximum * SIGNIFICANT_ENERGY_RATIO;
            const double confidence = temporalConfidence(input, frame.previousInput[i], frame.phaseAdvance[i],
                2 * PI * layers.binToFrequency(bin) * layers.hop());
            const WideComplex phase = significant_[bin] ? WideComplex(output[i]) :
                std::polar(1.0, randomPhase(random_));
            diagonal_[bin] = 1 + confidence;
            solution_[bin] = withEnergy(phase, input, frame.energy[i]) * diagonal_[bin];
            upper_[bin] = 0;
        }
    }

    static double temporalConfidence(Complex input, Complex previous, double phaseAdvance, double binAdvance) {
        const double power = std::norm(input);
        const double previousPower = std::norm(previous);
        if (power + previousPower <= TINY) {
            return 0;
        }
        const double measured = std::arg(input * std::conj(previous)) - binAdvance;
        const double error = wrap(measured - phaseAdvance) / PHASE_ERROR_RANGE;
        return 2 * std::sqrt(power * previousPower) / (power + previousPower) / (1 + error * error);
    }

    void coupleNeighbours(const WindowLayers& layers, const Frame& frame) {
        for (int bin = 1; bin < bins_; ++bin) {
            if (!significant_[bin - 1] || !significant_[bin]) {
                continue;
            }
            const double leftEnergy = frame.energy[strongestIndex(bin - 1)];
            const double rightEnergy = frame.energy[strongestIndex(bin)];
            const int channel = sharedChannel(frame, bin);
            const int right = index(channel, bin);
            const int left = right - 1;
            const double overlap = std::sqrt((frame.energy[left] / leftEnergy) * (frame.energy[right] / rightEnergy));
            const WideComplex current = WideComplex(frame.input[right]) * std::conj(WideComplex(frame.input[left]));
            const WideComplex previous = WideComplex(frame.previousInput[right]) *
                std::conj(WideComplex(frame.previousInput[left]));
            const double crossMagnitude = std::sqrt(std::norm(current) * std::norm(previous));
            const int layer = layers.layerOf(bin);
            const double agreement = (current * std::conj(previous)).real() / (crossMagnitude + TINY);
            if (agreement <= MINIMUM_AGREEMENT[layer]) {
                continue;
            }
            const double persistence = 4 * crossMagnitude /
                ((std::norm(frame.input[left]) + std::norm(frame.previousInput[left]) + TINY) *
                (std::norm(frame.input[right]) + std::norm(frame.previousInput[right]) + TINY));
            const double offset = 0.5 * (frame.timeOffset[left] + frame.timeOffset[right]);
            const double twist = std::clamp(wrap(-2 * PI * (frame.stretch - 1) * offset *
                (layers.binToFrequency(bin) - layers.binToFrequency(bin - 1))),
                -MAX_NEIGHBOUR_TWIST, MAX_NEIGHBOUR_TWIST);
            const WideComplex relation = strongest_[bin - 1] == strongest_[bin] ? current :
                WideComplex(frame.input[strongestIndex(bin)]) *
                std::conj(WideComplex(frame.input[strongestIndex(bin - 1)]));
            const WideComplex rotation = unit(relation) * std::polar(1.0, twist);
            const double weight = COUPLING[layer] * overlap * persistence *
                (agreement - MINIMUM_AGREEMENT[layer]) / (1 - MINIMUM_AGREEMENT[layer]);
            const double leftShare = rightEnergy / (leftEnergy + rightEnergy);
            const double rightShare = leftEnergy / (leftEnergy + rightEnergy);
            diagonal_[bin - 1] += weight * leftShare;
            diagonal_[bin] += weight * rightShare;
            upper_[bin - 1] = -weight * std::sqrt(leftShare * rightShare) * std::conj(rotation);
        }
    }

    int sharedChannel(const Frame& frame, int bin) const {
        if (strongest_[bin - 1] == strongest_[bin]) {
            return strongest_[bin];
        }
        int result = strongest_[bin];
        double strongestShared = 0;
        for (int channel = 0; channel < channels_; ++channel) {
            const int right = index(channel, bin);
            const double shared = static_cast<double>(frame.energy[right - 1]) * frame.energy[right];
            if (shared > strongestShared) {
                strongestShared = shared;
                result = channel;
            }
        }
        return result;
    }

    void eliminate() {
        for (int bin = 1; bin < bins_; ++bin) {
            const WideComplex lower = std::conj(upper_[bin - 1]);
            diagonal_[bin] -= std::norm(lower) / diagonal_[bin - 1];
            solution_[bin] -= lower * solution_[bin - 1] / diagonal_[bin - 1];
        }
        solution_[bins_ - 1] /= diagonal_[bins_ - 1];
        for (int bin = bins_ - 2; bin >= 0; --bin) {
            solution_[bin] = (solution_[bin] - upper_[bin] * solution_[bin + 1]) / diagonal_[bin];
        }
    }

    void writeOutput(const Frame& frame, std::vector<Complex>& output) const {
        for (int bin = 0; bin < bins_; ++bin) {
            const Complex reference = frame.input[strongestIndex(bin)];
            for (int channel = 0; channel < channels_; ++channel) {
                const int i = index(channel, bin);
                const WideComplex channelPhase = channel == strongest_[bin] ? solution_[bin] :
                    solution_[bin] * WideComplex(frame.input[i] * std::conj(reference));
                output[i] = Complex(withEnergy(channelPhase, frame.input[i], frame.energy[i]));
            }
        }
    }

    int channels_ = 0;
    int bins_ = 0;
    std::minstd_rand random_;
    std::vector<int> strongest_;
    std::vector<char> significant_;
    std::vector<double> diagonal_;
    std::vector<WideComplex> upper_;
    std::vector<WideComplex> solution_;
};

}
