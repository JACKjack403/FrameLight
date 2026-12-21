#include "presentmon.h"
#include "stats.h"
#include <charconv>

namespace {
constexpr DWORD readIntervalMs = 200;
constexpr double staleMs = 1000;
// A late batch has already used part of the normal wait. Shorten the next
// wait according to the newest actual present, never the batch arrival time.
DWORD nextWait(double at, double start, double frame, int fps=0, bool received=false) {
    const double age = at - (frame > 0 ? frame : start);
    if (age > 2400) return readIntervalMs;
    if (frame <= 0) return 75;
    // Only spend extra wakeups on a gap. Never change the telemetry rate
    // or reconnect to the service to try to force a queued frame through.
    if (age >= 700) return 32;
    // A fresh batch normally arrives once per ETW period. At lower FPS its
    // newest timestamp is older by another frame interval or two. Avoid
    // repeatedly waking just before the next batch. Do not delay gap recovery.
    if (received && fps>0 && age<275) {
        const double allowance = std::clamp(1800. / fps - 6., 0., 24.);
        return DWORD(std::clamp(275. + allowance - age, 95., double(readIntervalMs)));
    }
    return DWORD(std::clamp(275.0 - age, 55.0, double(readIntervalMs)));
}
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
    HANDLE changed, stop;
    const DWORD worker = GetCurrentProcessId();
    double lastPublish = 0;
    double alertUntil = 0;
    Snapshot previous{};
    int previousState = 0;
    bool stale = false;

    bool needsPublish(double at) const {
        return at - lastPublish >= 1000 ||
               (!stale && previous.time > 0 && at - previous.time >= staleMs);
    }

    bool wanted() const {
        const double beat = page.beat;
        double age = now() - beat;
        return page.activation == epoch && !page.recorder && age >= 0 && age < 4000;
    }

    void publish(double at, int state, Snapshot s = {}, const char* error = nullptr) {
        if (page.activation != epoch) return;
        // Even a dip and recovery in one batch must survive a delayed UI read.
        if (state != 1 || s.fps < 1 || !page.threshold) alertUntil = 0;
        else if (s.alert && !previous.alert) alertUntil = at + 2000;
        s.alert = s.alert || at < alertUntil;
        const bool expired = state == 1 && s.time > 0 && at - s.time >= staleMs;
        // Wake the HUD on both edges, even when the recovered FPS is identical.
        const bool notify = expired != stale || state != previousState || previous.fps != s.fps ||
                            previous.low != s.low || previous.alert != s.alert;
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
        previous = s;
        previousState = state;
        stale = expired;
        if (notify && changed) SetEvent(changed);
    }

    void run() {
        if (!wanted() || !foreground(pid)) return;
        publish(now(), 1);
        const double start = page.start;
        LiveStats stats(page.fpsMs, page.lowMs);
        pm::Reader reader;
        reader.open(pid);
        // This worker only consumes completed events. Let the foreground
        // renderer run first if both threads need the same CPU.
        SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_BELOW_NORMAL);
        double lastInput = 0;
        bool dirty = false;
        while (wanted() && foreground(pid)) {
            const auto count = reader.read();
            const double at = now();
            if (!wanted()) break;
            stats.setThreshold(page.threshold);
            if (lastInput && at - lastInput > 3200) {
                stats.reset();
                lastInput = 0;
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
            // Drain backlogged frames before publishing one consistent snapshot.
            if (count == pm::Reader::capacity) continue;
            if (dirty || needsPublish(at)) {
                publish(at, 1, stats.snapshot());
                dirty = false;
            }
            // The tray can interrupt the wait immediately on focus loss.
            const DWORD timeout = nextWait(at,start,previous.time,previous.fps,count!=0);
            if (!stop) Sleep(timeout); // older clients and test probes
            else {
                DWORD result = WaitForSingleObject(stop, timeout);
                if (result == WAIT_OBJECT_0) break;
                if (result != WAIT_TIMEOUT) throw std::runtime_error("FrameLight wait failed");
            }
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
        const auto session = name + L"." + std::to_wstring(epoch);
        pm::Handle changed(OpenEventW(EVENT_MODIFY_STATE, FALSE, (session + L".changed").c_str()));
        pm::Handle stop(OpenEventW(SYNCHRONIZE, FALSE, (session + L".stop").c_str()));
        Relay relay{*page, pid, epoch, changed.value, stop.value};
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
