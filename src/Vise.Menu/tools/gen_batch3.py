"""Generate Data/StoryMissions.json from the pinned VISE story flow table (MIT, data from ViceHook)."""
import ast
import json
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[1]
SOURCE = "2b9fe256:sdk/include/vise_story.hpp"
ROW = re.compile(r'\{0x([0-9A-F]{8})u, ("(?:[^"\\]|\\.)*"), ("(?:[^"\\]|\\.)*"), '
                 r'Category::(\w+), (\d), (true|false)\},')

text = subprocess.check_output(["git", "show", SOURCE], cwd=ROOT, encoding="utf-8")
declared = int(re.search(r"std::array<Mission, (\d+)> missions", text)[1])
rows = [[int(node, 16), ast.literal_eval(title), ast.literal_eval(content), category, int(chapter), start == "true"]
        for node, title, content, category, chapter, start in ROW.findall(text)]
if len(rows) != declared:
    raise SystemExit(f"parsed {len(rows)} of {declared} story missions")
lines = ",\n".join(json.dumps(row, ensure_ascii=False, separators=(",", ":")) for row in rows)
(ROOT / "Data" / "StoryMissions.json").write_text(f"[\n{lines}\n]\n", encoding="utf-8")
print(f"{len(rows)} story missions")
