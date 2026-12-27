#!/usr/bin/env bash
# Test tools/install.sh against local file:// release fixtures (no network).
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SCRIPT="$ROOT/tools/install.sh"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

fail()
{
    echo "FAIL $*" >&2
    exit 1
}

# Build a release zip from a staging directory using python3 (deterministic, no unzip/zip dependency).
make_zip()
{
    local src_dir="$1"
    local out_zip="$2"
    python3 -I - "$src_dir" "$out_zip" <<'PY'
import os, sys, zipfile
src, out = sys.argv[1], sys.argv[2]
os.makedirs(os.path.dirname(out), exist_ok=True)
with zipfile.ZipFile(out, "w", compression=zipfile.ZIP_DEFLATED) as zf:
    for root, dirs, files in os.walk(src):
        dirs.sort()
        files.sort()
        for name in files:
            full = os.path.join(root, name)
            rel = os.path.relpath(full, src).replace(os.sep, "/")
            zf.write(full, rel)
PY
}

# Build a fake VISE.NET release tree for a version and register it under $RELEASES/download/v<ver>.
make_release()
{
    local ver="$1"
    local rt_ver="$2"
    local extra_file="${3:-}"
    local stage="$WORK/stage-$ver"
    rm -rf "$stage"
    mkdir -p "$stage/plugins" \
        "$stage/dotnet/host" \
        "$stage/dotnet/mods/HelloMod" \
        "$stage/dotnet/mods/ViseMenu" \
        "$stage/dotnet/runtime/host/fxr/$rt_ver" \
        "$stage/dotnet/runtime/shared/Microsoft.NETCore.App/$rt_ver"

    printf 'asi-%s\n' "$ver" > "$stage/plugins/vise-dotnet.asi"
    printf 'host-%s\n' "$ver" > "$stage/dotnet/host/Vise.Host.dll"
    printf 'vise-%s\n' "$ver" > "$stage/dotnet/host/Vise.dll"
    printf 'hello-%s\n' "$ver" > "$stage/dotnet/mods/HelloMod/HelloMod.dll"
    printf 'menu-%s\n' "$ver" > "$stage/dotnet/mods/ViseMenu/ViseMenu.dll"
    printf 'fxr-%s\n' "$rt_ver" > "$stage/dotnet/runtime/host/fxr/$rt_ver/hostfxr.dll"
    printf 'core-%s\n' "$rt_ver" > "$stage/dotnet/runtime/shared/Microsoft.NETCore.App/$rt_ver/coreclr.dll"
    printf 'license-%s\n' "$ver" > "$stage/dotnet/LICENSE.txt"
    printf 'install-%s\n' "$ver" > "$stage/VISE.NET-INSTALL.txt"
    if [ -n "$extra_file" ]; then
        mkdir -p "$stage/$(dirname "$extra_file")"
        printf 'extra-%s\n' "$ver" > "$stage/$extra_file"
    fi

    local rel_dir="$RELEASES/download/v$ver"
    local zip_name="VISE.NET-$ver-windows-x64.zip"
    mkdir -p "$rel_dir"
    make_zip "$stage" "$rel_dir/$zip_name"
    (cd "$rel_dir" && sha256sum "$zip_name" > SHA256SUMS)
}

run_install()
{
    local out="$1"
    shift
    set +e
    VISE_RELEASE_URL="file://$RELEASES" bash "$SCRIPT" "$@" >"$out" 2>"$out.err"
    local code=$?
    set -e
    printf '%s' "$code"
}

RELEASES="$WORK/releases"
make_release "0.4.0" "10.0.1" "dotnet/obsolete-in-0.5.txt"
make_release "0.5.0" "10.0.2" "dotnet/new-in-0.5.txt"
# Point latest/download at 0.4.0 initially.
mkdir -p "$RELEASES/latest"
cp -r "$RELEASES/download/v0.4.0" "$RELEASES/latest/download"

