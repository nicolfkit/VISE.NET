# VISE Menu parity inventory

Source: upstream `plugins/vise-menu` at `v1.3.0`. The port was made from `2b9fe256`, brought up to v1.2.0
in T41 and to v1.3.0 in T51 (see "VISE 1.3.0" and "VISE 1.2.0" below). The page tables and their file:line references still describe `2b9fe256`.
Contract: `contract/vise-menu.md`. File:line references below are into upstream `src/`.
Status: `todo`, `done`, or `left out: <reason>`. A feature that is left out must not appear as a dead row.

## Status (T41)

**Nothing has been tested in the game.** Every `done` or `partial` below means ported and run against a
fake host with fake game calls; no run has used the real helper inside the real game.

The page and feature tables hold 147 rows marked `done`, 16 `partial` and 1 `left out`; each cell says what
is missing. `done` is a porting status, not proof that the game accepts the calls.

Guarded game code lives in `vise-menu-native.dll` (`native/menu_helper`), reached through `menu.Calls`.
Spawning, the garage, stance, plates, weapon acquiring, Fast Run hooks, first person and parts of the
wardrobe use it. It works only on Windows x64 with game build 1.0.2.1. Without it, rows that need it are
hidden or report that they are unavailable.

`Settings > At Start` sets what each toggle does at launch (it replaced `Persist Core Gameplay Toggles`, whose
saved choice is still read). Toggles are switched on once there is a player. The `config.applying` crash guard
is written before each start setting is applied, before the saved settings first reach a player, and again when
the player first is in a vehicle with a vehicle toggle saved or started; it stays for 60 seconds. Other later
triggers, such as the first shot with explosive ammo set to ON, are not tracked. A risky choice takes two
separate presses; a repeating key or button confirms nothing. A mod's setting is kept for one menu id and item
id, and is not applied to another item that took over its label.

The menu's JSON files are checked whole: repeated properties, unknown versions and (except where they are kept,
in loadouts) unknown properties refuse the file, which is then neither applied in part nor overwritten. No file
changed on disk after it was read is overwritten. The mod's settings file belongs to the manager: unknown
settings are written back, and a damaged file (also one with a repeated property) gives defaults and is copied to
`ViseMenu.json.damaged` before it is written again. Translations apply at display time, so row ids stay English.

A final process shutdown has no script tick for native cleanup: disable or reload through F3 while the host is
running to restore game state. A bridge hot reload gives no tick either. The menu keeps a record, in the memory
of the game process, of what is still applied (ammo cheats and reset flags, per-ped self effects, noclip,
freecam and scripted camera, HUD and clock, a worn ped model), and the next instance switches it off; the player
lock is released through its marker file. World, vehicle and NPC effects are not recorded and can stay until the
game changes them. If the menu is removed during the reload, nothing releases anything. When the lock cannot be
recorded, the player is not locked and only the controls are disabled. Handles are trusted across the reload,
which has only been tried against the fake host.

## VISE 1.3.0

Changes between `v1.2.0` and `v1.3.0` (releases 1.2.1 to 1.3.0). None has been tried in the game.

| Upstream change | Here |
|---|---|
| Start setting per toggle (OFF, ON, SAVE, LEAVE), F7 or X on a row, At Start page | done: `start_states.json`. Noclip, freecam and mod toggles take two separate presses on both paths. God mode, infinite focus, never wanted, vehicle god mode, seatbelt and infinite ammo keep their value in the mod's settings. The dot and hint are drawn on the HUD |
| Self toggles saved between sessions | done through At Start (default SAVE) |
| Vehicle version picker, factory badges, stock and version favourites, other-kit versions created from their preset | done, including Quick Search. Row ids stay the label slugs; old favourites and key bindings still resolve |
| Switching a preview vehicle in place, 3D hover previews, preview capture, preset preview store, automatic 2D snapshots | left out: they need upstream's overlay |
| Weapon attachment customizer; attachments kept by loadouts and the weapon pages | done; needs the helper. Saving a loadout captures the parts of the weapon in hand. A kit preset does not capture parts before it clears a slot (upstream does not either) |
| Flight Keys layouts, layout-aware typing, Alt Gr | done (Flight Keys on the Self and Camera pages) |
| Always Teleport to Waypoint | done |
| Gamepad Open Shortcut toggle | done (XInput) |
| Wider list of game controls disabled while the menu is open | done |
| Fixes: explosive and fire ammo cleared, chaos peds fight, paint catalogue, upper body animation flag, model change keeps control, personality and relationships | done |
| Remove All Clothes, Default to Modeled Base Parts | done; needs the helper |
| Core language and skipped-Luau-package events | done. The core's language is asked at load while the settings file names none |
| Catalogues, vehicle versions, locales de, es, fr, pt-BR, ru, tr, vi | converted by the committed scripts |
| zh-CN, zh-TW, Korean and Arabic locales, Arabic shaping | left out: the HUD font has no such glyphs |
| Own overlay, D3D11/D3D12, external HUD renderer, bundled Luau HUD | left out: the port has no overlay |
| PlayStation (Sony HID) pads | left out: XInput only |
| Training level memory access change | partial: records and heap pointers are read only from one committed readable region. Pages are never made writable |
| Manager, Studio, updater, antivirus and outfit content tag natives | not part of the menu |
| Upstream C++ tests | not ported |

The helper is now `VM_ABI_VERSION` 4; the menu refuses an older one.

## VISE 1.2.0

Changes between `2b9fe256` and `v1.2.0`, including the v1.1.0 ones. None has been tried in the game.

| Upstream change | Here |
|---|---|
| Emergency Siren uses `_SET_VEHICLE_SPECIAL_LIGHTS` | done |
| Player control locked while the menu is open | done: `SET_PLAYER_CONTROL` every tick while open, given back on close, disable, reload, unload and when Lock Game Input is turned off, and after a bridge hot reload by the next instance. The mod manager's input capture disables 55 individual controls and the menu the rest of upstream's list (80 in v1.2.0) |
| `Settings > Lock Game Input`, default on | done (T45): covers both the player lock and the manager disabling game controls. Off, the menu still captures the keyboard, so keyboard movement stays blocked |
| `lock_game_input` under `[vise]` in `vise.ini` | done (T45): wins over the saved setting at load; changing the setting updates the key. Looked for beside the game, then in the runner folder |
| D-pad navigation; the left stick no longer moves the menu | already so: the port never used the stick |
| Garage schema 2: factory preset, captured kit and preset, roof and tracker state; schema 1 read | done. Upstream's `model_hash` string is now written; numbers from VISE.NET 0.6 and older are still read, in files without schema 2. The first schema 2 save copies the old file to `vise-menu-garage.v1.json`. A newer or damaged file is refused as a whole and not overwritten, and edits are refused when the file changed on disk after the menu read it (reload the menu to pick it up). Names are limited to 64 bytes and written without `\u` escapes |
| Garage restore in passes, preset first, partial copies reported and not entered | done |
| A restored vehicle keeps its handling: the sliders switch to it on entry and back on exit | partial: grip, power, top speed and brakes follow upstream. The helper holds one stance at a time, so applying a stance to another vehicle puts a parked garage vehicle back to stock height until you re-enter it. The tuning is kept for the session, as upstream does |
| `Factory Preset` page of a saved vehicle | done |
| Clone Current Vehicle copies parts, paint, plate and lights | done; needs the helper |
| Devil's Rope Gauntlet factory version | done |
| Training records found in the young and old script heaps | done; the memory walk has only been compiled, as it needs Windows and the game |
| Vietnamese locale, updated Turkish | done. The `vi` letters are in the glyph ranges of the VISE 1.2.0 HUD font |
| Vietnamese and Korean phrase composition of catalogue help, Vietnamese save warnings | left out: the port translates whole strings and label prefixes only |
| Simplified Chinese (`zh-CN.json` and built-in table), Korean | left out: the HUD font has no CJK or Hangul glyphs |
| Glyph ranges, font density, accented upper case, external HUD renderer, D3D overlay changes | left out: they belong to upstream's own overlay, which the port does not have |
| Stricter story script launch checks | no change needed: the port never passes a launch descriptor or payload, so its decision is the same |
| `add_kit`, story script SDK header, `draw_game_backdrop` | not used by upstream's menu |
| Upstream C++ tests | not ported: they test the C++ overlay and stores |

The T41 helper (`VM_ABI_VERSION` 3) was built from the v1.2.0 runtime and accepts hosts from ABI 1.10.

## Shared helpers (T17)

See the [framework guide](README.md) for routes, favorites, storage, lifecycle, streaming, scans,
blips, teleport and canvas drawing. The managed spawn controller is ready for a guarded backend.
Game-function calls, live spawn submission, task pins and pool handle conversion come from the T24 helper.
Without it, the managed array and closest-object paths still supply nearby entities. X here is the keyboard key.

## Preview canvases at shutdown

VISE frees a canvas only through the draw table of a HUD callback, and there is none during shutdown or after
a quarantine. The manager keeps the ids of the canvases still on screen and destroys them on the first HUD
frame of the next session. If the plugin is unloaded and never initialised again, they stay allocated until the
game exits (VISE holds 16 at most).

## How to read the tables
- Page tables were extracted by script from the `MenuPage` builders dispatched by `Trainer::build_page`
  (`trainer.cpp:11809`). **Check each page against its builder when porting**: rows labelled
  *(dynamic)* come from data or string expressions, and row factories other than `make_*` are not expanded
  (`make_vehicle_spawn_row` :15042, `make_extension_row` :20043, `append_streamed_pack_controls` :27647).
- "Actions" are the `Trainer` methods the builder calls directly (first 10).
- "Non-native" lists `scarlett::` runtime functions (raw memory, patching or game-function calls) and other
  subsystems reachable within two calls. It over-reports for shared actions and can miss deeper calls.
  `-` means natives only as far as the scan sees.

## Non-native dependencies and what C# can do

This table is the analysis made before porting (T15). Its recommendations were since carried out by the
helper above; for what a row does now, read the status in the page tables.

