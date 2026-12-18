#pragma once

#include <algorithm>
#include <climits>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <functional>
#include <optional>
#include <tuple>
#include <vector>

// One PID per reader. Keep the windows and rounding in sync with
// ApexCapture/game_live_stats.py, which handles the shared v3 stream.
struct Snapshot {
    double time = 0;
    int fps = -1;
    int low = -1;
    bool alert = false;
};

class LiveStats {
    static constexpr double eps = .0002; // QPC milliseconds rounded to 4 decimals
    struct Sample {
        double time, duration;
        bool displayed;
    };

    static int rounded(double value) {
        // Like Python round(), use ties to even under the default FP mode.
        return value >= 0 && value <= INT_MAX ? static_cast<int>(std::nearbyint(value)) : -1;
    }

    struct Chain {
        std::uint64_t id;
        double start = 0, last = 0, holdUntil = 0;
        bool pending = false;
        int cachedLow = -1;

        // Sliding cursors into a single ring. Only grow on a new high-water
        // mark, without duplicating records for the overlapping windows.
        std::vector<Sample> ring;
        std::size_t base = 0, low = 0, average = 0, recent = 0, end = 0;

        explicit Chain(std::uint64_t key) : id(key) {}

        const Sample& at(std::size_t i) const { return ring[i & (ring.size() - 1)]; }

        void push(Sample s) {
            if (end - base == ring.size()) {
                std::vector<Sample> larger(ring.empty() ? 64 : ring.size() * 2);
                for (auto i = base; i < end; ++i)
                    larger[i & (larger.size() - 1)] = at(i);
                ring.swap(larger);
            }
            ring[end++ & (ring.size() - 1)] = s;
        }

        void slide(std::size_t& cursor, double window) const {
            const double cutoff = last - window + eps;
            while (cursor + 1 < end && at(cursor).time <= cutoff) ++cursor;
        }

        double rate(std::size_t first, std::size_t stop) const {
            const double from = at(first).time - at(first).duration;
            return 1000. * (stop - first) / (at(stop - 1).time - from);
        }

        void add(double t, double duration, bool displayed, int threshold, int fpsMs, int lowMs) {
            const double from = t - duration;
            if (t <= last || (last && from < last - .05)) return;
            if (duration >= 2000 || (last && from > last + .05)) {
                // A gap invalidates the baseline as well as the FPS readings.
                base = low = average = recent = end = 0;
                start = last = holdUntil = 0;
                pending = false;
                cachedLow = -1;
                if (duration >= 2000) return;
            }
            if (!last) start = from;
            last = t;
            cachedLow = -1;
            push({t, duration, displayed});
            slide(base, 5500);
            slide(low, lowMs);
            slide(average, fpsMs);
            slide(recent, 500);

            // Check every interval so a dip and recovery in the same
            // PresentMon batch still produce a visible alert.
            if (threshold && last - start >= 5500 - eps && base < recent) {
                const double drop = 100 * (1 - rate(recent, end) / rate(base, recent));
                if (!holdUntil && drop >= threshold - .0001) {
                    holdUntil = last + 2000;
                    pending = true;
                } else if (last >= holdUntil && drop < threshold - (std::min)(5., threshold * .5)) {
                    holdUntil = 0;
                }
            }
        }

        auto rank(double newest, bool previous) const {
            std::size_t i = end, displayed = 0;
            while (i > base && at(i - 1).time > newest - 1000 + eps)
                displayed += at(--i).displayed;
            return std::make_tuple(end - i, displayed, previous);
        }

        int lowRate(std::vector<double>& slow) const {
            // Retain just the slowest ceil(1%) in a reusable min-heap.
            const auto count = (end - low + 99) / 100;
            const std::greater<double> greater;
            slow.clear();
            slow.reserve(count);
            for (auto i = low; i < end; ++i) {
                const double d = at(i).duration;
                if (slow.size() < count) {
                    slow.push_back(d);
                } else {
                    if (d <= slow.front()) continue;
                    std::pop_heap(slow.begin(), slow.end(), greater);
                    slow.back() = d;
                }
                std::push_heap(slow.begin(), slow.end(), greater);
            }
            // Descending order and compensated summation match the Python
            // 3.12 reader even near a half-integer FPS boundary.
            std::sort_heap(slow.begin(), slow.end(), greater);
            double sum = 0, correction = 0;
            for (double d : slow) {
                const double next = sum + d;
                correction += (sum - next) + d;
                sum = next;
            }
            return rounded(1000. * count / (sum + correction));
        }

        Snapshot snapshot(std::vector<double>& slow, int fpsMs, int lowMs) {
            if (!last) return {};
            int fps = -1;
            if (last - start >= 100 - eps && (end - average >= 3 || (fpsMs < 1000 && end - base >= 3)))
                fps = rounded(rate(average, end));
            if (cachedLow < 0 && (end - low >= 100 ||
                (lowMs < 5000 && last - start >= lowMs - eps && end - low >= 3))) cachedLow = lowRate(slow);
            const bool alert = pending || holdUntil != 0;
            pending = false;
            return {last, fps, cachedLow, alert};
        }
    };

    const int fpsMs, lowMs;
    int threshold = 25;
    std::optional<std::uint64_t> primary;
    std::vector<Chain> chains;
    std::vector<double> slow;

public:
    explicit LiveStats(int fps = 1000, int low = 5000)
        : fpsMs(fps == 100 || fps == 250 || fps == 500 ? fps : 1000),
          lowMs(low == 1000 || low == 2000 || low == 3000 ? low : 5000) {}

    void reset() {
        chains.clear();
        primary.reset();
    }

    void setThreshold(int value) {
        value = std::clamp(value, 0, 100);
        if (threshold == value) return;
        threshold = value;
        for (auto& c : chains) {
            c.pending = false;
            c.holdUntil = 0;
        }
    }

    void add(double t, std::uint64_t key, double duration, bool displayed) {
        if (!std::isfinite(t) || t <= 0 || !std::isfinite(duration) || duration <= 0) return;
        for (auto& c : chains) {
            if (c.id == key) {
                c.add(t, duration, displayed, threshold, fpsMs, lowMs);
                return;
            }
        }
        if (chains.size() == 8)
            chains.erase(std::min_element(chains.begin(), chains.end(),
                [](const Chain& a, const Chain& b) { return a.last < b.last; }));
        chains.emplace_back(key);
        chains.back().add(t, duration, displayed, threshold, fpsMs, lowMs);
    }

    Snapshot snapshot() {
        if (chains.empty()) return {};
        if (chains.size() == 1) {
            primary = chains.front().id;
            return chains.front().snapshot(slow, fpsMs, lowMs);
        }
        double newest = 0;
        for (const auto& c : chains) newest = (std::max)(newest, c.last);
        chains.erase(std::remove_if(chains.begin(), chains.end(),
            [newest](const Chain& c) { return newest - c.last >= 1000; }), chains.end());
        // Insertion order resolves any remaining ties, as in the Python dict.
        Chain* best = nullptr;
        std::tuple<std::size_t, std::size_t, bool> top{};
        for (auto& c : chains) {
            const auto rank = c.rank(newest, primary == c.id);
            if (!best || rank > top) {
                top = rank;
                best = &c;
            }
        }
        for (auto& c : chains) if (&c != best) c.pending = false;
        primary = best->id;
        return best->snapshot(slow, fpsMs, lowMs);
    }
};
