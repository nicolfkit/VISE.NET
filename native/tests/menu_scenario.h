// The built-in mod manager end to end: real Vise.Host, Vise.Manager and HelloMod,
// with keys, ticks and HUD frames each on their own thread, as in the game.
// Included by host_test.cpp inside its anonymous namespace.

constexpr uint32_t kEnter = 13, kEsc = 27, kRight = 39, kDown = 40, kF3 = 114;

// A thread that runs one job at a time while the caller waits.
class Worker {
public:
    Worker() : thread_([this] { loop(); }) {}
    ~Worker()
    {
        post({});
        thread_.join();
    }

    void run(std::function<void()> job)
    {
        post(std::move(job));
        std::unique_lock lock(mutex_);
        changed_.wait(lock, [this] { return !pending_; });
    }

private:
    void post(std::function<void()> job)
    {
        {
            std::lock_guard lock(mutex_);
            job_ = std::move(job);
            pending_ = true;
        }
        changed_.notify_all();
    }

    void loop()
    {
        for (;;) {
            std::unique_lock lock(mutex_);
            changed_.wait(lock, [this] { return pending_; });
            const auto job = std::move(job_);
            lock.unlock();
            if (job)
                job();
            lock.lock();
            pending_ = false;
            changed_.notify_all();
            if (!job)
                return;
        }
    }

    std::mutex mutex_;
    std::condition_variable changed_;
    std::function<void()> job_;
    bool pending_ = false;
    std::thread thread_;
};

// Draw table that keeps the text of one frame.
struct Frame {
    std::string text;
    std::vector<std::string> selected; // text in the VISE Menu's selected-row ink
    int rects = 0;

    bool has(std::string_view needle) const { return text.find(needle) != std::string::npos; }
};

void VISE_CALL draw_rect(void *ctx, float, float, float, float, float, float, float, float, float)
{
    ++static_cast<Frame *>(ctx)->rects;
}
void VISE_CALL draw_outline(void *, float, float, float, float, float, float, float, float, float, float) {}
void VISE_CALL draw_line(void *, float, float, float, float, float, float, float, float, float) {}
void VISE_CALL draw_text(void *ctx, float, float, vise_str_view_t text, float, float, float, float, float,
                         int32_t)
{
    static_cast<Frame *>(ctx)->text.append(text.data, text.len).push_back('\n');
}
void VISE_CALL measure_text(void *, vise_str_view_t text, float scale, float *width, float *height)
{
    *width = static_cast<float>(text.len) * scale * 8;
    *height = scale * 16;
}
void VISE_CALL draw_text_px(void *ctx, float, float, vise_str_view_t text, float, int32_t, float r, float g,
                            float b, float, int32_t)
{
    Frame &frame = *static_cast<Frame *>(ctx);
    frame.text.append(text.data, text.len).push_back('\n');
    if (std::lround(r * 255) == 16 && std::lround(g * 255) == 20 && std::lround(b * 255) == 27)
        frame.selected.emplace_back(text.data, text.len);
}
void VISE_CALL measure_text_px(void *, vise_str_view_t text, float size, int32_t, float *width,
                               float *height)
{
    *width = static_cast<float>(text.len) * size * 0.5f;
    *height = size;
}
void VISE_CALL draw_gradient(void *, float, float, float, float, float, float, float, float, float, float,
                             float, float, int32_t)
{
}

std::set<uint32_t> g_canvases; // live preview images; touched by the render thread only
uint32_t g_next_canvas = 0;

uint32_t VISE_CALL create_canvas(void *, uint32_t, uint32_t)
{
    g_canvases.insert(++g_next_canvas);
    return g_next_canvas;
}
int32_t VISE_CALL update_canvas(void *, uint32_t id, const uint8_t *, size_t, uint32_t)
{
    return g_canvases.contains(id);
}
int32_t VISE_CALL draw_canvas(void *, uint32_t id, float, float, float, float, float, float, float, float)
{
    return g_canvases.contains(id);
}
void VISE_CALL destroy_canvas(void *, uint32_t id) { g_canvases.erase(id); }
// No game artwork here, so callers take their fallback.
int32_t VISE_CALL draw_game_backdrop(void *, uint32_t, float, float, float, float, float, float, float, float)
{
    return 0;
}

