// Upstream's runtime, compiled unchanged. It is included rather than compiled on its own so that
// one adapter can reach its file-local pool-to-handle helpers.
#pragma warning(push, 3)
#include "scarlett_runtime.cpp"
#pragma warning(pop)

#include "runtime.hpp"

namespace vise_menu_native {

// Same checks as upstream's pool scans, for one entry given by address.
bool entity_handle(uintptr_t address, vise::NativeHandle& out) noexcept {
    using namespace vise_menu::scarlett;
    const uintptr_t base = game_image_base();
    if (base == 0u || !is_exec_rva(kRvaEntityToGuid)) {
        return false;
    }
    bool (*const readers[])(uintptr_t, RawVehiclePool&) noexcept = {
        read_raw_ped_pool, read_raw_vehicle_pool, read_raw_object_pool};
    for (const auto read : readers) {
        RawVehiclePool pool{};
        if (!read(base, pool) || pool.stride == 0u || address < pool.storage) {
            continue;
        }
        const uintptr_t offset = address - pool.storage;
        const size_t index = offset / pool.stride;
        uint32_t state = 0u;
        if (offset % pool.stride != 0u || index >= pool.capacity ||
            !safe_read(pool.slots + index * sizeof(uint32_t), state)) {
            continue;
        }
        // The game function must not run on a free slot. Same test as upstream's scans.
        const bool vehicle = read == read_raw_vehicle_pool;
        uint8_t type = 0u;
        if (((state & pool.mask) == pool.mask) == vehicle ||
            (vehicle && (!safe_read(address + 0x30u, type) || type != 2u))) {
            return false;
        }
        ReadableRegionCache storage{};
        ReadableRegionCache vtable{};
        ReadableRegionCache slots{};
        const auto guid = seh_entity_to_guid(base, address);
        if (!pool_entity_guid_ready_for_exists_cached(base, address, guid, pool.slots, index, state,
                                                      storage, vtable, slots)) {
            return false;
        }
        out = guid;
        return true;
    }
    return false;
}

} // namespace vise_menu_native
