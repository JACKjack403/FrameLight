#include "presentmon.h"
#include "stats.h"
#include <charconv>

namespace {
// Same 512-byte mapping and mutex as game_live.Relay. Only one reader can
// own a PID. v3 sets recorder before waiting, so a handoff never double-reads.
struct Page {
    volatile uint32_t activation;
    volatile int threshold;
    volatile double start, beat;
    volatile LONG sequence;
    uint32_t epoch, worker, source;
    double published, frame;
    int fps, low, red, state;
    char error[432];
    volatile uint16_t fpsMs, lowMs;
    volatile uint32_t recorder;
};
static_assert(sizeof(Page) == 512 && offsetof(Page, sequence) == 24 &&
              offsetof(Page, published) == 40 && offsetof(Page, error) == 72 &&
              offsetof(Page, fpsMs) == 504 && offsetof(Page, recorder) == 508);

double clockScale() {
    LARGE_INTEGER frequency;
    QueryPerformanceFrequency(&frequency);
    return 1000. / frequency.QuadPart;
}
const double scale = clockScale();
double now() {
    LARGE_INTEGER counter;
    QueryPerformanceCounter(&counter);
    return counter.QuadPart * scale;
}

bool foreground(uint32_t pid) {
    DWORD owner = 0;
    GetWindowThreadProcessId(GetForegroundWindow(), &owner);
#ifdef FRAMELIGHT_TEST_PROBE
    // Only used by tests/reader_memory.py with the invisible D3D11 target.
    static const bool probe = [pid] {
        pm::Handle target(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid));
        wchar_t name[MAX_PATH];
        DWORD size = MAX_PATH;
        return target.value && QueryFullProcessImageNameW(target.value, 0, name, &size)
               && size >= 13 && !_wcsicmp(name + size - 13, L"\\D3DProbe.exe");
    }();
    return probe;
#else
    return owner == pid;
#endif
}

struct Relay {
    Page& page;
    const uint32_t pid, epoch;
    const DWORD worker = GetCurrentProcessId();
    double lastPublish = 0;

    bool wanted() const {
        const double beat = page.beat;
        double age = now() - beat;
        return page.activation == epoch && !page.recorder && age >= 0 && age < 4000;
    }

    void publish(double at, int state, Snapshot s = {}, const char* error = nullptr) {
        if (page.activation != epoch) return;
        const uint32_t next = (uint32_t(page.sequence) + 2u) & ~1u;
        InterlockedExchange(&page.sequence, LONG(next - 1));
        page.epoch = epoch;
        page.worker = worker;
        page.source = 1;
        page.published = lastPublish = at;
        page.frame = s.time;
        page.fps = s.fps;
        page.low = s.low;
        page.red = s.alert;
        page.state = state;
        if (error) {
            auto length = std::min(std::strlen(error), size_t(430));
            std::memcpy(page.error, error, length);
            page.error[length] = 0;
        }
        InterlockedExchange(&page.sequence, LONG(next));
    }

    void run() {
        if (!wanted() || !foreground(pid)) return;
        publish(now(), 1);
        const double start = page.start;
        LiveStats stats(page.fpsMs, page.lowMs);
        pm::Reader reader;
        reader.open(pid);
        // One-shot wait, like the previous reader's sleep(0.080).
        // No spinning or global timer resolution changes.
        pm::Handle timer(CreateWaitableTimerExW(nullptr, nullptr, 2, TIMER_MODIFY_STATE | SYNCHRONIZE));
        double lastInput = 0, lastFrame = 0;
        bool dirty = false;
        while (wanted() && foreground(pid)) {
            const auto count = reader.read();
            const double at = now();
            if (!wanted()) break;
            stats.setThreshold(page.threshold);
            if (lastInput && at - lastInput > 3200) {
                stats.reset();
                lastFrame = lastInput = 0;
                dirty = false;
                publish(at, 1);
            }
            for (uint32_t row = 0; row < count; ++row) {
                auto ticks = reader.field<uint64_t>(row, 1);
                double elapsed = reader.field<double>(row, 2);
                if (!ticks || !std::isfinite(elapsed) || elapsed <= 0) continue;
                double t = std::nearbyint(ticks * scale * 1e4) / 1e4;
                double duration = std::nearbyint(elapsed * 1e5) / 1e5;
                if (t > at || t - duration < start || duration <= 0) continue;
                double displayed = reader.field<double>(row, 3);
                stats.add(t, reader.field<uint64_t>(row, 0), duration,
                          std::isfinite(displayed) && displayed > 0);
                lastInput = at;
                dirty = true;
            }
            if ((dirty && (!lastFrame || at - lastPublish >= 55)) || at - lastPublish >= 1000) {
                auto result = stats.snapshot();
                publish(at, 1, result);
                lastFrame = result.time;
                dirty = false;
            }
            if (count == pm::Reader::capacity) continue;
            LARGE_INTEGER due;
            due.QuadPart = -800000;
            if (!timer.value || !SetWaitableTimer(timer.value, &due, 0, nullptr, nullptr, FALSE))
                Sleep(80);
            else if (WaitForSingleObject(timer.value, 1000) != WAIT_OBJECT_0)
                throw std::runtime_error("FrameLight timer failed");
        }
    }
};

uint32_t number(const char* s) {
    uint32_t value = 0;
    auto end = s + std::strlen(s);
    auto r = std::from_chars(s, end, value);
    return r.ec == std::errc{} && r.ptr == end ? value : 0;
}
} // namespace

int main(int argc, char** argv) {
    if (argc != 3) return 2;
    const auto pid = number(argv[1]), epoch = number(argv[2]);
    if (!pid || !epoch) return 2;
    const std::wstring name = L"Local\\FrameLight.v1." + std::to_wstring(pid);
    pm::Handle map(OpenFileMappingW(FILE_MAP_WRITE, FALSE, name.c_str()));
    if (!map.value) return 0;
    pm::Handle lock(CreateMutexW(nullptr, FALSE, (name + L".reader").c_str()));
    if (!lock.value) return 1;
    DWORD status = WaitForSingleObject(lock.value, 2400);
    if (status != WAIT_OBJECT_0 && status != WAIT_ABANDONED) return 1;
    auto page = static_cast<Page*>(MapViewOfFile(map.value, FILE_MAP_WRITE, 0, 0, sizeof(Page)));
    int result = 0;
    if (page) {
        Relay relay{*page, pid, epoch};
        try {
            relay.run();
            if (relay.lastPublish) relay.publish(now(), 0);
        } catch (const std::exception& error) {
            relay.publish(now(), -1, {}, error.what());
            result = 1;
        }
        UnmapViewOfFile(page);
    } else result = 1;
    ReleaseMutex(lock.value);
    return result;
}
