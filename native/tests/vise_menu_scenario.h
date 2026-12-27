// The packaged VISE Menu (the release zip: real ViseMenu.dll, vise-menu-native.dll
// and private runtime) under a fake host and a fake, all-zero 1.0.2.1 game image.
// Included by host_test.cpp after menu_scenario.h.

constexpr uint32_t kF4 = 115;
// The menu draws its own image of this size; reads outside committed memory fail.
constexpr uint64_t kImageSize = 0x0C000000;

uint8_t *g_image = nullptr;
std::atomic<uint64_t> g_natives{0};

vise_status_t VISE_CALL fake_invoke_native(void *, uint64_t, vise_native_ctx_v1 *call)
{
    // Every native "succeeds" with two zero cells: no ped, no entity, false.
    ++g_natives;
    call->return_count = 2;
    call->returns[0] = call->returns[1] = 0;
    return VISE_OK;
}

vise_status_t VISE_CALL fake_resolve_native_name(void *, vise_str_view_t, uint64_t *)
{
    return VISE_ERR_NOT_FOUND;
}

vise_status_t VISE_CALL fake_target_image(void *, vise_target_image_info_v1 *info)
{
    static const char build[] = "1.0.2.1";
    info->coff_timestamp = 0;
    info->base_address = reinterpret_cast<uint64_t>(g_image);
    info->image_size = kImageSize;
    info->coff_timestamp = 0x6AF783D4; // 1.0.2.1: vise-menu-native.dll refuses any other
    info->build = {build, sizeof(build) - 1};
    return VISE_OK;
}

// The text line after `from`, which moves past it.
std::string next_line(const std::string &text, size_t &from)
{
    const size_t end = text.find('\n', from);
    if (end == std::string::npos)
        return {};
    std::string line = text.substr(from, end - from);
    from = end + 1;
    return line;
}

struct MenuState {
    bool drawn = false;
    std::string title;
    int index = 0, count = 0;
};

MenuState menu_state(const Frame &frame)
{
    MenuState state;
    size_t at = frame.text.starts_with("VISE\n") ? 0 : frame.text.find("\nVISE\n");
    if (at == std::string::npos)
        return state;
    at = frame.text.find('\n', at + 1) + 1;
    state.title = next_line(frame.text, at);
    const std::string counter = next_line(frame.text, at);
    state.drawn = sscanf_s(counter.c_str(), "%d / %d", &state.index, &state.count) == 2;
    return state;
}

struct Walk {
    Game &game;
    std::set<std::string> seen;
    int pages = 0, rows = 0, lost = 0;

    // Visits every selectable row of the open page and every page behind it.
    // Only submenu rows are activated, so nothing is switched on.
    void page(const std::string &title, int depth)
    {
        ++pages;
        std::set<int> visited;
        for (;;) {
            const Frame frame = game.frame();
            const MenuState state = menu_state(frame);
            if (!state.drawn || state.title != title) {
                std::printf("lost page '%s' (now '%s')\n", title.c_str(), state.title.c_str());
                ++lost;
                return;
            }
            if (!visited.insert(state.index).second)
                return;
            ++rows;
            if (depth < 5 && frame.selected.size() >= 2 && frame.selected.back() == ">" &&
                seen.insert(title + "/" + frame.selected.front()).second) {
                game.press(kEnter);
                const MenuState child = menu_state(game.frame());
                if (child.drawn && child.title != title) {
                    page(child.title, depth + 1);
                    game.tick(); // a slow page must not look like a stalled script thread
                    game.press(kEsc);
                    // A page opened with its search box up takes one Esc to close the box.
                    if (menu_state(game.frame()).title == child.title)
                        game.press(kEsc);
                }
            }
            game.tick();
            game.press(kDown);
        }
    }
};

// Opens the F3 manager on the VISE Menu mod page.
bool open_mod_page(Game &game)
{
    game.tick();
    game.press(kF3);
    for (int i = 0; i < 4; ++i) {
        game.press(kEnter);
        const Frame frame = game.frame();
        if (frame.has("VISE Menu") && frame.has("Enabled\n"))
            return true;
        game.press(kEsc);
        game.press(kDown);
    }
    return false;
}

void close_manager(Game &game)
{
    game.tick();
    game.press(kF3);
}