| Dependency | Used by (upstream) | C# | How / what it needs |
|---|---|---|---|
| Game image base and version gate | `scarlett_runtime.cpp:1355` from `host->target_image` | Yes | `Context.GetTargetImage()` already exists. Keep every RVA gated on 1.0.2.1 plus the prologue byte checks. |
| Reading/writing game memory | `scarlett_runtime.cpp` (wardrobe, vehicle mods/pool/plate, ped pool, weather, cash, reset flags, pause, relationship lock), `training_levels.cpp:40-100`, `mission_replay.cpp` | Yes | `unsafe` code, but .NET has no `__try`: an access violation kills the game. Read through `ReadProcessMemory`, write through `WriteProcessMemory` or after `VirtualQuery`. One shared `Framework/Memory` helper. |
| Calling game functions by RVA (inventory, vehicle/ped create tasks, outfit build, weapon acquire, bank transaction, plate writer) | 26 `__try` blocks in `scarlett_runtime.cpp` | Partly | `delegate* unmanaged` calls work, but a fault inside is fatal where upstream survives it. Recommended: a small SEH-guarded invoke helper in `native/` exposed through `src/Vise`. Until then keep the same gates, or leave the feature out. Script thread only. |
| First-person camera patch (rewrite one call's rel32 to an allocated asm stub) | `first_person_controller.hpp`, `scarlett_runtime.cpp:6190-6470` | Yes | `VirtualAlloc` near the image, `VirtualProtect`, 4-byte atomic write. The stub is pure asm (stores a pointer), so no managed code runs in the hook. Must disarm on unload; never free the stub. |
| Fast Run physics hooks (5 patch sites, thread suspension, unwind tables, stub calls `fast_run_phys_hook`) | `fast_run_hooks.hpp` | Not safely | Suspending threads from managed code can deadlock the GC, and the callback runs on the physics thread (`UnmanagedCallersOnly` there breaks "no mod code off the tick thread"). Move the engine to a native helper with a shared settings block, or leave Fast Run's hook mode out. |
| Keyboard polling, focus | `input_nav.hpp`, `menu_overlay.cpp` (`GetAsyncKeyState`, `GetForegroundWindow`) | Yes | Public held-key API (contract) or P/Invoke. Upstream warns these user32 calls can stall; keep them off hot paths (`trainer.cpp:3544`). |
| Gamepads | `hid_gamepad.hpp` (hid.dll/SetupDi), `sdl3_gamepad.hpp`, XInput and `vise_xinput_*` exports | Yes | P/Invoke / `NativeLibrary`. SDL3.dll is optional and not shipped. Controller suppression needs the input-capture API. |
| D3D11/DX12 overlay, fonts, glyph atlas | `overlay_d3d11.cpp`, `overlay_dx12.cpp`, `menu_ui.cpp` | Not ported | Replaced by the public HUD API (tick thread submits a snapshot). CJK glyph coverage depends on the host overlay font: check before shipping zh/ko. |
| UI sounds | `PlaySoundW` (winmm) in the overlays | Yes | P/Invoke. |
| Picture previews (TTPF texture store, BCPack/BC7 decode) | `ttpf.cpp`, `preview*.cpp/hpp` | Yes | Pure computation and file reads; `ZLibStream` for zlib. Upload with the public `HudCanvas` and `HudFrame.Canvas` APIs. Decode on a worker; it must not touch mod callbacks. |
| Live hover previews (spawns a preview entity) | `hover_preview.cpp` | Yes | Natives plus the async spawn helpers. |
| Named-pipe control server | `menu_control_pipe.cpp/hpp` | Yes | `NamedPipeServerStream` with `PipeSecurity` (current user only); queue commands to the tick. Stop the thread on unload or the load context leaks. |
| Pause-menu entry | `trainer.cpp:26693-26780` `register_pause_entry` | Needs API | Host slot exists, not exposed to mods. |
| Core exports: plugin reload, `vise_core_set_menu_open`, `vise_core_get_status` | `trainer.cpp:20115`, `plugin_entry.cpp:31`, `overlay_boot_wait.hpp` | Yes | `NativeLibrary.TryGetExport` on `vise_core.dll`. Set-menu-open belongs with the shared capture API. |
| Events `vise.menu.open`, `vise.vfs.anim_*` | `plugin_entry.cpp:388`, `trainer.cpp:26831` | Yes | `Context.Subscribe`. |
| vise-vfs animation catalog | `custom_anim_catalog.hpp:785` (`vise_vfs_get_anim_catalog_v1`) | Yes | `NativeLibrary` export with a blittable struct. Hide the rows when absent. |
| vise-luau scripts | `luau_script_manager.hpp` | Yes | Plain file management with the same path/symlink checks. |
| Extension ABI for other plugins (exports `vise_menu_get_ext_v1`, `vise_menu_register_submenu`, ...) | `plugin_entry.cpp:501-609`, `plugin_menu_registry.hpp` | Not as exports | A collectible managed assembly cannot export symbols. `custom_menu.json` items are portable; C++ plugin submenus need a native forwarder or are left out. |
| Pinning its own module, dev-action export | `trainer.cpp:11400`, `:26660` | Not needed | The manager owns lifetime. |
| `VISE::_*` virtual natives (cash, create object, part params, handling) | `natives.hpp`, `vehicle_handling.*` | Yes | Ordinary `ResolveNativeName` + `InvokeNative`; they are provided by the core. |
| `vise_story.hpp`, `script_program_1021.hpp` | `mission_catalog.cpp`, `mission_replay.*`, `save_protection.cpp` | Yes | Story tables go to `Data/` by script; script-program inspection is memory reads. |
| Data headers | `extra_catalog_data`, `wardrobe_catalog_data`, `ped_catalog_data`, `world_poi_catalog`, `factory_versions`, `vehicle/weapon/scenario/explosion/object_ped/custom_anim` catalogs, `leonida_landmarks`, `preview_data` | Yes | Convert by committed script into `Data/`, never retype. |
| Translations | `menu_i18n.cpp`, `menu_zh_*.inl`, `locales/*.json` | Yes | Convert by script; same row ids regardless of language. |
| Saved files (`vise-menu-settings.json`, garage, propsets, `saved_locations.json`, `loadouts.json`, `favorites.json`, `custom_menu*.json`) | various stores | Yes | `dotnet/config/ViseMenu/`, atomic writes. Decide whether to import upstream files. |

## Framework features (not pages)

| Feature | Upstream | Status |
|---|---|---|
| Page stack, row kinds (Action, Submenu, Toggle, IntSlider, FloatSlider, Choice, SectionHeader, SearchTrigger, TextInput), stable row ids `<page>/<slug>` | `menu_ui.hpp:260`, `menu_ui.cpp`, `menu_rows.hpp` | done |
| Search (`/`) on searchable pages, favourites stars, secondary action (Right/F7/X) | `menu_ui.cpp` | done |
| Keyboard/numpad/gamepad navigation, key repeat, text input | `input_nav.hpp`, `menu_overlay.cpp` | partial: XInput pads only (no PlayStation pads) |
| Themes, UI scale, font size, opacity, width/position, toasts, banner, save-warning banner | `menu_chrome.hpp`, `menu_banner.hpp`, `menu_ui.cpp` | partial: no banner image or save-warning banner |
| Speedometer, compact perf HUD, status HUD | `update_hud_snapshot`, `menu_ui.cpp`, `perf_profiler.hpp` | partial: fixed position, ignores UI Scale and Opacity, script tick rate instead of game FPS |
| Settings persistence and `config.applying` 60 s crash guard | `menu_settings.hpp`, `crash_guard_path` | done |
| Row key bindings (Ctrl+K, contexts, 64 max) | `row_key_bindings.hpp` | done |
| Quick hotkeys (noclip, freecam, first person, F6 teleport) | `poll_quick_hotkeys` | done |
| Control pipe | `menu_control_pipe.*` | partial: `list_rows` has no numeric min/max |
| Extensions and `custom_menu.json` | `plugin_menu_registry.hpp` | partial: `custom_menu.json` only |
| Pause/quit entry | `pause_quit_logic.hpp`, `sync_pause_quit_entry` | left out: no pause-menu API (Pause Game on the misc page is ported) |
| Game-control suppression while open | `trainer.cpp` input handling | done |
| Version gating, clamps, confirm-twice, restore on disable/unload | throughout | done |

## Needed from the public API (`src/Vise`, managed lane)
Tick HUD drawing with canvases, shared input capture and control suppression, held keys, typed native calls and joaat
are available. Guarded game-function calls and Fast Run come from the T24 helper (`native/menu_helper`).
Remaining needs: pause-menu entry and a forwarder for the extension ABI.

## Pages

### Shell (main, settings, misc, extensions, Luau)

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `settings_key_bindings` | Enable Key Bindings, How to Bind a Row<br>**BOUND ROWS**: No Key Bindings Yet, *(dynamic)*<br>**MANAGE**: Remove All Key Bindings<br>**LOCAL CONTROL PIPE**: Local Control Pipe (Stream Deck), Control Pipe Status | `build_settings_key_bindings_page` trainer.cpp:9752<br>`row_key_bindings`, `quick_hotkeys`, `menu_settings`, `set_row_key_bindings_enabled`, `row_bindings_availability`, `cycle_row_key_binding_condition`, `clear_row_key_binding`, `clear_all_row_key_bindings`, `control_pipe_active`, `control_pipe_error` +2 | - | done |
| `main` | Self Menu, NPC Spawner, Wardrobe & Model Changer, Wanted Level, Vehicle Menu, Object Spawner, Weapon Menu, Teleport Menu, Camera & Freecam, World & Time, Luau Scripts, Extensions & Custom Menus, Misc & Radio, Loadout Presets, Settings | `build_main_page` trainer.cpp:11996<br>`luau_snapshot`, `extension_registry` | - | done |
| `luau_scripts` | Refresh List, Reload All Active Scripts, Create Starter Script, Import / Install Example Mod<br>**SCRIPTS FOLDER ERROR**: Scripts Folder Rejected<br>**SCRIPTS FOLDER**: Scripts Folder Missing<br>**SCRIPTS (**: No .luau Scripts Found, *(dynamic)*<br>**HOT-RELOAD ACTIVE**: Reload | `build_luau_scripts_page` trainer.cpp:19270<br>`luau_snapshot` | - | done |
| `luau_examples` | Refresh Examples<br>**SCRIPTS/EXAMPLES**: No Example Scripts Found, *(dynamic)* | `build_luau_examples_page` trainer.cpp:19457<br>`luau_snapshot` | - | done |
| `misc` | Live Diagnostics, Next Radio Track, Hide HUD, Hide Minimap, Reveal Full Map (Hide Fog of War), Clear Timecycle Modifier, Pause Game | `build_misc_page` trainer.cpp:19523<br>`game_paused` | - | done |
| `misc_diagnostics` | **PLAYER & REGION**: Protagonist, Player XYZ, Heading, Leonida Region, Street Hash, Road / Speed Limit<br>**CURRENT VEHICLE**: Vehicle Model Hash, Vehicle Speed, Engine RPM, Engine Health, Fuel Level, License Plate<br>**WORLD & RUNTIME**: Wanted Level, Cash (Wallet / Bank / Stash), Active Radio Station, Active Luau Scripts, Active Controller, VISE Menu Build<br>**QUICK ACTIONS**: Log Full Telemetry Snapshot, Save Current Spot to Bookmarks | `build_live_diagnostics_page` trainer.cpp:19595<br>`diagnostics_snapshot`, `luau_snapshot`, `format_telemetry_snapshot_line`, `save_current_position_bookmark` | - | partial: License Plate row not ported |
| `extensions` | Reload Eligible Plugins<br>**QUICK ITEMS**: *(header only)*<br>**REGISTERED SUBMENUS**: *(dynamic)*<br>**NO EXTENSIONS REGISTERED**: No custom plugin or script menus yet<br>**SCRIPT BRIDGE**: Refresh Script Menus (custom_menu.json) | `build_extensions_page` trainer.cpp:20105<br>`extension_registry`, `make_extension_row` | - | partial: `custom_menu.json` bridge only; no C++ plugin submenus (a managed mod cannot export the extension ABI) |
| `ext_*` | Submenu no longer registered, No items in this submenu | `build_extension_submenu_page` trainer.cpp:20184<br>`extension_registry`, `make_extension_row` | - | partial: `custom_menu.json` menus only |
| `settings` | **APPEARANCE**: Live Hover Previews, Language, Reload Locale Files, Theme, UI Scale, Font Size, Menu Opacity, Picture Previews, Menu Width, Position X, Position Y, Toggle Key<br>**CONTROLS & QUICK HOTKEYS (OPT-IN)**: Noclip Quick Hotkey, Freecam Quick Hotkey, Waypoint TP Quick Hotkey, Heal & Repair Quick Hotkey, First-Person Quick Hotkey, Key Bindings<br>**HUD, GAMEPAD & FEEDBACK**: Save Warning, Live Telemetry HUD, Speedometer HUD, Xbox Gamepad Navigation, Gamepad Open Combo, Menu Sound & Haptics<br>**PAUSE MENU**: Pause Menu: Quit Game<br>**DIAGNOSTICS**: Diagnostics<br>**UPDATES**: Outdated VISE Watermark<br>**PERSISTENCE**: Persist Core Gameplay Toggles, Save Settings Now, Load Saved Settings, Reset Settings to Defaults | `build_settings_page` trainer.cpp:20220<br>`menu_settings`, `set_menu_settings`, `maybe_auto_save_profile`, `quick_hotkeys`, `set_quick_hotkeys`, `active_gamepad_kind`, `update_reminder_enabled`, `set_update_reminder_enabled`, `save_toggles_enabled`, `set_save_toggles_enabled` +2 | - | partial: left out: Live Hover Previews (spawns a preview entity, needs game-call rows), Save Warning (needs save protection), Menu Sound & Haptics (no action hook), Pause Menu: Quit Game (no pause-menu API), Outdated VISE Watermark (needs the update checker), Save/Load Settings Now (the manager saves automatically). Languages are de, es, fr, pt-BR, ru, tr: the HUD font has no CJK glyphs, so zh-CN, zh-TW and ko-KR are left out |
| `settings_diagnostics` | Plugin Performance, Live Diagnostics, Active Controller | `build_settings_diagnostics_page` trainer.cpp:20585<br>`diagnostics_snapshot` | - | partial: shell timings only |
| `settings_perf` | **RUNTIME SUMMARY**: Script Tick Rate, Frame Budget (16.67ms), Trainer Tick (Last/Avg/Max), Total Script Ticks<br>**PER-SUBSYSTEM TIMING**: *(dynamic)*<br>**LUAU & EXTENSIONS BRIDGE**: Active Luau Scripts, Extension Bridge Registry<br>**HUD & ACTIONS**: Compact Perf HUD (FPS + Tick ms), Reset Peak Stats | `build_settings_perf_page` trainer.cpp:20624<br>`menu_settings`, `luau_snapshot`, `extension_registry`, `set_menu_settings`, `maybe_auto_save_profile` | - | partial: shell timings only; a managed mod cannot see per-subsystem or Luau bridge timings |

### Teleport

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `teleport` | Saved Locations, Teleport to Waypoint, Teleport to Nearest Road, Quick Teleport Presets, World POIs & Shops, Undo Last Teleport, Teleport Forward (m), Go Forward Now, Teleport Up (m), Go Up Now, Teleport to Space (4000m), Saved Bookmarks | `build_teleport_page` trainer.cpp:16465<br>`quick_hotkeys`, `trigger_quick_waypoint`, `teleport_to_nearest_road`, `teleport_entity_safe`, `get_move_target` | clear_ped_script_lock, read_player_switch_in_progress | done |
| `tp_presets` | ***(dynamic)***: *(dynamic)*<br>**LOCAL SKY & CARDINAL EXPLORE**: Snap Current X/Y to Solid Ground, *(dynamic)* | `build_teleport_presets_page` trainer.cpp:16620<br>`begin_ground_sweep_teleport`, `get_move_target` | clear_ped_script_lock, read_player_switch_in_progress | done |
| `tp_pois` | **SEARCH ALL LOCATIONS**: Search All World POIs (Press /)<br>**CATEGORIES**: *(dynamic)* | `build_teleport_pois_page` trainer.cpp:16695 | - | done |
| `tp_poi_all` | *(dynamic)* | `build_teleport_pois_all_page` trainer.cpp:16720<br>`begin_ground_sweep_teleport` | clear_ped_script_lock, read_player_switch_in_progress | done |
| `poi_cat_*` | *(dynamic)* | `build_teleport_poi_category_page` trainer.cpp:16751<br>`begin_ground_sweep_teleport` | clear_ped_script_lock, read_player_switch_in_progress | done |
| `tp_saved_locations` | Save Current Spot, Show Bookmark Blips on Minimap<br>**SAVED SPOTS (**: *(dynamic)*<br>**MANAGE SAVED SPOTS**: Delete Last Saved Spot, Clear All Saved Spots | `build_saved_locations_page` trainer.cpp:16945<br>`save_current_spot_location`, `set_show_bookmark_blips`, `begin_ground_sweep_teleport`, `save_saved_locations` | clear_ped_script_lock, read_player_switch_in_progress | done |
| `tp_saved, tp_bookmarks` | Save Current Position, Show Bookmark Blips on Minimap<br>**BOOKMARKS (**: *(dynamic)*<br>**MANAGE BOOKMARKS**: Delete Last Bookmark, Delete Individual Bookmark | `build_saved_positions_page` trainer.cpp:17067<br>`save_current_position_bookmark`, `set_show_bookmark_blips`, `begin_ground_sweep_teleport` | clear_ped_script_lock, read_player_switch_in_progress | done |
| `tp_saved_delete` | No Saved Bookmarks<br>**SELECT BOOKMARK TO DELETE**: Delete | `build_saved_bookmarks_delete_page` trainer.cpp:17175 | - | done |

### Self

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `self` | Full Player Reset (Heal + Armor + Clear Wanted + Clean), Protagonist (Jason <-> Lucia), Criminal Profile, Jason & Lucia Relationship, Bodyguards & Companions, Scenarios & Emotes, Animation Player, Protagonist Core Stats, Training & Fitness, God Mode, Infinite Health, Bulletproof, Fireproof, Explosionproof, Meleeproof, No Critical Hits, No Ragdoll, Invisible, No Gravity, Super Jump, Fast Run Speed, Infinite Stamina, Sprint Indoors, No Restricted Areas, Infinite Focus, Never Drown, Infinite Breath, Noclip<br>**ANIMAL CONTROLS**: Animal Controls, Trigger Animal Attack, Noclip Speed<br>**RECOVERY & CURRENCY (WALLET / BANK / STASH)**: Heal & Full Armor, Refill Armor (6-Zone), Clean Ped / Clear Blood & Wetness, Cash Bucket, Check All Cash Balances, Check Cash Balance, *(dynamic)*<br>**TRANSFER MONEY**: From, To, Amount, Transfer, Unstick / Rescue Self | `build_self_page` trainer.cpp:12049<br>`maybe_auto_save_toggles`, `maybe_auto_save_profile`, `set_noclip_enabled`, `add_animal_control_rows`, `get_player_vehicle`, `stop_noclip_unconditionally` | bank_credit_status_text, cash_bucket_name, cash_bucket_pathset_hash, clear_ped_script_lock, credit_bank_transaction, plan_cash_adjustment, protagonist_name_from_hash, read_cash_bucket, read_cash_bucket_native, set_cash_bucket, set_clock_paused_safe | done |
| `self_relationship` | Warning: Apply and Lock change your story save<br>**CURRENT**: Read Relationship<br>**SET VALUE**: Target Value, Apply Target Value<br>**LOCK**: Lock Relationship Level, Unlock Relationship Level | `build_self_relationship_page` trainer.cpp:12697<br>`refresh_relationship_snapshot` | unlock_protagonist_relationship_level | done |
| `self_protagonist` | **SAFE PATH A SWITCH (_CHANGE_PLAYER_TO_PED)**: Swap to Partner, Switch to Jason, Switch to Lucia<br>**POST-SWAP RECOVERY**: Teleport to Pre-Swap Spot<br>**LIVE STATUS**: Check Protagonist & Partner Status | `build_protagonist_page` trainer.cpp:12879<br>`try_swap_protagonist_path_a`, `begin_ground_sweep_teleport` | clear_ped_script_lock, protagonist_name_from_hash, read_player_switch_in_progress | done |
| `self_criminal_profile` | **CHARACTER**: Character, *(dynamic)*<br>**CHANGE PROFILE**: Target Profile, Apply Target Profile, Warning: Changes Your Story Save, Lock Profile | `build_criminal_profile_page` trainer.cpp:13135<br>`resolve_criminal_profile_key`, `read_criminal_profile`, `run_criminal_profile_plan`, `maybe_auto_save_profile` | resolve_ped_perschar_hash | done |
| `self_scenarios` | Stop Current Scenario / Clear Tasks, Search All Scenarios (Press /)<br>**CATEGORIES**: *(dynamic)* | `build_self_scenarios_page` trainer.cpp:16794 | - | done |
| `self_scen_all` | Stop Current Scenario / Clear Tasks, *(dynamic)* | `build_self_scenarios_all_page` trainer.cpp:16831 | - | done |
| `scen_cat_*` | Stop Current Scenario / Clear Tasks, *(dynamic)* | `build_self_scenario_category_page` trainer.cpp:16882 | - | done |
| `self_core_stats` | **ONE-CLICK CORE PRESETS**: Refill All Cores (Health + Stamina + Focus + Armor + Breath), Max Out Protagonist Cores (HP 500 + Boosts), Restore Default Core Stats<br>**HEALTH & ARMOR CORES**: Max Health, Health Recharge Multiplier, Max Health Recharge Cap, Refill 6-Zone Body Armor<br>**STAMINA, FOCUS & BREATH CORES**: Refill Stamina Now, Stamina Depletion Multiplier, Stamina Recharge Multiplier, Refill Focus / Special Ability, Health Core Boost, Stamina Core Boost, Focus Core Boost, Infinite Underwater Breath (Engine Flag)<br>**LIVE PROTAGONIST ATTRIBUTE RANKS**: *(dynamic)* | `build_self_core_stats_page` trainer.cpp:28082 | - | done |
| `self_training[_jason|_lucia]` | *(dynamic)*<br>**NOTES**: Story VM Sync (1.0.2.1)<br>**TRAINING SKILLS (FITNESS APP)**: Max Out Training, *(dynamic)*, Story VM Training Record<br>**HEALTH & FITNESS ATTRIBUTES**: Max Health Rank (Attr 30), Max Stamina Rank (Attr 31), Muscle Rank (Attr 29), Weight Rank (Attr 14), *(dynamic)*, Refresh Body Appearance Tip | `build_training_page` training_levels.cpp:386 | - | done |

### Animations

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `self_animations` | Stop Animation / Clear Tasks, Custom Streamed Packs, Favorite Animations, Search All Curated Presets (Press /)<br>**CATEGORIES**: *(dynamic)*<br>**PLAYBACK FLAGS & OPTIONS**: Loop Animation, Hold Last Frame, Upper Body Only, Movable / Secondary Slot, Playback Speed, Curated Play Mode: At Position, Play Enter Transition<br>**CUSTOM ANIM DICT & CLIP (1.0.2.1 JOAAT32)**: Set Anim Dict (Name or 0xHEX), Set Anim Clip (Name or 0xHEX), Play Custom Dict + Clip | `build_self_animations_page` trainer.cpp:26915<br>`request_custom_anim_playback` | - | done |
| `npc_spawned_anim_*` | NPC no longer tracked, Stop Animation / Clear Tasks, Custom Streamed Packs, Favorite Animations, Search All Curated Presets (Press /)<br>**CATEGORIES**: *(dynamic)*<br>**PLAYBACK FLAGS & OPTIONS**: Loop Animation, Hold Last Frame, Upper Body Only, Movable / Secondary Slot, Playback Speed, Curated Play Mode: At Position, Play Enter Transition<br>**CUSTOM ANIM DICT & CLIP**: Set Anim Dict (Name or 0xHEX), Set Anim Clip (Name or 0xHEX), Play Custom Dict + Clip | `build_spawned_npc_anim_page` trainer.cpp:27096<br>`spawned_npcs_snapshot`, `stop_spawned_npc_animation`, `request_spawned_npc_anim_playback` | - | done (hidden without game calls) |
| `npc_spawned_anim_favorites_*` | NPC no longer tracked, Stop Animation / Clear Tasks, *(dynamic)*, No favorites yet | `build_spawned_npc_anim_favorites_page` trainer.cpp:27268<br>`spawned_npcs_snapshot`, `stop_spawned_npc_animation`, `play_curated_anim_on_spawned_npc` | - | done (hidden without game calls) |
| `npc_spawned_anim_all_*` | NPC no longer tracked, Stop Animation / Clear Tasks, *(dynamic)* | `build_spawned_npc_anim_all_page` trainer.cpp:27335<br>`spawned_npcs_snapshot`, `stop_spawned_npc_animation`, `play_curated_anim_on_spawned_npc` | - | done (hidden without game calls) |
| `npc_spawned_anim_cat_*` | NPC no longer tracked, Stop Animation / Clear Tasks, *(dynamic)* | `build_spawned_npc_anim_category_page` trainer.cpp:27389<br>`spawned_npcs_snapshot`, `stop_spawned_npc_animation`, `play_curated_anim_on_spawned_npc` | - | done (hidden without game calls) |
| `npc_spawned_anim_custom_*` | NPC no longer tracked, Stop Animation / Clear Tasks, Drop .zcd / .mrf files into mods/stream/addon/<br>**CLIP DICTIONARIES (.zcd)**: *(dynamic)*<br>**MOVE ANIMGRAPHS (.mrf)**: *(header only)*<br>**FRAME FILTERS (.zfd)**: *(header only)* | `build_spawned_npc_anim_custom_page` trainer.cpp:27455<br>`spawned_npcs_snapshot`, `stop_spawned_npc_animation`, `append_streamed_pack_controls` | - | done (hidden without game calls) |
| `npc_spawned_anim_zcd_*` | NPC no longer tracked, Stop Animation / Clear Tasks, Clip dictionary is no longer registered, *(dynamic)* | `build_spawned_npc_anim_zcd_page` trainer.cpp:27562<br>`spawned_npcs_snapshot`, `stop_spawned_npc_animation`, `append_streamed_pack_controls`, `request_spawned_npc_anim_playback` | - | done (hidden without game calls) |
| `self_anim_custom` | Stop Animation / Clear Tasks, Drop .zcd / .mrf files into mods/stream/addon/<br>**CLIP DICTIONARIES (.zcd)**: *(dynamic)*<br>**MOVE ANIMGRAPHS (.mrf)**: *(header only)*<br>**FRAME FILTERS (.zfd)**: *(header only)* | `build_self_anim_custom_page` trainer.cpp:27691<br>`append_streamed_pack_controls` | - | done |
| `self_anim_zcd_*` | Stop Animation / Clear Tasks, Clip dictionary is no longer registered, *(dynamic)* | `build_self_anim_zcd_page` trainer.cpp:27790<br>`append_streamed_pack_controls`, `request_custom_anim_playback` | - | done |
| `self_anim_favorites` | Stop Animation / Clear Tasks, No favorites yet (Browse presets & press Right/F7/X), *(dynamic)* | `build_self_anim_favorites_page` trainer.cpp:27862 | - | done |
| `self_anim_all` | Stop Animation / Clear Tasks, *(dynamic)* | `build_self_anim_all_page` trainer.cpp:27933 | - | done |
| `anim_cat_*` | Stop Animation / Clear Tasks, *(dynamic)* | `build_self_anim_category_page` trainer.cpp:27991 | - | done |

### Wanted

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `wanted` | Never Wanted, Police Ignore Player, Everyone Ignore Player, Crimes Add No Stars, Set Wanted Level, Max Wanted Level, Clear Wanted Level Now, Criminal Record & Heat | `build_wanted_page` trainer.cpp:13489<br>`maybe_auto_save_toggles` | - | done |
| `wanted_record` | **STATUS**: *(dynamic)*<br>**RECORD & IDENTITY**: Clear Crime Record, Absolve Crimes, Absolve Witnesses, Absolve Recognition, Wipe All Heat & ID<br>**LAW EXEMPTION & WITNESSES**: Exemption Duration, Timed Law Exemption, Revoke Law Exemption, Auto-suppress Witness Reports | `build_wanted_record_page` trainer.cpp:13596<br>`run_heat_wipe_step` | - | done |

### Camera

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `camera` | **FIRST-PERSON VIEW**: First-Person View, First-Person Mode, First-Person in Vehicles, First-Person FOV, Head Forward Offset, Head Height Offset<br>**FREECAM & PHOTO MODE**: Freecam / Photo Mode, Freecam, Freecam Speed Scale, Freecam Speed, Freecam FOV, Look Sensitivity, Freecam Motion Blur, Freeze Player in Freecam, Freeze World Time, Hide Game HUD<br>**CAMERA ACTIONS**: Teleport Player to Freecam, Gameplay Shake Amplitude, Reset Gameplay Camera | `build_camera_page` trainer.cpp:17219<br>`quick_hotkeys`, `set_first_person_enabled`, `set_freecam_enabled`, `maybe_auto_save_profile`, `begin_ground_sweep_teleport`, `stop_freecam_unconditionally`, `stop_first_person_unconditionally` | clear_ped_script_lock, firstperson_native_shutdown, firstperson_native_tick, read_player_switch_in_progress, set_clock_paused_safe | done (native mode needs game calls; the scripted eye camera works without) |
| `camera_freecam` | Free-Cam / Photo Mode, Speed Preset, Freecam Speed, Freecam FOV, Camera Roll, Reset Roll<br>**PHOTO MODE ENVIRONMENT**: Freeze World / Pause Clock, Hide HUD, Freeze Player in Freecam, Motion Blur<br>**ACTIONS**: Teleport Player to Camera, Reset Gameplay Camera | `build_camera_freecam_page` trainer.cpp:17475<br>`set_freecam_enabled`, `begin_ground_sweep_teleport`, `stop_freecam_unconditionally` | clear_ped_script_lock, firstperson_native_shutdown, firstperson_native_tick, read_player_switch_in_progress, set_clock_paused_safe | partial: no right-mouse-drag or gamepad look (no API) |

### Vehicle

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `vehicle` | **QUICK ACTIONS**: Full Pit Stop (Repair + Wash + Refuel + Fix Wheels), Flip Vehicle Upright, Clone Current Vehicle, Super Boost (Launch), Seat Swap (Driver / Passenger)<br>**SPAWNER & GARAGE**: Quick-Spawn Top Favorite, Pin / Unpin Current Vehicle to Favorites, My Garage, Vehicle Spawner, Recently Spawned Vehicles (, Spawn Options, Mod Parts (1.0.2.1), Sirens, Lights & Appearance, Handling & Stance, Warp Into Nearest Vehicle, Unlock & Clear Hotwire<br>**PROTECTION & HANDLING**: Vehicle God Mode, Auto-Repair Vehicle, Bulletproof Tyres, Seatbelt (No Fly Thru Windscreen), Prevent Auto-Shuffle to Driver, Auto-Clean, Auto-Flip Upright, Vehicle No Gravity<br>**BOOST & NITROUS**: Repair & Wash Now, Speed Boost Now, Instant Stop Vehicle, Boost Speed Cap, Horn Boost (Hold E), Auto Drive to Waypoint, Rainbow Paint Cycle, Vehicle Invisibility, Refill Nitrous & Fuel, Infinite Nitrous, Infinite Fuel, Top Speed Multiplier<br>**DOORS, LIGHTS & CONTROLS**: Flip Upright Now, Engine On / Off, Lock Doors, Open All Doors, Close All Doors, Headlights, Hazard Lights, Interior Light, Handbrake, Burnout Mode, Speedometer HUD, Tag Spawned Vehicles on Minimap, Delete Current Vehicle | `build_vehicle_page` trainer.cpp:13735<br>`get_player_vehicle`, `begin_vehicle_spawn_by_hash`, `begin_vehicle_spawn`, `save_favorites`, `maybe_auto_save_toggles`, `maybe_auto_save_profile`, `set_hazard_lights`, `set_tag_spawned_vehicles_blip`, `remove_spawned_vehicle_blip` | async_task_spawner_ready, find_nearest_empty_vehicle, hover_preview, unlock_and_clear_hotwire | partial: the Speedometer HUD choice is only on the Settings page |
| `veh_mods` | **PAINT PRESETS (g_PaintCatalog + _ADD_MOD_ITEM)**: Paint:<br>**WINDOW TINT, ROOF, WHEELS & MUD**: Apply Dark Window Tint, Clear Window Tint, Inspect Window Tint & Plate Type, Mud Level, Unbreakable Lights, Wheels Can Break Off, Reset Wheel Physics, Lower Convertible Roof, Raise Convertible Roof, Loadout Presets...<br>**INSTALL VERIFIED MOD PARTS**: Install<br>**REMOVE VERIFIED MOD PARTS**: Remove<br>**SLOT INSPECTION**: Remove Active Tracker (Any Tier), Inspect Boost & Tracker Slots | `build_vehicle_mods_page` trainer.cpp:14319<br>`get_player_vehicle`, `apply_paint_preset` | clear_vehicle_theft_and_alarm_state, enumerate_paint_mod_items, enumerate_trait_mod_items, enumerate_vehicle_paint_items, find_closest_paint_mod_item, mod_part_name_from_hash, remove_vehicle_trackers | done |
| `veh_extras` | **EMERGENCY SIRENS**: Emergency Siren, Mute Siren Audio (Lights Only), Inspect Siren Status<br>**LIGHTING CONTROLS**: Headlights Mode, High Beams / Fullbeam, Hazard Lights, Left Turn Signal, Right Turn Signal, Interior Dome Light, Interior Light Intensity<br>**VERIFIED LIGHT-GROUP OVERRIDES**: *(dynamic)*, Release All Light Overrides<br>**LICENSE PLATE (8-CHAR MAX)**: Set Plate:, Reset License Plate<br>**DIRT, ENGINE, NITROUS & DOORS**: Exterior Dirt Level, Interior Dirt Level, Deep Wash (Exterior + Interior), Max Dirt (Exterior + Interior), Engine Health, Enable Nitrous Capacity (Any Vehicle), Inspect Fuel & Nitrous, Inspect Vehicle Doors (0..5) | `build_vehicle_extras_page` trainer.cpp:14627<br>`get_player_vehicle`, `set_hazard_lights` | read_vehicle_plate_text, set_vehicle_plate_text | done |
| `veh_versions[_*]` | *(dynamic)* | `build_vehicle_versions_page` trainer.cpp:15072<br>`make_vehicle_spawn_row` | - | done |
| `veh_standout_variants` | *(rows built from data or shared helpers)* | `build_vehicle_standout_variants_page` trainer.cpp:15112<br>`make_vehicle_spawn_row` | - | done |
| `veh_live_presets` | Apply Preset by 0xHash (Current Vehicle), Scan Current Vehicle Presets, Scan Live Vehicle Preset Catalog, Unlisted / Standout Presets Only<br>**NOT SCANNED YET**: Press a Scan action above to inspect runtime presets<br>***(dynamic)***: No matching presets, *(dynamic)* | `build_vehicle_live_presets_page` trainer.cpp:15136<br>`apply_vehicle_preset_to_current`, `get_player_vehicle` | enumerate_live_vehicle_presets, enumerate_vehicle_presets | done |
| `veh_spawner` | **INSTALLED ADD-ONS (**: Test airfield, *(dynamic)*, Check registration /, Inspect seating, Delete last add-on, Refresh Installed Add-ons<br>**FAVORITES (**: Manage Favorites (, Favorite Vehicles (0), Recently Spawned Vehicles (, Quick Search & Filter, Factory Versions (, Standout & Named Variants (, Live Preset Catalog (Runtime), Spawn by Name / 0xHash, Custom Vehicle Presets (<br>**VEHICLE CLASSES (**: *(dynamic)* | `build_vehicle_spawner_page` trainer.cpp:15364<br>`ensure_installed_addons_loaded`, `begin_ground_sweep_teleport`, `begin_vehicle_spawn_by_hash`, `get_player_vehicle`, `reload_installed_addons`, `make_vehicle_spawn_row` | async_task_spawner_ready, clear_ped_script_lock, hover_preview, read_player_switch_in_progress | partial: the INSTALLED ADD-ONS section (add-on index rows) is not ported |
| `veh_favorites` | Star / Unstar Current Vehicle<br>**STARRED VEHICLES (**: *(header only)*<br>**MANAGE**: Clear All Favorites | `build_vehicle_favorites_page` trainer.cpp:15578<br>`get_player_vehicle`, `save_favorites`, `make_vehicle_spawn_row` | - | done |
| `veh_recent` | **NO RECENT SPAWNS YET**: Open Vehicle Spawner<br>**LAST**: *(header only)*<br>**MANAGE**: Clear Recent Spawn History | `build_vehicle_recent_page` trainer.cpp:15649<br>`make_vehicle_spawn_row`, `save_favorites` | - | done |
| `veh_search` | Letter Filter, Brand / Make, Vehicle Type, Reset All Filters<br>**MATCHES**: *(dynamic)* | `build_vehicle_search_page` trainer.cpp:15714<br>`make_vehicle_spawn_row`, `ensure_installed_addons_loaded` | - | done |
| `veh_presets` | Save Current Vehicle as Preset<br>**CUSTOM PRESETS (**: *(dynamic)*, Delete Last Custom Preset<br>**FEATURED PRESETS**: *(dynamic)* | `build_vehicle_presets_page` trainer.cpp:15824<br>`get_player_vehicle`, `save_favorites`, `begin_vehicle_spawn` | async_task_spawner_ready, hover_preview | done |
| `veh_cat_*` | *(rows built from data or shared helpers)* | `build_vehicle_category_page` trainer.cpp:15928<br>`make_vehicle_spawn_row` | - | done |
| `veh_spawn_opts` | Auto-Warp Into Spawned Vehicle, Spawn Upgraded / Pit-Stopped, Delete Previous Spawned Vehicle, Unlock & Clear Hotwire, Remove Trackers on Spawn, Spawn Godmode, Tag Spawned Vehicles on Minimap | `build_vehicle_spawn_opts_page` trainer.cpp:15957<br>`set_tag_spawned_vehicles_blip` | - | done |
| `veh_handling` | **RESET & DIAGNOSTICS**: Reset Handling & Stance to Stock, Stance Backend Status, Estimated Top Speed<br>**HANDLING & DRIFT**: Drift Mode (Low Grip), Power / Torque Multiplier, Top Speed Boost (%), Brake Strength, Brake Bias (Rear <-> Front)<br>**STANCE & WHEELS (1.0.2.1)**: Suspension Height (All Wheels), Front Suspension Height, Rear Suspension Height, Front Wheel Camber, Rear Wheel Camber, Front Track Width, Rear Track Width<br>**HANDLING PRESETS**: Preset: | `build_vehicle_handling_page` trainer.cpp:29009<br>`get_player_vehicle`, `stance_controller_for`, `reset_vehicle_handling_to_stock` | vehicle_stance_backend_ops, vehicle_stance_supported | partial: one stance at a time, see VISE 1.2.0 above |
| `veh_garage[/...]` | Spawn, Overwrite With Current Vehicle, Rename, Delete, Save Current Vehicle, *(dynamic)* | `build_garage_page` garage_menu.cpp:295<br>`start_garage_spawn`, `save_current_garage_vehicle` | async_task_spawner_ready, hover_preview, is_tracker_mod_hash, read_vehicle_light_groups, read_vehicle_mods, read_vehicle_plate_text | partial: one stance at a time, see VISE 1.2.0 above |

### Weapon

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `weapon` | **WEAPONS & INVENTORY**: Acquire / Equip Weapon, Weapon Loadout Presets<br>**WEAPON KITS**: *(dynamic)*, Refill All Ammo<br>**INVENTORY SLOTS**: Longarm Carry Limit<br>**COMBAT CHEATS & DAMAGE**: Infinite Ammo, No Reload / Infinite Clip, Explosive Ammo, Fire Ammo, One-Hit Kill, Damage Multiplier<br>**FUN GUNS & SPECIAL AMMO**: Teleport Gun, Delete Gun, Vehicle Cannon, Vehicle Cannon Ammo, Vehicle Cannon Speed, Vehicle Cannon Pitch Lift, Launch / Gravity Gun, Carry / Gravity Hold, Sandbox Toys, Explosion Gun, Airstrike Gun, Explosion Type, Detonate Explosion Ahead, Refill Current Ammo, Remove All Weapons | `build_weapon_page` trainer.cpp:15997<br>`begin_weapon_kit`, `refill_all_weapon_ammo`, `maybe_auto_save_profile`, `maybe_auto_save_toggles`, `set_vehicle_cannon_model_index`, `set_vehicle_cannon_launch_speed`, `set_vehicle_cannon_pitch_lift` | is_transient_task_token_reason, submit_give_item_task_ex, submit_weapon_acquire, weapon_acquire_ready | done |
| `weap_loadouts` | **1-CLICK WEAPON LOADOUTS**: *(dynamic)*<br>**CUSTOM WEAPON LOADOUT**: Save Current Loadout, Apply Saved Loadout, Clear Saved Loadout<br>**OPTIONS**: Clear Existing Slots Before Loadout | `build_weapon_loadouts_page` trainer.cpp:16309<br>`begin_weapon_loadout_preset`, `save_current_weapon_loadout`, `apply_saved_weapon_loadout` | is_transient_task_token_reason, retire_async_entity_task, submit_give_item_task_ex, submit_weapon_acquire, weapon_acquire_ready | done |
| `weap_give` | **SELECT ONE WEAPON AT A TIME**: *(dynamic)*<br>**CATALOG ONLY**: Unique Variants (, Hidden & Unused ( | `build_weapon_give_page` trainer.cpp:16389 | - | done |
| `weap_cat_*` | *(dynamic)* | `build_weapon_category_page` trainer.cpp:16409<br>`begin_weapon_acquire` | hover_preview, is_transient_task_token_reason, retire_async_entity_task, submit_give_item_task_ex, submit_weapon_acquire, weapon_acquire_ready | done |

### Loadouts

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `loadouts` | **CAPTURE & MANAGE**: Save Current Loadout, Delete Loadout...<br>**SAVED LOADOUTS**: No Saved Loadouts Yet, *(dynamic)* | `build_loadouts_page` trainer.cpp:19825<br>`get_player_vehicle`, `save_loadouts`, `apply_loadout_preset` | clear_ped_script_lock, hover_preview, is_transient_task_token_reason, read_player_switch_in_progress, read_vehicle_plate_text, set_vehicle_plate_text, submit_give_item_task_ex, submit_weapon_acquire, weapon_acquire_ready | done |
| `loadouts_delete` | No Saved Loadouts, Delete:<br>**DANGER ZONE**: Clear All Loadouts | `build_loadouts_delete_page` trainer.cpp:19978<br>`save_loadouts` | - | done |

### NPCs and bodyguards

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `self_bodyguards` | **RECRUIT & SPAWN (1.0.2.1 VERIFIED)**: Recruit Partner as Bodyguard, Spawn Random Bodyguard, Spawn Any NPC as Bodyguard<br>**SQUAD MANAGEMENT**: Teleport All Bodyguards to Me, Heal All Bodyguards, Bodyguard God Mode, Group Formation, Dismiss All Bodyguards | `build_bodyguards_page` trainer.cpp:13293<br>`prune_invalid_bodyguards`, `configure_bodyguard`, `begin_bodyguard_spawn_on_tick` | pick_loaded_ped_model_hash64 | done (spawn rows hidden without game calls) |
| `bg_spawn_hub` | **PICK ANY NPC**: Quick Picks (SWAT, Police & Animals), Search All 2,500+ NPCs (Press /)<br>**NPC CATEGORIES**: *(dynamic)*<br>**CUSTOM**: Custom Name / 0xHash, Show Unshipped / Unavailable Models | `build_bodyguard_spawn_hub_page` trainer.cpp:22630<br>`ped_show_all_models`, `validate_ped_category`, `spawn_bodyguard_by_name`, `set_ped_show_all_models` | - | done (hidden without game calls) |
| `bg_spawn_quick` | **POLICE, SWAT & FIRST RESPONDERS**: *(dynamic)*<br>**ANIMALS & WILDLIFE**: *(dynamic)* | `build_bodyguard_spawn_quick_picks_page` trainer.cpp:22686<br>`spawn_bodyguard_by_hash` | - | done (hidden without game calls) |
| `bg_spawn_all` | *(dynamic)* | `build_bodyguard_spawn_all_page` trainer.cpp:22745<br>`spawn_bodyguard_by_hash` | - | done (hidden without game calls) |
| `bg_spawn_cat_*` | Invalid category (Press Back), *(dynamic)* | `build_bodyguard_spawn_category_page` trainer.cpp:22788<br>`spawn_bodyguard_by_hash` | - | done (hidden without game calls) |
| `npc_spawner` | Spawn Quick Picks, Search All NPCs, Browse Categories, Custom NPC (Name / 0xHash), Spawned NPCs | `build_npc_spawner_page` trainer.cpp:22845<br>`spawned_npcs_snapshot`, `spawn_npc_by_name` | - | done (hidden without game calls) |
| `npc_spawn_quick` | **ANIMALS & WILDLIFE**: *(dynamic)*<br>**POLICE, SWAT & FIRST RESPONDERS**: *(dynamic)* | `build_npc_spawn_quick_picks_page` trainer.cpp:22897<br>`spawn_npc_by_hash` | - | done (hidden without game calls) |
| `npc_spawn_all` | Show Unshipped / Unavailable Models, *(dynamic)* | `build_npc_spawn_all_page` trainer.cpp:22946<br>`set_ped_show_all_models`, `spawn_npc_by_hash` | - | done (hidden without game calls) |
| `npc_spawn_categories` | **NPC CATEGORIES**: *(dynamic)* | `build_npc_spawn_categories_page` trainer.cpp:22995<br>`validate_ped_category` | - | done (hidden without game calls) |
| `npc_spawn_cat_*` | Invalid category (Press Back), *(dynamic)* | `build_npc_spawn_category_page` trainer.cpp:23022<br>`spawn_npc_by_hash` | - | done (hidden without game calls) |
| `npc_spawned` | Delete All Spawned NPCs, No Spawned NPCs<br>**TRACKED NPCS (**: *(dynamic)* | `build_spawned_npcs_page` trainer.cpp:23077<br>`spawned_npcs_snapshot`, `delete_all_spawned_npcs` | - | done (hidden without game calls) |
| `npc_spawned_npc_*` | NPC no longer tracked, Animation Player, Customize Outfit, Delete NPC | `build_spawned_npc_page` trainer.cpp:23113<br>`spawned_npcs_snapshot`, `delete_spawned_npc` | - | done (hidden without game calls) |
| `npc_spawned_outfit_*` | NPC no longer tracked, Remove | `build_spawned_npc_outfit_page` trainer.cpp:23150<br>`spawned_npcs_snapshot`, `remove_spawned_npc_wardrobe_tag` | strip_ped_outfit_slot | done (hidden without game calls) |

### Wardrobe and model

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `wardrobe_models` | **CUSTOMIZATION SUBMENUS**: Model Changer (NPCs & Peds), Character Customizer & Wardrobe<br>**PROTAGONIST RECOVERY**: Save Protection, Restore Original Protagonist, Restore Character (Failsafe)<br>**QUICK ACTIONS**: Become Nearest NPC (1-Click), Copy Outfit from Nearest NPC, Clean All (Blood/Dirt/Wet/Sweat), Restore Jason, Restore Lucia | `build_wardrobe_models_hub_page` trainer.cpp:25243<br>`refresh_player_wardrobe`, `add_save_protection_rows`, `become_nearest_npc`, `copy_outfit_from_nearest_npc`, `clean_character_all`, `restore_protagonist` | clear_ped_script_lock, find_nearby_peds, load_player_wardrobe, protagonist_name_from_hash, read_player_switch_in_progress, resolve_ped_perschar_hash | done (Save Protection warns by toast, with no HUD banner) |
| `model_changer` | **BECOME LIVE NPCS**: Become Nearest NPC (1-Click), Quick Picks (Popular & Animals), Nearby NPCs (Refresh), Search All 2,500+ Peds<br>**PED CATEGORIES (9)**: *(dynamic)*<br>**LIVE & CUSTOM**: Live Loaded Ped Models (CModelInfo), Custom Name / 0xHash, Show Unshipped / Unavailable Models<br>**PROTAGONIST RECOVERY**: Save Protection, Restore Original Protagonist, Restore Character (Failsafe), Restore Jason, Restore Lucia<br>**ANIMAL CONTROLS**: Animal Controls, Trigger Animal Attack | `build_model_changer_page` trainer.cpp:25302<br>`nearby_npcs_snapshot`, `live_ped_models_snapshot`, `ped_show_all_models`, `become_nearest_npc`, `refresh_nearby_npcs`, `validate_ped_category`, `refresh_live_ped_models`, `change_player_model_name`, `set_ped_show_all_models`, `add_save_protection_rows` +2 | clear_ped_script_lock, enumerate_loaded_ped_models, find_nearby_peds, protagonist_name_from_hash, read_player_switch_in_progress, resolve_ped_perschar_hash | done (Become and custom model rows hidden without game calls) |
| `model_quick_picks` | **ANIMALS & WILDLIFE**: *(dynamic)*<br>**POLICE, SWAT & FIRST RESPONDERS**: *(dynamic)*<br>**PROTAGONIST RECOVERY**: Save Protection, Restore Original Protagonist, Restore Character (Failsafe), Restore Jason, Restore Lucia | `build_model_quick_picks_page` trainer.cpp:25420<br>`change_player_model_hash`, `add_save_protection_rows`, `restore_protagonist` | clear_ped_script_lock, protagonist_name_from_hash, read_player_switch_in_progress, resolve_ped_perschar_hash | done (hidden without game calls) |
| `model_all` | Show Unshipped / Unavailable Models, *(dynamic)* | `build_model_all_page` trainer.cpp:25482<br>`set_ped_show_all_models`, `change_player_model_hash` | protagonist_name_from_hash, resolve_ped_perschar_hash | done (hidden without game calls) |
| `model_cat_*` | Invalid ped category (Press Back), Show Unshipped / Unavailable Models, *(dynamic)* | `build_model_category_page` trainer.cpp:25532<br>`set_ped_show_all_models`, `change_player_model_hash` | protagonist_name_from_hash, resolve_ped_perschar_hash | done (hidden without game calls) |
| `model_nearby` | Refresh Nearby NPCs, No nearby NPCs found (Select Refresh), *(dynamic)* | `build_model_nearby_page` trainer.cpp:25603<br>`refresh_nearby_npcs` | find_nearby_peds | done (Become rows hidden without game calls) |
| `model_nearby_act_*` | NPC entry expired (Refresh Nearby NPCs)<br>**NPC INSPECTOR**: Model Name, MM3-64 Hash, Distance & Health<br>**QUICK ACTIONS**: Become This NPC, Become This NPC (Model Only), Copy Outfit from This NPC, Teleport To NPC, Bring NPC Here, Heal NPC, Spawn Copy as Bodyguard, Delete NPC | `build_model_nearby_action_page` trainer.cpp:25654<br>`refresh_nearby_npcs`, `become_nearby_npc`, `copy_outfit_from_nearby_npc`, `teleport_to_nearby_npc`, `bring_nearby_npc`, `heal_nearby_npc`, `spawn_nearby_npc_as_bodyguard`, `delete_nearby_npc` | find_nearby_peds, protagonist_name_from_hash, resolve_ped_perschar_hash | done (Become and Spawn Copy rows hidden without game calls) |
| `model_verified` | *(dynamic)* | `build_model_verified_page` trainer.cpp:25749<br>`change_player_model_hash` | protagonist_name_from_hash, resolve_ped_perschar_hash | done (hidden without game calls) |
| `model_live` | Refresh Live Ped Models (CModelInfo), No live ped models scanned yet (Select Refresh), *(dynamic)* | `build_model_live_page` trainer.cpp:25775<br>`live_ped_models_snapshot`, `refresh_live_ped_models`, `change_player_model_hash` | enumerate_loaded_ped_models, protagonist_name_from_hash, resolve_ped_perschar_hash | done (hidden without game calls) |
| `wardrobe_customizer` | **NAMED WARDROBE (6,311 ITEMS)**: Clothing Categories (31), Hair & Body Categories (12), Search All Wardrobe Items, Show All Genders, Refresh Wardrobe Inventory<br>**RANDOMIZE OUTFIT**: Randomize Outfit, Randomize Slot, Lock<br>**OUTFITS & SNAPSHOTS**: Copy Outfit from Nearest NPC, Save Current Outfit Snapshot, Restore Saved Snapshot, Reset Default Protagonist Outfit, Strip / Remove by Slot Tag, Outfit Presets & Live Catalog Items<br>**GROOMING & APPEARANCE**: *(dynamic)*, Clean All (Blood/Dirt/Wet/Sweat), Facial Mood, Knock Off Hat / Props, Reset Props Visibility | `build_wardrobe_customizer_page` trainer.cpp:25816<br>`wardrobe_state_snapshot`, `live_outfit_presets_snapshot`, `live_wardrobe_items_snapshot`, `wardrobe_is_male`, `wardrobe_show_all_genders`, `refresh_player_wardrobe`, `set_wardrobe_show_all_genders`, `wardrobe_random_lock_mask`, `randomize_wardrobe_outfit`, `set_wardrobe_random_slot_locked` +13 | dress_ped_live_items, enumerate_loaded_outfit_items, enumerate_loaded_outfit_presets, find_nearby_peds, game_image_base, load_player_wardrobe, read_ped_body_type, resolve_ped_perschar_hash | done |
| `wardrobe_clothing` | *(dynamic)* | `build_wardrobe_clothing_categories_page` trainer.cpp:26045<br>`wardrobe_is_male`, `wardrobe_show_all_genders` | - | partial: no hover preview; without game calls, owned items only |
| `wardrobe_hair_body` | *(dynamic)* | `build_wardrobe_hair_body_categories_page` trainer.cpp:26084<br>`wardrobe_is_male`, `wardrobe_show_all_genders` | - | partial: no hover preview; without game calls, owned items only |
| `wardrobe_cat_*` | Invalid wardrobe category (Press Back), Show All Genders, No items in this category for current protagonist, *(dynamic)* | `build_wardrobe_category_page` trainer.cpp:26123<br>`wardrobe_is_male`, `wardrobe_show_all_genders`, `set_wardrobe_show_all_genders`, `equip_catalog_wardrobe_item` | clear_story_outfit_overrides, dress_ped_live_items, equip_wardrobe_inventory_item, game_image_base, hover_preview, is_transient_task_token_reason, load_player_wardrobe, remove_ped_metaped_categories, resolve_ped_perschar_hash | partial: no hover preview; without game calls, owned items only |
| `wardrobe_all` | Show All Genders, *(dynamic)* | `build_wardrobe_all_page` trainer.cpp:26195<br>`wardrobe_is_male`, `wardrobe_show_all_genders`, `set_wardrobe_show_all_genders`, `equip_catalog_wardrobe_item` | clear_story_outfit_overrides, dress_ped_live_items, equip_wardrobe_inventory_item, game_image_base, hover_preview, is_transient_task_token_reason, load_player_wardrobe, remove_ped_metaped_categories, resolve_ped_perschar_hash | partial: no hover preview; without game calls, owned items only |
| `wardrobe_catalog` | Refresh Live Wardrobe Catalog, Equip Custom Item / Kit (Name / 0xHash), Apply Custom Outfit Preset (Name / 0xHash)<br>**LIVE OUTFIT PRESETS (**: No live presets scanned yet (Select Refresh), *(dynamic)*<br>**LIVE CATALOG ITEMS & KITS (**: No live catalog items scanned yet (Select Refresh), *(dynamic)* | `build_wardrobe_catalog_page` trainer.cpp:26251<br>`live_outfit_presets_snapshot`, `live_wardrobe_items_snapshot`, `refresh_live_wardrobe_catalog`, `equip_wardrobe_item`, `apply_outfit_preset`, `remove_wardrobe_item` | clear_story_outfit_overrides, dress_ped_live_items, enumerate_loaded_outfit_items, enumerate_loaded_outfit_presets, equip_wardrobe_inventory_item, game_image_base, hover_preview, is_transient_task_token_reason, load_player_wardrobe, read_ped_body_type, remove_ped_metaped_categories, resolve_ped_perschar_hash | partial: no hover preview; without game calls an unowned item cannot be granted |
| `wardrobe_strip` | Remove | `build_wardrobe_strip_page` trainer.cpp:26343<br>`remove_wardrobe_tag` | load_player_wardrobe, resolve_ped_perschar_hash, strip_ped_outfit_slot, strip_wardrobe_inventory_slot | done (arbitrary ped strip needs game calls) |

### Objects and sandbox

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `world_carry` | **TELEKINESIS / GRAVITY HOLD**: Carry / Gravity Hold, Pick Up Nearest NPC, Pick Up Nearest Vehicle, Drop Gently, Throw Forward!<br>**TUNING**: Throw Strength, Hold Distance | `build_world_carry_page` trainer.cpp:17919<br>`set_carry_active`, `carry_pickup_nearest_npc`, `carry_pickup_nearest_vehicle`, `carry_drop_gently`, `carry_throw_forward`, `set_carry_throw_speed`, `set_carry_hold_distance` | find_nearby_peds, find_nearby_vehicles, scan_managed_entity_array | done |
| `obj_spawner` | Saved Prop Sets, Prop Catalog (<br>**WORLD PROPS (HUMAN-SCALE)**: Nearby / Live World Props (Human-Scale), Refresh Human-Scale World Props<br>**MANAGE SPAWNED**: Manage Spawned Objects (, Delete All Spawned Objects<br>**SPAWN OPTIONS**: Place On Ground, Spawn Frozen, Dynamic Physics<br>**CUSTOM PROP**: Custom Prop (Name / 0xHash) | `build_object_spawner_page` trainer.cpp:24874<br>`object_spawn_options`, `spawned_objects_snapshot`, `live_object_models_count`, `ensure_live_object_models_loaded`, `refresh_live_object_models`, `object_delete_all`, `set_object_spawn_options`, `spawn_object_by_name` | enumerate_human_scale_props | done (hidden without game calls) |
| `obj_catalog, obj_all, obj_pictures, obj_group_*` | With Pictures (, Search All Props, *(dynamic)* | `build_prop_catalog_page` trainer.cpp:24974<br>`object_spawn_options`, `spawn_object_by_hash` | - | done (hidden without game calls) |
| `obj_verified` | *(dynamic)* | `build_object_verified_page` trainer.cpp:25032<br>`object_spawn_options`, `spawn_object_by_hash` | - | done (hidden without game calls) |
| `obj_live` | Refresh Human-Scale World Props, No live human-scale props scanned yet (Select Refresh), *(dynamic)* | `build_object_live_page` trainer.cpp:25060<br>`live_object_models_snapshot`, `refresh_live_object_models`, `object_spawn_options`, `spawn_object_by_hash` | enumerate_human_scale_props | done (hidden without game calls) |
| `obj_manage` | No spawned objects tracked, #<br>**BULK CLEANUP**: Delete All Spawned Objects | `build_object_manage_page` trainer.cpp:25108<br>`spawned_objects_snapshot`, `object_delete_all` | - | done (hidden without game calls) |
| `obj_inspect_*` | Object no longer exists (Press Back)<br>**POSITION & TELEPORT**: Bring To Me, Teleport To Object, Place On Ground<br>**PROPERTIES**: Freeze Position, Collision, Visible, Attach To Player<br>**NUDGE (+/-0.5M)**: Nudge X (+0.5m), Nudge X (-0.5m), Nudge Y (+0.5m), Nudge Y (-0.5m), Nudge Z (+0.5m), Nudge Z (-0.5m)<br>**ROTATE (+/-15 DEG)**: Rotate Yaw (+15 deg), Rotate Yaw (-15 deg), Rotate Pitch (+15 deg), Rotate Pitch (-15 deg)<br>**REMOVE**: Delete Object | `build_object_inspector_page` trainer.cpp:25155<br>`spawned_objects_snapshot`, `object_bring_to_player`, `object_teleport_to`, `object_place_on_ground`, `object_toggle_freeze`, `object_toggle_collision`, `object_toggle_visible`, `object_attach_to_player`, `object_detach`, `object_nudge` +2 | set_entity_visibility_safe | done (hidden without game calls) |
| `obj_sets[/...]` | Load / Spawn Set at Original World Coords, Spawn Relative to Player, Delete Set, Save Current Placed Props, Clear Loaded Props, *(dynamic)* | `build_prop_sets_page` prop_sets_menu.cpp:178<br>`start_prop_set`, `save_current_prop_set`, `clear_loaded_props` | - | done (hidden without game calls) |
| `world_sandbox[_*]` | **SHOCKWAVE**: Trigger Shockwave Now, Shockwave Radius, Shockwave Strength, Shockwave Affects, Shockwave Blast FX<br>**FORCE FIELD**: Force Field Active, Force Field Radius, Force Field Strength, Force Field Affects, Tornado Active, Place Tornado Where Looking, Game Particle FX Funnel, Movement Mode, Affects, Funnel Radius, Funnel Height, Spin Speed, Lift Speed, Travel Speed, Black Hole Active, Place Black Hole Where Looking, Collapse Black Hole (Blast), Swallow Non-Mission Entities, Game Particle FX & Purple Light, Pull Radius, Pull Strength, Swirl Factor, Core Radius<br>**GRAVITY INVERTER**: Gravity Inverter Active, Drop Everything Now, Inverter Radius, Float Ceiling, Lift Speed, Inverter Affects<br>**LOW-GRAVITY CARS**: Low-Gravity Cars Active, Vehicle Gravity %, Low-Gravity Scope<br>**EJECTOR SEAT & DASH**: Trigger Ejector Seat, Eject Speed, Eject Safe Landing, Explode Ejected Vehicle, Trigger Dash Forward, Dash Distance<br>**SUPER PUNCH**: Super Punch Active, Punch Shockwave, Punch Throw Speed, Punch Upward Lift<br>**GROUND SLAM**: Trigger Ground Slam, Slam Fall Speed, Slam Radius, Slam Strength, Slam Blast Effect<br>**FREEZE & GRAVITY GUNS**: Freeze Gun, Gravity Gun, Gravity Gun Lift, Gravity Gun Duration, Unfreeze All Entities<br>**EARTHQUAKE**: Earthquake Active, Quake Strength, Quake Radius, Shake Own Vehicle<br>**METEOR SHOWER & CHAIN EXPLOSIONS**: Meteor Shower Active, Meteor Radius, Meteor Safe Radius, Meteor Rate, Chain Explosions, Chain Radius, Chain Fuse Delay<br>**FIRE TRAIL & IGNITION TOUCH**: Fire Trail Active, Extinguish Fire Trail, Fire Spacing, Fire Lifetime, Ignition Touch, Ignition Keep Player Fireproof, Disable All Sandbox Toys & Clean Up<br>**QUICK TOGGLES & ACTIONS**: Shockwave, Force Field, Gravity Inverter, Tornado, Black Hole, Super Punch, Ground Slam, Ejector Seat, Dash Forward, Low-Gravity Cars, Earthquake, Meteor Shower, Chain Explosions, Fire Trail, Ignition Touch, Freeze Gun, Gravity Gun<br>**TOY SETTINGS & CONTROLS**: Shockwave & Force Field Settings, Tornado Settings, Black Hole Settings, Gravity, Ejector & Dash Settings, Super Punch, Slam & Guns Settings, Disasters & Fire Settings | `build_sandbox_page` sandbox_toys.cpp:1375<br>`get_player_vehicle`, `is_tracked_bodyguard`, `raycast_from_camera`, `shutdown_sandbox_toys` | find_nearby_peds, find_nearby_vehicles, scan_managed_entity_array | done |

### World

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `world` | Free-Cam / Photo Mode, Mission Replay / Stage Launcher, Zones & Pathfind, Weather, Time, Ocean & Water, Audio & Radio, Visual FX / PostFX, Traffic & Population, World Chaos, Object Spawner, Carry / Telekinesis Throw, Sandbox Toys<br>**ATMOSPHERE PRESETS**: *(dynamic)*, Reset to Live Weather & Clock<br>**WORLD CONTROLS**: Time Scale / Slow-Mo, Slow-Motion Preset, Blackout / Disable Far Lights, Hide Radar / Minimap, Reveal Full Map (Hide Fog of War), Show Bookmark Blips on Minimap, *(dynamic)*, Gravity Well / Black Hole Pulse, Trigger Explosion Ahead | `build_world_page` trainer.cpp:17685<br>`apply_atmosphere_preset`, `reset_atmosphere_to_live`, `set_show_bookmark_blips`, `clear_area_entities` | find_nearby_peds, find_nearby_vehicles, read_weather_frozen_flag, scan_managed_entity_array, set_clock_paused_safe | done |
| `world_zones` | **LIVE LOCATION & ROAD TELEMETRY**: Current Area / Region, Current Street Hash, Crossing Road Hash, On Road / Speed Limit<br>**ROAD & PATHFIND UTILITIES**: Teleport to Nearest Road, Teleport to Safe Sidewalk, Teleport to Random Nearby Road (500m)<br>**MAP ZONE & QUICK POPULATION**: Reset Minimap Zone to WORLD, Pausemap Zone Override, Ghost Town Mode (0x Traffic & Peds), Traffic Density Multiplier, Ped Crowd Density Multiplier | `build_world_zones_page` trainer.cpp:17986<br>`diagnostics_snapshot`, `teleport_to_nearest_road`, `get_move_target`, `teleport_entity_safe`, `begin_ground_sweep_teleport` | clear_ped_script_lock, read_player_switch_in_progress | done |
| `world_chaos` | **CHAOS CONTROLS**: Rage Drivers, Random Ped Weapons, Traffic Speed Multiplier, Minimum Wanted Stars, Cop Response Scale, Rage Drivers When Damaged, Arm All Nearby Peds, Traffic Speed Preset, Gang Ambush Frequency, Long-Arm Interaction Bypass, Minimum Starting Wanted Level, Cop Response / Dispatch Rate | `build_world_chaos_page` trainer.cpp:18188 | - | done |
| `world_audio` | **RADIO STATUS (1.0.2.1)**: Current Radio Station Hash<br>**RADIO CONTROLS**: Skip Radio Forward (+5 min), Turn Vehicle Radio Off, Next Unlocked Vehicle Station | `build_world_audio_page` trainer.cpp:18361<br>`get_player_vehicle` | - | done |
| `world_weather` | **LOADED WEATHER TYPES (**: *(dynamic)*<br>**STANDARD WEATHER PRESETS**: *(dynamic)*<br>**WEATHER CONTROLS**: Restore Original Weather, Refresh Loaded Weather List, Force Lightning Flash, Surface Wetness Override, Clear Surface Wetness Override, Wind Speed | `build_weather_page` trainer.cpp:18476 | read_loaded_weather_hashes, read_weather_frozen_flag | done |
| `world_water` | Ocean Wave Intensity (Beaufort)<br>**OCEAN PRESETS**: Glassy Calm Ocean (0), Rough Seas (6), Hurricane Waves (12), Auto Ocean Waves (-1)<br>**FLOOD LEONIDA & WAVE SCALER**: Global Water Height Offset (Flood), Reset Water Level (0m), Calmed Wave Height Scaler, Reset All Water Overrides | `build_water_page` trainer.cpp:18605 | - | done |
| `world_fx` | **VISION MODES**: Night Vision, Thermal Vision, Blackout / Disable Far Lights<br>**ANIMPOSTFX STACKS (1.0.2.1)**: *(dynamic)*, Stop All PostFX<br>**TIMECYCLE MODIFIER**: Timecycle Strength, Clear Timecycle Modifier<br>**TIMECYCLE PRESETS**: *(dynamic)*, Reset All Visual FX | `build_world_fx_page` trainer.cpp:18694 | - | done |
| `world_pop` | **MODES & QUICK PRESETS**: Ghost Town Mode (0x Traffic & Peds), Quick Preset: Rush Hour Chaos (3x Traffic & Crowds), Quick Preset: Normal Population (1x)<br>**DENSITY MULTIPLIERS**: Traffic Density Multiplier, Parked Vehicle Density, Ped Crowd Density Multiplier, Scenario Ped Density<br>**AREA CLEANUP**: Clear Area Radius, Spare Story Mission Entities, Clear Everything (Radius), Clear Vehicles (Radius), Clear NPCs / Peds (Radius), Keep Area Clear, Clear Area Around Player (100m), Clear Ambient Traffic Now, Clear All Ambient Peds Now, Instantly Repopulate World, Reset Population Defaults<br>**AMBIENT SPAWNERS**: Disable Road Population, Random Boats, Random Trains, Random Cops | `build_world_pop_page` trainer.cpp:18847<br>`clear_area_entities` | find_nearby_peds, find_nearby_vehicles, scan_managed_entity_array | done |
| `world_time` | *(dynamic)*<br>**CLOCK CONTROLS**: +1 Hour, -1 Hour, Freeze Time, Slow-Motion Preset, Clock Speed | `build_time_page` trainer.cpp:19136 | set_clock_paused_safe | done |

### Missions and story flow

| Page | Row groups and rows | Upstream (builder; actions) | Non-native | Status |
|---|---|---|---|---|
| `world_missions` | **SAVE SAFETY & ACTIVE MISSION STATUS**: Mission Guard Status, Active:, Clear Stuck Mission Flag (SET_MISSION_FLAG=false)<br>**STAGE PICKER & LAUNCH OPTIONS**: Default Launch Stage, Custom Stage Hash (0xHEX or Name), Allow Known-Risk Missions<br>**STORY FLOW (1.0.2.1)**: Active Story Nodes, Search All Flow Nodes, Chapter<br>**SCRIPT STAGE TABLES (1.0.2.1)**: Verified Working Missions (Tested on 1.0.2.1), Script Stage Catalog (Search with /) | `build_world_missions_page` trainer.cpp:28698<br>`add_story_flow_catalog_rows` | - | done |
| `build_world_missions_list_page` | *(dynamic)* | `build_world_missions_list_page` trainer.cpp:28849 | - | done |
| `world_missions` | Script Metadata, Stage To Launch, Launch Mission at Selected Stage, Preload & Inspect Script Program (Single Async), Warp to Mission Start Area | `build_mission_detail_page` trainer.cpp:28876<br>`request_mission_stage_launch`, `begin_ground_sweep_teleport` | clear_ped_script_lock, mission_replay memory reads, read_player_switch_in_progress | done |
| `(story router)` | *(rows built from data or shared helpers)* | `try_build_story_flow_page` mission_catalog.cpp:112 | - | done |
| `story flow: active (world_missions subtree)` | **ACTIVE STORY FLOW (1.0.2.1)**: Refresh Active Story Nodes<br>**ACTIVE STORY NODES (**: *(dynamic)* | `build_story_flow_active_page` mission_catalog.cpp:138<br>`refresh_story_flow_active_snapshot`, `notify_story_flow_refreshed` | - | done |
| `story flow: active node` | **CHAPTER**: *(header only)*<br>**ACTIVE STORY NODE /**: Skip / Pass Active Node, Refresh Active Story Nodes | `build_story_flow_active_node_detail` mission_catalog.cpp:212<br>`request_pass_active_story_node`, `refresh_story_flow_active_snapshot`, `notify_story_flow_refreshed` | - | done |
| `story flow: chapter` | ***(dynamic)***: *(dynamic)* | `build_story_flow_page` mission_catalog.cpp:266 | - | done |
| `story flow: node` | **CHAPTER**: Run Story Flow, Skip / Pass Active Node | `build_story_flow_detail` mission_catalog.cpp:303<br>`request_pass_active_story_node` | - | done |

## Per-tick features (run while the menu is closed)
Rooted at `Trainer::on_script_tick` (`trainer.cpp:1647`). Each belongs to the batch that owns its area.

| Tick function | Area | Upstream | Non-native | Status |
|---|---|---|---|---|
| `apply_noclip_tick` | Self | trainer.cpp:2254 | clear_ped_script_lock, set_clock_paused_safe | done |
| `apply_first_person_tick` | Camera | trainer.cpp:2674 | firstperson_native_busy, firstperson_native_shutdown, firstperson_native_supported, firstperson_native_tick | done |
| `apply_camera_tick` | Camera | trainer.cpp:2829 | clear_ped_script_lock, firstperson_native_busy, firstperson_native_shutdown, firstperson_native_supported, firstperson_native_tick, set_clock_paused_safe | done |
| `apply_world_tick` | World | trainer.cpp:3086 | - | done |
| `apply_population_tick` | World | trainer.cpp:3436 | find_nearby_peds, find_nearby_vehicles, scan_managed_entity_array | done |
| `apply_chaos_tick` | World | trainer.cpp:5179 | async_entity_task_pinned, poll_async_entity_task, retire_async_entity_task, scan_managed_entity_array, submit_give_item_task | done |
| `apply_self_tick` | Self | trainer.cpp:3511 | apply_player_reset_flags, clear_ped_script_lock, fast_run hooks, set_clock_paused_safe, set_entity_visibility_safe, set_ped_move_rate_unclamped | done |
| `apply_animal_controls_tick` | Self | trainer.cpp:4009 | - | done |
| `apply_criminal_profile_tick` | Self | trainer.cpp:13073 | resolve_ped_perschar_hash | done |
| `sample_core_stats_tick` | Self | trainer.cpp:28063 | - | done |
| `apply_training_levels_tick` | Self | training_levels.cpp:278 | - | done |
| `apply_wanted_tick` | Wanted | trainer.cpp:4231 | - | done |
| `apply_vehicle_tick` | Vehicle | trainer.cpp:5387 | enumerate_paint_mod_items, enumerate_vehicle_paint_items, find_closest_paint_mod_item, read_vehicle_mod_part, vehicle_stance_backend_ops | done |
| `advance_vehicle_spawn` | Vehicle | trainer.cpp:6804 | clear_vehicle_theft_and_alarm_state, is_tracker_mod_hash, is_transient_task_token_reason, poll_async_entity_task, read_vehicle_light_groups, read_vehicle_mods, remove_vehicle_trackers, set_vehicle_plate_text, submit_vehicle_create_task, unlock_and_clear_hotwire, vehicle_stance_backend_ops | done |
| `advance_cannon_vehicle` | Vehicle | trainer.cpp:20821 | async_entity_task_pinned, is_transient_task_token_reason, poll_async_entity_task, retire_async_entity_task, submit_vehicle_create_task | done |
| `advance_tracker_strip_jobs` | Vehicle | trainer.cpp:7092 | clear_vehicle_theft_and_alarm_state, remove_vehicle_trackers, unlock_and_clear_hotwire | done |
| `discard_unfinished_garage_spawn` | Vehicle | garage_menu.cpp:256 | - | done |
| `remove_spawned_vehicle_blip` | Vehicle | trainer.cpp:9455 | - | done |
| `apply_weapon_tick` | Weapon | trainer.cpp:6035 | apply_player_reset_flags, async_entity_task_pinned | done |
| `advance_weapon_acquire` | Weapon | trainer.cpp:7244 | is_transient_task_token_reason, poll_async_entity_task, retire_async_entity_task, submit_give_item_task_ex, submit_weapon_acquire, weapon_acquire_ready | done |
| `apply_carry_tick` | Objects and sandbox | trainer.cpp:6499 | - | done |
| `apply_sandbox_toys_tick` | Objects and sandbox | sandbox_toys.cpp:303 | find_nearby_peds, find_nearby_vehicles, scan_managed_entity_array | done |
| `advance_object_spawn` | Objects and sandbox | trainer.cpp:21116 | game_image_base, is_transient_task_token_reason, poll_async_entity_task, retire_async_entity_task, submit_object_create_task | done |
| `apply_bodyguards_tick` | NPCs and bodyguards | trainer.cpp:8428 | - | done |
| `advance_bodyguard_spawn` | NPCs and bodyguards | trainer.cpp:22400 | game_image_base, is_transient_task_token_reason, poll_async_entity_task, retire_async_entity_task, set_entity_visibility_safe, submit_ped_create_task | done |
| `advance_npc_spawn` | NPCs and bodyguards | trainer.cpp:22504 | game_image_base, is_transient_task_token_reason, poll_async_entity_task, retire_async_entity_task, set_entity_visibility_safe, submit_ped_create_task | done |
| `apply_blips_tick` | Teleport | trainer.cpp:9476 | - | done |
| `advance_teleport` | Teleport | trainer.cpp:7841 | clear_ped_script_lock | done |
| `advance_anim_player_tick` | Animations | trainer.cpp:26532 | - | done |
| `advance_spawned_npc_anim_tick` | Animations | trainer.cpp:26584 | - | done |
| `advance_mission_replay_tick` | Missions and story flow | trainer.cpp:28541 | mission_replay memory reads | done |
| `advance_story_flow_status` | Missions and story flow | mission_catalog.cpp:495 | - | done |
| `advance_wardrobe_op` | Wardrobe and model | trainer.cpp:23981 | equip_wardrobe_inventory_item, is_transient_task_token_reason, load_player_wardrobe, poll_async_entity_task, resolve_ped_perschar_hash, submit_give_item_task | done |
| `advance_outfit_strip` | Wardrobe and model | trainer.cpp:23932 | - | done |
| `poll_deferred_outfit_collections` | Wardrobe and model | trainer.cpp:7226 | - | done |
| `advance_live_dress_cleanup` | Wardrobe and model | trainer.cpp:9085 | dress_ped_live_items, remove_ped_metaped_categories | done |
| `advance_ped_morph` | Wardrobe and model | trainer.cpp:21751 | clear_ped_script_lock, game_image_base, is_transient_task_token_reason, poll_async_entity_task, resolve_ped_perschar_hash, retire_async_entity_task, set_entity_visibility_safe, submit_ped_create_task | done |
| `advance_save_protection` | Wardrobe and model | save_protection.cpp:19 | - | partial: toasts in place of the HUD banner |
| `advance_random_outfit` | Wardrobe and model | trainer.cpp:24230 | clear_story_outfit_overrides, dress_ped_live_items, equip_wardrobe_inventory_item, game_image_base, hover_preview, is_transient_task_token_reason, load_player_wardrobe, remove_ped_metaped_categories, resolve_ped_perschar_hash | done |
| `advance_protag_bring` | Self | trainer.cpp:8972 | clear_ped_script_lock, read_player_switch_in_progress | done |
| `sync_pause_quit_entry` | Shell | trainer.cpp:26693 | - | left out: no pause-menu API |
| `poll_quick_hotkeys` | Shell | trainer.cpp:9929 | - | done |
| `update_hud_snapshot` | Shell | trainer.cpp:8458 | protagonist_name_from_hash, read_vehicle_plate_text | partial: see the HUD feature row |
| `crash_guard_path` | Shell | trainer.cpp:11122 | - | done |

## Proposed split into 4 batches

Historical: the plan the porting followed.
Effort is a rough estimate from upstream line counts (builders, the methods they reach, and the helper
files), not a measured cost.

| Batch | Areas | Rough upstream C++ (k lines) | Owns |
|---|---|---|---|
| 1 | Framework, Shell (main, settings, misc, extensions, Luau, diagnostics), Teleport | 12 | `Framework/`, `Pages/Shell/`, `Pages/Teleport/`, matching `Data/`, locales |
| 2 | Vehicle (incl. handling, garage), Weapon, Loadouts, World | 13 | `Pages/{Vehicle,Weapon,Loadouts,World}/`, matching `Data/` |
| 3 | Self, Wanted, Camera, Animations, Missions and story flow | 12 | `Pages/{Self,Wanted,Camera,Animations,Missions}/`, matching `Data/` |
| 4 | Wardrobe and model, NPCs and bodyguards, Objects and sandbox (incl. prop sets, carry) | 12 | `Pages/{Wardrobe,Npcs,Objects}/`, matching `Data/` |

Rules so batches share no files:
- Batch 1 lands the `Framework/` interfaces first (rows, pages, registration, ticks, restore, notify,
  search, persistence) together with the shared helpers every batch needs: memory access and version gate,
  model request / async entity spawn state machine, nearby-entity scans. Others request changes from it.
- Pages register themselves; no central switch. Cross-area links use page ids only (for example NPC pages
  link to `npc_spawned_anim_<n>`, owned by batch 3).
- Each batch writes its own converter, `tools/gen_<area>.py`, and its own `Data/<Area>/`.
- Area-specific `scarlett_runtime.cpp` code is ported into that area's folder.
- Rows in another area's page stay with the page owner (cash on `self` is batch 3; save protection on
  `wardrobe_models` is batch 4).
