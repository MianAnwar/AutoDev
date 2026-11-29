#!/usr/bin/env python3
"""Regenerates docs/backlog.md from every TODO(spec §x.y) and VERIFY(spec §x.y) marker in the repository.

Usage (from the AutoDev folder):
    python3 docs/tools/make-backlog.py            # writes docs/backlog.md
    python3 docs/tools/make-backlog.py --summary  # prints only the counts table (CI step summary)

Section titles come from the spec (../design/spec.md, or --spec PATH) when it is present; otherwise only numbers show.
The scan skips bin/, obj/, TestResults/ and docs/ (this script and its output).
"""
import argparse
import re
import sys
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUTPUT = ROOT / "docs" / "backlog.md"
SKIP_DIRS = {"bin", "obj", "TestResults", "docs", ".git", ".vs", ".idea", "node_modules"}
SUFFIXES = {".cs", ".razor", ".md", ".yaml", ".yml", ".json", ".proto", ".csproj", ".props", ".targets", ".sh", ".py"}
MARKER = re.compile(r"\b(TODO|VERIFY)\(spec §(\d+(?:\.\d+)*)([^)]*)\):?\s*")
COMMENT = re.compile(r"^\s*(///|//|#|\*|<!--)\s?")
SEE = re.compile(r"<see cref=\"([^\"]+)\"\s*/>")
TAG = re.compile(r"</?[A-Za-z][^>]*>")
BLOCK_OPEN = ("@*", "/*")


def source_files():
    for path in sorted(ROOT.rglob("*")):
        if any(part in SKIP_DIRS for part in path.relative_to(ROOT).parts[:-1]) or not path.is_file():
            continue
        if path.suffix in SUFFIXES or path.name == "Dockerfile":
            yield path


def clean(text):
    text = TAG.sub("", SEE.sub(lambda m: m.group(1).split(".")[-1], text))
    text = re.sub(r"\s*(\*/|\*@|-->).*$", "", text)
    return " ".join(text.replace("|", "\\|").split())


def marker_text(lines, index, match):
    """The marker's description: the rest of its line, plus wrapped comment lines until the sentence ends."""
    line = lines[index]
    start = match.end()
    if match.start() > 0 and line[match.start() - 1] == '"':           # inside a string literal: stop at its end
        return clean(line[start:].split('"', 1)[0])
    text = line[start:]
    nxt = MARKER.search(text)
    if nxt:
        text = text[:nxt.start()]
    prefix = COMMENT.match(line)
    in_block = prefix is None and any(o in line[:match.start()] for o in BLOCK_OPEN)
    for follow in lines[index + 1:index + 4]:
        if text.rstrip().endswith((".", ";", ":", "!", "?")) or "*@" in text or "*/" in text or MARKER.search(follow):
            break
        if in_block:
            text += " " + follow.strip()
            continue
        cont = COMMENT.match(follow)
        if not prefix or not cont or cont.group(1) != prefix.group(1) or "<summary>" in follow or "</summary>" in follow:
            break
        text += " " + follow[cont.end():]
    text = clean(text)
    return text if len(text) <= 240 else text[:237].rstrip() + "..."


def collect():
    found = []
    for path in source_files():
        try:
            lines = path.read_text(encoding="utf-8").splitlines()
        except UnicodeDecodeError:
            continue
        for i, line in enumerate(lines):
            for m in MARKER.finditer(line):
                text = marker_text(lines, i, m)
                if not text:                                                # a test quoting a production marker
                    continue
                found.append({
                    "kind": m.group(1),
                    "section": m.group(2),
                    "qualifier": m.group(3).strip(),
                    "path": path.relative_to(ROOT).as_posix(),
                    "line": i + 1,
                    "text": text,
                })
    return found


def section_key(section):
    return tuple(int(p) for p in section.split("."))