int run_vise_menu(const fs::path &runner, const fs::path &fake_core, vise_plugin_entry_fn init,
                  vise_plugin_shutdown_fn shutdown, vise_host_api_v1 &host, vise_plugin_info_v1 &info)
{
    g_image = static_cast<uint8_t *>(VirtualAlloc(nullptr, kImageSize, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE));
    check(g_image != nullptr, "fake game image allocated");
    host.invoke_native = fake_invoke_native;
    host.resolve_native_name = fake_resolve_native_name;
    host.target_image = fake_target_image;

    const fs::path core_path = runner / L"vise_core.dll";
    fs::copy_file(fake_core, core_path);
    const HMODULE core = LoadLibraryW(core_path.c_str());
    check(core != nullptr, "fake vise_core.dll loaded");
    if (!core || !g_image)
        return 1;
    Game game;
    game.calls = reinterpret_cast<decltype(game.calls)>(GetProcAddress(core, "fake_core_calls"));
    check(game.calls != nullptr, "fake core export");
    if (!game.calls)
        return 1;
    const auto released = [&] { const std::string c = game.capture(); return c.empty() || c.back() == '0'; };

    // The first session gets its own table, so that it can be taken away as a quarantine would.
    auto *first = static_cast<vise_host_api_v1 *>(
        VirtualAlloc(nullptr, sizeof(host), MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE));
    check(first != nullptr, "first host table allocated");
    if (!first)
        return 1;
    *first = host;

    vise_status_t status = VISE_ERR_INTERNAL;
    check(guarded([&] { status = init(first, &info); }) && status == VISE_OK, "init succeeds");
    if (status != VISE_OK)
        return 1;
    check(logged("dotnet\\runtime"), "packaged private runtime used");
    game.tick(10);
    check(!logged("Failed to load") && !logged("remain inactive"), "packaged mods loaded");
    check(GetModuleHandleW(L"vise-menu-native.dll") != nullptr, "vise-menu-native.dll loaded");
    check(!logged("vise-menu-native.dll is missing") && !logged("another ABI version") && !logged("cannot use this game"),
          "native helper accepted");

    game.press(kF4);
    MenuState state = menu_state(game.frame());
    check(state.drawn && state.title == "MAIN MENU" && state.count > 5, "F4 draws the main menu");
    check(game.capture() == "1", "input captured");

    Walk walk{game};
    walk.page(state.title, 0);
    std::printf("walked %d pages, %d rows, %llu natives, %zu canvases live\n", walk.pages, walk.rows,
                static_cast<unsigned long long>(g_natives.load()), g_canvases.size());
    check(walk.lost == 0, "every page was entered and left");
    check(walk.pages >= 40 && walk.rows >= 300, "the whole menu was walked");
    check(menu_state(game.frame()).title == "MAIN MENU", "back on the main menu");
    check(std::ranges::any_of(walk.seen, [](const std::string &key) { return key.ends_with("/My Garage"); }),
          "rows that need the native helper are shown");

    game.tick();
    game.press(kF4);
    check(!menu_state(game.frame()).drawn && released(), "F4 closes and releases input");
    check(g_canvases.empty(), "preview canvases destroyed on close");
    game.press(kF4);
    game.press(kEsc);
    check(!menu_state(game.frame()).drawn && released(), "Backspace/Esc on the main menu closes");

    // The manager takes input over from the open menu, then reloads it.
    game.tick();
    game.press(kF4);
    check(open_mod_page(game), "F3 opens the manager over the menu");
    check(!menu_state(game.frame()).drawn, "menu hidden while the manager is open");
    game.press(kDown);
    game.press(kEnter); // Reload
    game.tick(10);
    check(game.frame().has("Loaded"), "reloaded from the manager");
    close_manager(game);
    check(released(), "manager closed, input released");
    game.tick();
    game.press(kF4);
    check(menu_state(game.frame()).title == "MAIN MENU", "menu works after reload");
    game.tick();
    game.press(kF4);

    check(open_mod_page(game), "manager page again");
    game.press(kEnter); // Enabled off
    game.tick(10);
    check(game.frame().has("Disabled"), "disabled from the manager");
    close_manager(game);
    game.tick();
    game.press(kF4);
    check(!menu_state(game.frame()).drawn && released(), "F4 does nothing when disabled");

    check(open_mod_page(game), "manager page of the disabled mod");
    game.press(kEnter); // Enabled on
    game.tick(10);
    close_manager(game);
    game.tick();
    game.press(kF4);
    check(menu_state(game.frame()).drawn, "enabled again");

    check(guarded([&] { shutdown(first); }), "shutdown with the menu open did not fault");
    check(released(), "shutdown releases input");
    check(g_keys.empty() && g_huds.empty() && g_ticks.empty() && g_events.empty(), "all registrations released");

    check(guarded([&] { status = init(first, &info); }) && status == VISE_OK, "init after shutdown");
    game.tick(3);

    // Quarantine: VISE drops the registrations, never calls shutdown, and the old table goes away.
    game.press(kF4);
    g_keys.clear();
    g_huds.clear();
    g_ticks.clear();
    g_events.clear();
    DWORD old = 0;
    check(VirtualProtect(first, sizeof(host), PAGE_NOACCESS, &old) != 0, "old host table made unreadable");
    check(guarded([&] { status = init(&host, &info); }) && status == VISE_OK, "init after quarantine");
    game.tick(3);
    game.tick();
    game.press(kF4);
    check(menu_state(game.frame()).drawn, "menu works after quarantine");
    check(guarded([&] { shutdown(&host); }), "last shutdown did not fault");
    check(g_keys.empty() && g_huds.empty() && g_ticks.empty() && g_events.empty(), "all registrations released again");
    check(game.clean, "no callback faulted");
    check(g_errors == 0, "no errors logged");
    check(!logged("callback failed") && !logged("Restore failed") && !logged("cleanup failed"), "no failures logged");
    return g_failures ? 1 : 0;
}
