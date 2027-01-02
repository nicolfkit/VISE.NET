#!/usr/bin/env python3
"""Converts upstream vise-menu locale packs into embedded Data/Locale_<code>.json files.

Usage: gen_i18n.py [upstream-revision]
Only languages that the VISE HUD font can draw are taken (Latin, Latin Extended, Cyrillic).
"""
import json
import subprocess
import sys
from pathlib import Path

LANGUAGES = ["de", "es", "fr", "pt-BR", "ru", "tr", "vi"]
revision = sys.argv[1] if len(sys.argv) > 1 else "v1.3.0"
data = Path(__file__).resolve().parent.parent / "Data"

for code in LANGUAGES:
    source = subprocess.check_output(
        ["git", "show", f"{revision}:plugins/vise-menu/locales/{code}.json"], cwd=data)
    entries = json.loads(source.decode("utf-8-sig"))
    meta = entries.pop("_meta", {})
    name = entries.pop("_name", meta.get("name", code))
    table = {"_name": name}
    table.update({k: v for k, v in entries.items() if isinstance(v, str) and k and v})
    (data / f"Locale_{code}.json").write_text(
        json.dumps(table, ensure_ascii=False, indent=0) + "\n", encoding="utf-8")
    print(f"{code}: {len(table) - 1} strings ({name})")
