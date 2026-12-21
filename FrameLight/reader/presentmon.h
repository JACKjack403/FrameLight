#pragma once

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <bcrypt.h>
#include <cstdint>
#include <cstring>
#include <stdexcept>
#include <string>
#include <vector>

// Same x64 ABI, DLL and per-process query as ApexCapture/game_presentmon.py.
// Keep the native library isolated from the tray. No telemetry queries.
namespace pm {
struct Handle {
    HANDLE value;
    explicit Handle(HANDLE h) : value(h) {}
    ~Handle() { if (value && value != INVALID_HANDLE_VALUE) CloseHandle(value); }
    Handle(const Handle&) = delete;
    Handle& operator=(const Handle&) = delete;
};

inline HMODULE loadVerified() {
    wchar_t path[32768];
    DWORD n = GetModuleFileNameW(nullptr, path, std::size(path));
    if (!n || n >= std::size(path)) throw std::runtime_error("FrameLight path unavailable");
    std::wstring file(path, n);
    file.resize(file.rfind(L'\\') + 1);
    file += L"..\\ApexCapture\\PresentMonAPI2-IGS.dll";
    // Hold the file against writes and replacement throughout verification and load.
    Handle input(CreateFileW(file.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr,
                             OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr));
    if (input.value == INVALID_HANDLE_VALUE) throw std::runtime_error("找不到 Intel PresentMon 组件");
    struct Digest {
        BCRYPT_ALG_HANDLE algorithm = nullptr;
        BCRYPT_HASH_HANDLE hash = nullptr;
        ~Digest() {
            if (hash) BCryptDestroyHash(hash);
            if (algorithm) BCryptCloseAlgorithmProvider(algorithm, 0);
        }
    } sha;
    auto check = [](bool ok) {
        if (!ok) throw std::runtime_error("Intel PresentMon 2.5.1 库校验失败");
    };
    check(BCryptOpenAlgorithmProvider(&sha.algorithm, BCRYPT_SHA256_ALGORITHM, nullptr, 0) == 0);
    check(BCryptCreateHash(sha.algorithm, &sha.hash, nullptr, 0, nullptr, 0, 0) == 0);
    UCHAR buffer[32768], digest[32];
    for (;;) {
        DWORD bytes = 0;
        check(ReadFile(input.value, buffer, sizeof buffer, &bytes, nullptr));
        if (!bytes) break;
        check(BCryptHashData(sha.hash, buffer, bytes, 0) == 0);
    }
    check(BCryptFinishHash(sha.hash, digest, sizeof digest, 0) == 0);
    constexpr UCHAR expected[] = {
        0xb6,0x3d,0xbb,0x9c,0x6a,0x6b,0xa4,0x8b,0xfe,0x06,0xfd,0x0f,0x65,0xd6,0x73,0x2b,
        0x4a,0xc3,0xfe,0x84,0xf0,0x16,0x38,0x47,0x31,0xf8,0xc9,0x4b,0x4a,0x7c,0x41,0x8c
    };
    check(!std::memcmp(digest, expected, sizeof digest));
    HMODULE lib = LoadLibraryExW(file.c_str(), nullptr,
                                LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!lib) throw std::runtime_error("无法加载 Intel PresentMon 组件");
    return lib;
}

struct Element {
    uint32_t metric, stat = 0, device = 0, index = 0;
    uint64_t offset = 0, size = 0;
};
static_assert(sizeof(Element) == 32 && sizeof(void*) == 8);

class Reader {
    HMODULE lib = nullptr;
    void *session = nullptr, *query = nullptr;
    uint32_t pid = 0, stride = 0;
    bool tracked = false, adjusted = false;
    Element fields[4]{ {1}, {77}, {78}, {80} };
    std::vector<unsigned char> buffer;
    using Close = int (*)(void*);
    using Set = int (*)(void*, uint32_t);
    using Consume = int (*)(void*, uint32_t, void*, uint32_t*);
    Close freeQuery = nullptr, close = nullptr;
    Set stop = nullptr, flush = nullptr;
    Consume consume = nullptr;

    template<class T> T api(const char* name) {
        auto fn = GetProcAddress(lib, name);
        if (!fn) throw std::runtime_error(std::string("Intel PresentMon API 缺少 ") + name);
        static_assert(sizeof(T) == sizeof(fn));
        T result;
        std::memcpy(&result, &fn, sizeof result);
        return result;
    }
    static void check(int code, const char* op) {
        if (code) throw std::runtime_error(std::string("Intel PresentMon ") + op +
                                           " failed (" + std::to_string(code) + ")");
    }

public:
    static constexpr uint32_t capacity = 256;
    Reader() = default;
    Reader(const Reader&) = delete;
    Reader& operator=(const Reader&) = delete;

    void open(uint32_t target) {
        lib = loadVerified();
        pid = target;
        uint16_t version[32]{};
        check(api<int (*)(uint16_t*)>("pmGetApiVersion")(version), "version");
        if (version[0] != 3 || version[1] != 3) throw std::runtime_error("PresentMon API 版本不兼容");
        freeQuery = api<Close>("pmFreeFrameQuery");
        stop = api<Set>("pmStopTrackingProcess");
        close = api<Close>("pmCloseSession");
        flush = api<Set>("pmSetEtwFlushPeriod");
        consume = api<Consume>("pmConsumeFrames");
        auto connect = api<int (*)(void**, const char*)>("pmOpenSessionWithPipe");
        auto start = api<Set>("pmStartTrackingProcess");
        auto setup = api<int (*)(void*, void**, Element*, uint64_t, uint32_t*)>("pmRegisterFrameQuery");
        check(connect(&session, R"(\\.\pipe\pm2_igs)"), "connect");
        check(start(session, pid), "start");
        tracked = true;
        check(setup(session, &query, fields, std::size(fields), &stride), "register");
        for (const auto& e : fields)
            if (stride < 32 || stride > 4096 || e.size != 8 || e.offset > stride - 8)
                throw std::runtime_error("Unexpected PresentMon frame schema");
        buffer.resize(capacity * stride);
        // As in v3, keep receiving frames at the service's current rate if
        // another client or the service refuses this session's flush hint.
        // This requests ETW buffer delivery only. It leaves all hardware
        // telemetry settings untouched and is released with this session.
        adjusted = flush(session, 120) == 0;
    }

    ~Reader() {
        if (adjusted) flush(session, 0);
        if (query) freeQuery(query);
        if (tracked) stop(session, pid);
        if (session) close(session);
        if (lib) FreeLibrary(lib);
    }
    uint32_t read() {
        uint32_t count = capacity;
        check(consume(query, pid, buffer.data(), &count), "consume");
        if (count > capacity) throw std::runtime_error("Invalid PresentMon frame count");
        return count;
    }
    template<class T> T field(uint32_t row, unsigned col) const {
        static_assert(sizeof(T) == 8);
        T value;
        std::memcpy(&value, buffer.data() + row * stride + fields[col].offset, sizeof value);
        return value;
    }
};
} // namespace pm