# ---------------------------------------------------------------------------
# 1. Fresh install (latest via file://), runner path with spaces, passed via plugins/
# ---------------------------------------------------------------------------
runner="$WORK/My Game Runner"
mkdir -p "$runner/plugins" "$runner/dotnet/config" "$runner/dotnet/mods/UserMod"
printf 'core\n' > "$runner/vise_core.dll"
printf 'other-plugin\n' > "$runner/plugins/other.asi"
printf '{"MenuKey":114}\n' > "$runner/dotnet/config/manager.json"
printf 'user-mod\n' > "$runner/dotnet/mods/UserMod/UserMod.dll"

code="$(run_install "$WORK/t1.out" "$runner/plugins/")"
[ "$code" = 0 ] || fail "install via plugins/ exited $code: $(cat "$WORK/t1.out" "$WORK/t1.out.err")"
[ "$(cat "$runner/plugins/vise-dotnet.asi")" = "asi-0.4.0" ] || fail "vise-dotnet.asi not installed in parent"
[ ! -e "$runner/plugins/plugins" ] || fail "created nested plugins/plugins folder"
[ "$(cat "$runner/dotnet/runtime/host/fxr/10.0.1/hostfxr.dll")" = "fxr-10.0.1" ] || fail "runtime missing"
[ "$(cat "$runner/dotnet/obsolete-in-0.5.txt")" = "extra-0.4.0" ] || fail "0.4.0 extra file missing"
[ -f "$runner/dotnet/.vise-dotnet-manifest" ] || fail "manifest missing"
[ "$(cat "$runner/plugins/other.asi")" = "other-plugin" ] || fail "clobbered other.asi"
[ "$(cat "$runner/dotnet/config/manager.json")" = '{"MenuKey":114}' ] || fail "clobbered config"
[ "$(cat "$runner/dotnet/mods/UserMod/UserMod.dll")" = "user-mod" ] || fail "clobbered UserMod"
echo "PASS install (latest, file://, spaces, plugins/ parent)"

# ---------------------------------------------------------------------------
# 2. Upgrade (0.4.0 -> 0.5.0 via --version v0.5.0, then pinned --version 0.4.0 without v),
#    removing obsolete files and keeping user files
# ---------------------------------------------------------------------------
printf 'my-notes\n' > "$runner/dotnet/mods/HelloMod/user-note.txt"
code="$(run_install "$WORK/t2.out" --version v0.5.0 "$runner")"
[ "$code" = 0 ] || fail "upgrade exited $code: $(cat "$WORK/t2.out" "$WORK/t2.out.err")"
[ "$(cat "$runner/plugins/vise-dotnet.asi")" = "asi-0.5.0" ] || fail "vise-dotnet.asi not upgraded"
[ "$(cat "$runner/dotnet/runtime/host/fxr/10.0.2/hostfxr.dll")" = "fxr-10.0.2" ] || fail "new runtime missing"
[ "$(cat "$runner/dotnet/new-in-0.5.txt")" = "extra-0.5.0" ] || fail "new 0.5.0 file missing"
[ ! -e "$runner/dotnet/obsolete-in-0.5.txt" ] || fail "obsolete 0.4.0 file was not removed on upgrade"
[ ! -e "$runner/dotnet/runtime/host/fxr/10.0.1" ] || fail "obsolete 10.0.1 runtime dir was not pruned"
[ "$(cat "$runner/dotnet/config/manager.json")" = '{"MenuKey":114}' ] || fail "upgrade clobbered config"
[ "$(cat "$runner/dotnet/mods/UserMod/UserMod.dll")" = "user-mod" ] || fail "upgrade deleted UserMod"
[ "$(cat "$runner/dotnet/mods/HelloMod/user-note.txt")" = "my-notes" ] || fail "upgrade deleted user note in HelloMod"
[ "$(cat "$runner/plugins/other.asi")" = "other-plugin" ] || fail "upgrade deleted other.asi"
# Also check --version without leading 'v'
code="$(run_install "$WORK/t2b.out" --version 0.4.0 "$runner")"
[ "$code" = 0 ] || fail "--version 0.4.0 exited $code: $(cat "$WORK/t2b.out" "$WORK/t2b.out.err")"
[ "$(cat "$runner/plugins/vise-dotnet.asi")" = "asi-0.4.0" ] || fail "--version 0.4.0 did not switch version"
[ ! -e "$runner/dotnet/new-in-0.5.txt" ] || fail "--version 0.4.0 did not remove 0.5.0-only file"
# Upgrade back to 0.5.0 before uninstall test
code="$(run_install "$WORK/t2c.out" --version 0.5.0 "$runner")"
[ "$code" = 0 ] || fail "re-upgrade to 0.5.0 exited $code"
echo "PASS upgrade (obsolete pruned, config & user mods preserved)"

