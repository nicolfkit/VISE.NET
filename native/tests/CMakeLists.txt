find_program(VISE_DOTNET_EXE dotnet REQUIRED)

set(stub_out "${CMAKE_CURRENT_BINARY_DIR}/stub")
add_custom_target(vise-host-stub ALL
    COMMAND "${VISE_DOTNET_EXE}" build "${CMAKE_CURRENT_SOURCE_DIR}/stub/Vise.Host.csproj"
            -c Release -o "${stub_out}" -nologo -warnaserror
    VERBATIM)

add_executable(host_test host_test.cpp)
target_include_directories(host_test PRIVATE ${vise_includes})
vise_strict(host_test)
add_dependencies(host_test vise-dotnet vise-host-stub)

foreach(scenario ok hot private empty-private missing-host no-runtime bad-config managed-fail
        managed-fail-subscribed large reinit abi)
    add_test(NAME host.${scenario}
        COMMAND host_test "$<TARGET_FILE:vise-dotnet>" "${stub_out}"
                "${CMAKE_CURRENT_BINARY_DIR}/run" ${scenario})
endforeach()

# vise_core.dll stand-in for the mod manager's input capture.
add_library(fake_core MODULE fake_core.cpp)
set_target_properties(fake_core PROPERTIES PREFIX "" OUTPUT_NAME vise_core)
vise_strict(fake_core)
add_dependencies(host_test fake_core)

# End to end against the real managed build, when its output folders are given.
if(VISE_DOTNET_REAL_HOST_DIR AND VISE_DOTNET_REAL_MOD_DIR)
    add_test(NAME host.real
        COMMAND host_test "$<TARGET_FILE:vise-dotnet>" "${VISE_DOTNET_REAL_HOST_DIR}"
                "${CMAKE_CURRENT_BINARY_DIR}/run" real "${VISE_DOTNET_REAL_MOD_DIR}")
    add_test(NAME host.real-reinit
        COMMAND host_test "$<TARGET_FILE:vise-dotnet>" "${VISE_DOTNET_REAL_HOST_DIR}"
                "${CMAKE_CURRENT_BINARY_DIR}/run" real-reinit "${VISE_DOTNET_REAL_MOD_DIR}")
    add_test(NAME host.menu
        COMMAND host_test "$<TARGET_FILE:vise-dotnet>" "${VISE_DOTNET_REAL_HOST_DIR}"
                "${CMAKE_CURRENT_BINARY_DIR}/run" menu "${VISE_DOTNET_REAL_MOD_DIR}"
                "$<TARGET_FILE:fake_core>")
endif()