// Call on any thread. Like VISE, runs every registered HUD callback.
Frame render()
{
    Frame frame;
    vise_draw_api_v1 draw{};
    draw.size = sizeof(draw);
    draw.ctx = &frame;
    draw.viewport_width = 1920;
    draw.viewport_height = 1080;
    draw.draw_rect = draw_rect;
    draw.draw_rect_outline = draw_outline;
    draw.draw_line = draw_line;
    draw.draw_text = draw_text;
    draw.measure_text = measure_text;
    draw.draw_text_px = draw_text_px;
    draw.measure_text_px = measure_text_px;
    draw.draw_rect_gradient = draw_gradient;
    draw.create_canvas = create_canvas;
    draw.update_canvas = update_canvas;
    draw.draw_canvas = draw_canvas;
    draw.destroy_canvas = destroy_canvas;
    draw.draw_game_backdrop = draw_game_backdrop;
    for (const auto &[id, fn, user] : g_huds)
        fn(user, &draw);
    return frame;
}

struct Game {
    Worker window, script, renderer;
    void(__cdecl *calls)(char *, size_t) = nullptr;
    bool clean = true;

    std::string capture()
    {
        char buffer[256]{};
        calls(buffer, sizeof(buffer));
        return buffer;
    }
    void key(uint32_t vk)
    {
        window.run([&] {
            for (const int down : {1, 0}) {
                const auto snapshot = g_keys;
                for (const auto &[id, fn, user] : snapshot)
                    clean = guarded([&] { fn(user, vk, down, 0); }) && clean;
            }
        });
    }
    void tick(int times = 1)
    {
        script.run([&] { run_ticks(times, clean); });
    }
    void press(uint32_t vk, int times = 1)
    {
        for (int i = 0; i < times; ++i) {
            key(vk);
            tick();
        }
    }
    Frame frame()
    {
        Frame result;
        renderer.run([&] { clean = guarded([&] { result = render(); }) && clean; });
        return result;
    }
    // Ticks until the log holds `times` lines with needle, or five seconds pass.
    bool tick_until(std::string_view needle, size_t times)
    {
        const ULONGLONG end = GetTickCount64() + 5000;
        while (count(needle) < times && GetTickCount64() < end) {
            Sleep(20);
            tick();
        }
        return count(needle) >= times;
    }
};

std::string read_file(const fs::path &path)
{
    std::ifstream in(path, std::ios::binary);
    return {std::istreambuf_iterator<char>(in), {}};
}

bool write_file(const fs::path &path, const std::string &bytes)
{
    std::ofstream out(path, std::ios::binary | std::ios::trunc);
    out.write(bytes.data(), static_cast<std::streamsize>(bytes.size()));
    return static_cast<bool>(out.flush());
}

// Same assembly with one string literal changed, so the new build is observable.
std::string rebuilt(std::string image)
{
    const auto utf16 = [](std::string_view text) {
        std::string result;
        for (const char c : text)
            result.append({c, '\0'});
        return result;
    };
    const std::string from = utf16("Goodbye after "), to = utf16("New build bye ");
    const size_t at = image.find(from);
    check(at != std::string::npos, "literal to patch found in HelloMod.dll");
    if (at != std::string::npos)
        image.replace(at, from.size(), to);
    return image;
}

