#pragma once

#include "pffft/pffft.h"

#include <algorithm>
#include <cmath>
#include <complex>
#include <memory>
#include <numbers>
#include <stdexcept>
#include <vector>

namespace yarg::audio {

// Real transform whose bins sit halfway between the usual ones, at (bin + 0.5) / size. The even bins are one
// complex transform of half the size, and the odd bins are the conjugates of its second half. Neither
// direction is scaled, so a round trip multiplies the signal by size.
class HalfBinTransform final {
public:
    using Complex = std::complex<float>;

    void resize(int size) {
        half_ = size / 2;
        setup_.reset(pffft_new_setup(half_, PFFFT_COMPLEX));
        if (!setup_) {
            throw std::invalid_argument("Unsupported transform size");
        }
        cosines_.resize(half_);
        sines_.resize(half_);
        for (int i = 0; i < half_; ++i) {
            cosines_[i] = static_cast<float>(std::cos(std::numbers::pi * i / size));
            sines_[i] = static_cast<float>(std::sin(std::numbers::pi * i / size));
        }
        folded_.resize(half_);
        work_.resize(half_);
    }

    void forward(const float* time, Complex* spectrum) {
        float* folded = reinterpret_cast<float*>(folded_.data());
        for (int i = 0; i < half_; ++i) {
            const float first = time[i];
            const float second = time[half_ + i];
            folded[2 * i] = first * cosines_[i] - second * sines_[i];
            folded[2 * i + 1] = -second * cosines_[i] - first * sines_[i];
        }
        transform(PFFFT_FORWARD);
        for (int i = 0; i < half_ / 2; ++i) {
            spectrum[2 * i] = folded_[i];
            spectrum[2 * i + 1] = std::conj(folded_[half_ - 1 - i]);
        }
    }

    void inverse(const Complex* spectrum, float* time) {
        for (int i = 0; i < half_ / 2; ++i) {
            folded_[i] = spectrum[2 * i];
            folded_[half_ - 1 - i] = std::conj(spectrum[2 * i + 1]);
        }
        transform(PFFFT_BACKWARD);
        const float* folded = reinterpret_cast<const float*>(folded_.data());
        for (int i = 0; i < half_; ++i) {
            const float real = folded[2 * i];
            const float imag = folded[2 * i + 1];
            time[i] = 2 * (real * cosines_[i] - imag * sines_[i]);
            time[half_ + i] = -2 * (real * sines_[i] + imag * cosines_[i]);
        }
    }

private:
    static_assert(__STDCPP_DEFAULT_NEW_ALIGNMENT__ >= 16, "PFFFT needs buffers aligned to 16 bytes");

    struct SetupDeleter {
        void operator()(PFFFT_Setup* setup) const { pffft_destroy_setup(setup); }
    };

    void transform(pffft_direction_t direction) {
        float* folded = reinterpret_cast<float*>(folded_.data());
        pffft_transform_ordered(setup_.get(), folded, folded, reinterpret_cast<float*>(work_.data()), direction);
    }

    int half_ = 0;
    std::unique_ptr<PFFFT_Setup, SetupDeleter> setup_;
    std::vector<float> cosines_;
    std::vector<float> sines_;
    std::vector<Complex> folded_;
    std::vector<Complex> work_;
};

}
