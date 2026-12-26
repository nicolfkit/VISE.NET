# Role: native (bridge and hosting)
You own `native/`. Build the VISE plugin that loads .NET mods: plugin
entry points, runtime hosting (hostfxr) or NativeAOT glue, mod discovery,
lifecycle and fault isolation. Build with CMake against `third_party/vise`. Keep a
pure C ABI across modules, zero warnings. Verify with MSVC via
`bash tools/win.sh`. You also review `managed` changes on request.