# ---------------------------------------------------------------------------
# 3. Uninstall (via plugins/, preserving config, user mods, user files, other plugins)
# ---------------------------------------------------------------------------
code="$(run_install "$WORK/t3.out" --uninstall "$runner/plugins")"
[ "$code" = 0 ] || fail "uninstall exited $code: $(cat "$WORK/t3.out" "$WORK/t3.out.err")"
[ ! -e "$runner/plugins/vise-dotnet.asi" ] || fail "uninstall left vise-dotnet.asi"
[ ! -e "$runner/VISE.NET-INSTALL.txt" ] || fail "uninstall left VISE.NET-INSTALL.txt"
[ ! -e "$runner/dotnet/host" ] || fail "uninstall left dotnet/host"
[ ! -e "$runner/dotnet/runtime" ] || fail "uninstall left dotnet/runtime"
[ ! -e "$runner/dotnet/mods/ViseMenu" ] || fail "uninstall left ViseMenu"
[ ! -e "$runner/dotnet/mods/HelloMod/HelloMod.dll" ] || fail "uninstall left HelloMod.dll"
[ ! -e "$runner/dotnet/.vise-dotnet-manifest" ] || fail "uninstall left manifest"
[ "$(cat "$runner/vise_core.dll")" = "core" ] || fail "uninstall touched vise_core.dll"
[ "$(cat "$runner/plugins/other.asi")" = "other-plugin" ] || fail "uninstall deleted other.asi"
[ "$(cat "$runner/dotnet/config/manager.json")" = '{"MenuKey":114}' ] || fail "uninstall deleted config"
[ "$(cat "$runner/dotnet/mods/UserMod/UserMod.dll")" = "user-mod" ] || fail "uninstall deleted UserMod"
[ "$(cat "$runner/dotnet/mods/HelloMod/user-note.txt")" = "my-notes" ] || fail "uninstall deleted user file in HelloMod"
# Idempotent second uninstall
code="$(run_install "$WORK/t3b.out" --uninstall "$runner")"
[ "$code" = 0 ] || fail "second uninstall exited $code"
echo "PASS uninstall (manifest-based, preserves user data)"

# ---------------------------------------------------------------------------
# 4. Local --zip install (no network) + clean uninstall removes empty dotnet/
# ---------------------------------------------------------------------------
clean_runner="$WORK/Clean Runner"
mkdir -p "$clean_runner/plugins"
printf 'core\n' > "$clean_runner/vise_core.dll"
set +e
VISE_RELEASE_URL="file://$WORK/does-not-exist" \
    bash "$SCRIPT" --zip "$RELEASES/download/v0.5.0/VISE.NET-0.5.0-windows-x64.zip" "$clean_runner" \
    >"$WORK/t4.out" 2>"$WORK/t4.out.err"
