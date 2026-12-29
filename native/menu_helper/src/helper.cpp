// The C API of include/vise_menu_native.h over upstream VISE Menu (letilav0 and contributors, MIT).
#define VM_BUILDING
#include "vise_menu_native.h"

#pragma warning(push, 3)
#include "fast_run_hooks.hpp"
#include "scarlett_runtime.hpp"
#include "vehicle_handling.hpp"
#pragma warning(pop)
#include "runtime.hpp"

#include <windows.h>

#include <algorithm>
#include <cstring>
#include <map>
#include <string>
#include <vector>

namespace {

namespace scarlett = vise_menu::scarlett;

struct State {
    vise_menu::natives::Invoker inv;
    bool bound = false;
    std::map<uint64_t, scarlett::AsyncEntityTask> tasks;
    // Tickets the upstream retired list had no room for; finished by vm_tick.
    std::vector<scarlett::AsyncEntityTask> overflow;
    uint64_t next_ticket = 1;
    vise_menu::VehicleStanceController stance;
    vise_menu::fast_run::FastRunEngine fast_run;
    bool fast_run_hooked = false;
    std::string error;
};

State& state() {
    // Never destroyed: the fast-run destructor must not run while the loader lock is held.
    static State* s = new State;
    return *s;
}

bool ready() {
    State& s = state();
    return s.bound && s.inv.ready() && scarlett::game_image_base() != 0u;
}

// Once the game holds a pointer into this module or a task holder, FreeLibrary must not unmap it.
void pin_module() {
    HMODULE module = nullptr;
    (void)GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
                             reinterpret_cast<LPCWSTR>(&pin_module), &module);
}

vise::NativeHandle handle(const vm_handle* h) {
    return h ? vise::NativeHandle{h->lo, h->hi} : vise::NativeHandle{};
}

// No C++ exception may cross into the caller.
template <typename T, typename F>
T guarded(T unavailable, F&& body) noexcept {
    try {
        return ready() ? static_cast<T>(body()) : unavailable;
    } catch (...) {
        return unavailable;
    }
}

int32_t done(bool ok) { return ok ? VM_COMPLETE : VM_FAILED; }

template <typename T>
int32_t copy_out(const std::vector<T>& from, T* to, int32_t capacity) {
    const int32_t count = to ? std::min(static_cast<int32_t>(from.size()), std::max(capacity, 0)) : 0;
    std::copy_n(from.begin(), count, to);
    return count;
}

void copy_text(const std::string& from, char* to, int32_t capacity) {
    if (!to || capacity <= 0) return;
    const size_t n = std::min(from.size(), static_cast<size_t>(capacity) - 1u);
    std::memcpy(to, from.data(), n);
    to[n] = '\0';
}

template <typename Submit>
int32_t submit(uint64_t* ticket, Submit&& send) noexcept {
    if (ticket) *ticket = 0;
    return guarded<int32_t>(VM_UNAVAILABLE, [&]() -> int32_t {
        if (!ticket) return VM_FAILED;
        if (!scarlett::async_task_spawner_ready()) return VM_UNAVAILABLE;
        State& s = state();
        s.error.clear();
        scarlett::AsyncEntityTask task{};
        if (!send(s.inv, task, s.error)) {
            return scarlett::is_transient_task_token_reason(s.error) ? VM_RETRY : VM_FAILED;
        }
        pin_module(); // The game now points at the task holder.
        *ticket = s.next_ticket++;
        s.tasks.emplace(*ticket, task);
        return VM_PENDING;
    });
}

void retire(scarlett::AsyncEntityTask task) {
    if (!scarlett::retire_async_entity_task(task)) state().overflow.push_back(task);
}

void drop(uint64_t ticket) {
    State& s = state();
    const auto it = s.tasks.find(ticket);
    if (it != s.tasks.end()) {
        retire(it->second);
        s.tasks.erase(it);
    }
}

// VISE 1.1.0. Not VISE_ABI_MINOR or vise_host_compatible: those follow the newest header
// and would refuse that core (contract/abi-1.11.md).
constexpr uint16_t kMinHostMinor = 10;

void restore_stance() {
    State& s = state();
    if (s.stance.has_binding()) {
        (void)s.stance.restore_stock(vise_menu::scarlett::vehicle_stance_backend_ops());
        s.stance.clear_binding();
    }
}

} // namespace

