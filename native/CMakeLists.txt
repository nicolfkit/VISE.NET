cmake_minimum_required(VERSION 3.24)
project(vise_dotnet_native LANGUAGES CXX)

if(NOT WIN32 OR NOT CMAKE_SIZEOF_VOID_P EQUAL 8)
    message(FATAL_ERROR "vise-dotnet.asi is Windows x64 only for now")
endif()

# The one <Version> of the managed build, for the plugin info too.
set(version_file "${CMAKE_CURRENT_SOURCE_DIR}/../Directory.Build.props")
set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS "${version_file}")
file(STRINGS "${version_file}" version_line REGEX "<Version>[^<]+</Version>")
if(NOT version_line MATCHES "<Version>([^<\"]+)</Version>")
    message(FATAL_ERROR "no <Version> in ${version_file}")
endif()
set(VISE_DOTNET_VERSION "${CMAKE_MATCH_1}")

# libnethost.lib ships a release static-CRT build; the plugin also must not
# depend on the VC++ redistributable.
set(CMAKE_MSVC_RUNTIME_LIBRARY MultiThreaded)
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# hostfxr.h, coreclr_delegates.h, nethost.h and libnethost.lib from the SDK.
if(NOT VISE_DOTNET_HOST_PACK_DIR)
    if(DEFINED ENV{DOTNET_ROOT})
        file(TO_CMAKE_PATH "$ENV{DOTNET_ROOT}" dotnet_root)
    else()
        file(TO_CMAKE_PATH "$ENV{ProgramFiles}/dotnet" dotnet_root)
    endif()
    file(GLOB packs "${dotnet_root}/packs/Microsoft.NETCore.App.Host.win-x64/10.*/runtimes/win-x64/native")
    if(NOT packs)
        message(FATAL_ERROR ".NET 10 host pack not found; set VISE_DOTNET_HOST_PACK_DIR")
    endif()
    list(SORT packs COMPARE NATURAL ORDER DESCENDING)
    list(GET packs 0 pack)
    set(VISE_DOTNET_HOST_PACK_DIR "${pack}" CACHE PATH "Directory with hostfxr.h and libnethost.lib")
endif()

set(vise_includes
    "${CMAKE_CURRENT_SOURCE_DIR}/../third_party/vise"
    "${CMAKE_CURRENT_SOURCE_DIR}/../contract")

function(vise_strict target)
    target_compile_options(${target} PRIVATE /W4 /WX /permissive- /utf-8 /EHsc)
    target_link_options(${target} PRIVATE /WX)
    target_compile_definitions(${target} PRIVATE UNICODE _UNICODE NOMINMAX WIN32_LEAN_AND_MEAN)
endfunction()

add_library(vise-dotnet MODULE src/plugin.cpp src/events.cpp)
target_compile_definitions(vise-dotnet PRIVATE VISE_DOTNET_VERSION="${VISE_DOTNET_VERSION}")
set_target_properties(vise-dotnet PROPERTIES PREFIX "" SUFFIX ".asi")
target_include_directories(vise-dotnet PRIVATE ${vise_includes})
target_include_directories(vise-dotnet SYSTEM PRIVATE "${VISE_DOTNET_HOST_PACK_DIR}")
target_compile_definitions(vise-dotnet PRIVATE NETHOST_USE_AS_STATIC)
target_link_libraries(vise-dotnet PRIVATE "${VISE_DOTNET_HOST_PACK_DIR}/libnethost.lib" advapi32)
vise_strict(vise-dotnet)
# Microsoft ships libnethost.lib without its PDB.
target_link_options(vise-dotnet PRIVATE /IGNORE:4099)

include(CTest)
add_subdirectory(menu_helper)
if(BUILD_TESTING)
    add_subdirectory(tests)
endif()
