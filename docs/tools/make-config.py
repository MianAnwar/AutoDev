#!/usr/bin/env python3
"""Regenerates docs/configuration.md by reading the options classes under src/.

Usage (from the AutoDev folder):
    python3 docs/tools/make-config.py

Every class or record with `const string Section = "AutoDev:..."` is a root. Its public settable properties become
keys; a property whose type is another class under src/ (directly, or as a list or dictionary value) is expanded.
Section constants with another name (for example `KeySection`) are mapped to their type in EXTRA_ROOTS below.
Keys read directly with `config["AutoDev:..."]` are listed too.
"""
import re
import sys
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUTPUT = ROOT / "docs" / "configuration.md"

# Section constants that bind a type other than their own class (a known, short list; extend it when adding one).
EXTRA_ROOTS = {
    "AutoDev:ApprovalSigner:Key": "SigningKeyOptions",
    "AutoDev:Dispatcher:EnvelopeKey": "SigningKeyOptions",
    "AutoDev:Portal:KillSwitchKey": "SigningKeyOptions",
    "AutoDev:LocalKeys:{Purpose}": "LocalKeyOptions",
    "AutoDev:Replay:Temporal": "TemporalHostOptions",
}
# Keys read with config["..."] outside an options class, and what they mean.
DIRECT_KEY_DOCS = {
    "AutoDev:Mode": "`Local` (default) or `Production`. Selects fakes or real integrations; Production fails fast on missing settings.",
    "AutoDev:Environment": "The `deployment.environment` resource attribute; defaults to the host environment name.",
    "AutoDev:Tenant": "The `autodev.tenant` resource attribute on every span and metric.",
    "BUILD_ID": "The Worker Deployment build ID and `service.version`. Required in Production.",
}
# Static helper classes whose Section constant is covered by an EXTRA_ROOTS entry.
SECTION_ALIASES = {"AutoDev:LocalKeys": "AutoDev:LocalKeys:{Purpose}"}

TYPE_DECL = re.compile(r"^\s*(?:public|internal)\s+(?:sealed\s+|static\s+|abstract\s+|partial\s+)*(class|record)\s+(\w+)\s*(\(([^)]*)\))?")
PROP = re.compile(r"^\s*public\s+(?:required\s+)?(?P<type>[\w<>\[\],.? ]+?)\s+(?P<name>\w+)\s*\{\s*get;\s*(?:set|init);\s*\}\s*(?:=\s*(?P<default>.*))?$")
SECTION = re.compile(r'const\s+string\s+(\w*Section)\s*=\s*"(AutoDev:[^"]+)"')
DIRECT_KEY = re.compile(r'(?:onfig|onfiguration)\[\$?"(AutoDev:[A-Za-z:]+|BUILD_ID)"\]')
INTERP_KEY = re.compile(r'(?:onfig|onfiguration)\[\$"\{(\w+)\.Section\}:(\w+)"\]')
DOC_TAG = re.compile(r"<see cref=\"([^\"]+)\"\s*/>|<c>(.*?)</c>|<paramref name=\"(\w+)\"\s*/>|</?[A-Za-z][^>]*>")
SIMPLE = {"string", "bool", "int", "long", "decimal", "double", "Uri", "TimeSpan", "DateTimeOffset", "Guid", "char"}


def doc_text(raw):
    m = re.search(r"<summary>(.*?)</summary>", raw, re.S)
    text = m.group(1) if m else raw
    text = DOC_TAG.sub(lambda t: t.group(1).split(".")[-1] if t.group(1) else f"`{t.group(2)}`" if t.group(2) else (t.group(3) or ""), text)
    return " ".join(text.replace("&lt;", "<").replace("&gt;", ">").replace("&amp;", "&").replace("|", "\\|").split())


def param_docs(raw):
    return {m.group(1): doc_text(m.group(2)) for m in re.finditer(r'<param name="(\w+)">(.*?)</param>', raw, re.S)}


def default_text(text):
    text = " ".join(text.strip().rstrip(";").split())
    m = re.fullmatch(r"TimeSpan\.From(Seconds|Minutes|Hours|Days)\((\d+)\)", text)
    if m:
        seconds = int(m.group(2)) * {"Seconds": 1, "Minutes": 60, "Hours": 3600, "Days": 86400}[m.group(1)]
        days, rest = divmod(seconds, 86400)
        prefix = f"{days}." if days else ""
        return f"`{prefix}{rest // 3600:02d}:{rest % 3600 // 60:02d}:{rest % 60:02d}`"
    if text in {"new()", "[]", "new(StringComparer.Ordinal)", "new(StringComparer.OrdinalIgnoreCase)", "\"\""}:
        return "(empty)"
    if text.startswith("new(") and text.endswith('")') and text.count('"') == 2:
        return f"`{text[5:-2]}`"                                          # new("https://...") -> the URI
    text = re.sub(r"^new\((StringComparer\.\w+)?\)\s*", "", text)
    if len(text) > 140:
        text = text[:137].rstrip() + "..."
    return f"`{text}`" if text else "(empty)"