def spec_titles(spec):
    titles = {}
    if spec and spec.is_file():
        for line in spec.read_text(encoding="utf-8").splitlines():
            m = re.match(r"^#{2,3} (\d+(?:\.\d+)*)\.? (.+)$", line)
            if m:
                titles[m.group(1)] = m.group(2).strip()
    return titles


def area(path):
    parts = path.split("/")
    return "/".join(parts[:2]) if parts[0] in {"src", "tests", "aspire", "deploy"} else parts[0]


def counts_table(found):
    by_top = defaultdict(lambda: [0, 0])
    for f in found:
        by_top[f["section"].split(".")[0]][0 if f["kind"] == "TODO" else 1] += 1
    todo = sum(1 for f in found if f["kind"] == "TODO")
    rows = ["| Spec section | TODO | VERIFY |", "|---|---:|---:|"]
    rows += [f"| §{s} | {c[0]} | {c[1]} |" for s, c in sorted(by_top.items(), key=lambda kv: int(kv[0]))]
    rows.append(f"| **Total** | **{todo}** | **{len(found) - todo}** |")
    return rows


def render(found, titles):
    todo = sum(1 for f in found if f["kind"] == "TODO")
    out = [
        "# Backlog",
        "",
        "Every deferred item in the code is marked `TODO(spec §x.y): <what>` (not built yet; production paths throw or are",
        "gated off) or `VERIFY(spec §x.y): <what to check>` (an assumption to confirm before production, with the",
        "conservative fallback in place). This page lists them all, grouped by spec section.",
        "",
        "Do not edit it by hand. Regenerate it from the `AutoDev` folder:",
        "",
        "```bash",
        "python3 docs/tools/make-backlog.py",
        "```",
        "",
        f"**{len(found)} markers: {todo} TODO and {len(found) - todo} VERIFY.**",
        "",
        "## Counts by spec section",
        "",
        *counts_table(found),
        "",
        "## Counts by project",
        "",
        "| Project or folder | TODO | VERIFY |",
        "|---|---:|---:|",
    ]
    by_area = defaultdict(lambda: [0, 0])
    for f in found:
        by_area[area(f["path"])][0 if f["kind"] == "TODO" else 1] += 1
    out += [f"| `{a}` | {c[0]} | {c[1]} |" for a, c in sorted(by_area.items())]

    by_section = defaultdict(list)
    for f in found:
        by_section[f["section"]].append(f)
    current_top = None
    for section in sorted(by_section, key=section_key):
        top = section.split(".")[0]
        if top != current_top:
            current_top = top
            out += ["", f"## §{top} {titles.get(top, '')}".rstrip()]
        items = sorted(by_section[section], key=lambda f: (f["kind"], f["path"], f["line"]))
        t = sum(1 for f in items if f["kind"] == "TODO")
        heading = f"§{section} {titles.get(section, '')}".rstrip() if section != top else f"§{section} (whole section)"
        out += ["", f"### {heading} ({t} TODO, {len(items) - t} VERIFY)", "", "| Kind | Where | What |", "|---|---|---|"]
        for f in items:
            qualifier = f" ({f['qualifier']})" if f["qualifier"] else ""
            where = f"[`{f['path']}:{f['line']}`](../{f['path']}#L{f['line']})"
            out.append(f"| {f['kind']}{qualifier} | {where} | {f['text']} |")
    return "\n".join(out) + "\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--summary", action="store_true", help="print only the counts table")
    parser.add_argument("--spec", type=Path, default=ROOT.parent / "design" / "spec.md", help="spec used for section titles")
    args = parser.parse_args()
    found = collect()
    if args.summary:
        todo = sum(1 for f in found if f["kind"] == "TODO")
        print(f"### Backlog: {len(found)} markers ({todo} TODO, {len(found) - todo} VERIFY)\n")
        print("\n".join(counts_table(found)))
        return 0
    OUTPUT.write_text(render(found, spec_titles(args.spec)), encoding="utf-8")
    print(f"wrote {OUTPUT.relative_to(ROOT)}: {len(found)} markers")
    return 0


if __name__ == "__main__":
    sys.exit(main())
