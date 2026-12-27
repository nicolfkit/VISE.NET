#!/usr/bin/env bash
# Compare this tree with the latest upstream VISE release.
# Exit 0: latest is checked and sdk/include/vise.h matches ours.
# Exit 10: a newer release exists and the header is identical.
# Exit 20: the header differs or is missing.
# Any other status means the check itself failed.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
URL="${VISE_UPSTREAM_URL:-https://github.com/letilav0/VISE}"
PIN="$ROOT/third_party/vise/UPSTREAM"
OURS="$ROOT/third_party/vise/vise.h"

fail()
{
    echo "check-upstream: $*" >&2
    exit 1
}

[ -f "$PIN" ] || fail "missing $PIN"
[ -f "$OURS" ] || fail "missing $OURS"

checked="$(sed -n 's/^checked=//p' "$PIN" | tail -1)"
[[ "$checked" =~ ^v[0-9]+\.[0-9]+\.[0-9]+$ ]] || fail "UPSTREAM checked= is missing or not vX.Y.Z"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
repo="$work/upstream"
mkdir -p "$repo"
git -C "$repo" init -q

# Stay off this repository: no remotes, tags or branches are added here.
if ! git ls-remote --tags "$URL" >"$work/tags.txt"; then
    fail "could not list tags from $URL"
fi

latest="$(
    awk '{print $2}' "$work/tags.txt" |
        sed 's|\^{}$||; s|^refs/tags/||' |
        grep -E '^v[0-9]+\.[0-9]+\.[0-9]+$' |
        sort -u |
        sort -V |
        tail -1
)"
[ -n "$latest" ] || fail "no vX.Y.Z release tags at $URL"

fetch_tag()
{
    local tag="$1"
    git -C "$repo" fetch -q --depth 1 "$URL" "refs/tags/${tag}:refs/tags/${tag}" ||
        fail "could not fetch tag $tag from $URL"
}

fetch_tag "$latest"
if [ "$checked" != "$latest" ]; then
    fetch_tag "$checked"
fi

header_state="identical"
missing_header=0
if ! git -C "$repo" show "${latest}:sdk/include/vise.h" >"$work/upstream.h" 2>"$work/header.err"; then
    missing_header=1
    header_state="differs"
    : >"$work/upstream.h"
elif ! cmp -s "$OURS" "$work/upstream.h"; then
    header_state="differs"
fi

menu_files=""
if [ "$checked" = "$latest" ]; then
    menu_files=""
else
    menu_files="$(git -C "$repo" diff --name-only "$checked" "$latest" -- plugins/vise-menu plugins/scarlett_image.cpp sdk/include/vise_builtins.hpp \
        plugins/vise-console/src/console_engine.cpp)" ||
        fail "could not diff menu files between $checked and $latest"
fi

echo "# Upstream VISE compatibility"
echo
echo "- Latest release: \`$latest\`"
echo "- Checked: \`$checked\`"
echo "- Header: $header_state"
echo

if [ "$header_state" = "differs" ]; then
    echo "## Header diff"
    echo
    if [ "$missing_header" -eq 1 ]; then
        echo "Upstream \`sdk/include/vise.h\` is missing at \`$latest\`."
        echo
    else
        echo '```diff'
        diff -u "$OURS" "$work/upstream.h" || true
        echo '```'
        echo
    fi
fi

echo "## Menu and built-in native files changed since checked"
echo
if [ -z "$menu_files" ]; then
    echo "None."
else
    printf '%s\n' "$menu_files" | sed 's/^/- /'
fi
echo

if [ "$header_state" = "differs" ] && [ "$missing_header" -eq 0 ]; then
    copy="$work/tree"
    mkdir -p "$copy"
    tar -C "$ROOT" --exclude=./.git --exclude=./.tools --exclude=./build --exclude=./dist \
        --exclude=bin --exclude=obj -cf - . | tar -C "$copy" --no-same-owner -xf -
    cp "$work/upstream.h" "$copy/third_party/vise/vise.h"
    echo "## tests/run.sh with the new header"
    echo
    set +e
    (
        cd "$copy"
        VISE_UPSTREAM_NESTED=1 bash tests/run.sh
    ) >"$work/tests.out" 2>&1
    test_status=$?
    set -e
    if [ "$test_status" -eq 0 ]; then
        echo "Result: pass"
    else
        echo "Result: fail (exit $test_status)"
    fi
    echo
    echo '```'
    tail -n 40 "$work/tests.out"
    echo '```'
    echo
fi

if [ "$header_state" = "differs" ]; then
    exit 20
fi
if [ "$latest" = "$checked" ]; then
    exit 0
fi

newest="$(printf '%s\n%s\n' "$checked" "$latest" | sort -V | tail -1)"
if [ "$newest" = "$latest" ]; then
    exit 10
fi
fail "latest release $latest is older than checked $checked"