def parse_types():
    """name -> list of {file, project, props: [(name, type, default, doc)]}"""
    types = defaultdict(list)
    roots = []
    for path in sorted((ROOT / "src").rglob("*.cs")):
        rel = path.relative_to(ROOT)
        if {"obj", "bin"} & set(rel.parts):
            continue
        lines = path.read_text(encoding="utf-8").splitlines()
        current, doc, i = None, [], 0
        while i < len(lines):
            line = lines[i]
            stripped = line.strip()
            if stripped.startswith("///"):
                doc.append(stripped[3:].strip())
                i += 1
                continue
            decl = TYPE_DECL.match(line)
            if decl:
                current = {"name": decl.group(2), "file": rel.as_posix(), "project": rel.parts[1], "props": [], "doc": doc_text(" ".join(doc))}
                types[current["name"]].append(current)
                if decl.group(4):                                           # positional record parameters
                    pdocs = param_docs(" ".join(doc))
                    for param in filter(None, (p.strip() for p in decl.group(4).split(","))):
                        bits = param.split("=")[0].split()
                        if len(bits) >= 2:
                            current["props"].append((bits[-1], bits[-2], "", pdocs.get(bits[-1], "")))
                doc = []
                i += 1
                continue
            for m in SECTION.finditer(line):
                if current is not None:
                    roots.append((m.group(1), m.group(2), current))
            prop = PROP.match(line)
            if prop and current is not None:
                default = prop.group("default") or ""
                while default and not default.rstrip().endswith(";") and i + 1 < len(lines):
                    i += 1
                    default += " " + lines[i].strip()
                current["props"].append((prop.group("name"), prop.group("type").strip(), default, doc_text(" ".join(doc))))
            if stripped and not stripped.startswith("["):
                doc = []
            i += 1
    return types, roots


def resolve(types, name, project):
    candidates = [t for t in types.get(name, []) if t["props"]]
    same = [t for t in candidates if t["project"] == project]
    return (same or candidates or [None])[0]


def element(type_name):
    """(kind, inner) where kind is '', 'list' or 'dict'."""
    t = type_name.rstrip("?").strip()
    m = re.fullmatch(r"(?:List|IReadOnlyList|IList|ICollection|IEnumerable|HashSet|ISet)<(.+)>", t) or re.fullmatch(r"(.+)\[\]", t)
    if m:
        return "list", m.group(1).strip().rstrip("?")
    m = re.fullmatch(r"(?:Dictionary|IReadOnlyDictionary|IDictionary)<\s*([\w.]+)\s*,\s*(.+)>", t)
    if m:
        return "dict", m.group(2).strip().rstrip("?")
    return "", t


def unwrap(type_name):
    """The element type and the key suffix of a possibly nested collection, e.g. ':{key}:{index}'."""
    suffix, inner = "", type_name.rstrip("?").strip()
    while True:
        kind, element_type = element(inner)
        if not kind:
            return suffix, inner
        suffix += {"list": ":{index}", "dict": ":{key}"}[kind]
        inner = element_type


def expand(types, cls, prefix, rows, depth=0):
    for name, type_name, default, doc in cls["props"]:
        key = f"{prefix}:{name}"
        suffix, inner = unwrap(type_name)
        nested = None if inner.split(".")[-1] in SIMPLE or depth > 3 else resolve(types, inner.split(".")[-1], cls["project"])
        if nested is not None and nested is not cls:
            rows.append((key, type_name, default_text(default) if default else "", doc or nested["doc"], True))
            expand(types, nested, key + suffix, rows, depth + 1)
        else:
            rows.append((key, type_name, default_text(default) if default else "", doc, False))


def direct_keys(types):
    keys = defaultdict(set)
    section_of = {}
    for name, entries in types.items():
        for t in entries:
            section_of.setdefault(name, None)
    for path in sorted((ROOT / "src").rglob("*.cs")):
        rel = path.relative_to(ROOT)
        if {"obj", "bin"} & set(rel.parts):
            continue
        text = path.read_text(encoding="utf-8")
        for m in DIRECT_KEY.finditer(text):
            keys[m.group(1)].add(rel.parts[1])
        for m in INTERP_KEY.finditer(text):
            keys[(m.group(1), m.group(2))].add(rel.parts[1])
    return keys