code=$?
set -e
[ "$code" = 0 ] || fail "--zip install exited $code: $(cat "$WORK/t4.out" "$WORK/t4.out.err")"
[ "$(cat "$clean_runner/plugins/vise-dotnet.asi")" = "asi-0.5.0" ] || fail "--zip did not install"
code="$(run_install "$WORK/t4u.out" --uninstall "$clean_runner")"
[ "$code" = 0 ] || fail "clean uninstall exited $code"
[ ! -e "$clean_runner/dotnet" ] || fail "clean uninstall left empty dotnet/ folder"
[ -d "$clean_runner/plugins" ] || fail "clean uninstall deleted plugins/ folder"
[ -f "$clean_runner/vise_core.dll" ] || fail "clean uninstall deleted vise_core.dll"
echo "PASS --zip offline install & clean uninstall"

# ---------------------------------------------------------------------------
# 5. Bad checksum leaves runner folder completely untouched
# ---------------------------------------------------------------------------
bad_rel="$WORK/bad-releases"
mkdir -p "$bad_rel/latest/download"
cp "$RELEASES/download/v0.4.0/VISE.NET-0.4.0-windows-x64.zip" "$bad_rel/latest/download/"
printf '0000000000000000000000000000000000000000000000000000000000000000  VISE.NET-0.4.0-windows-x64.zip\n' \
    > "$bad_rel/latest/download/SHA256SUMS"

bad_runner="$WORK/Bad Checksum Runner"
mkdir -p "$bad_runner/plugins"
printf 'core\n' > "$bad_runner/vise_core.dll"
printf 'original\n' > "$bad_runner/plugins/vise-dotnet.asi"
before_snap="$(cd "$bad_runner" && find . -type f | sort | xargs sha256sum)"

set +e
VISE_RELEASE_URL="file://$bad_rel" bash "$SCRIPT" "$bad_runner" >"$WORK/t5.out" 2>"$WORK/t5.out.err"
code=$?
set -e
[ "$code" != 0 ] || fail "bad checksum unexpectedly succeeded"
grep -qi "checksum" "$WORK/t5.out.err" || fail "bad checksum error did not mention checksum: $(cat "$WORK/t5.out.err")"
after_snap="$(cd "$bad_runner" && find . -type f | sort | xargs sha256sum)"
[ "$before_snap" = "$after_snap" ] || fail "bad checksum modified the runner folder"
echo "PASS bad checksum rejected without touching runner"

# ---------------------------------------------------------------------------
# 6. Native Linux runner (libvise_core.so, no vise_core.dll) rejected even with --force
# ---------------------------------------------------------------------------
linux_runner="$WORK/Native Linux Runner"
mkdir -p "$linux_runner/plugins"
printf 'elf\n' > "$linux_runner/libvise_core.so"

code="$(run_install "$WORK/t6a.out" "$linux_runner")"
[ "$code" != 0 ] || fail "native Linux runner unexpectedly succeeded"
grep -qi "native Linux" "$WORK/t6a.out.err" || fail "native Linux error unclear: $(cat "$WORK/t6a.out.err")"
[ ! -e "$linux_runner/plugins/vise-dotnet.asi" ] || fail "native Linux runner was modified"

code="$(run_install "$WORK/t6b.out" --force "$linux_runner")"
[ "$code" != 0 ] || fail "native Linux runner unexpectedly succeeded with --force"
[ ! -e "$linux_runner/plugins/vise-dotnet.asi" ] || fail "native Linux runner was modified with --force"
echo "PASS native Linux runner rejected"

# ---------------------------------------------------------------------------
# 7. Missing vise_core.dll rejected by default, allowed with --force
# ---------------------------------------------------------------------------
empty_runner="$WORK/Empty Runner"
mkdir -p "$empty_runner"

code="$(run_install "$WORK/t7a.out" "$empty_runner")"
[ "$code" != 0 ] || fail "missing vise_core.dll unexpectedly succeeded without --force"
grep -q "vise_core.dll" "$WORK/t7a.out.err" || fail "missing vise_core.dll error unclear: $(cat "$WORK/t7a.out.err")"
[ ! -e "$empty_runner/plugins" ] || fail "missing vise_core.dll modified runner folder"

