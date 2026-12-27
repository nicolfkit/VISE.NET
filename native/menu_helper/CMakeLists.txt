# vise-menu-native.dll: upstream VISE Menu's guarded game calls behind a C API, loaded by ViseMenu.dll.
set(upstream "${CMAKE_CURRENT_SOURCE_DIR}/upstream")

add_library(vise-menu-native SHARED
    src/helper.cpp
    src/runtime.cpp
    "${upstream}/plugins/scarlett_image.cpp"
    "${upstream}/plugins/vise-menu/src/vehicle_handling.cpp")
target_include_directories(vise-menu-native PRIVATE
    include src
    "${CMAKE_CURRENT_SOURCE_DIR}/../../third_party/vise")
# Vendored code keeps its own warning level.
target_include_directories(vise-menu-native SYSTEM PRIVATE
    "${upstream}/plugins"
    "${upstream}/plugins/vise-menu/src"
    "${upstream}/sdk/include")
target_compile_options(vise-menu-native PRIVATE /WX /utf-8 /EHsc /external:W0)
set_source_files_properties(src/helper.cpp src/runtime.cpp PROPERTIES COMPILE_OPTIONS "/W4;/permissive-")
set_source_files_properties(
    "${upstream}/plugins/scarlett_image.cpp" "${upstream}/plugins/vise-menu/src/vehicle_handling.cpp"
    PROPERTIES COMPILE_OPTIONS "/W3")
target_compile_definitions(vise-menu-native PRIVATE UNICODE _UNICODE NOMINMAX WIN32_LEAN_AND_MEAN)
target_link_options(vise-menu-native PRIVATE /WX)

# Proves every export is inert outside the game. BUILD_TESTING is set by include(CTest) in the parent.
if(BUILD_TESTING)
    add_executable(menu_native_test test/menu_native_test.cpp)
    target_include_directories(menu_native_test PRIVATE include "${CMAKE_CURRENT_SOURCE_DIR}/../../third_party/vise")
    vise_strict(menu_native_test)
    add_dependencies(menu_native_test vise-menu-native)
    add_test(NAME menu.native COMMAND menu_native_test "$<TARGET_FILE:vise-menu-native>")
endif()
