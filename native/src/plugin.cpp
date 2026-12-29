// vise-dotnet.asi: starts .NET through hostfxr and hands the VISE host table to
// Vise.Host.dll (see ../../contract/vise_dotnet_boot.h). No managed code is
// entered from here other than Initialize, shutdown and event callbacks.

#include <windows.h>

#include <coreclr_delegates.h>
#include <hostfxr.h>
#include <nethost.h>

#include <vise_dotnet_boot.h>

#include "events.h"

#include <filesystem>
#include <string>
#include <string_view>

namespace fs = std::filesystem;

namespace {

// VISE 1.1.0 is enough. Not VISE_ABI_MINOR or vise_host_compatible, which follow the newest
// header: a 1.10 core would refuse, or be refused by, the plugin. Newer slots are gated by size.
constexpr uint16_t kHostMinor = 10;

const vise_host_api_v1 *g_host = nullptr;
vise_dotnet_managed_v1 g_managed{};

std::string utf8(std::wstring_view text)
{
    if (text.empty())
        return {};
    const int length = static_cast<int>(text.size());
    const int size = WideCharToMultiByte(CP_UTF8, 0, text.data(), length, nullptr, 0, nullptr, nullptr);
    std::string out(static_cast<size_t>(size), '\0');
    WideCharToMultiByte(CP_UTF8, 0, text.data(), length, out.data(), size, nullptr, nullptr);
    return out;
}

vise_str_view_t view(const std::string &text)
{
    return {text.data(), text.size()};
}

void log(vise_log_level_t level, const std::string &message)
{
    const std::string line = "vise-dotnet: " + message;
    g_host->log(g_host->ctx, level, view(line));
}

std::string hex(int value)
{
    char buffer[11]{};
    sprintf_s(buffer, "0x%08X", static_cast<unsigned>(value));
    return buffer;
}

fs::path module_path()
{
    HMODULE module = nullptr;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS |
                                GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                            reinterpret_cast<LPCWSTR>(&module_path), &module))
        return {};
    std::wstring buffer(MAX_PATH, L'\0');
    for (;;) {
        const DWORD size = static_cast<DWORD>(buffer.size());
        const DWORD length = GetModuleFileNameW(module, buffer.data(), size);
        if (length == 0)
            return {};
        if (length < size) {
            buffer.resize(length);
            return buffer;
        }
        buffer.resize(buffer.size() * 2);
    }
}

fs::path runner_dir()
{
    fs::path folder = module_path().parent_path();
    // With enable_plugin_watch, VISE loads a copy from plugins/.vise-hot/.
    if (_wcsicmp(folder.filename().c_str(), L".vise-hot") == 0)
        folder = folder.parent_path();
    return folder.parent_path();
}

bool pin_module()
{
    HMODULE module = nullptr;
    return GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
                              reinterpret_cast<LPCWSTR>(&pin_module), &module) != 0;
}

// dotnet_root null searches DOTNET_ROOT, the registry and Program Files.
int find_hostfxr(const wchar_t *dotnet_root, fs::path &out)
{
    get_hostfxr_parameters parameters{sizeof(get_hostfxr_parameters), nullptr, dotnet_root};
    wchar_t probe[1]{};
    size_t size = 0;
    int result = get_hostfxr_path(probe, &size, &parameters);
    if (size == 0)
        return result;
    std::wstring buffer(size, L'\0');
    result = get_hostfxr_path(buffer.data(), &size, &parameters);
    if (result == 0)
        out = buffer.c_str();
    return result;
}

// Scoped to this thread: routes hostfxr's own diagnostics to the VISE log.
void HOSTFXR_CALLTYPE write_hostfxr_error(const char_t *message)
{
    try {
        log(VISE_LOG_ERROR, "hostfxr: " + utf8(message));
    } catch (...) {
    }
}

struct Hostfxr {
    hostfxr_initialize_for_runtime_config_fn initialize = nullptr;
    hostfxr_get_runtime_delegate_fn get_delegate = nullptr;
    hostfxr_set_error_writer_fn set_error_writer = nullptr;
    hostfxr_close_fn close = nullptr;
};

