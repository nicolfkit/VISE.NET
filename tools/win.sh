#!/usr/bin/env bash
# Mirror the working tree to a Windows-local folder and run a command there inside
# the VS 2022 x64 developer environment (cl, cmake, ninja, ctest, Windows dotnet).
#   bash tools/win.sh cmake -S . -B build/win -G Ninja
# The mirror is disposable: edit files in WSL only. build/ survives between runs.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
WIN_MIRROR="${VISE_WIN_MIRROR:-$(wslpath "$(cd /mnt/c && cmd.exe /c 'echo %LOCALAPPDATA%' 2>/dev/null | tr -d '\r')")/VISE.NET-build}"
mkdir -p "$WIN_MIRROR"
exec 9>"$WIN_MIRROR.lock"; flock 9   # one Windows build at a time
# the marker proves this folder is ours; written before anything can fail
if [ -n "$(ls -A "$WIN_MIRROR" 2>/dev/null)" ] && [ ! -e "$WIN_MIRROR/.vise-mirror" ]; then
  echo "refusing to clean $WIN_MIRROR: not a mirror made by this script" >&2; exit 1
fi
touch "$WIN_MIRROR/.vise-mirror"
# tar, not rsync, so nothing extra is needed; drop sources deleted in WSL first
find "$WIN_MIRROR" -mindepth 1 -maxdepth 1 ! -name build ! -name .vise-mirror -exec rm -rf {} +
# Codex's sandbox creates and removes .agents/.aws/.codex while it runs. Other
# panes may also be editing, so tar status 1 ("file changed") is not fatal.
tar -C "$ROOT" --exclude=./.git --exclude=./.tools --exclude=./build --exclude=./dist \
    --exclude=./.agents --exclude=./.aws --exclude=./.codex \
    --exclude=bin --exclude=obj -cf - . | tar -C "$WIN_MIRROR" --no-same-owner -xf - \
  || { st=("${PIPESTATUS[@]}"); [ "${st[0]}" -le 1 ] && [ "${st[1]}" -eq 0 ]; }
printf '@echo off\r\ncall "C:\\Program Files (x86)\\Microsoft Visual Studio\\2022\\BuildTools\\VC\\Auxiliary\\Build\\vcvars64.bat" >nul\r\nset DOTNET_CLI_TELEMETRY_OPTOUT=1\r\nset DOTNET_GENERATE_ASPNET_CERTIFICATE=false\r\nset DOTNET_NOLOGO=1\r\nset "PATH=C:\\Program Files\\dotnet;C:\\Program Files\\CMake\\bin;%%LOCALAPPDATA%%\\Microsoft\\WinGet\\Links;%%PATH%%;C:\\Program Files (x86)\\Microsoft Visual Studio\\Installer"\r\ncd /d "%%~dp0"\r\n%s\r\n' "$*" > "$WIN_MIRROR/_run.cmd"
cd "$WIN_MIRROR" && /mnt/c/Windows/System32/cmd.exe /c _run.cmd
