# Contract

`vise_dotnet_boot.h` is the only native/managed boundary we define. Everything
else is `third_party/vise/vise.h`, which managed code calls directly.

C# side, public so tests can check layout against the headers: namespace
`Vise.Interop` in `Vise.dll`, blittable structs `StrView`, `Handle`,
`HostApiV1`, `NativeCtxV1`, `TargetImageInfoV1`, `BootV1`, `ManagedV1`, with
fields in C declaration order, named in PascalCase (`abi_major` -> `AbiMajor`).
`HostApiV1` covers the whole ABI 1.10 table; slots not yet used may be `nint`.

The host registers with no plugin of its own beyond vise-dotnet: all mods share
its registrations, so `Vise.Host` isolates faults per mod itself.
