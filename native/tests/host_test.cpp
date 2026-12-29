// Loads vise-dotnet.asi with a fake host table from a runner folder with a
// non-ASCII name.
//   host_test <asi> <host files dir> <work dir> <scenario> [HelloMod build dir] [fake core]
// The "real" scenarios take the real Vise.Host and HelloMod instead of the stub.
// "menu" drives the built-in mod manager (menu_scenario.h).
// "vise-menu" takes an extracted release package as <host files dir>, then the fake
// core (vise_menu_scenario.h; run_package_test.cmake).

#include <windows.h>

#include <vise.h>

#include <algorithm>
#include <atomic>
#include <cmath>
#include <condition_variable>
#include <cstdio>
#include <filesystem>
#include <fstream>
#include <functional>
#include <mutex>
#include <set>
#include <string>
#include <string_view>
#include <thread>
#include <vector>

namespace fs = std::filesystem;

namespace {

struct Line {
    std::string text;
    const void *stack; // stack base of the caller: tells fibers apart
};

struct Tick {
    uint32_t id;
    vise_tick_fn fn;
    void *user;
};

struct Event {
    uint32_t id;
    std::string name;
    vise_event_fn fn;
    void *user;
};

struct Hud {
    uint32_t id;
    vise_hud_fn fn;
    void *user;
};

struct Key {
    uint32_t id;
    vise_key_fn fn;
    void *user;
};

std::mutex g_log_mutex;
std::vector<Line> g_lines;
std::vector<Hud> g_huds;
std::vector<Key> g_keys;
bool g_menu_host = false;
bool g_game_host = false; // "vise-menu": natives and events too
int g_errors = 0;
std::vector<Tick> g_ticks;
std::vector<Event> g_events;
uint32_t g_next_id = 0;

const void *stack_base()
{
    return reinterpret_cast<const NT_TIB *>(NtCurrentTeb())->StackBase;
}

void VISE_CALL fake_log(void *, vise_log_level_t level, vise_str_view_t message)
{
    std::lock_guard lock(g_log_mutex);
    g_lines.push_back({std::string(message.data, message.len), stack_base()});
    if (level == VISE_LOG_ERROR)
        ++g_errors;
    // Thousands of queued echoes would drown the output.
    if (g_lines.back().text.find("event echo bulk") == std::string::npos)
        std::printf("[%d] %.*s\n", static_cast<int>(level), static_cast<int>(message.len), message.data);
}

vise_status_t VISE_CALL fake_register_tick(void *, vise_tick_fn fn, void *user, vise_handle_t *handle)
{
    g_ticks.push_back({++g_next_id, fn, user});
    *handle = {g_next_id, 1};
    return VISE_OK;
}

vise_status_t VISE_CALL fake_unregister_tick(void *, vise_handle_t handle)
{
    return std::erase_if(g_ticks, [&](const Tick &t) { return t.id == handle.id; }) ? VISE_OK
                                                                                    : VISE_ERR_NOT_FOUND;
}

vise_status_t VISE_CALL fake_register_hud(void *, vise_hud_fn fn, void *user, vise_handle_t *handle)
{
    g_huds.push_back({++g_next_id, fn, user});
    *handle = {g_next_id, 1};
    return VISE_OK;
}

vise_status_t VISE_CALL fake_unregister_hud(void *, vise_handle_t handle)
{
    return std::erase_if(g_huds, [&](const Hud &h) { return h.id == handle.id; }) ? VISE_OK
                                                                                  : VISE_ERR_NOT_FOUND;
}

vise_status_t VISE_CALL fake_register_key(void *, vise_key_fn fn, void *user, vise_handle_t *handle)
{
    g_keys.push_back({++g_next_id, fn, user});
    *handle = {g_next_id, 1};
    return VISE_OK;
}

vise_status_t VISE_CALL fake_unregister_key(void *, vise_handle_t handle)
{
    return std::erase_if(g_keys, [&](const Key &k) { return k.id == handle.id; }) ? VISE_OK
                                                                                 : VISE_ERR_NOT_FOUND;
}

vise_status_t VISE_CALL fake_query_capability(void *, vise_str_view_t name, int32_t *present)
{
    const std::string_view capability(name.data, name.len);
    *present = (g_menu_host && (capability == "keyboard" || capability == "overlay_draw")) ||
               (g_game_host && (capability == "natives" || capability == "events"));
    return VISE_OK;
}

vise_status_t VISE_CALL fake_subscribe(void *, vise_str_view_t name, vise_event_fn fn, void *user,
                                       vise_handle_t *handle)
{
    g_events.push_back({++g_next_id, std::string(name.data, name.len), fn, user});
    *handle = {g_next_id, 1};
    return VISE_OK;
}

vise_status_t VISE_CALL fake_unsubscribe(void *, vise_handle_t handle)
{
    return std::erase_if(g_events, [&](const Event &e) { return e.id == handle.id; }) ? VISE_OK
                                                                                     : VISE_ERR_NOT_FOUND;
}

// Like VISE for a script fiber: delivers right away on the caller's stack.
void emit(const std::string &name, const std::string &payload)
{
    const auto snapshot = g_events;
    for (const Event &e : snapshot)
        if (e.name == name &&
            std::any_of(g_events.begin(), g_events.end(), [&](const Event &live) { return live.id == e.id; }))
            e.fn(e.user, {name.data(), name.size()}, {payload.data(), payload.size()});
}

bool logged(std::string_view needle)
{
    for (const auto &line : g_lines)
        if (line.text.find(needle) != std::string::npos)
            return true;
    return false;
}

size_t count(std::string_view needle)
{
    return static_cast<size_t>(std::count_if(g_lines.begin(), g_lines.end(), [&](const Line &line) {
        return line.text.find(needle) != std::string::npos;
    }));
}

int g_failures = 0;

void check(bool condition, const char *what)
{
    std::printf("%s: %s\n", condition ? "ok" : "FAIL", what);
    if (!condition)
        ++g_failures;
}

// The guard VISE puts around every plugin callback (core/src/fault_guard.cpp).
template <typename F> bool guarded(F &&call)
{
    __try {
        call();
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

void run_ticks(int times, bool &clean)
{
    for (int i = 0; i < times; ++i) {
        const auto snapshot = g_ticks;
        for (const Tick &t : snapshot)
            clean = guarded([&] { t.fn(t.user, 0.016); }) && clean;
    }
}

struct FiberCall {
    void (*body)();
    void *host;
};

// Runs body on a real Win32 fiber of this thread, as VISE does for scripts.
void on_fiber(void (*body)())
{
    FiberCall call{body, ConvertThreadToFiber(nullptr)};
    void *fiber = CreateFiber(
        0,
        [](void *p) {
            auto &c = *static_cast<FiberCall *>(p);
            c.body();
            SwitchToFiber(c.host);
        },
        &call);
    check(call.host && fiber, "fiber created");
    if (call.host && fiber)
        SwitchToFiber(fiber);
    DeleteFiber(fiber);
    ConvertFiberToThread();
}

// Every event must have reached the managed stub on the tick thread's own stack.
void check_stacks(const void *tick_stack, const char *what)
{
    check(std::all_of(g_lines.begin(), g_lines.end(),
                      [&](const Line &line) {
                          return line.text.find("stub: event") == std::string::npos ||
                                 line.stack == tick_stack;
                      }),
          what);
}

// Call on the tick thread, after at least one tick.
void exercise_events(bool &clean)
{
    const void *tick_stack = stack_base();

    emit("echo", "direct");
    check(count("event echo direct") == 1, "tick-stack event delivered directly");

    on_fiber([] {
        emit("echo", "from-fiber");
        emit("once", "first");
        emit("once", "second");
        emit("drop", "queued");
    });
    check(!logged("from-fiber") && !logged("event once"), "fiber events not delivered on the fiber");
    emit("stop-drop", "now"); // unsubscribes "drop" while its event is queued
    check(logged("unsubscribe drop 0"), "unsubscribe with events queued");

    std::thread([] { emit("echo", "other-thread"); }).join();
    check(!logged("other-thread"), "other-thread event deferred");

    run_ticks(1, clean);
    check(count("event echo from-fiber") == 1, "fiber event delivered on the next tick");
    check(count("event echo other-thread") == 1, "other-thread event delivered on the next tick");
    check(count("event once first") == 1 && !logged("event once second"),
          "unsubscribe inside a callback drops its queued events");
    check(logged("unsubscribe once 0, again 6"), "stale handle not found");
    check(!logged("event drop"), "queued events of an unsubscribed handler dropped");

    on_fiber([] {
        for (int i = 0; i < 1100; ++i)
            emit("echo", "bulk");
    });
    run_ticks(1, clean);
    check(count("event echo bulk") == 1024, "queue is bounded");
    check(count("deferred event queue full") == 1, "drop logged once");

    check_stacks(tick_stack, "managed events only on the tick stack");

    on_fiber([] { emit("echo", "never"); }); // still queued at shutdown
}

void copy_tree(const fs::path &from, const fs::path &to)
{
    fs::create_directories(to);
    fs::copy(from, to, fs::copy_options::recursive | fs::copy_options::overwrite_existing);
}

// Copies the installed hostfxr and runtime into <runner>/dotnet/runtime.
void make_private_runtime(const fs::path &root)
{
    wchar_t program_files[MAX_PATH]{};
    GetEnvironmentVariableW(L"ProgramFiles", program_files, MAX_PATH);
    const fs::path installed = fs::path(program_files) / L"dotnet";
    for (const fs::path relative : {fs::path(L"host/fxr"), fs::path(L"shared/Microsoft.NETCore.App")}) {
        fs::path newest;
        for (const auto &entry : fs::directory_iterator(installed / relative))
            if (entry.path().filename().native().starts_with(L"10.") && entry.path() > newest)
                newest = entry.path();
        copy_tree(newest, root / relative / newest.filename());
    }
}

#include "menu_scenario.h"
#include "vise_menu_scenario.h"

} // namespace

int wmain(int argc, wchar_t **argv)
{
    SetConsoleOutputCP(CP_UTF8);
    std::setvbuf(stdout, nullptr, _IONBF, 0);
    if (argc < 5 || argc > 7) {
        std::puts("usage: host_test <asi> <host files dir> <work dir> <scenario> [mod dir] [fake core]");
        return 2;
    }
    const std::wstring_view scenario = argv[4];
    const fs::path runner = fs::path(argv[3]) / argv[4] / L"r\u00fcnner \u30c6\u30b9\u30c8";
    fs::remove_all(runner);
    // "hot" mimics the shadow copy VISE loads with enable_plugin_watch.
    const fs::path plugin_dir =
        scenario == L"hot" ? runner / L"plugins" / L".vise-hot" : runner / L"plugins";
    fs::create_directories(plugin_dir);
    const fs::path asi = plugin_dir / L"vise-dotnet.asi";
    const bool packaged = scenario == L"vise-menu";
    fs::copy_file(argv[1], asi);
    if (packaged)
        copy_tree(argv[2], runner); // the whole release, private runtime included
    else if (scenario != L"missing-host")
        copy_tree(argv[2], runner / L"dotnet" / L"host");
    if (argc >= 6 && !packaged)
        copy_tree(argv[5], runner / L"dotnet" / L"mods" / L"HelloMod");
    if (scenario == L"bad-config") {
        FILE *file = nullptr;
        _wfopen_s(&file, (runner / L"dotnet/host/Vise.Host.runtimeconfig.json").c_str(), L"wb");
        std::fputs("{ not json", file);
        std::fclose(file);
    }
    if (scenario == L"private")
        make_private_runtime(runner / L"dotnet" / L"runtime");
    if (scenario == L"empty-private")
        fs::create_directories(runner / L"dotnet" / L"runtime");
    if (scenario == L"no-runtime") {
        fs::create_directories(runner / L"nothing");
        SetEnvironmentVariableW(L"DOTNET_ROOT_X64", (runner / L"nothing").c_str());
        SetEnvironmentVariableW(L"DOTNET_ROOT", (runner / L"nothing").c_str());
    }
    if (scenario == L"managed-fail")
        SetEnvironmentVariableW(L"VISE_STUB_FAIL", L"1");
    if (scenario == L"managed-fail-subscribed")
        SetEnvironmentVariableW(L"VISE_STUB_FAIL", L"2");

    const HMODULE module = LoadLibraryExW(asi.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    check(module != nullptr, "LoadLibrary");
    if (!module)
        return 1;
    const auto init = reinterpret_cast<vise_plugin_entry_fn>(GetProcAddress(module, "vise_plugin_init"));
    const auto shutdown =
        reinterpret_cast<vise_plugin_shutdown_fn>(GetProcAddress(module, "vise_plugin_shutdown"));
    check(init && shutdown, "exports");
    if (!init || !shutdown)
        return 1;

    // A newer VISE has a longer table; the extra bytes are unknown to us.
    struct {
        vise_host_api_v1 api;
        unsigned char newer[64];
    } table{};
    vise_host_api_v1 &host = table.api;
    host.size = sizeof(host);
    host.abi_major = VISE_ABI_MAJOR;
    host.abi_minor = VISE_ABI_MINOR;
    host.log = fake_log;
    host.register_tick = fake_register_tick;
    host.unregister_tick = fake_unregister_tick;
    host.query_capability = fake_query_capability;
    host.subscribe_event = fake_subscribe;
    host.unsubscribe_event = fake_unsubscribe;
    if (scenario == L"large") {
        std::fill_n(table.newer, sizeof(table.newer), static_cast<unsigned char>(0xCC));
        host.size = sizeof(table);
        host.abi_minor = VISE_ABI_MINOR + 1;
    }
    if (scenario == L"minor10")
        host.abi_minor = 10; // VISE 1.1.0; every other scenario is 1.2.0 or newer
    vise_plugin_info_v1 info{};
    info.size = sizeof(info);

    if (scenario == L"menu") {
        if (argc != 7) {
            std::puts("the menu scenario needs the mod dir and the fake core");
            return 2;
        }
        g_menu_host = true;
        host.register_hud = fake_register_hud;
        host.unregister_hud = fake_unregister_hud;
        host.register_key = fake_register_key;
        host.unregister_key = fake_unregister_key;
        return run_menu(runner, argv[6], init, shutdown, host, info);
    }

    if (packaged) {
        if (argc != 6) {
            std::puts("the vise-menu scenario needs the fake core");
            return 2;
        }
        g_menu_host = g_game_host = true;
        host.register_hud = fake_register_hud;
        host.unregister_hud = fake_unregister_hud;
        host.register_key = fake_register_key;
        host.unregister_key = fake_unregister_key;
        return run_vise_menu(runner, argv[5], init, shutdown, host, info);
    }

    if (scenario == L"abi") {
        host.abi_minor = 9;
        check(init(&host, &info) == VISE_ERR_ABI_MISMATCH, "older host rejected");
        host.abi_minor = VISE_ABI_MINOR;
        host.abi_major = VISE_ABI_MAJOR + 1;
        check(init(&host, &info) == VISE_ERR_ABI_MISMATCH, "other major rejected");
        return g_failures ? 1 : 0;
    }

    vise_status_t status = VISE_ERR_INTERNAL;
    check(guarded([&] { status = init(&host, &info); }), "init did not fault");

    const bool success = scenario == L"ok" || scenario == L"hot" || scenario == L"private" ||
                         scenario == L"empty-private" || scenario == L"real" || scenario == L"large" || scenario == L"minor10" || scenario == L"reinit" || scenario == L"real-reinit";
    const bool stub = scenario != L"real" && scenario != L"real-reinit";
    if (!success) {
        check(status != VISE_OK, "init fails");
        if (scenario == L"missing-host")
            check(logged("missing host file"), "error names the missing file");
        if (scenario == L"no-runtime")
            check(logged("no .NET runtime found"), "error names the missing runtime");
        if (scenario == L"bad-config")
            check(logged("cannot initialize the .NET runtime"), "bad runtimeconfig reported");
        if (scenario == L"managed-fail" || scenario == L"managed-fail-subscribed")
            check(logged("Vise.Host failed to initialize"), "managed failure reported");
        check(g_ticks.empty() && g_events.empty(), "failed init leaves no registrations");
        return g_failures ? 1 : 0;
    }

    check(status == VISE_OK, "init succeeds");
    check(info.abi_major == VISE_ABI_MAJOR && info.abi_minor == 10, "plugin info reports ABI 1.10");
    check(std::string_view(info.version.data, info.version.len) == VISE_DOTNET_VERSION,
          "plugin info reports the release version");
    if (stub) {
        check(logged("stub: host_dir="), "stub ran");
        check(logged("r\xc3\xbcnner \xe3\x83\x86\xe3\x82\xb9\xe3\x83\x88\\dotnet\\mods"),
              "non-ASCII UTF-8 path");
        check(logged("caught NullReferenceException"), "managed fault handled under SEH guard");
        check(!logged(".vise-hot\\dotnet"), "runner folder resolved");
        check(logged("table size=" + std::to_string(sizeof(vise_host_api_v1)) +
                     " minor=" + std::to_string(std::min<int>(host.abi_minor, VISE_ABI_MINOR))),
              "managed sees only the known table");
        check(logged("duplicate subscribe 4"), "duplicate subscription rejected");
    } else {
        check(logged("Hello from .NET!"), "HelloMod loaded from a non-ASCII path");
    }
    if (scenario == L"private")
        check(logged("dotnet\\runtime\\shared"), "private runtime used");

    check(FreeLibrary(module) && GetModuleHandleW(asi.c_str()) != nullptr, "module stays pinned");

    if (scenario == L"reinit" || scenario == L"real-reinit") {
        // One thread throughout, so a leftover stack record would still match.
        std::thread([&] {
            bool clean = true;
            run_ticks(3, clean);
            if (stub)
                on_fiber([] { emit("echo", "stale"); });

            // Quarantine: VISE drops the registrations and never calls shutdown.
            g_ticks.clear();
            g_events.clear();
            g_lines.clear();
            check(guarded([&] { status = init(&host, &info); }) && status == VISE_OK,
                  "init again without shutdown");
            if (status != VISE_OK)
                return;
            if (stub) {
                emit("echo", "early");
                check(!logged("event echo early"), "tick stack forgotten until the next tick");
            } else {
                check(logged("Hello from .NET!"), "mod loaded again");
            }
            run_ticks(3, clean);
            if (stub) {
                check(count("event echo early") == 1, "early event delivered once on the tick");
                check(!logged("stale"), "queued event of the dropped session discarded");
                emit("echo", "fresh");
                check(count("event echo fresh") == 1, "one subscription per event");
            }
            check(clean, "ticks did not fault");
            check(guarded([&] { shutdown(&host); }), "shutdown did not fault");
            check(logged(stub ? "shutdown after 3 ticks" : "Goodbye after 3 ticks."),
                  "new session shut down");
            check(g_ticks.empty() && g_events.empty(), "all registrations released");
        }).join();
        return g_failures ? 1 : 0;
    }

    for (int cycle = 0; cycle < 2 && status == VISE_OK; ++cycle) {
        check(!g_ticks.empty(), "ticks registered");
        if (g_ticks.empty())
            break;
        // VISE ticks on the game's script thread, not the init thread.
        bool clean = true;
        std::thread([&] {
            run_ticks(stub ? 998 : 1000, clean);
            if (stub)
                exercise_events(clean); // two more ticks
        }).join();
        check(clean, "ticks did not fault");
        check(guarded([&] { shutdown(&host); }), "shutdown did not fault");
        if (stub) {
            check(logged("shutdown after 1000 ticks"), "managed shutdown saw the ticks");
            check(!logged("event echo never"), "queued events discarded at shutdown");
        } else {
            check(logged("Resumed on the script thread."), "await resumed on a tick");
            check(logged("Goodbye after 1000 ticks."), "mod unloaded after the ticks");
        }
        check(g_ticks.empty() && g_events.empty(), "all registrations released");
        g_lines.clear();
        if (cycle == 0) {
            status = init(&host, &info);
            check(status == VISE_OK, "init again after shutdown");
        }
    }
    return g_failures ? 1 : 0;
}