def main():
    types, roots = parse_types()
    sections = {}
    for const, section, cls in roots:
        section = SECTION_ALIASES.get(section, section)
        if const == "Section" and section not in EXTRA_ROOTS:
            sections.setdefault(section, []).append(cls)
    for section, type_name in EXTRA_ROOTS.items():
        cls = resolve(types, type_name, "")
        if cls:
            sections.setdefault(section, []).append(cls)
    untyped = sorted({(section, cls["name"], cls["file"]) for const, section, cls in roots
                      if const != "Section" and section not in EXTRA_ROOTS and SECTION_ALIASES.get(section, section) not in EXTRA_ROOTS})

    known = set()
    body = []
    for section in sorted(sections, key=str.lower):
        classes = sections[section]
        body += ["", f"## `{section}`"]
        if len(classes) > 1:
            body += ["", f"{len(classes)} options classes bind this section, each in its own hosts. Set the keys every host "
                     "that loads the section needs; keys one class does not know are ignored by it."]
        for cls in classes:
            rows = []
            expand(types, cls, section, rows)
            known.update(r[0] for r in rows)
            if len(classes) > 1:
                body += ["", f"### `{cls['name']}` ({cls['project']})"]
            body += ["", f"Bound to [`{cls['name']}`](../{cls['file']}) in `{cls['project']}`."]
            if cls["doc"]:
                body += ["", cls["doc"]]
            body += ["", "| Key | Type | Default | Description |", "|---|---|---|---|"]
            if not rows:                                                  # a key read directly by a static helper
                rows.append((section, "see the class", "", cls["doc"], False))
                known.add(section)
            for key, type_name, default, doc, nested in rows:
                type_cell = type_name if type_name == "see the class" else f"`{type_name.replace('|', '')}`" + (" (section)" if nested else "")
                body.append(f"| `{key}` | {type_cell} | {default} | {doc} |")

    section_names = {}
    for const, section, cls in roots:
        if const == "Section":
            section_names[cls["name"]] = section
    extra = []
    for key, projects in sorted(direct_keys(types).items(), key=lambda kv: str(kv[0])):
        if isinstance(key, tuple):
            section = section_names.get(key[0])
            if not section:
                continue
            key = f"{section}:{key[1]}"
        if key in known or key.startswith("AutoDev:LocalKeys"):
            continue
        extra.append(f"| `{key}` | {DIRECT_KEY_DOCS.get(key, '')} | {', '.join(f'`{p}`' for p in sorted(projects))} |")

    header = [
        "# Configuration",
        "",
        "Every `AutoDev:*` setting, generated from the options classes under `src/`. Do not edit this page by hand;",
        "regenerate it from the `AutoDev` folder after changing an options class:",
        "",
        "```bash",
        "python3 docs/tools/make-config.py",
        "```",
        "",
        "## How settings are supplied",
        "",
        "- **Sources, last wins:** `appsettings.json`, `appsettings.{Environment}.json`, user-secrets (Development only),",
        "  environment variables, command-line arguments. In an environment variable, `:` becomes `__`:",
        "  `AutoDev__Temporal__Namespace`.",
        "- **`AutoDev:Mode`** is `Local` (the default) or `Production`. Local registers in-memory and fake integrations;",
        "  Production registers the real ones and fails start-up when a required setting is missing (`ValidateOnStart`).",
        "- **Secrets never go in appsettings or in this repository.**",
        "  - Production reads most secrets from Key Vault at run time through the pod's workload identity: options",
        "    ending in `Secret`, `SecretId`, `KeyUri` or `VaultUri` hold a Key Vault URI, never the value.",
        "  - The few secrets that are plain settings (the Temporal API key and payload codec keys) reach the pod as",
        "    environment variables from the Key Vault CSI driver (see `deploy/README.md`).",
        "  - Local runs use user-secrets or the values the AppHost generates for each run.",
        "- **Keys with `{index}` or `{key}`** are list items or dictionary entries, for example",
        "  `AutoDev__Temporal__PayloadKeys__k2026a`.",
        "- **`TimeSpan` values** use `[d.]hh:mm:ss`, for example `00:10:00` for 10 minutes.",
        "",
        "## Other variables",
        "",
        "| Variable | Read by | Meaning |",
        "|---|---|---|",
        "| `BUILD_ID` | Workflow hosts, Observability | The Worker Deployment build ID and `service.version`. Required in Production. |",
        "| `OTEL_EXPORTER_OTLP_*` | Every host | Standard OpenTelemetry exporter settings (endpoint, protocol, headers). |",
        "| `ANTHROPIC_OPEN_TELEMETRY*` | Every host | **Forbidden.** Start-up fails when any is set (spec 7.7); `deploy/tools/check-manifests.py` fails CI too. |",
        "| `AUTODEV_TEST_PG` | Test projects | PostgreSQL connection string; the PostgreSQL tests skip when it is unset. |",
        "| `AUTODEV_REGENERATE_HISTORIES` | `AutoDev.Replay.Tests` | `1` rewrites the golden histories instead of replaying them. |",
    ]
    if extra:
        header += ["", "## Keys read directly", "", "Read with `config[...]` rather than through an options class.", "",
                   "| Key | Meaning | Read in |", "|---|---|---|", *extra]
    if untyped:
        header += ["", "## Other sections", "", "Sections bound by a third-party library or read without an options class here.", "",
                   "| Section | Declared in |", "|---|---|", *[f"| `{s}` | [`{n}`](../{f}) |" for s, n, f in untyped]]
    OUTPUT.write_text("\n".join(header + body) + "\n", encoding="utf-8")
    print(f"wrote {OUTPUT.relative_to(ROOT)}: {len(sections)} sections, {len(known)} keys, {len(extra)} direct keys")
    return 0


if __name__ == "__main__":
    sys.exit(main())