bool load_hostfxr(const fs::path &path, Hostfxr &out)
{
    // Never freed: the runtime it starts cannot be unloaded.
    const HMODULE library = LoadLibraryExW(path.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    if (!library) {
        log(VISE_LOG_ERROR, "cannot load " + utf8(path.native()) + " (Windows error " +
                                std::to_string(GetLastError()) + ")");
        return false;
    }
    out.initialize = reinterpret_cast<hostfxr_initialize_for_runtime_config_fn>(
        GetProcAddress(library, "hostfxr_initialize_for_runtime_config"));
    out.get_delegate = reinterpret_cast<hostfxr_get_runtime_delegate_fn>(
        GetProcAddress(library, "hostfxr_get_runtime_delegate"));
    out.set_error_writer = reinterpret_cast<hostfxr_set_error_writer_fn>(
        GetProcAddress(library, "hostfxr_set_error_writer"));
    out.close = reinterpret_cast<hostfxr_close_fn>(GetProcAddress(library, "hostfxr_close"));
    if (!out.initialize || !out.get_delegate || !out.set_error_writer || !out.close) {
        log(VISE_LOG_ERROR, utf8(path.native()) + " lacks the hosting exports");
        return false;
    }
    return true;
}

// Starts (or joins) the runtime and returns Vise.Host.Entry.Initialize.
vise_dotnet_initialize_fn resolve_initialize(const Hostfxr &fxr, const fs::path &dotnet_root,
                                             const fs::path &config, const fs::path &assembly)
{
    hostfxr_initialize_parameters parameters{sizeof(hostfxr_initialize_parameters), nullptr,
                                             dotnet_root.c_str()};
    hostfxr_handle context = nullptr;
    int result = fxr.initialize(config.c_str(), &parameters, &context);
    // 0 started, 1 and 2 joined a runtime already in the process; errors are negative.
    if (result < 0 || !context) {
        log(VISE_LOG_ERROR, "cannot initialize the .NET runtime (" + hex(result) +
                                "); .NET 10 x64 is required");
        if (context)
            fxr.close(context);
        return nullptr;
    }

    void *loader = nullptr;
    result = fxr.get_delegate(context, hdt_load_assembly_and_get_function_pointer, &loader);
    fxr.close(context);
    if (result != 0 || !loader) {
        log(VISE_LOG_ERROR, "cannot start the .NET runtime (" + hex(result) + ")");
        return nullptr;
    }

    void *entry = nullptr;
    result = reinterpret_cast<load_assembly_and_get_function_pointer_fn>(loader)(
        assembly.c_str(), L"Vise.Host.Entry, Vise.Host", L"Initialize", UNMANAGEDCALLERSONLY_METHOD,
        nullptr, &entry);
    if (result != 0 || !entry) {
        log(VISE_LOG_ERROR, "cannot resolve Vise.Host.Entry.Initialize (" + hex(result) + ")");
        return nullptr;
    }
    return reinterpret_cast<vise_dotnet_initialize_fn>(entry);
}

vise_status_t start()
{
    const fs::path runner = runner_dir();
    if (runner.empty()) {
        log(VISE_LOG_ERROR, "cannot determine the runner folder");
        return VISE_ERR_INTERNAL;
    }
    const fs::path host_dir = runner / L"dotnet" / L"host";
    const fs::path mods_dir = runner / L"dotnet" / L"mods";
    const fs::path config = host_dir / L"Vise.Host.runtimeconfig.json";
    const fs::path assembly = host_dir / L"Vise.Host.dll";

    std::error_code error;
    for (const fs::path &file : {config, assembly}) {
        if (!fs::is_regular_file(file, error)) {
            log(VISE_LOG_ERROR, "missing host file " + utf8(file.native()));
            return VISE_ERR_NOT_FOUND;
        }
    }

    const fs::path private_root = runner / L"dotnet" / L"runtime";
    fs::path hostfxr;
    if (fs::is_directory(private_root, error)) {
        if (find_hostfxr(private_root.c_str(), hostfxr) != 0)
            log(VISE_LOG_WARN, "no hostfxr in " + utf8(private_root.native()) +
                                   ", trying the installed .NET");
    }
    if (hostfxr.empty()) {
        const int result = find_hostfxr(nullptr, hostfxr);
        if (result != 0) {
            log(VISE_LOG_ERROR, "no .NET runtime found (" + hex(result) +
                                    "). Install the .NET 10 x64 runtime or unpack it into " +
                                    utf8(private_root.native()));
            return VISE_ERR_NOT_FOUND;
        }
    }
    log(VISE_LOG_INFO, "using " + utf8(hostfxr.native()));

    if (!pin_module()) {
        log(VISE_LOG_ERROR, "cannot pin the plugin module");
        return VISE_ERR_INTERNAL;
    }

    Hostfxr fxr;
    if (!load_hostfxr(hostfxr, fxr))
        return VISE_ERR_UNAVAILABLE;

    // <root>/host/fxr/<version>/hostfxr.dll
    const fs::path dotnet_root = hostfxr.parent_path().parent_path().parent_path().parent_path();

    const hostfxr_error_writer_fn previous = fxr.set_error_writer(&write_hostfxr_error);
    const vise_dotnet_initialize_fn initialize = resolve_initialize(fxr, dotnet_root, config, assembly);
    fxr.set_error_writer(previous);
    if (!initialize)
        return VISE_ERR_UNAVAILABLE;

    const std::string host_utf8 = utf8(host_dir.native());
    const std::string mods_utf8 = utf8(mods_dir.native());
    const vise_dotnet_boot_v1 boot{sizeof(vise_dotnet_boot_v1), VISE_DOTNET_BOOT_VERSION, events::table(),
                                   view(host_utf8), view(mods_utf8)};
    vise_dotnet_managed_v1 managed{sizeof(vise_dotnet_managed_v1), 0, nullptr};
    const vise_status_t attached = events::attach(g_host);
    if (attached != VISE_OK) {
        log(VISE_LOG_ERROR, "cannot register the event tick (status " +
                                std::to_string(static_cast<int>(attached)) + ")");
        return attached;
    }
    const vise_status_t status = initialize(&boot, &managed);
    if (status != VISE_OK) {
        log(VISE_LOG_ERROR, "Vise.Host failed to initialize (status " +
                                std::to_string(static_cast<int>(status)) + ")");
        events::detach();
        return status;
    }
    if (!managed.shutdown)
        log(VISE_LOG_WARN, "Vise.Host set no shutdown callback");
    g_managed = managed;
    return VISE_OK;
}

vise_str_view_t literal(std::string_view text)
{
    return {text.data(), text.size()};
}

} // namespace

