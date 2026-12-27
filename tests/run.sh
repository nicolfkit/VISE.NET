#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")"
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

gcc -std=c11 -pedantic -Wall -Wextra -Werror -I../third_party/vise -I../contract layout.c -o "$tmp/layout"
"$tmp/layout" > "$tmp/layout.txt"
export DOTNET_GCHeapHardLimit=0x80000000
python3 -I ../tools/gen_llms.py --check
dotnet run --project Vise.Tests --configuration Release -- "$tmp/layout.txt" "$PWD/../build/ui" "$PWD/../llms.txt"
bash "$PWD/install.sh"
if [ "${VISE_UPSTREAM_NESTED:-}" != 1 ]; then
    bash "$PWD/upstream.sh"
fi
