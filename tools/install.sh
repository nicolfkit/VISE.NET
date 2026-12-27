#!/usr/bin/env bash
# Install, upgrade or uninstall VISE.NET in a Windows VISE runner folder on Linux (Wine/Proton).
# Usage: install.sh [--version <v> | --zip <file> | --uninstall] [--force] <runner_dir>
# Override the release base URL with VISE_RELEASE_URL (defaults to GitHub releases).
set -euo pipefail

BASE_URL="${VISE_RELEASE_URL:-https://github.com/nicolfkit/VISE.NET/releases}"
BASE_URL="${BASE_URL%/}"
MANIFEST_REL="dotnet/.vise-dotnet-manifest"

usage()
{
    cat <<'EOF'
Usage: install.sh [options] <runner_dir>

Install, upgrade, or uninstall VISE.NET for a Windows VISE runner under Wine/Proton.
Passing the runner's plugins/ folder targets its parent directory.

Options:
  -v, --version <v>   Install a specific release version (e.g. 0.4.0 or v0.4.0)
      --zip <file>    Install from a local release zip (no network)
      --uninstall     Remove VISE.NET files, keeping dotnet/config and user mods
  -f, --force         Install even when vise_core.dll is absent
  -h, --help          Show this help

Environment:
  VISE_RELEASE_URL    Override release base URL
                      (default: https://github.com/nicolfkit/VISE.NET/releases)
EOF
}

die()
{
    echo "install.sh: $*" >&2
    exit 1
}

is_safe_rel_path()
{
    local p="$1"
    [ -n "$p" ] || return 1
    case "$p" in
        /* | *\\* | *$'\r'* | *$'\n'* | ?:*) return 1 ;;
        . | .. | ./* | ../* | */. | */.. | */./* | */../*) return 1 ;;
    esac
    return 0
}

# Paths allowed to be installed from a release zip or removed via the manifest.
is_managed_rel_path()
{
    local p="$1"
    is_safe_rel_path "$p" || return 1
    case "$p" in
        dotnet/config | dotnet/config/* | "$MANIFEST_REL") return 1 ;;
    esac
    return 0
}

# Verify that no path component inside $root along $rel is a symlink.
check_no_symlink_inside()
{
    local root="$1"
    local rel="$2"
    local cur="$root"
    local -a parts=()
    local part
    IFS='/' read -r -a parts <<< "$rel"
    for part in "${parts[@]}"; do
        [ -n "$part" ] || continue
        cur="$cur/$part"
        if [ -L "$cur" ]; then
            return 1
        fi
    done
    return 0
}

sha256_file()
{
    local file="$1"
    local hash=""
    if command -v sha256sum >/dev/null 2>&1; then
        IFS=' ' read -r hash _ < <(sha256sum -- "$file")
    elif command -v shasum >/dev/null 2>&1; then
        IFS=' ' read -r hash _ < <(shasum -a 256 -- "$file")
    elif command -v python3 >/dev/null 2>&1; then
        hash="$(python3 -I -c '
import hashlib, sys
h = hashlib.sha256()
with open(sys.argv[1], "rb") as f:
    for chunk in iter(lambda: f.read(65536), b""):
        h.update(chunk)
print(h.hexdigest())
' "$file")"
    else
        die "Need sha256sum, shasum, or python3 to verify SHA-256 checksums."
    fi
    [[ "$hash" =~ ^[0-9a-fA-F]{64}$ ]] || die "Failed to compute SHA-256 for $file."
    printf '%s\n' "${hash,,}"
}

parse_checksums()
{
    local sums_file="$1"
    local want_version="$2"
    local expected_name=""
    if [ -n "$want_version" ]; then
        expected_name="VISE.NET-${want_version}-windows-x64.zip"
    fi

    local found_hash="" found_name="" count=0
    local line hash name
    while IFS= read -r line || [ -n "$line" ]; do
        line="${line%$'\r'}"
        [ -n "$line" ] || continue
        if [[ "$line" =~ ^([0-9a-fA-F]{64})[[:space:]][[:space:]\*](.+)$ ]]; then
            hash="${BASH_REMATCH[1],,}"
            name="${BASH_REMATCH[2]}"
            if [ -n "$expected_name" ]; then
                if [ "$name" = "$expected_name" ]; then
                    found_hash="$hash"
                    found_name="$name"
                    count=$((count + 1))
                fi
            elif [[ "$name" =~ ^VISE\.NET-[0-9A-Za-z][0-9A-Za-z._-]*-windows-x64\.zip$ ]] && [[ "$name" != *..* ]]; then
                found_hash="$hash"
                found_name="$name"
                count=$((count + 1))
            fi
        fi
    done < "$sums_file"

    if [ "$count" -eq 0 ]; then
        if [ -n "$expected_name" ]; then
            die "SHA256SUMS does not contain an entry for $expected_name."
        fi
        die "SHA256SUMS does not contain a VISE.NET windows-x64 zip entry."
    fi
    if [ "$count" -gt 1 ]; then
        die "SHA256SUMS contains multiple matching zip entries."
    fi

    RESOLVED_HASH="$found_hash"
    RESOLVED_ZIP="$found_name"
}

extract_zip_python()
{
    local zip_path="$1"
    local dest_dir="$2"
    python3 -I - "$zip_path" "$dest_dir" <<'PY'
import os
import stat
import sys
import zipfile

zip_path, dest_dir = sys.argv[1], sys.argv[2]
dest_real = os.path.realpath(dest_dir)

def bad(msg):
    print(f"install.sh: {msg}", file=sys.stderr)
    sys.exit(1)

try:
    zf = zipfile.ZipFile(zip_path, "r")
except (OSError, zipfile.BadZipFile) as exc:
    bad(f"Cannot read zip archive {zip_path}: {exc}")

with zf:
    infos = zf.infolist()
    if not infos:
        bad("Zip archive is empty.")
    for info in infos:
        name = info.filename
        if not name or "\\" in name or name.startswith("/") or "\x00" in name or "\n" in name or "\r" in name:
            bad(f"Refusing unsafe zip entry: {name!r}")
        if len(name) >= 2 and name[1] == ":":
            bad(f"Refusing unsafe zip entry: {name!r}")
        trimmed = name[:-1] if name.endswith("/") else name
        if not trimmed:
            bad(f"Refusing unsafe zip entry: {name!r}")
        parts = trimmed.split("/")
        if any(p in ("", ".", "..") for p in parts):
            bad(f"Refusing unsafe zip entry: {name!r}")
        if parts == ["dotnet", "config"] or (len(parts) >= 2 and parts[:2] == ["dotnet", "config"]):
            bad(f"Refusing zip entry under dotnet/config: {name!r}")
        if parts == ["dotnet", ".vise-dotnet-manifest"]:
            bad(f"Refusing reserved manifest entry in zip: {name!r}")
        mode = (info.external_attr >> 16) & 0o170000
        if mode == stat.S_IFLNK:
            bad(f"Refusing symlink entry in zip: {name!r}")
        target = os.path.realpath(os.path.join(dest_real, *parts))
        if target != dest_real and not target.startswith(dest_real + os.sep):
            bad(f"Zip entry escapes destination: {name!r}")

    for info in infos:
        name = info.filename
        trimmed = name[:-1] if name.endswith("/") else name
        parts = trimmed.split("/")
        target = os.path.join(dest_real, *parts)
        if info.is_dir():
            os.makedirs(target, exist_ok=True)
        else:
            os.makedirs(os.path.dirname(target), exist_ok=True)
            with zf.open(info, "r") as src, open(target, "wb") as dst:
                while True:
                    chunk = src.read(65536)
                    if not chunk:
                        break
                    dst.write(chunk)
PY
}

extract_zip_unzip()
{
    local zip_path="$1"
    local dest_dir="$2"
    local list_file="$tmp/zip_entries"
    local info_file="$tmp/zip_info"

    unzip -Z1 -- "$zip_path" > "$list_file" 2>/dev/null || die "Cannot inspect zip archive: $zip_path"
    unzip -Z -s -- "$zip_path" > "$info_file" 2>/dev/null || die "Cannot inspect zip metadata: $zip_path"

    local line trimmed count=0
    while IFS= read -r line; do
        case "$line" in
            l?????????' '*) die "Refusing symlink entry in zip." ;;
        esac
    done < "$info_file"

    while IFS= read -r line; do
        count=$((count + 1))
        case "$line" in
            /*) die "Refusing unsafe zip entry: $line" ;;
        esac
        trimmed="${line%/}"
        is_managed_rel_path "$trimmed" || die "Refusing unsafe zip entry: $line"
        case "$trimmed" in
            *//*) die "Refusing unsafe zip entry: $line" ;;
        esac
    done < "$list_file"

    [ "$count" -gt 0 ] || die "Zip archive is empty."

    unzip -qq -o -- "$zip_path" -d "$dest_dir" || die "Failed to extract $zip_path"
}

extract_zip()
{
    local zip_path="$1"
    local dest_dir="$2"
    if command -v python3 >/dev/null 2>&1; then
        extract_zip_python "$zip_path" "$dest_dir"
    elif command -v unzip >/dev/null 2>&1; then
        extract_zip_unzip "$zip_path" "$dest_dir"
    else
        die "Need unzip or python3 to extract the release archive."
    fi
}

prune_empty_dirs()
{
    local root="$1"
    local dir="$2"
    while [ "$dir" != "$root" ] && [ "$dir" != "$root/plugins" ] && [ "$dir" != "/" ] && [ "$dir" != "." ]; do
        # Never remove dotnet/config even if empty.
        if [ "$dir" = "$root/dotnet/config" ]; then
            break
        fi
        rmdir -- "$dir" 2>/dev/null || break
        dir="$(dirname -- "$dir")"
    done
}

remove_installed_file()
{
    local root="$1"
    local rel="$2"
    is_managed_rel_path "$rel" || return 0
    check_no_symlink_inside "$root" "$rel" || return 0
    local target="$root/$rel"
    if [ -f "$target" ] && [ ! -L "$target" ]; then
        rm -f -- "$target"
        prune_empty_dirs "$root" "$(dirname -- "$target")"
    fi
}

uninstall_runner()
{
    local runner_dir="$1"
    local manifest="$runner_dir/$MANIFEST_REL"
    local removed=0

    if [ -f "$manifest" ] && [ ! -L "$manifest" ]; then
        local rel
        while IFS= read -r rel || [ -n "$rel" ]; do
            rel="${rel%$'\r'}"
            [ -n "$rel" ] || continue
            if is_managed_rel_path "$rel" && check_no_symlink_inside "$runner_dir" "$rel"; then
                local target="$runner_dir/$rel"
                if [ -f "$target" ] && [ ! -L "$target" ]; then
                    rm -f -- "$target"
                    prune_empty_dirs "$runner_dir" "$(dirname -- "$target")"
                    removed=$((removed + 1))
                fi
            fi
        done < "$manifest"
        rm -f -- "$manifest"
        prune_empty_dirs "$runner_dir" "$(dirname -- "$manifest")"
        echo "Uninstalled VISE.NET from $runner_dir ($removed files removed; dotnet/config and user mods preserved)."
        return 0
    fi

    # Fallback for manual zip installs without a manifest: remove only known shipped VISE.NET files.
    local -a known_files=(
        "plugins/vise-dotnet.asi"
        "VISE.NET-INSTALL.txt"
        "dotnet/LICENSE.txt"
        "dotnet/llms.txt"
        "dotnet/host/Vise.dll"
        "dotnet/host/Vise.xml"
        "dotnet/host/Vise.Manager.dll"
        "dotnet/host/Vise.Host.dll"
        "dotnet/host/Vise.Host.deps.json"
        "dotnet/host/Vise.Host.runtimeconfig.json"
        "dotnet/mods/HelloMod/HelloMod.dll"
        "dotnet/mods/HelloMod/HelloMod.deps.json"
        "dotnet/mods/ViseMenu/ViseMenu.dll"
        "dotnet/mods/ViseMenu/ViseMenu.deps.json"
        "dotnet/mods/ViseMenu/NOTICES.md"
        "dotnet/mods/ViseMenu/vise-menu-native.dll"
    )
    local rel
    for rel in "${known_files[@]}"; do
        if check_no_symlink_inside "$runner_dir" "$rel"; then
            local target="$runner_dir/$rel"
            if [ -f "$target" ] && [ ! -L "$target" ]; then
                rm -f -- "$target"
                prune_empty_dirs "$runner_dir" "$(dirname -- "$target")"
                removed=$((removed + 1))
            fi
        fi
    done

    # Only remove dotnet/runtime if it looks like our bundled private .NET runtime and is not a symlink.
    if [ -d "$runner_dir/dotnet/runtime" ] && [ ! -L "$runner_dir/dotnet" ] && [ ! -L "$runner_dir/dotnet/runtime" ]; then
        if [ -d "$runner_dir/dotnet/runtime/host/fxr" ] || [ -d "$runner_dir/dotnet/runtime/shared/Microsoft.NETCore.App" ]; then
            rm -rf -- "$runner_dir/dotnet/runtime"
            prune_empty_dirs "$runner_dir" "$runner_dir/dotnet"
            removed=$((removed + 1))
        fi
    fi

    if [ "$removed" -eq 0 ]; then
        echo "VISE.NET is not installed in $runner_dir."
    else
        echo "Uninstalled VISE.NET from $runner_dir (dotnet/config and user mods preserved)."
    fi
}

version=""
local_zip=""
uninstall=0
force=0
runner_arg=""

while [ "$#" -gt 0 ]; do
    case "$1" in
        -h | --help)
            usage
            exit 0
            ;;
        -v | --version)
            [ "$#" -ge 2 ] || die "$1 requires a version argument."
            version="$2"
            shift 2
            ;;
        --version=*)
            version="${1#*=}"
            shift
            ;;
        --zip)
            [ "$#" -ge 2 ] || die "--zip requires a file path."
            local_zip="$2"
            shift 2
            ;;
        --zip=*)
            local_zip="${1#*=}"
            shift
            ;;
        --uninstall)
            uninstall=1
            shift
            ;;
        -f | --force)
            force=1
            shift
            ;;
        --)
            shift
            while [ "$#" -gt 0 ]; do
                [ -z "$runner_arg" ] || die "Unexpected extra argument: $1"
                runner_arg="$1"
                shift
            done
            ;;
        -*)
            die "Unknown option: $1 (try --help)"
            ;;
        *)
            [ -z "$runner_arg" ] || die "Unexpected extra argument: $1"
            runner_arg="$1"
            shift
            ;;
    esac
done

[ -n "$runner_arg" ] || die "Missing <runner_dir> (try --help)."

if [ "$uninstall" -eq 1 ] && { [ -n "$version" ] || [ -n "$local_zip" ]; }; then
    die "--uninstall cannot be combined with --version or --zip."
fi
if [ -n "$version" ] && [ -n "$local_zip" ]; then
    die "--version and --zip cannot be used together."
fi

if [ -n "$version" ]; then
    version="${version#v}"
    if [[ ! "$version" =~ ^[0-9A-Za-z][0-9A-Za-z._-]*$ ]] || [[ "$version" == *..* ]]; then
        die "Invalid version: $version"
    fi
fi

[ -d "$runner_arg" ] || die "Runner folder does not exist: $runner_arg"
runner_dir="$(cd -- "$runner_arg" && pwd)"

# Picking plugins/ means its parent folder.
base_name="$(basename -- "$runner_dir")"
if [ "${base_name,,}" = "plugins" ] && [ "$runner_dir" != "/" ]; then
    runner_dir="$(dirname -- "$runner_dir")"
fi

if [ "$uninstall" -eq 1 ]; then
    uninstall_runner "$runner_dir"
    exit 0
fi

# Native Linux runners cannot load Windows .asi plugins.
if [ -e "$runner_dir/libvise_core.so" ] && [ ! -e "$runner_dir/vise_core.dll" ]; then
    die "Native Linux runners (libvise_core.so without vise_core.dll) are unsupported; VISE.NET only supports Windows VISE runners (including under Wine/Proton)."
fi

if [ ! -e "$runner_dir/vise_core.dll" ]; then
    if [ "$force" -ne 1 ]; then
        die "vise_core.dll not found in $runner_dir. Pass the VISE runner folder, or use --force to install anyway."
    fi
    echo "Warning: vise_core.dll not found in $runner_dir; continuing because --force was set." >&2
fi

tmp="$(mktemp -d)"
cleanup()
{
    rm -rf -- "$tmp"
}
trap cleanup EXIT

zip_path=""
if [ -n "$local_zip" ]; then
    [ -f "$local_zip" ] || die "Zip file not found: $local_zip"
    zip_path="$local_zip"
else
    command -v curl >/dev/null 2>&1 || die "curl is required to download releases."
    if [ -n "$version" ]; then
        release_url="$BASE_URL/download/v$version"
    else
        release_url="$BASE_URL/latest/download"
    fi

    sums_file="$tmp/SHA256SUMS"
    curl -fsSL -o "$sums_file" -- "$release_url/SHA256SUMS" ||
        die "Failed to download $release_url/SHA256SUMS."

    RESOLVED_HASH=""
    RESOLVED_ZIP=""
    parse_checksums "$sums_file" "$version"

    zip_path="$tmp/$RESOLVED_ZIP"
    curl -fsSL -o "$zip_path" -- "$release_url/$RESOLVED_ZIP" ||
        die "Failed to download $release_url/$RESOLVED_ZIP."

    actual_hash="$(sha256_file "$zip_path")"
    if [ "$actual_hash" != "$RESOLVED_HASH" ]; then
        die "SHA-256 checksum mismatch for $RESOLVED_ZIP (expected $RESOLVED_HASH, got $actual_hash)."
    fi
fi

# Validate and stage extraction before touching the runner folder.
stage="$tmp/extract"
mkdir -p -- "$stage"
extract_zip "$zip_path" "$stage"

if [ -n "$(find "$stage" -type l -print -quit)" ]; then
    die "Refusing archive containing symlinks."
fi

[ -f "$stage/plugins/vise-dotnet.asi" ] ||
    die "Archive does not look like a VISE.NET release (missing plugins/vise-dotnet.asi)."

new_manifest="$tmp/new_manifest"
: > "$new_manifest"
while IFS= read -r -d '' entry; do
    rel="${entry#./}"
    is_managed_rel_path "$rel" || die "Refusing unsafe archive path: $rel"
    printf '%s\n' "$rel" >> "$new_manifest"
done < <(cd -- "$stage" && find . -type f -print0)

LC_ALL=C sort -u -o "$new_manifest" "$new_manifest"
[ -s "$new_manifest" ] || die "Archive contained no files."

# Ensure no target path in the runner traverses an existing symlink.
while IFS= read -r rel; do
    check_no_symlink_inside "$runner_dir" "$rel" ||
        die "Refusing to write through symlink at $runner_dir/$rel"
done < "$new_manifest"

# Copy staged files into the runner folder.
while IFS= read -r rel; do
    mkdir -p -- "$runner_dir/$(dirname -- "$rel")"
    cp -f -- "$stage/$rel" "$runner_dir/$rel"
done < "$new_manifest"

# On upgrade, remove files installed by the previous version that are no longer shipped.
manifest="$runner_dir/$MANIFEST_REL"
if [ -f "$manifest" ] && [ ! -L "$manifest" ]; then
    old_manifest="$tmp/old_manifest"
    tr -d '\r' < "$manifest" | LC_ALL=C sort -u > "$old_manifest"
    while IFS= read -r old_rel; do
        [ -n "$old_rel" ] || continue
        remove_installed_file "$runner_dir" "$old_rel"
    done < <(LC_ALL=C comm -23 "$old_manifest" "$new_manifest")
fi

# Atomically write the new manifest.
mkdir -p -- "$runner_dir/dotnet"
check_no_symlink_inside "$runner_dir" "$MANIFEST_REL" ||
    die "Refusing to write manifest through symlink."
cp -f -- "$new_manifest" "$runner_dir/$MANIFEST_REL.tmp.$$"
mv -f -- "$runner_dir/$MANIFEST_REL.tmp.$$" "$manifest"

echo "Installed VISE.NET into $runner_dir."
