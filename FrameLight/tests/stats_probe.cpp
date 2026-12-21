// Offline test driver. Each record is '<ddQii' from stats_parity.py.
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#ifdef _WIN32
#include <fcntl.h>
#include <io.h>
#endif
#include "../reader/stats.h"

struct Record {
    double time, duration;
    uint64_t chain;
    int32_t op, value;
};
static_assert(sizeof(Record) == 32);

int main(int argc, char** argv) {
#ifdef _WIN32
    _setmode(_fileno(stdin), _O_BINARY);
#endif
    int fps = argc > 1 ? std::atoi(argv[1]) : 1000;
    int low = argc > 2 ? std::atoi(argv[2]) : 5000;
    LiveStats stats(fps, low);
    Record r;
    while (std::fread(&r, sizeof r, 1, stdin) == 1) {
        switch (r.op) {
            case 0: stats.reset(); break;
            case 1: stats.setThreshold(r.value); break;
            case 2: stats.add(r.time, r.chain, r.duration, r.value != 0); break;
            case 3: {
                auto s = stats.snapshot();
                std::printf("%.17g %d %d %d\n", s.time, s.fps, s.low, int(s.alert));
                break;
            }
            default: return 2;
        }
    }
    return std::ferror(stdin) ? 1 : 0;
}
