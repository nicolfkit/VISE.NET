// Loads vise-menu-native.dll in a process that is not the game and checks that every export
// reports unavailable or failure, without crashing or changing memory.
#include "vise_menu_native.h"

#include <windows.h>

#include <cstddef>
#include <cstdio>
#include <cstring>
#include <initializer_list>

namespace {

#define EXPORTS(X) \
    X(abi_version) X(init) X(shutdown) X(tick) X(capabilities) X(retired_pending) X(last_error) X(spawn) \
    X(give_item) X(weapon_object) X(poll) X(retire) X(entity_handle) X(weapon_acquire) X(reset_flags) \
    X(move_rate) X(clear_ped_lock) X(set_visible) X(set_clock_paused) X(bank_credit) X(fast_run) \
    X(first_person_supported) X(first_person_tick) X(first_person_busy) X(first_person_status) \
    X(dress_items) X(remove_categories) X(strip_outfit) X(outfit_items) X(read_plate) X(set_plate) \
    X(mod_part) X(vehicle_mods) X(light_groups) X(remove_trackers) X(vehicle_presets) X(stance_apply) \
    X(stance_restore) X(loaded_models) X(pick_ped_model) \
    X(clear_reset_flags) X(personality_override) X(ensure_base_parts) X(weapon_customizer) \
    X(capture_attachments) X(weapon_guid) X(attach_parent) X(find_child) X(attachment_add) X(equip_item) \
    X(weapon_components)

struct Api {
#define FIELD(name) decltype(&::vm_##name) name = nullptr;
    EXPORTS(FIELD)
#undef FIELD
};

int failures = 0;
int natives_invoked = 0;
int capability_queries = 0;
const char* phase = "";

#define CHECK(condition)                                                        \
    do {                                                                        \
        if (!(condition)) {                                                     \
            std::printf("FAIL [%s] line %d: %s\n", phase, __LINE__, #condition); \
            ++failures;                                                         \
        }                                                                       \
    } while (false)

struct FakeImage {
    uint32_t timestamp = 0;
    uint64_t base = 0;
    uint64_t size = 0;
    vise_status_t status = VISE_OK;
} image;

vise_status_t VISE_CALL target_image(void*, vise_target_image_info_v1* out) {
    out->coff_timestamp = image.timestamp;
    out->base_address = image.base;
    out->image_size = image.size;
    return image.status;
}

vise_status_t VISE_CALL query_capability(void*, vise_str_view_t, int32_t* present) {
    ++capability_queries;
    *present = 1;
    return VISE_OK;
}

vise_status_t VISE_CALL invoke_native(void*, uint64_t, vise_native_ctx_v1*) {
    ++natives_invoked;
    return VISE_ERR_UNAVAILABLE;
}

// Calls every export. `gated` means the version gate refused, so nothing may even reach the host.
void exercise(const Api& api, bool gated) {
    const vm_handle handle{1, 2};
    vm_handle out{3, 4};
    uint64_t ticket = 99;
    uint32_t values[4] = {1, 2, 3, 4};
    char text[16] = "junk";
    const auto none = [&](int32_t result) { return gated ? result == VM_UNAVAILABLE : result != VM_COMPLETE && result != VM_PENDING; };
    const auto empty = [&](int32_t count) { return gated ? count == -1 : count <= 0; };

    api.tick();
    CHECK(api.capabilities() == 0u);
    CHECK(api.retired_pending() == 0);
    CHECK(api.last_error() != nullptr);
    for (int32_t kind = VM_SPAWN_PED; kind <= VM_SPAWN_OBJECT; ++kind) {
        const vm_spawn_request request{0x1234u, 1.0f, 2.0f, 3.0f, 0.0f, kind, 1, 0, 0u};
        ticket = 99;
        CHECK(none(api.spawn(&request, &ticket)));
        CHECK(ticket == 0u);
    }
    CHECK(none(api.give_item(&handle, 5u, 1, 0, &ticket)));
    CHECK(none(api.weapon_object(5u, 0, 0, 0, 0, &ticket)));
    CHECK(none(api.poll(1u, &out)));
    CHECK(out.lo == 0u && out.hi == 0u);
    api.retire(1u);
    CHECK(none(api.entity_handle(0x10000u, &out)));
    CHECK(none(api.weapon_acquire(&handle, 5u, 10u)));
    CHECK(none(api.reset_flags(&handle, 15u)));
    CHECK(none(api.move_rate(&handle, 2.0f, 1)));
    CHECK(none(api.clear_ped_lock(&handle, 0, 0, 0, 0, 1)));
    // These three are host natives in upstream, with no game code to check: past the gate they only
    // have to return.
    const int32_t visible = api.set_visible(&handle, 0);
    CHECK(!gated || visible == VM_UNAVAILABLE);
    const int32_t paused = api.set_clock_paused(1);
    CHECK(!gated || paused == VM_UNAVAILABLE);
    int64_t fits = 7;
    const int32_t bank = api.bank_credit(100, &fits);
    CHECK(gated ? bank == -1 : bank != 0);
    CHECK(fits == 0);
    CHECK(api.fast_run(1, 1, 3.0f) == 0);
    CHECK(api.fast_run(0, 0, 1.0f) == 0);
    CHECK(api.first_person_supported() == 0);
    api.first_person_tick(1, 0, 1.0);
    api.first_person_tick(0, 0, 2.0);
    CHECK(api.first_person_busy() == 0);
    CHECK(api.first_person_status(1, 0, 0) != nullptr);
    CHECK(none(api.dress_items(&handle, values, 4)));
    CHECK(none(api.remove_categories(&handle, values, 4)));
    vm_strip_result strip{};
    strip.base_parts_applied = 9u;
    const int32_t stripped = api.strip_outfit(&handle, 5u, 1, &strip);
    CHECK(!gated || stripped == VM_UNAVAILABLE);
    CHECK(strip.base_parts_applied == 0u);
    CHECK(strip.request_pending == 0);
    CHECK(empty(api.outfit_items(&handle, values, 4)));
    CHECK(none(api.read_plate(&handle, text, sizeof(text))));
    CHECK(text[0] == '\0');
    CHECK(none(api.set_plate(&handle, "TEST", text, sizeof(text))));
    uint32_t part = 9;
    CHECK(none(api.mod_part(&handle, 5u, &part)));
    CHECK(part == 0u);
    uint32_t kit = 7u, preset = 7u;
    CHECK(empty(api.vehicle_mods(&handle, values, 4, &part, &kit, &preset)));
    CHECK(part == 0u && kit == 0u && preset == 0u);
    CHECK(empty(api.light_groups(values, 4)));
    CHECK(empty(api.remove_trackers(&handle)));
    vm_vehicle_preset presets[2]{};
    CHECK(empty(api.vehicle_presets(&handle, presets, 2)));
    CHECK(empty(api.vehicle_presets(nullptr, presets, 2)));
    const vm_stance stance{10, 10, 1.0f, 1.0f, 5, 5};
    const int32_t applied = api.stance_apply(&handle, &stance);
    CHECK(gated ? applied == -1 : applied != 0);
    const int32_t restored = api.stance_restore();
    CHECK(!gated || restored == VM_UNAVAILABLE);
    CHECK(none(api.clear_reset_flags(&handle, 15u)));
    CHECK(none(api.personality_override(&handle, 5u)));
    CHECK(none(api.ensure_base_parts(&handle, 1, 1)));
    vm_weapon_info info{};
    info.weapon_key = 7u;
    vm_weapon_mod mods[2]{};
    CHECK(empty(api.weapon_customizer(&handle, &info, mods, 2)));
    CHECK(info.weapon_key == 0u && info.has_weapon == 0);
    vm_attachment attachments[2]{};
    CHECK(empty(api.capture_attachments(&handle, 5u, 1, attachments, 2)));
    const vm_guid item{5, 6};
    vm_guid guid{7, 8};
    CHECK(none(api.weapon_guid(&handle, 1, 5u, 1, &guid)));
    CHECK(guid.lo == 0u && guid.hi == 0u);
    uint32_t receiver = 9u;
    int32_t flag = 9;
    // Past the gate upstream falls back to the weapon itself when it finds no receiver child.
    const int32_t parented = api.attach_parent(1, &item, 5u, &guid, &receiver, &flag);
    CHECK(gated ? parented == VM_UNAVAILABLE && guid.lo == 0u
                : parented == VM_COMPLETE && guid.lo == item.lo && guid.hi == item.hi);
    CHECK(receiver == 0u && flag == 0);
    CHECK(none(api.find_child(1, &item, 5u, &guid, &flag)));
    CHECK(none(api.attachment_add(&handle, &item, 5u, 0u)));
    CHECK(none(api.equip_item(1, &item, 1, VM_ATTACH_REASON)));
    CHECK(none(api.weapon_components(&handle, 1, &item, 1, 1, values, 4)));
    CHECK(none(api.weapon_components(&handle, 1, &item, 1, 0, values, 4)));
    vm_model models[2]{};
    CHECK(empty(api.loaded_models(VM_SPAWN_PED, models, 2)));
    CHECK(empty(api.loaded_models(VM_SPAWN_OBJECT, models, 2)));
    CHECK(api.pick_ped_model(0u) == 0u);
}

// vm_entity_handle runs the game's GUID function only on an occupied slot. A counter stands in for it.
void pool_slots(const Api& api, const vise_host_api_v1& host) {
    constexpr uint64_t size = 0x0AC00000u;
    constexpr size_t kRvaEntityToGuid = 0x002A6520u, kRvaPedPool = 0x0ABB6918u, kRvaVehiclePool = 0x0ABBE8C8u;
    struct Pool {
        uintptr_t storage;
        uint32_t stride, capacity, used, reserved;
        uintptr_t pages;
        uint64_t free_head;
        uintptr_t slots;
        uint32_t mask, padding;
    };
    static uint32_t calls = 0;
    static unsigned char peds[2 * 0x100], vehicles[3 * 0x100];
    static uint32_t ped_slots[2] = {0xFFu, 0u};
    static uint32_t vehicle_slots[3] = {0u, 0x1FFFFu, 0u};
    static Pool ped_pool{reinterpret_cast<uintptr_t>(peds), 0x100u, 2u, 0, 0, 0, 0,
                         reinterpret_cast<uintptr_t>(ped_slots), 0xFFu, 0};
    static Pool vehicle_pool{reinterpret_cast<uintptr_t>(vehicles), 0x100u, 3u, 0, 0, 0, 0,
                             reinterpret_cast<uintptr_t>(vehicle_slots), 0x1FFFFu, 0};
    vehicles[0x30] = 2;         // slot 0: a vehicle
    vehicles[0x100 + 0x30] = 2; // slot 1: free
    vehicles[0x200 + 0x30] = 0; // slot 2: not a vehicle

    auto* memory = static_cast<unsigned char*>(
        VirtualAlloc(nullptr, size, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE));
    CHECK(memory != nullptr);
    if (memory == nullptr) return;
    *reinterpret_cast<Pool**>(memory + kRvaPedPool) = &ped_pool;
    *reinterpret_cast<Pool**>(memory + kRvaVehiclePool) = &vehicle_pool;
    // mov rax, &calls; inc dword [rax]; ret
    unsigned char code[] = {0x48, 0xB8, 0, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0x00, 0xC3};
    const uint32_t* counter = &calls;
    std::memcpy(code + 2, &counter, sizeof(counter));
    std::memcpy(memory + kRvaEntityToGuid, code, sizeof(code));
    DWORD old = 0;
    CHECK(VirtualProtect(memory + (kRvaEntityToGuid & ~size_t{0xFFF}), 0x1000, PAGE_EXECUTE_READ, &old) != 0);

    image = {0x6AF783D4u, reinterpret_cast<uint64_t>(memory), size, VISE_OK};
    CHECK(api.init(&host) == 1);
    vm_handle out{};
    const auto ran = [&](const unsigned char* entity) {
        const uint32_t before = calls;
        CHECK(api.entity_handle(reinterpret_cast<uintptr_t>(entity), &out) == VM_FAILED);
        return calls != before;
    };
    CHECK(ran(peds));
    CHECK(!ran(peds + 0x100));
    CHECK(ran(vehicles));
    CHECK(!ran(vehicles + 0x100));
    CHECK(!ran(vehicles + 0x200));
    // The image stays mapped: the helper keeps its address after shutdown.
}

bool load(const char* path, HMODULE& module, Api& api) {
    module = LoadLibraryA(path);
    if (module == nullptr) return false;
    bool ok = true;
#define RESOLVE(name)                                                                      \
    api.name = reinterpret_cast<decltype(api.name)>(                                       \
        reinterpret_cast<void*>(GetProcAddress(module, "vm_" #name)));                     \
    if (api.name == nullptr) {                                                             \
        std::printf("missing export vm_" #name "\n");                                      \
        ok = false;                                                                        \
    }
    EXPORTS(RESOLVE)
#undef RESOLVE
    return ok;
}

} // namespace

int main(int argc, char** argv) {
    HMODULE module = nullptr;
    Api api;
    if (argc != 2 || !load(argv[1], module, api)) {
        std::printf("cannot load the helper\n");
        return 1;
    }
    vise_host_api_v1 host{};
    host.size = sizeof(host);
    host.abi_major = VISE_ABI_MAJOR;
    host.abi_minor = VISE_ABI_MINOR;
    host.target_image = target_image;
    host.query_capability = query_capability;
    host.invoke_native = invoke_native;

    CHECK(api.abi_version() == VM_ABI_VERSION);

    phase = "before init";
    exercise(api, true);
    CHECK(api.init(nullptr) == 0);

    phase = "no target image";
    image.status = VISE_ERR_UNAVAILABLE;
    CHECK(api.init(&host) == 0);
    exercise(api, true);

    // VISE 1.0.0 is too old; 1.1.0 and newer pass the host check.
    phase = "old host";
    image = {0x6AF783D4u, 0x10000u, 0x0AC00000u, VISE_OK};
    host.abi_minor = 9;
    CHECK(api.init(&host) == 0);
    host.abi_minor = VISE_ABI_MINOR;

    // This process's own image is not the game.
    phase = "other executable";
    image = {0x12345678u, reinterpret_cast<uint64_t>(GetModuleHandleA(nullptr)), 0x200000u, VISE_OK};
    CHECK(api.init(&host) == 0);
    exercise(api, true);
    CHECK(natives_invoked == 0);

    // The right version stamp over memory that is not the game: the byte and page checks must hold.
    constexpr uint64_t size = 0x0AC00000u;
    constexpr size_t kRvaClockPaused = 0x092E0031u;
    for (const DWORD type : {static_cast<DWORD>(MEM_RESERVE), static_cast<DWORD>(MEM_RESERVE | MEM_COMMIT)}) {
        phase = type == MEM_RESERVE ? "impostor, unmapped" : "impostor, zeroed";
        auto* memory = static_cast<unsigned char*>(
            VirtualAlloc(nullptr, size, type, type == MEM_RESERVE ? PAGE_NOACCESS : PAGE_READWRITE));
        CHECK(memory != nullptr);
        image = {0x6AF783D4u, reinterpret_cast<uint64_t>(memory), size, VISE_OK};
        host.abi_minor = 10; // VISE 1.1.0
        CHECK(api.init(&host) == 1);
        host.abi_minor = VISE_ABI_MINOR;
        CHECK(api.init(&host) == 1);
        exercise(api, false);
        api.shutdown(1);
        if (type != MEM_RESERVE) {
            size_t changed = 0;
            for (size_t i = 0; i < size; ++i) {
                // Upstream writes the clock-pause byte directly when there is no script handler.
                if (memory[i] == 0 || i == kRvaClockPaused) continue;
                ++changed;
            }
            CHECK(changed == 0);
        }
        VirtualFree(memory, 0, MEM_RELEASE);
    }

    phase = "after shutdown";
    exercise(api, true);

    // Off the script tick, or after a quarantine: the host table may be gone, and must not be read.
    phase = "shutdown without a host";
    {
        auto* memory = static_cast<unsigned char*>(VirtualAlloc(nullptr, size, MEM_RESERVE, PAGE_NOACCESS));
        auto* table = static_cast<vise_host_api_v1*>(
            VirtualAlloc(nullptr, sizeof(host), MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE));
        CHECK(memory != nullptr && table != nullptr);
        image = {0x6AF783D4u, reinterpret_cast<uint64_t>(memory), size, VISE_OK};
        *table = host;
        CHECK(api.init(table) == 1);
        const int queries = capability_queries, natives = natives_invoked;
        DWORD old = 0;
        CHECK(VirtualProtect(table, sizeof(host), PAGE_NOACCESS, &old) != 0);
        api.shutdown(0);
        CHECK(capability_queries == queries && natives_invoked == natives);
        exercise(api, true);
        VirtualFree(table, 0, MEM_RELEASE);
        VirtualFree(memory, 0, MEM_RELEASE);
    }

    phase = "pool slots";
    pool_slots(api, host);
    api.shutdown(1);
    CHECK(FreeLibrary(module) != 0);
    CHECK(load(argv[1], module, api));
    exercise(api, true);

    std::printf("%s: %d failures, %d natives reached the fake host\n", failures ? "FAILED" : "ok",
                failures, natives_invoked);
    return failures == 0 ? 0 : 1;
}
