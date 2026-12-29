#!/usr/bin/env bash
# Drive tools/check-upstream.sh against local fake upstream repositories.
set -euo pipefail

# Keep personal signing helpers, hooks and URL rewrites out of the fake repos.
export GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SCRIPT="$ROOT/tools/check-upstream.sh"
CHECKED="$(sed -n 's/^checked=//p' "$ROOT/third_party/vise/UPSTREAM" | tail -1)"
WORK="${VISE_UPSTREAM_TEST_DIR:-$(mktemp -d)}"
mkdir -p "$WORK"
cleanup()
{
    if [ -z "${VISE_UPSTREAM_TEST_DIR:-}" ]; then
        rm -rf "$WORK"
    fi
}
trap cleanup EXIT

fail()
{
    echo "FAIL $*" >&2
    exit 1
}

git_id=(-c user.name=vise-qa -c user.email=vise-qa@example.invalid)

make_repo()
{
    local dir="$1"
    rm -rf "$dir"
    mkdir -p "$dir/sdk/include" "$dir/plugins/vise-menu"
    git -C "$dir" init -q
    cp "$ROOT/third_party/vise/vise.h" "$dir/sdk/include/vise.h"
    printf 'menu\n' >"$dir/plugins/vise-menu/plugin.cpp"
    printf 'scarlett\n' >"$dir/plugins/scarlett_image.cpp"
    git -C "$dir" add sdk plugins
    git -C "$dir" "${git_id[@]}" commit -q -m 'checked'
    git -C "$dir" tag "$CHECKED"
    git -C "$dir" tag not-a-release
    git -C "$dir" tag v1.1
}

run_check()
{
    local url="$1"
    local out="$2"
    set +e
    VISE_UPSTREAM_URL="$url" bash "$SCRIPT" >"$out" 2>"$out.err"
    local code=$?
    set -e
    printf '%s' "$code"
}

before_header="$(sha256sum "$ROOT/third_party/vise/vise.h")"
before_remotes="$(git -C "$ROOT" remote -v || true)"
before_tags="$(git -C "$ROOT" tag -l || true)"

# Exit 0: latest release is the checked pin and the header matches.
same="$WORK/same"
make_repo "$same"
code="$(run_check "$same" "$WORK/same.out")"
[ "$code" = 0 ] || fail "identical checked release exited $code: $(cat "$WORK/same.out" "$WORK/same.out.err")"
grep -q "Latest release: \`$CHECKED\`" "$WORK/same.out" || fail "exit 0 report missing latest release"
grep -q "Checked: \`$CHECKED\`" "$WORK/same.out" || fail "exit 0 report missing checked"
grep -q 'Header: identical' "$WORK/same.out" || fail "exit 0 report missing identical header"
echo "PASS check-upstream exit 0"

# Exit 10: a newer vX.Y.Z tag, header unchanged, ignore non-release tags.
newer="$WORK/newer"
make_repo "$newer"
printf 'changed menu\n' >"$newer/plugins/vise-menu/plugin.cpp"
git -C "$newer" add plugins/vise-menu/plugin.cpp
git -C "$newer" "${git_id[@]}" commit -q -m 'newer'
git -C "$newer" tag v9.0.0
git -C "$newer" tag v9.0
code="$(run_check "$newer" "$WORK/newer.out")"
[ "$code" = 10 ] || fail "newer identical header exited $code: $(cat "$WORK/newer.out" "$WORK/newer.out.err")"
grep -q 'Latest release: `v9.0.0`' "$WORK/newer.out" || fail "exit 10 did not pick the highest vX.Y.Z tag"
grep -q 'Header: identical' "$WORK/newer.out" || fail "exit 10 report missing identical header"
grep -q 'plugins/vise-menu/plugin.cpp' "$WORK/newer.out" || fail "exit 10 report missing menu file change"
echo "PASS check-upstream exit 10"

# Exit 20: header differs. Nested tests/run.sh must not rewrite this tree.
changed="$WORK/changed"
make_repo "$changed"
printf '\n/* upstream test change */\n' >>"$changed/sdk/include/vise.h"
git -C "$changed" add sdk/include/vise.h
git -C "$changed" "${git_id[@]}" commit -q -m 'header'
git -C "$changed" tag v9.0.1
code="$(run_check "$changed" "$WORK/changed.out")"
[ "$code" = 20 ] || fail "changed header exited $code: $(cat "$WORK/changed.out" "$WORK/changed.out.err")"
grep -q 'Header: differs' "$WORK/changed.out" || fail "exit 20 report missing differs"
grep -q 'upstream test change' "$WORK/changed.out" || fail "exit 20 report missing header diff"
grep -q 'tests/run.sh with the new header' "$WORK/changed.out" || fail "exit 20 report missing nested tests"
echo "PASS check-upstream exit 20"

# Missing upstream header counts as changed.
missing="$WORK/missing"
make_repo "$missing"
git -C "$missing" rm -q sdk/include/vise.h
git -C "$missing" "${git_id[@]}" commit -q -m 'no header'
git -C "$missing" tag v9.0.2
code="$(run_check "$missing" "$WORK/missing.out")"
[ "$code" = 20 ] || fail "missing header exited $code: $(cat "$WORK/missing.out" "$WORK/missing.out.err")"
grep -q 'missing' "$WORK/missing.out" || fail "missing header report did not say missing"
echo "PASS check-upstream missing header"

# Unreachable remotes must not look like success.
code="$(run_check "$WORK/does-not-exist" "$WORK/unreachable.out")"
[ "$code" != 0 ] && [ "$code" != 10 ] && [ "$code" != 20 ] ||
    fail "unreachable upstream exited $code"
echo "PASS check-upstream unreachable"

after_header="$(sha256sum "$ROOT/third_party/vise/vise.h")"
after_remotes="$(git -C "$ROOT" remote -v || true)"
after_tags="$(git -C "$ROOT" tag -l || true)"
[ "$before_header" = "$after_header" ] || fail "check-upstream modified third_party/vise/vise.h"
[ "$before_remotes" = "$after_remotes" ] || fail "check-upstream changed git remotes"
[ "$before_tags" = "$after_tags" ] || fail "check-upstream changed git tags"
echo "PASS check-upstream left this tree unchanged"
