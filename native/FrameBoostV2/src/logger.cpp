#include "logger.h"

#include <windows.h>
#include <shlobj.h>
#include <fstream>
#include <filesystem>
#include <mutex>
#include <chrono>
#include <ctime>
#include <iomanip>
#include <sstream>
#include <deque>
#include <thread>
#include <condition_variable>
#include <cstdlib>

namespace fbv2::Logger {

namespace {
std::mutex g_mutex;
std::wstring g_logPath;

std::wstring Timestamp() {
    using namespace std::chrono;
    auto now = system_clock::now();
    auto t = system_clock::to_time_t(now);
    std::tm tmBuf{};
    localtime_s(&tmBuf, &t);
    std::wstringstream ss;
    ss << std::put_time(&tmBuf, L"%Y-%m-%d %H:%M:%S");
    return ss.str();
}
} // namespace

void Init() {
    std::lock_guard<std::mutex> lock(g_mutex);
    if (!g_logPath.empty()) return;

    PWSTR localAppData = nullptr;
    if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_LocalAppData, 0, nullptr, &localAppData))) {
        std::wstring dir = std::wstring(localAppData) + L"\\ResetFpsBooster\\Logs";
        CoTaskMemFree(localAppData);
        CreateDirectoryW(dir.c_str(), nullptr);
        g_logPath = dir + L"\\framebooost_beta.log";
    }
}

// KEEP THE FILE SMALL, BECAUSE SOMETHING ELSE READS ALL OF IT.
//
// The telemetry line is about 2.5 KB and is written every second, so this file
// grows roughly 9 MB an hour and never stopped. It reached 122 MB in a single
// evening of testing.
//
// That would be harmless if nothing read it. The app.s telemetry panel reads
// the WHOLE file every 500 ms, from the first byte, to find the last line
// mentioning "Native FPS:" - and it does so on the UI thread. At 122 MB that
// is a quarter of a gigabyte of text parsing per second, on the thread that
// also draws the window, beside a game that needs the machine.
//
// The real fix is on the other side - read the tail, not the file - and that
// is done too, but the C# cannot be rebuilt on this machine. Bounding the size
// here is worth doing regardless: an unbounded log is a defect on its own.
//
// A rename rather than a copy, and one generation kept, so the last hour or so
// survives for diagnosis.
constexpr std::uintmax_t kMaxLogBytes = 4 * 1024 * 1024;
// NO DISK WAIT ON THE CALLER'S THREAD (2026-12-17).
//
// During a film the main loop stopped for whole seconds. The watchdog put it in
// the once-a-second report, and the timer around the write proved it: one log
// write took 14,301 ms, another 227 ms. Why Windows held the file that long is
// not knowable from here (a scanner, the disk); what is knowable is that a
// frame generator must never wait for a text file.
//
// So Log() only stamps the line and queues it; a writer thread owns the file.
// The file stays open between lines (it used to be opened and closed for every
// line, fifty times a second with the [seq] lines) and is flushed after each
// batch so the app's reader sees new lines at once. A write slower than 200 ms
// is reported in the log itself. Should the disk stall for long, the queue is
// capped and the oldest lines are dropped - counted, never silently.
namespace {
std::mutex g_queueMutex;
std::condition_variable g_queueCv;
std::deque<std::wstring> g_queue;
size_t g_dropped = 0;
bool g_writerStarted = false;
constexpr size_t kMaxQueued = 20000;

std::wofstream g_file;
std::uintmax_t g_written = 0;

void WriteBatch(std::deque<std::wstring>& batch) {
    if (g_logPath.empty()) return;
    if (!g_file.is_open()) {
        std::error_code ec;
        const std::uintmax_t size = std::filesystem::file_size(g_logPath, ec);
        g_written = ec ? 0 : size;
    }
    if (g_written > kMaxLogBytes) {
        if (g_file.is_open()) g_file.close();
        std::error_code ec;
        const std::wstring previous = g_logPath + L".old";
        std::filesystem::remove(previous, ec);
        std::filesystem::rename(g_logPath, previous, ec);
        g_written = 0;
    }
    if (!g_file.is_open()) {
        g_file.open(g_logPath, std::ios::app);
        if (!g_file.is_open()) return;
    }
    for (const auto& text : batch) {
        g_file << text;
        g_written += text.size();
    }
    g_file.flush();
}

void WriterLoop() {
    for (;;) {
        std::deque<std::wstring> batch;
        size_t dropped = 0;
        {
            std::unique_lock<std::mutex> lock(g_queueMutex);
            g_queueCv.wait(lock, [] { return !g_queue.empty(); });
            batch.swap(g_queue);
            dropped = g_dropped;
            g_dropped = 0;
        }
        if (dropped > 0)
            batch.push_front(Timestamp() + L"  [FrameBoostV2][logger] " + std::to_wstring(dropped)
                             + L" lines dropped while the disk was not taking writes\n");
        const auto t0 = std::chrono::steady_clock::now();
        WriteBatch(batch);
        const double ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t0).count();
        if (ms > 200.0) {
            std::lock_guard<std::mutex> lock(g_queueMutex);
            g_queue.push_back(Timestamp() + L"  [FrameBoostV2][logger] a log write took "
                              + std::to_wstring(static_cast<int>(ms)) + L" ms (the engine did not wait for it)\n");
        }
    }
}
} // namespace

void Log(const std::string& line) {
    if (g_logPath.empty()) return;
    std::wstring text = Timestamp() + L"  " + std::wstring(line.begin(), line.end()) + L"\n";
    {
        std::lock_guard<std::mutex> lock(g_queueMutex);
        if (!g_writerStarted) {
            g_writerStarted = true;
            std::thread(WriterLoop).detach();
            // Every way out of the engine, early error returns included, gets
            // its last lines onto the disk.
            std::atexit([] { Flush(500); });
        }
        if (g_queue.size() >= kMaxQueued) {
            g_queue.pop_front();
            ++g_dropped;
        }
        g_queue.push_back(std::move(text));
    }
    g_queueCv.notify_one();
}

void Flush(int timeoutMs) {
    const auto until = std::chrono::steady_clock::now() + std::chrono::milliseconds(timeoutMs);
    while (std::chrono::steady_clock::now() < until) {
        {
            std::lock_guard<std::mutex> lock(g_queueMutex);
            if (g_queue.empty()) break;
        }
        Sleep(10);
    }
    Sleep(20);   // the batch just taken may still be on its way to the disk
}

} // namespace fbv2::Logger
