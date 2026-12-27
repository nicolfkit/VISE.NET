#!/usr/bin/env python3
"""Write llms.txt, the single file that teaches a language model to write VISE.NET mods.

It joins tools/llms/guide.md with the public API taken from src/Vise, the HelloMod
sample and VISE's built-in natives. Run after changing any of those.
--check exits 1 if llms.txt is out of date.
"""
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
API = ["ViseMod.cs", "ViseContext.cs", "Events.cs", "Keys.cs", "Settings.cs",
       "HudFrame.cs", "HudCanvas.cs", "Native.cs", "Interop/Abi.cs"]
# The rest of Interop is the raw C ABI, which mods do not use.
INTEROP = {"Status", "NativeCtxV1"}


def code_only(line):
    """The line without string/char literals and line comments, for brace counting."""
    line = re.sub(r'"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])\'', '""', line)
    return line.split("//")[0]


def declaration(lines, i):
    """Join a declaration up to its body. Returns (text, is_type)."""
    text = ""
    for line in lines[i:]:
        text = f"{text} {line.strip()}".strip()
        depth = 0
        for pos, char in enumerate(code_only(text) if '"' not in text else text):
            depth += (char == "(") - (char == ")")
            if depth:
                continue
            rest = text[pos:]
            if char == "{":
                accessors = re.match(r"\{\s*(get[^}]*set|get|set)\b", rest)
                head = text[:pos].strip()
                if accessors:
                    public_rest = re.sub(r"\b(private|internal) set\b", "", rest)
                    words = "get; set;" if re.search(r"\bset\b", public_rest) else "get;"
                    return f"{head} {{ {words} }}", False
                return head, bool(re.search(r"\b(class|struct|record|enum|interface)\b", head))
            if char == ";" or rest.startswith("=>"):
                head = text[:pos].strip()
                if rest.startswith("=>") and "(" not in head:
                    return f"{head} {{ get; }}", False
                return head + ";", False
    return text, False


def public_api(path, interop):
    lines = path.read_text().splitlines()
    out, docs, types, depth, i = [], [], [], 0, 0
    while i < len(lines):
        line = lines[i].strip()
        inside = len(types) == depth  # directly in the namespace or a public type
        if inside and line.startswith("///"):
            docs.append(line)
        elif inside and line.startswith("[") and line.endswith("]") and "UnmanagedCallersOnly" not in line:
            docs.append(line)
        elif inside and (line.startswith(("public ", "protected ")) and not line.startswith("protected override")):
            text, is_type = declaration(lines, i)
            name = re.search(r"\b(?:class|struct|enum|record(?: struct)?)\s+(\w+)", text)
            wanted = not (interop and depth == 0 and (not name or name[1] not in INTEROP))
            wanted = wanted and all(types)
            pad = "    " * depth
            if wanted:
                out += [pad + d for d in docs]
            docs = []
            if is_type and re.search(r"\benum\b", text):
                body = []
                while "}" not in code_only(lines[i]):
                    body.append(lines[i])
                    i += 1
                body.append(lines[i])
                if wanted:
                    if len(body) == 1:
                        out.append(pad + body[0].strip())
                    else:
                        out += body
                i += 1
                continue
            if wanted:
                if not is_type and not text.endswith((";", "}")):
                    text += ";"
                out.append(pad + text)
            # Skip to the end of the declaration header.
            while i + 1 < len(lines) and not re.search(r"[{;]|=>", code_only(lines[i])):
                next_line = lines[i + 1].strip()
                if is_type and next_line == "{":
                    break
                i += 1
            if is_type and not text.endswith(";"):
                while "{" not in code_only(lines[i]):
                    i += 1
                depth += 1
                types.append(wanted)
                if wanted:
                    out.append(pad + "{")
                i += 1
                continue
            line = lines[i].strip()
        elif line and not line.startswith("//"):
            docs = []
        depth_change = code_only(lines[i]).count("{") - code_only(lines[i]).count("}")
        if types and depth_change < 0 and len(types) == depth and depth + depth_change < len(types):
            if types.pop():
                out.append("    " * len(types) + "}")
        depth += depth_change
        i += 1
    return "\n".join(out)


def builtins():
    rows = ["| Name | Hash | Signature |", "| :-- | :-- | :-- |"]
    for line in (ROOT / "third_party/vise/builtins.tsv").read_text().splitlines():
        if line.startswith("#"):
            continue
        name, value, note = line.split("\t")
        note = note.removeprefix(name).strip().replace("|", "\\|") or "not documented upstream"
        rows.append(f"| `{name}` | `{value}UL` | {note} |")
    return "\n".join(rows)


def render():
    version = re.search(r"<Version>(.*)</Version>", (ROOT / "Directory.Build.props").read_text())[1]
    api = []
    for name in API:
        block = public_api(ROOT / "src/Vise" / name, name.startswith("Interop/"))
        namespace = "Vise.Interop" if name.startswith("Interop/") else "Vise"
        api.append(f"// src/Vise/{name}\nnamespace {namespace};\n\n{block}")
    text = (ROOT / "tools/llms/guide.md").read_text()
    for key, value in {
        "VERSION": version,
        "API": "\n\n".join(api),
        "HELLOMOD": (ROOT / "samples/HelloMod/HelloMod.cs").read_text().rstrip(),
        "BUILTINS": builtins(),
    }.items():
        text = text.replace("{{" + key + "}}", value)
    return text


if __name__ == "__main__":
    target = ROOT / "llms.txt"
    if "--check" in sys.argv:
        if not target.exists() or target.read_text() != render():
            sys.exit("llms.txt is out of date: run python3 tools/gen_llms.py")
    else:
        target.write_text(render())