int run_menu(const fs::path &runner, const fs::path &fake_core, vise_plugin_entry_fn init,
             vise_plugin_shutdown_fn shutdown, vise_host_api_v1 &host, vise_plugin_info_v1 &info)
{
    const fs::path mods = runner / L"dotnet" / L"mods";
    const fs::path config = runner / L"dotnet" / L"config";
    const fs::path mod_dll = mods / L"HelloMod" / L"HelloMod.dll";
    fs::create_directories(config);
    check(write_file(config / L"manager.json",
                     R"({"Disabled":[],"AutoReload":true,"MenuKey":{"VirtualKey":114,"Modifiers":0}})"),
          "auto-reload enabled");

    const fs::path core_path = runner / L"vise_core.dll";
    fs::copy_file(fake_core, core_path);
    const HMODULE core = LoadLibraryW(core_path.c_str());
    check(core != nullptr, "fake vise_core.dll loaded");
    if (!core)
        return 1;

    Game game;
    game.calls = reinterpret_cast<decltype(game.calls)>(GetProcAddress(core, "fake_core_calls"));
    check(game.calls != nullptr, "fake core export");
    if (!game.calls)
        return 1;

    vise_status_t status = VISE_ERR_INTERNAL;
    check(guarded([&] { status = init(&host, &info); }) && status == VISE_OK, "init succeeds");
    if (status != VISE_OK)
        return 1;
    check(g_keys.size() == 1 && g_huds.size() == 1, "key and HUD callbacks registered");
    check(logged("Hello from .NET!"), "HelloMod loaded from a non-ASCII path");
    game.tick(3);
    // Logged once per instance, on its first tick: counts loads.
    const std::string_view started = "Resumed on the script thread.";
    check(count(started) == 1, "one instance running");
    check(game.frame().rects == 0 && game.capture().empty(), "menu starts closed, no capture");

    // Open, navigate to HelloMod's settings, change one, close.
    game.key(kF3);
    check(game.frame().rects == 0 && game.capture().empty(), "nothing happens before the tick");
    game.tick();
    check(game.capture() == "1", "capture on when opened");
    Frame frame = game.frame();
    check(frame.has("MOD MANAGER") && frame.has("HelloMod") && frame.has("Loaded"), "mod list drawn");
    game.press(kEnter);
    game.press(kDown, 2);
    game.press(kEnter);
    check(game.frame().has("Copies"), "settings page drawn");
    game.press(kDown, 3);
    game.press(kRight);
    check(logged("[HelloMod] Changed Copies"), "mod notified of the change");
    check(read_file(config / L"HelloMod.json").find("\"Copies\": 2") != std::string::npos,
          "setting saved under a non-ASCII path");

    // Frames keep coming while ticks publish new views.
    {
        std::atomic<bool> stop{false};
        bool complete = true;
        std::thread painter([&] {
            while (!stop) {
                const Frame live = render();
                complete = live.has("MOD MANAGER") && complete;
            }
        });
        for (int i = 0; i < 100; ++i)
            game.press(kDown);
        stop = true;
        painter.join();
        check(complete, "every concurrent frame was complete");
    }

    game.press(kEsc, 2); // settings -> mod -> list
    check(game.capture() == "1", "still captured after backing out to the list");
    game.press(kEsc);
    check(game.capture() == "10" && game.frame().rects == 0, "Esc closes and releases capture");
    game.press(kF3);
    game.press(kF3);
    check(game.capture() == "1010" && game.frame().rects == 0, "F3 opens and closes");

    // With ticks running, the window thread leaves closing to the tick.
    game.press(kF3);
    game.key(kEsc);
    check(game.capture() == "10101", "Esc waits for a running tick");
    game.tick();
    check(game.capture() == "101010", "and closes on it");

    // Paused game: no ticks, so the key callback itself must release capture.
    std::string history = game.capture();
    for (const uint32_t vk : {kEsc, kF3}) {
        game.press(kF3);
        Sleep(700);
        game.key(vk);
        history += "10";
        check(game.capture() == history && game.frame().rects == 0,
              vk == kEsc ? "paused Esc releases capture without a tick"
                         : "paused F3 releases capture without a tick");
        game.tick();
        check(game.frame().rects == 0 && game.capture() == history, "stays closed when ticks resume");
    }

    // Overwrite the loaded assembly: Windows must allow it and the watcher reload it.
    const std::string original = read_file(mod_dll);
    check(write_file(mod_dll, rebuilt(original)), "HelloMod.dll overwritten while loaded");
    check(game.tick_until(started, 2), "hot reload after overwrite");
    check(count("Goodbye after ") == 1, "old build unloaded");
    check(write_file(mod_dll, original), "overwritten a second time");
    check(game.tick_until(started, 3), "second hot reload");
    check(count("New build bye ") == 1, "the replaced build was the one running");

    // A mod folder with a non-ASCII name appears and disappears while running.
    const fs::path other = mods / L"M\u00f6d \u30c6\u30b9\u30c8";
    fs::create_directories(runner / L"staging");
    fs::copy_file(mod_dll, runner / L"staging" / L"M\u00f6d \u30c6\u30b9\u30c8.dll");
    fs::rename(runner / L"staging", other);
    check(game.tick_until(started, 4), "new non-ASCII mod folder picked up");
    fs::remove_all(other);
    check(game.tick_until("Goodbye after ", 2), "removed mod folder unloaded");

    // Shutdown with the menu open must release capture.
    game.press(kF3);
    history += "1";
    check(game.capture() == history, "open before shutdown");
    check(guarded([&] { shutdown(&host); }), "shutdown did not fault");
    history += "0";
    check(game.capture() == history, "shutdown releases capture");
    check(g_keys.empty() && g_huds.empty() && g_ticks.empty(), "all registrations released");

    // A second session starts closed and keeps the saved setting.
    check(guarded([&] { status = init(&host, &info); }) && status == VISE_OK, "init again");
    game.tick();
    check(game.frame().rects == 0 && game.capture() == history, "new session starts closed");
    check(read_file(config / L"HelloMod.json").find("\"Copies\": 2") != std::string::npos,
          "setting survives the restart");
    check(guarded([&] { shutdown(&host); }), "second shutdown did not fault");
    check(game.clean, "no callback faulted");
    check(!logged("callback failed") && !logged("saving failed"), "no managed errors logged");
    return g_failures ? 1 : 0;
}