VISE_PLUGIN_ENTRY(const vise_host_api_v1 *host, vise_plugin_info_v1 *info)
{
    if (!host || !info)
        return VISE_ERR_INVALID_ARG;
    if (host->size < sizeof(*host) || host->abi_major != VISE_ABI_MAJOR || host->abi_minor < kHostMinor)
        return VISE_ERR_ABI_MISMATCH;

    info->size = sizeof(*info);
    info->abi_major = VISE_ABI_MAJOR;
    info->abi_minor = kHostMinor;
    info->name = literal("VISE.NET");
    info->version = literal(VISE_DOTNET_VERSION);
    info->author = literal("VISE.NET");

    g_host = host;
    g_managed = {}; // stale if VISE quarantined us and is starting us again
    try {
        return start();
    } catch (const std::exception &exception) {
        events::detach();
        try {
            log(VISE_LOG_ERROR, std::string("initialization failed: ") + exception.what());
        } catch (...) {
        }
    } catch (...) {
        events::detach();
    }
    return VISE_ERR_INTERNAL;
}

VISE_PLUGIN_SHUTDOWN(const vise_host_api_v1 *)
{
    const auto shutdown = g_managed.shutdown;
    g_managed = {};
    if (shutdown)
        shutdown();
    events::detach();
}
