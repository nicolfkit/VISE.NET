#!/usr/bin/env python3
"""Extracts the BCPack and BC7 tables of upstream ttpf.cpp into Data/BcPackTables.json
(one base64 string of little-endian values).

Usage: gen_bcpack_tables.py [upstream-revision]
The tables are MIT data from bcpack-rs and silicon-rans, see NOTICES.md.
"""
import base64
import json
import re
import struct
import subprocess
import sys
from pathlib import Path

revision = sys.argv[1] if len(sys.argv) > 1 else "2b9fe256"
data = Path(__file__).resolve().parent.parent / "Data"
source = subprocess.check_output(
    ["git", "show", f"{revision}:plugins/vise-menu/src/ttpf.cpp"], cwd=data).decode("utf-8")

# Name, element format, element count. Previews/BcPackTables.cs reads them in this order.
TABLES = [("kBase", "H", 1440), ("kFreq", "H", 1440), ("kRf", "I", 1440), ("kRs", "B", 1440),
          ("kRn", "H", 1440), ("kBc7Control", "H", 512), ("kBc7Dict", "B", 255 * 24),
          ("ANCHOR_2", "B", 64), ("ANCHOR_3A", "B", 64), ("ANCHOR_3B", "B", 64),
          ("PARTITION_2", "I", 64), ("PARTITION_3", "I", 64)]

blob = bytearray()
for name, fmt, count in TABLES:
    match = re.search(rf"\b{name}(?:\[[^\]]*\])+\s*=\s*\{{(.*?)\}};", source, re.S)
    body = re.sub(r"//[^\n]*", "", match.group(1))
    values = [int(v.rstrip("uU"), 0) for v in re.findall(r"0x[0-9A-Fa-f]+[uU]?|\d+[uU]?", body)]
    assert len(values) == count, (name, len(values))
    blob += struct.pack(f"<{count}{fmt}", *values)
(data / "BcPackTables.json").write_text(json.dumps(base64.b64encode(blob).decode()) + "\n")
print(f"BcPackTables.json: {len(blob)} table bytes")
