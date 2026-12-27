#!/usr/bin/env bash
# Build the Windows x64 installer and zip:
#   dist/VISE.NET-<version>-Setup.exe
#   dist/VISE.NET-<version>-windows-x64.zip  (extract next to VISE's plugins/)
# Needs the Windows toolchain used by tools/win.sh, and Inno Setup 6
# (winget install JRSoftware.InnoSetup).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/Directory.Build.props")"
NAME="VISE.NET-$VERSION-windows-x64"
MIRROR="${VISE_WIN_MIRROR:-$(wslpath "$(cd /mnt/c && cmd.exe /c 'echo %LOCALAPPDATA%' 2>/dev/null | tr -d '\r')")/VISE.NET-build}"
DOTNET_WIN="/mnt/c/Program Files/dotnet"
export VISE_WIN_MIRROR="$MIRROR"

bash "$ROOT/tools/win.sh" 'dotnet publish src\Vise.Host -c Release -o build\pkg-host && dotnet publish samples\HelloMod -c Release -o build\pkg-mod && dotnet publish src\Vise.Menu -c Release -o build\pkg-menu && cmake -S native -B build\pkg --fresh -G Ninja -DCMAKE_BUILD_TYPE=Release -DBUILD_TESTING=OFF && cmake --build build\pkg --target vise-dotnet vise-menu-native'

stage="$MIRROR/build/stage"
rm -rf "$stage"
mkdir -p "$stage/plugins" "$stage/dotnet/host" "$stage/dotnet/mods/HelloMod" "$stage/dotnet/mods/ViseMenu" "$stage/dotnet/runtime"
cp "$(find "$MIRROR/build/pkg" -name vise-dotnet.asi)" "$stage/plugins/"
cp "$MIRROR"/build/pkg-host/{Vise.dll,Vise.Manager.dll,Vise.Host.dll,Vise.Host.deps.json,Vise.Host.runtimeconfig.json} "$stage/dotnet/host/"
cp "$MIRROR"/build/pkg-mod/HelloMod.{dll,deps.json} "$stage/dotnet/mods/HelloMod/"
cp "$MIRROR"/build/pkg-menu/ViseMenu.{dll,deps.json} "$stage/dotnet/mods/ViseMenu/"
cp "$ROOT/src/Vise.Menu/NOTICES.md" "$stage/dotnet/mods/ViseMenu/"
cp "$(find "$MIRROR/build/pkg" -name vise-menu-native.dll)" "$stage/dotnet/mods/ViseMenu/"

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
  "Requires VISE 1.0.0 or newer (header checked up to 1.1.0) in your runner folder." \
  "1. Close the game." \
  "2. Extract this zip into the runner folder: the one holding the runner .exe," \
  "   vise_core.dll and plugins/." \
  "3. Launch, then check vise.log for: [HelloMod] Hello from .NET!" "" \
  "Your own mods go in dotnet/mods/<Name>/<Name>.dll." \
  "Uninstall: delete plugins/vise-dotnet.asi and the dotnet folder." > "$stage/VISE.NET-INSTALL.txt"

mkdir -p "$ROOT/dist"
rm -f "$ROOT/dist/$NAME.zip"
(cd "$stage" && "/mnt/c/Program Files/CMake/bin/cmake.exe" -E tar cf "../$NAME.zip" --format=zip -- plugins dotnet VISE.NET-INSTALL.txt)
cp "$MIRROR/build/$NAME.zip" "$ROOT/dist/"
echo "dist/$NAME.zip"

iscc="${ISCC:-$(wslpath "$(cd /mnt/c && cmd.exe /c 'echo %LOCALAPPDATA%' 2>/dev/null | tr -d '\r')")/Programs/Inno Setup 6/ISCC.exe}"
cp "$ROOT/tools/installer.iss" "$MIRROR/build/installer.iss"
(cd "$MIRROR/build" && "$iscc" /Q "/DVersion=$VERSION" /DStage=stage /DOutput=. installer.iss)
cp "$MIRROR/build/VISE.NET-$VERSION-Setup.exe" "$ROOT/dist/"
echo "dist/VISE.NET-$VERSION-Setup.exe"