code="$(run_install "$WORK/t7b.out" --force "$empty_runner")"
[ "$code" = 0 ] || fail "--force install exited $code: $(cat "$WORK/t7b.out" "$WORK/t7b.out.err")"
[ "$(cat "$empty_runner/plugins/vise-dotnet.asi")" = "asi-0.4.0" ] || fail "--force did not install"
echo "PASS missing vise_core.dll (rejected without --force, allowed with --force)"

# ---------------------------------------------------------------------------
# 8. Zip-slip, symlink-in-zip, and dotnet/config overwrite protection (both python3 and unzip paths)
# ---------------------------------------------------------------------------
evil_dir="$WORK/evil"
mkdir -p "$evil_dir"
python3 -I - "$evil_dir" <<'PY'
import os, sys, zipfile
d = sys.argv[1]
with zipfile.ZipFile(os.path.join(d, "traversal.zip"), "w") as z:
    z.writestr("plugins/vise-dotnet.asi", b"asi")
    z.writestr("../escaped.txt", b"pwned")
with zipfile.ZipFile(os.path.join(d, "absolute.zip"), "w") as z:
    z.writestr("plugins/vise-dotnet.asi", b"asi")
    z.writestr("/tmp/vise-evil-abs.txt", b"pwned")
with zipfile.ZipFile(os.path.join(d, "symlink.zip"), "w") as z:
    z.writestr("plugins/vise-dotnet.asi", b"asi")
    info = zipfile.ZipInfo("dotnet/escape_link")
    info.create_system = 3
    info.external_attr = 0o120777 << 16
    z.writestr(info, "../../outside")
with zipfile.ZipFile(os.path.join(d, "config.zip"), "w") as z:
    z.writestr("plugins/vise-dotnet.asi", b"asi")
    z.writestr("dotnet/config/manager.json", b"{}")
PY

# Build minimal tool PATHs to exercise python3-only and unzip-only extractors.
make_tool_bin()
{
    local dir="$1"
    local exclude="$2"
    mkdir -p "$dir"
    local cmd path
    for cmd in bash mktemp mkdir cp rm rmdir mv dirname basename find sort comm tr curl sha256sum shasum unzip python3; do
        [ "$cmd" = "$exclude" ] && continue
        if path="$(command -v "$cmd" 2>/dev/null)"; then
            ln -sf "$path" "$dir/$cmd"
        fi
    done
}

py_bin="$WORK/bin-py"
unzip_bin="$WORK/bin-unzip"
make_tool_bin "$py_bin" "unzip"
make_tool_bin "$unzip_bin" "python3"

for mode in python3 unzip; do
    tpath="$py_bin"
    [ "$mode" = "unzip" ] && tpath="$unzip_bin"

    # First verify valid install works under this extractor alone.
    m_runner="$WORK/Mode $mode Runner"
    mkdir -p "$m_runner/plugins" "$m_runner/dotnet/config"
    printf 'core\n' > "$m_runner/vise_core.dll"
    printf 'keep\n' > "$m_runner/dotnet/config/manager.json"
    set +e
    PATH="$tpath" VISE_RELEASE_URL="file://$RELEASES" bash "$SCRIPT" "$m_runner" >"$WORK/m-$mode.out" 2>"$WORK/m-$mode.err"
    code=$?
    set -e
    [ "$code" = 0 ] || fail "$mode-only valid install exited $code: $(cat "$WORK/m-$mode.out" "$WORK/m-$mode.err")"
    [ "$(cat "$m_runner/plugins/vise-dotnet.asi")" = "asi-0.4.0" ] || fail "$mode-only install missing asi"

    # Now verify every malicious archive is rejected without touching runner or escaping.
    for evil in traversal absolute symlink config; do
        e_runner="$WORK/Evil $mode $evil"
        mkdir -p "$e_runner/plugins" "$e_runner/dotnet/config"
        printf 'core\n' > "$e_runner/vise_core.dll"
        printf 'keep\n' > "$e_runner/dotnet/config/manager.json"
        set +e
        PATH="$tpath" bash "$SCRIPT" --zip "$evil_dir/$evil.zip" "$e_runner" >"$WORK/e-$mode-$evil.out" 2>"$WORK/e-$mode-$evil.err"
        code=$?
        set -e
        [ "$code" != 0 ] || fail "$mode extractor accepted $evil.zip"
        [ ! -e "$WORK/escaped.txt" ] || fail "$mode extractor allowed path traversal"
        [ ! -e "$e_runner/plugins/vise-dotnet.asi" ] || fail "$mode extractor partially wrote $evil.zip"
        [ "$(cat "$e_runner/dotnet/config/manager.json")" = "keep" ] || fail "$mode extractor clobbered config"
    done