extern "C" {

int32_t vm_abi_version(void) { return VM_ABI_VERSION; }

int32_t vm_init(const vise_host_api_v1* host) {
    try {
        State& s = state();
        s.bound = false;
        s.inv.bind(nullptr);
        if (!host || host->size < offsetof(vise_host_api_v1, target_image) + sizeof(host->target_image) ||
            host->abi_major != VISE_ABI_MAJOR || host->abi_minor < kMinHostMinor || !host->target_image) {
            return 0;
        }
        vise_target_image_info_v1 image{};
        image.size = sizeof(image);
        if (host->target_image(host->ctx, &image) != VISE_OK) return 0;
        scarlett::set_host_target_image(static_cast<uintptr_t>(image.base_address), image.image_size,
                                        image.coff_timestamp);
        s.inv.bind(host);
        s.bound = true;
        if (ready()) return 1;
        s.bound = false;
        s.inv.bind(nullptr);
        return 0;
    } catch (...) {
        return 0;
    }
}

void vm_shutdown(int32_t on_script_tick) {
    try {
        State& s = state();
        s.fast_run.shutdown();
        s.fast_run_hooked = false;
        // Memory only: these must run even when the host is gone or refuses natives.
        if (s.bound && scarlett::game_image_base() != 0u) {
            scarlett::firstperson_native_shutdown();
            restore_stance();
        }
        for (auto& [ticket, task] : s.tasks) retire(task);
        s.tasks.clear();
        // Invokes natives, so it is left to a later session when this is not the script tick.
        if (on_script_tick != 0) vm_tick();
        // Keeps the image base: a later vm_init must still be able to finish retired tasks.
        s.bound = false;
        s.inv.bind(nullptr);
    } catch (...) {
    }
}

void vm_tick(void) {
    (void)guarded<int32_t>(0, [] {
        State& s = state();
        scarlett::poll_retired_async_tasks(s.inv);
        std::erase_if(s.overflow, [](scarlett::AsyncEntityTask& task) {
            return scarlett::retire_async_entity_task(task);
        });
        return 0;
    });
}

uint32_t vm_capabilities(void) {
    return guarded<uint32_t>(0u, [] {
        uint32_t caps = 0u;
        if (scarlett::async_task_spawner_ready()) caps |= VM_CAP_TASKS;
        if (scarlett::weapon_acquire_ready()) caps |= VM_CAP_WEAPON;
        if (scarlett::plate_writer_ready()) caps |= VM_CAP_PLATE;
        if (scarlett::vehicle_stance_supported()) caps |= VM_CAP_STANCE;
        if (scarlett::firstperson_native_supported()) caps |= VM_CAP_FIRST_PERSON;
        return caps;
    });
}

int32_t vm_retired_pending(void) {
    return guarded<int32_t>(0, [] {
        return scarlett::has_retired_async_tasks() || !state().overflow.empty() ? 1 : 0;
    });
}

const char* vm_last_error(void) {
    try {
        return state().error.c_str();
    } catch (...) {
        return "";
    }
}

int32_t vm_spawn(const vm_spawn_request* r, uint64_t* ticket) {
    return submit(ticket, [&](const auto& inv, auto& task, std::string& why) {
        if (!r) return false;
        const vise::Vec3 pos{r->x, r->y, r->z};
        switch (r->kind) {
        case VM_SPAWN_PED:
            return scarlett::submit_ped_create_task(inv, r->model, pos, r->heading, task, &why);
        case VM_SPAWN_VEHICLE:
            return scarlett::submit_vehicle_create_task(inv, r->model, pos, r->heading, task, &why);
        case VM_SPAWN_OBJECT:
            return scarlett::submit_object_create_task(inv, r->model, pos, r->dynamic != 0,
                                                       r->force_object != 0, r->flags, task, &why);
        default:
            return false;
        }
    });
}

int32_t vm_give_item(const vm_handle* ped, uint32_t item, int32_t count, int32_t fit, uint64_t* ticket) {
    return submit(ticket, [&](const auto& inv, auto& task, std::string& why) {
        using Fit = scarlett::GiveItemFit;
        constexpr Fit fits[] = {Fit::Keep, Fit::SwapDrop, Fit::SwapRemove, Fit::Store};
        return fit >= 0 && fit < 4 &&
               scarlett::submit_give_item_task_ex(inv, handle(ped), item, count, fits[fit], task, &why);
    });
}

int32_t vm_weapon_object(uint32_t key, float x, float y, float z, float heading, uint64_t* ticket) {
    return submit(ticket, [&](const auto& inv, auto& task, std::string&) {
        return scarlett::submit_weapon_object_task(inv, key, {x, y, z}, heading, task);
    });
}

int32_t vm_poll(uint64_t ticket, vm_handle* entity) {
    if (entity) *entity = {};
    if (!ready()) vm_retire(ticket); // The caller forgets the ticket whatever the answer is.
    return guarded<int32_t>(VM_UNAVAILABLE, [&]() -> int32_t {
        State& s = state();
        const auto it = s.tasks.find(ticket);
        if (it == s.tasks.end()) return VM_FAILED;
        vise::NativeHandle created{};
        bool refused = false;
        const int rc = scarlett::poll_async_entity_task(it->second, created, refused);
        if (rc == 0) return VM_PENDING;
        s.tasks.erase(it);
        if (rc < 0) return refused ? VM_REFUSED : VM_FAILED;
        if (entity) *entity = {created.lo, created.hi};
        return VM_COMPLETE;
    });
}

void vm_retire(uint64_t ticket) {
    try {
        drop(ticket); // Moves the task only, so it needs neither the host nor the game.
    } catch (...) {
    }
}

int32_t vm_entity_handle(uint64_t address, vm_handle* entity) {
    if (entity) *entity = {};
    return guarded<int32_t>(VM_UNAVAILABLE, [&] {
        vise::NativeHandle found{};
        if (!entity || !vise_menu_native::entity_handle(static_cast<uintptr_t>(address), found)) return VM_FAILED;
        *entity = {found.lo, found.hi};
        return VM_COMPLETE;
    });
}

int32_t vm_weapon_acquire(const vm_handle* ped, uint32_t weapon_key, uint32_t ammo) {
    return guarded<int32_t>(VM_UNAVAILABLE, [&]() -> int32_t {
        if (!scarlett::weapon_acquire_ready()) return VM_UNAVAILABLE;
        return done(scarlett::submit_weapon_acquire(handle(ped), weapon_key, ammo));
    });
}

int32_t vm_reset_flags(const vm_handle* ped, uint32_t flags) {
    return guarded<int32_t>(VM_UNAVAILABLE, [&] {
        return done(scarlett::apply_player_reset_flags(handle(ped), static_cast<uint8_t>(flags)));
    });
}

int32_t vm_move_rate(const vm_handle* ped, float rate, int32_t active) {
    return guarded<int32_t>(VM_UNAVAILABLE, [&] {
        return done(scarlett::set_ped_move_rate_unclamped(handle(ped), rate, active != 0));
    });
}

int32_t vm_clear_ped_lock(const vm_handle* ped, int32_t kind, int32_t has_owner, int32_t owner_tid,
                          int32_t current_tid, int32_t drain_all) {
    return guarded<int32_t>(VM_UNAVAILABLE, [&]() -> int32_t {
        if (kind != 0 && kind != 2) return VM_FAILED;
        return done(scarlett::clear_ped_script_lock(handle(ped), static_cast<scarlett::PedLockKind>(kind),
                                                    has_owner != 0, owner_tid, current_tid, drain_all != 0));
    });
}

int32_t vm_set_visible(const vm_handle* entity, int32_t visible) {
    return guarded<int32_t>(VM_UNAVAILABLE, [&] {
        return done(scarlett::set_entity_visibility_safe(state().inv, handle(entity), visible != 0));
    });
}

int32_t vm_set_clock_paused(int32_t paused) {
    return guarded<int32_t>(VM_UNAVAILABLE, [&] {
        return done(scarlett::set_clock_paused_safe(state().inv, paused != 0));
    });
}

int32_t vm_bank_credit(int64_t amount, int64_t* fits) {
    if (fits) *fits = 0;
    return guarded<int32_t>(-1, [&] {
        int64_t room = 0;
        const auto status = scarlett::credit_bank_transaction(amount, room);
        if (fits) *fits = room;
        return static_cast<int32_t>(status);
    });
}

int32_t vm_fast_run(int32_t active, int32_t moving, float multiplier) {
    return guarded<int32_t>(0, [&] {
        State& s = state();
        // Turning it off never installs anything.
        if (active != 0 && multiplier > 1.01f) {
            s.fast_run_hooked = s.fast_run.ensure_installed();
            if (s.fast_run_hooked) pin_module();
        }
        s.fast_run.update(active != 0, moving != 0, multiplier);
        return s.fast_run_hooked ? 1 : 0;
    });
}

int32_t vm_first_person_supported(void) {
    return guarded<int32_t>(0, [] { return scarlett::firstperson_native_supported() ? 1 : 0; });
}

void vm_first_person_tick(int32_t want_on, int32_t paused, double now_seconds) {
    (void)guarded<int32_t>(0, [&] {
        if (want_on != 0 && scarlett::firstperson_native_supported()) pin_module();
        scarlett::firstperson_native_tick(want_on != 0, paused != 0, now_seconds);
        return 0;
    });
}

int32_t vm_first_person_busy(void) {
    return guarded<int32_t>(0, [] { return scarlett::firstperson_native_busy() ? 1 : 0; });
}

const char* vm_first_person_status(int32_t want_on, int32_t paused_freecam, int32_t paused_vehicle) {
    return guarded<const char*>("", [&] {
        return scarlett::firstperson_native_status(want_on != 0, paused_freecam != 0, paused_vehicle != 0);
    });
}

int32_t vm_dress_items(const vm_handle* ped, const uint32_t* items, int32_t count) {
    return guarded<int32_t>(VM_UNAVAILABLE, [&]() -> int32_t {
        if (!items || count <= 0) return VM_FAILED;
        State& s = state();
        s.error.clear();
        return done(scarlett::dress_ped_live_items(s.inv, handle(ped), items, static_cast<size_t>(count), &s.error));
    });
}

int32_t vm_remove_categories(const vm_handle* ped, const uint32_t* categories, int32_t count) {
    return guarded<int32_t>(VM_UNAVAILABLE, [&]() -> int32_t {
        if (!categories || count <= 0) return VM_FAILED;
        State& s = state();
        s.error.clear();
        return done(scarlett::remove_ped_metaped_categories(s.inv, handle(ped), categories,
                                                            static_cast<size_t>(count), &s.error));
    });
}

int32_t vm_strip_outfit(const vm_handle* ped, uint32_t tag, vm_strip_result* result) {
    if (result) *result = {};
    return guarded<int32_t>(VM_UNAVAILABLE, [&]() -> int32_t {
        if (!result) return VM_FAILED;
        const auto r = scarlett::strip_ped_outfit_slot(state().inv, handle(ped), tag);
        *result = {r.ped_is_protag, r.collection_ready, r.request_pending, r.knocked_props,
                   r.removed, r.collection, r.request_lo, r.request_hi};
        return done(r.collection_ready);
    });
}

int32_t vm_outfit_items(const vm_handle* ped, uint32_t* items, int32_t capacity) {
    return guarded<int32_t>(-1, [&] {
        std::vector<uint32_t> found;
        if (!scarlett::read_live_ped_outfit_items(state().inv, handle(ped), found)) return -1;
        return copy_out(found, items, capacity);
    });
}

int32_t vm_read_plate(const vm_handle* vehicle, char* text, int32_t capacity) {
    copy_text({}, text, capacity);
    return guarded<int32_t>(VM_UNAVAILABLE, [&] {
        std::string plate;
        const bool ok = scarlett::read_vehicle_plate_text(handle(vehicle), plate);
        copy_text(plate, text, capacity);
        return done(ok);
    });
}

int32_t vm_set_plate(const vm_handle* vehicle, const char* text, char* applied, int32_t capacity) {
    copy_text({}, applied, capacity);
    return guarded<int32_t>(VM_UNAVAILABLE, [&]() -> int32_t {
        if (!text) return VM_FAILED;
        if (!scarlett::plate_writer_ready()) return VM_UNAVAILABLE;
        std::string written;
        const bool ok = scarlett::set_vehicle_plate_text(handle(vehicle), text, &written);
        copy_text(written, applied, capacity);
        return done(ok);
    });
}

int32_t vm_mod_part(const vm_handle* vehicle, uint32_t category, uint32_t* part) {
    if (part) *part = 0;
    return guarded<int32_t>(VM_UNAVAILABLE, [&] {
        uint32_t found = 0;
        const bool ok = scarlett::read_vehicle_mod_part(handle(vehicle), category, found);
        if (part) *part = found;
        return done(ok);
    });
}

int32_t vm_vehicle_mods(const vm_handle* vehicle, uint32_t* mods, int32_t capacity, uint32_t* plate_style,
                        uint32_t* kit, uint32_t* preset) {
    if (plate_style) *plate_style = 0;
    if (kit) *kit = 0;
    if (preset) *preset = 0;
    return guarded<int32_t>(-1, [&] {
        std::vector<uint32_t> installed;
        uint32_t style = 0;
        vise_menu::VehicleFactoryState factory{};
        if (!scarlett::read_vehicle_mods(handle(vehicle), installed, style, &factory)) return -1;
        if (plate_style) *plate_style = style;
        if (kit) *kit = factory.kit;
        if (preset) *preset = factory.preset;
        return copy_out(installed, mods, capacity);
    });
}

int32_t vm_light_groups(uint32_t* groups, int32_t capacity) {
    return guarded<int32_t>(-1, [&] { return copy_out(scarlett::read_vehicle_light_groups(), groups, capacity); });
}

int32_t vm_remove_trackers(const vm_handle* vehicle) {
    return guarded<int32_t>(-1, [&] {
        const int found = scarlett::remove_vehicle_trackers(state().inv, handle(vehicle));
        scarlett::clear_vehicle_theft_and_alarm_state(state().inv, handle(vehicle));
        return found;
    });
}

int32_t vm_vehicle_presets(const vm_handle* vehicle, vm_vehicle_preset* presets, int32_t capacity) {
    return guarded<int32_t>(-1, [&] {
        const auto found = vehicle ? scarlett::enumerate_vehicle_presets(state().inv, handle(vehicle))
                                   : scarlett::enumerate_live_vehicle_presets(state().inv);
        std::vector<vm_vehicle_preset> flat;
        for (const auto& p : found) flat.push_back({p.preset_hash, p.make_item_hash});
        return copy_out(flat, presets, capacity);
    });
}

int32_t vm_stance_apply(const vm_handle* vehicle, const vm_stance* stance) {
    return guarded<int32_t>(-1, [&]() -> int32_t {
        if (!stance || !vehicle) return -1;
        State& s = state();
        const auto target = handle(vehicle);
        if (s.stance.has_binding() && !(s.stance.bound_handle() == target)) restore_stance();
        vise_menu::VehicleHandlingTuning tuning{};
        tuning.front_height_mm = stance->front_height_mm;
        tuning.rear_height_mm = stance->rear_height_mm;
        tuning.front_camber_deg = stance->front_camber_deg;
        tuning.rear_camber_deg = stance->rear_camber_deg;
        tuning.front_track_mm = stance->front_track_mm;
        tuning.rear_track_mm = stance->rear_track_mm;
        return static_cast<int32_t>(s.stance.apply(target, tuning, scarlett::vehicle_stance_backend_ops()));
    });
}

int32_t vm_stance_restore(void) {
    return guarded<int32_t>(VM_UNAVAILABLE, [] {
        restore_stance();
        return VM_COMPLETE;
    });
}

int32_t vm_loaded_models(int32_t kind, vm_model* models, int32_t capacity) {
    return guarded<int32_t>(-1, [&]() -> int32_t {
        if (kind != VM_SPAWN_PED && kind != VM_SPAWN_OBJECT) return -1;
        const auto found = kind == VM_SPAWN_PED ? scarlett::enumerate_loaded_ped_models()
                                                : scarlett::enumerate_human_scale_props();
        const int32_t count = models ? std::min(static_cast<int32_t>(found.size()), std::max(capacity, 0)) : 0;
        for (int32_t i = 0; i < count; ++i) {
            models[i] = {found[i].hash64, found[i].is_known ? 1 : 0, {}};
            copy_text(found[i].label, models[i].label, static_cast<int32_t>(sizeof(models[i].label)));
        }
        return count;
    });
}

uint64_t vm_pick_ped_model(uint32_t index) {
    return guarded<uint64_t>(0u, [&] { return scarlett::pick_loaded_ped_model_hash64(index); });
}

} // extern "C"
