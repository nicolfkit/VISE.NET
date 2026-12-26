// Stands in for vise_core.dll: records every input capture change.

#include <windows.h>

#include <mutex>
#include <string>

namespace {

std::mutex g_mutex;
std::string g_calls; // one '1' or '0' per call

} // namespace

extern "C" __declspec(dllexport) void __cdecl vise_core_set_input_capture(int active)
{
    std::lock_guard lock(g_mutex);
    g_calls += active ? '1' : '0';
}

// Copies the NUL-terminated history into out.
extern "C" __declspec(dllexport) void __cdecl fake_core_calls(char *out, size_t size)
{
    std::lock_guard lock(g_mutex);
    strncpy_s(out, size, g_calls.c_str(), _TRUNCATE);
}