done
echo "PASS zip-slip, symlink, and config safety (both python3 and unzip extractors)"

# ---------------------------------------------------------------------------
# 9. Manifest-less uninstall and tampered manifest protection
# ---------------------------------------------------------------------------
manual_runner="$WORK/Manual Runner"
mkdir -p "$manual_runner/plugins" "$manual_runner/dotnet/config" "$manual_runner/dotnet/mods/UserMod"
printf 'core\n' > "$manual_runner/vise_core.dll"
printf 'cfg\n' > "$manual_runner/dotnet/config/manager.json"
printf 'umod\n' > "$manual_runner/dotnet/mods/UserMod/UserMod.dll"
# Install via --zip then remove manifest to simulate manual extraction.
code="$(run_install "$WORK/t9a.out" --zip "$RELEASES/download/v0.5.0/VISE.NET-0.5.0-windows-x64.zip" "$manual_runner")"
[ "$code" = 0 ] || fail "manual setup failed"
rm -f "$manual_runner/dotnet/.vise-dotnet-manifest"
code="$(run_install "$WORK/t9b.out" --uninstall "$manual_runner")"
[ "$code" = 0 ] || fail "manifest-less uninstall exited $code"
[ ! -e "$manual_runner/plugins/vise-dotnet.asi" ] || fail "manifest-less uninstall left asi"
[ ! -e "$manual_runner/dotnet/host" ] || fail "manifest-less uninstall left host"
[ ! -e "$manual_runner/dotnet/runtime" ] || fail "manifest-less uninstall left runtime"
[ "$(cat "$manual_runner/dotnet/config/manager.json")" = "cfg" ] || fail "manifest-less uninstall deleted config"
[ "$(cat "$manual_runner/dotnet/mods/UserMod/UserMod.dll")" = "umod" ] || fail "manifest-less uninstall deleted UserMod"

# Tampered manifest cannot delete outside runner or dotnet/config.
tamper_runner="$WORK/Tamper Runner"
mkdir -p "$tamper_runner/dotnet/config"
printf 'keep-outside\n' > "$WORK/outside-secret.txt"
printf 'keep-cfg\n' > "$tamper_runner/dotnet/config/manager.json"
printf '../outside-secret.txt\ndotnet/config/manager.json\n/etc/hosts\n' > "$tamper_runner/dotnet/.vise-dotnet-manifest"
code="$(run_install "$WORK/t9c.out" --uninstall "$tamper_runner")"
[ "$code" = 0 ] || fail "tampered manifest uninstall exited $code"
[ "$(cat "$WORK/outside-secret.txt")" = "keep-outside" ] || fail "tampered manifest deleted file outside runner"
[ "$(cat "$tamper_runner/dotnet/config/manager.json")" = "keep-cfg" ] || fail "tampered manifest deleted config"
echo "PASS manifest-less uninstall & tampered manifest safety"
