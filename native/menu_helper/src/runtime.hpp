#pragma once
#include <cstdint>
#include <vise.hpp>

namespace vise_menu_native {
bool entity_handle(uintptr_t address, vise::NativeHandle& out) noexcept;
}
