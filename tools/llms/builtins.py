#!/usr/bin/env python3
"""Refresh third_party/vise/builtins.tsv from an upstream VISE release.

Usage: python3 tools/llms/builtins.py <tag>   (the tag must already be fetched)
"""
import pathlib
import re
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]


def show(tag, path):
    return subprocess.run(["git", "-C", str(ROOT), "show", f"{tag}:{path}"],
                          check=True, capture_output=True, text=True).stdout


def main(tag):
    table = re.findall(r'\{"(VISE::_[A-Z0-9_]+)",\s*0x([0-9A-Fa-f]{16})ull',
                       show(tag, "plugins/vise-console/src/console_engine.cpp"))
    notes = {}
    for header in ("sdk/include/vise_builtins.hpp", "sdk/include/vise_story.hpp"):
        lines = show(tag, header).splitlines()
        for i, line in enumerate(lines):
            found = re.match(r"\s*//\s*(VISE::_[A-Z0-9_]+)\b(.*)", line)
            if not found or found[1] in notes:
                continue
            text = [found[1] + found[2].rstrip()]
            for more in lines[i + 1:]:
                extra = re.match(r"\s*//\s*(.*)", more)
                if not extra or "VISE::_" in extra[1]:
                    break
                text.append(extra[1].strip())
            notes[found[1]] = " ".join(t for t in text if t)
    if not table:
        sys.exit("no built-in natives found")
    out = [f"# VISE {tag} built-in natives: name, hash, signature. From upstream (MIT, see LICENSE)."]
    out += [f"{name}\t0x{value.upper()}\t{notes.get(name, '')}" for name, value in sorted(set(table))]
    (ROOT / "third_party/vise/builtins.tsv").write_text("\n".join(out) + "\n")
    print(f"{len(out) - 1} natives, {sum(1 for n, _ in set(table) if n in notes)} with signatures")


if __name__ == "__main__":
    main(sys.argv[1])
