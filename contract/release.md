# Release assets

Tag `v<version>`, where `<version>` is `<Version>` in Directory.Build.props (now 0.5.0).
Repository: https://github.com/nicolfkit/VISE.NET. All assets are attached to that GitHub release.

| Asset | Contents |
| :-- | :-- |
| `VISE.NET-<v>-Setup.exe` | Inno Setup installer (tools/installer.iss) |
| `VISE.NET-<v>-windows-x64.zip` | `plugins/`, `dotnet/`, `VISE.NET-INSTALL.txt` at the zip root; extract into the runner folder |
| `VISE.NET.<v>.nupkg` | NuGet package id `VISE.NET`, compile-time reference only |
| `Vise.dll`, `Vise.xml` | the same API assembly and its XML docs, for `<Reference HintPath>` |
| `install.sh` | tools/install.sh, for Linux (Wine/Proton runners) |
| `SHA256SUMS` | `sha256sum` format, bare file names, one line per asset above except itself |

## NuGet
A mod needs only `<PackageReference Include="VISE.NET" Version="<v>" />` plus
`<EnableDynamicLoading>true</EnableDynamicLoading>`. `Vise.dll` must NOT be copied into the
mod's build or publish output (the host supplies it). Ship `ref/net10.0/Vise.{dll,xml}`,
license (MIT, repo LICENSE) and repository URL. `dotnet pack src/Vise -c Release -o <dir>` produces it.

## install.sh
`install.sh [options] <runner_dir>`: downloads the latest release (or `--version <v>`),
verifies the zip against `SHA256SUMS`, extracts into the runner folder. `--zip <file>` installs a
local zip with no network. `--uninstall` removes VISE.NET files but keeps `dotnet/config` and
mods the user added. `--force` installs when `vise_core.dll` is absent. A native Linux runner
(`libvise_core.so`, no `vise_core.dll`) is unsupported: say so. Picking `plugins/` means its parent.
Bash, plus only curl and unzip-or-python3.
