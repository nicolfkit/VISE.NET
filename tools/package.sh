#!/usr/bin/env bash
# Build every release asset of contract/release.md into dist/:
#   VISE.NET-<version>-Setup.exe, VISE.NET-<version>-windows-x64.zip (extract next to VISE's plugins/),
#   VISE.NET.<version>.nupkg, Vise.dll, Vise.xml, install.sh and SHA256SUMS.
# Runs from WSL (building through tools/win.sh) or natively on Windows under Git Bash, with the MSVC
# toolchain, CMake, the .NET 10 SDK and Inno Setup 6 (winget install JRSoftware.InnoSetup).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/Directory.Build.props")"
NAME="VISE.NET-$VERSION-windows-x64"

publish='dotnet publish src/Vise.Host -c Release -o build/pkg-host && dotnet publish samples/HelloMod -c Release -o build/pkg-mod && dotnet publish src/Vise.Menu -c Release -o build/pkg-menu && dotnet pack src/Vise -c Release -o build/pkg-nuget'
configure='cmake -S native -B build/pkg --fresh -DCMAKE_BUILD_TYPE=Release -DBUILD_TESTING=OFF'
compile='cmake --build build/pkg --config Release --target vise-dotnet vise-menu-native'

case "$(uname -s)" in
  MINGW* | MSYS*)
    # Native programs get C:/ paths. CMake picks the installed Visual Studio itself.
    ROOT="$(cygpath -m "$ROOT")"
    WORK="$ROOT"
    mkdir -p "$WORK/build"
    rm -rf "$WORK/build/pkg-nuget"
    (cd "$ROOT" && eval "$publish" && eval "$configure -A x64" && eval "$compile")
    DOTNET_WIN="$(cygpath -m "$(dirname "$(command -v dotnet)")")"
    CMAKE=cmake
    iscc_dirs=("$(cygpath -m "${LOCALAPPDATA:?}")/Programs" "C:/Program Files (x86)" "C:/Program Files")
    ;;
  *)
    command -v wslpath >/dev/null || { echo "package.sh needs WSL or Git Bash on Windows" >&2; exit 1; }
    LOCAL="$(wslpath "$(cd /mnt/c && cmd.exe /c 'echo %LOCALAPPDATA%' 2>/dev/null | tr -d '\r')")"
    export VISE_WIN_MIRROR="${VISE_WIN_MIRROR:-$LOCAL/VISE.NET-build}"
    WORK="$VISE_WIN_MIRROR"
    rm -rf "$WORK/build/pkg-nuget"
    bash "$ROOT/tools/win.sh" "$publish && $configure -G Ninja && $compile"
    DOTNET_WIN="/mnt/c/Program Files/dotnet"
    CMAKE="/mnt/c/Program Files/CMake/bin/cmake.exe"
    iscc_dirs=("$LOCAL/Programs" "/mnt/c/Program Files (x86)" "/mnt/c/Program Files")
    ;;
esac

stage="$WORK/build/stage"
rm -rf "$stage"
mkdir -p "$stage/plugins" "$stage/dotnet/host" "$stage/dotnet/mods/HelloMod" "$stage/dotnet/mods/ViseMenu" "$stage/dotnet/runtime"
cp "$(find "$WORK/build/pkg" -name vise-dotnet.asi)" "$stage/plugins/"
cp "$WORK"/build/pkg-host/{Vise.dll,Vise.Manager.dll,Vise.Host.dll,Vise.Host.deps.json,Vise.Host.runtimeconfig.json} "$stage/dotnet/host/"
cp "$WORK"/build/pkg-mod/HelloMod.{dll,deps.json} "$stage/dotnet/mods/HelloMod/"
cp "$WORK"/build/pkg-menu/ViseMenu.{dll,deps.json} "$stage/dotnet/mods/ViseMenu/"
cp "$ROOT/src/Vise.Menu/NOTICES.md" "$stage/dotnet/mods/ViseMenu/"
cp "$(find "$WORK/build/pkg" -name vise-menu-native.dll)" "$stage/dotnet/mods/ViseMenu/"

# Private .NET runtime: newest installed 10.x, so the runner needs no .NET install.
runtime="$(ls "$DOTNET_WIN/shared/Microsoft.NETCore.App" | grep '^10\.' | sort -V | tail -1)"
for part in "host/fxr/$runtime" "shared/Microsoft.NETCore.App/$runtime"; do
  mkdir -p "$stage/dotnet/runtime/$part"
  cp -r "$DOTNET_WIN/$part/." "$stage/dotnet/runtime/$part/"
done
cp "$DOTNET_WIN"/{LICENSE.txt,ThirdPartyNotices.txt} "$stage/dotnet/runtime/"
cp "$ROOT/LICENSE" "$stage/dotnet/LICENSE.txt"
cp "$ROOT/llms.txt" "$stage/dotnet/llms.txt"

printf '%s\r\n' "VISE.NET $VERSION (.NET $runtime runtime included)" "" \
  "Requires VISE 1.0.0 or newer (header checked up to 1.3.0) in your runner folder." \
  "1. Close the game." \
  "2. Extract this zip into the runner folder: the one holding the runner .exe," \
  "   vise_core.dll and plugins/." \
  "3. Launch, then check vise.log for: [HelloMod] Hello from .NET!" "" \
  "Your own mods go in dotnet/mods/<Name>/<Name>.dll." \
  "Uninstall: delete plugins/vise-dotnet.asi and the dotnet folder." > "$stage/VISE.NET-INSTALL.txt"

mkdir -p "$ROOT/dist"
rm -f "$ROOT/dist/$NAME.zip"
(cd "$stage" && "$CMAKE" -E tar cf "../$NAME.zip" --format=zip -- plugins dotnet VISE.NET-INSTALL.txt)
cp "$WORK/build/$NAME.zip" "$ROOT/dist/"
echo "dist/$NAME.zip"

iscc="${ISCC:-}"
for dir in "${iscc_dirs[@]}"; do
  if [ -z "$iscc" ] && [ -x "$dir/Inno Setup 6/ISCC.exe" ]; then iscc="$dir/Inno Setup 6/ISCC.exe"; fi
done
[ -n "$iscc" ] || { echo "Inno Setup 6 not found; set ISCC to ISCC.exe" >&2; exit 1; }
cp "$ROOT/tools/installer.iss" "$WORK/build/installer.iss"
# Git Bash would rewrite the /switches into paths.
(cd "$WORK/build" && MSYS2_ARG_CONV_EXCL='*' "$iscc" /Q "/DVersion=$VERSION" /DStage=stage /DOutput=. installer.iss)
cp "$WORK/build/VISE.NET-$VERSION-Setup.exe" "$ROOT/dist/"
echo "dist/VISE.NET-$VERSION-Setup.exe"

cp "$WORK/build/pkg-nuget/VISE.NET.$VERSION.nupkg" "$ROOT/dist/"
cp "$WORK"/build/pkg-host/{Vise.dll,Vise.xml} "$ROOT/dist/"
cp "$ROOT/tools/install.sh" "$ROOT/dist/install.sh"
# Git Bash marks binary mode with '*'; the file holds bare names in the usual two-space format.
(cd "$ROOT/dist" && sha256sum "VISE.NET-$VERSION-Setup.exe" "$NAME.zip" "VISE.NET.$VERSION.nupkg" \
  Vise.dll Vise.xml install.sh | sed 's/ \*/  /' > SHA256SUMS)
echo "dist/VISE.NET.$VERSION.nupkg dist/Vise.dll dist/Vise.xml dist/install.sh dist/SHA256SUMS"
