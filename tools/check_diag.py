"""Check a Masterkey client diagnostics file against Diagnostics.

Usage (repo root):
  & .venv\\Scripts\\python.exe tools/check_diag.py <diag-*.json> [...]

Exit codes: 0 all valid / 1 a file breaks the schema / 2 bad arguments or unreadable file.
"""
from __future__ import annotations

import json
import re
import sys
from pathlib import Path

GROUPS = {"Core", "Feed", "Firing", "Animation", "Hud"}
GROUP_STATES = {"Unresolved", "Disabled", "Resolved", "Missing", "Blocked", "On", "Faulted"}
HANDSHAKE_STATES = {"NotStarted", "InProgress", "Ready", "Failed"}
TOP_LEVEL = ["schemaVersion", "utc", "clientBuild", "pluginVersion", "serverModVersion", "handshake",
             "groups", "incompatiblePlugins", "feedSnapshot", "recentLog"]
MAX_RECENT_LOG = 200


# C# 的 "O" 格式有 7 位小數秒，例如 2026-11-08T05:15:30.1234567Z。
ISO_RE = re.compile(r"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|[+-]\d{2}:\d{2})$")


def _iso(value) -> bool:
    return isinstance(value, str) and ISO_RE.match(value) is not None


def problems(doc) -> list[str]:
    if not isinstance(doc, dict):
        return ["top level is not an object"]
    out = [f"missing field '{k}'" for k in TOP_LEVEL if k not in doc]
    out += [f"unknown field '{k}'" for k in doc if k not in TOP_LEVEL]
    if doc.get("schemaVersion") != 1:
        out.append("schemaVersion must be 1")
    if "utc" in doc and not _iso(doc["utc"]):
        out.append("utc is not an ISO 8601 time")
    for k in ("clientBuild", "pluginVersion", "serverModVersion"):
        if k in doc and not isinstance(doc[k], str):
            out.append(f"{k} must be a string")
    hs = doc.get("handshake")
    if "handshake" in doc:
        if not isinstance(hs, dict) or hs.get("state") not in HANDSHAKE_STATES:
            out.append(f"handshake.state must be one of {sorted(HANDSHAKE_STATES)}")
        elif hs["state"] == "Failed" and not str(hs.get("code", "")).startswith("MK-C"):
            out.append("a failed handshake needs an MK-C code")
    groups = doc.get("groups")
    if "groups" in doc:
        if not isinstance(groups, dict):
            out.append("groups must be an object")
        else:
            for name, g in groups.items():
                if name not in GROUPS:
                    out.append(f"unknown group '{name}'")
                    continue
                if not isinstance(g, dict) or g.get("state") not in GROUP_STATES:
                    out.append(f"groups.{name}.state is invalid")
                    continue
                if "missingTargets" in g and not (isinstance(g["missingTargets"], list) and all(isinstance(x, str) for x in g["missingTargets"])):
                    out.append(f"groups.{name}.missingTargets must be a list of strings")
                if "faultedAt" in g and not _iso(g["faultedAt"]):
                    out.append(f"groups.{name}.faultedAt is not an ISO 8601 time")
                if g["state"] == "Faulted" and "faultedAt" not in g:
                    out.append(f"groups.{name} is Faulted without faultedAt")
    if "incompatiblePlugins" in doc and not (isinstance(doc["incompatiblePlugins"], list) and all(isinstance(x, str) for x in doc["incompatiblePlugins"])):
        out.append("incompatiblePlugins must be a list of strings")
    if "feedSnapshot" in doc and not (doc["feedSnapshot"] is None or isinstance(doc["feedSnapshot"], dict)):
        out.append("feedSnapshot must be null or an object")
    log = doc.get("recentLog")
    if "recentLog" in doc:
        if not (isinstance(log, list) and all(isinstance(x, str) for x in log)):
            out.append("recentLog must be a list of strings")
        elif len(log) > MAX_RECENT_LOG:
            out.append(f"recentLog has {len(log)} lines, limit {MAX_RECENT_LOG}")
    return out


def main(argv: list[str] | None = None) -> int:
    paths = [Path(a) for a in (sys.argv[1:] if argv is None else argv)]
    if not paths:
        print(__doc__, file=sys.stderr)
        return 2
    bad = False
    for path in paths:
        try:
            doc = json.loads(path.read_text(encoding="utf-8"))
        except (OSError, ValueError) as e:
            print(f"[check-diag] cannot read {path}: {e}", file=sys.stderr)
            return 2
        found = problems(doc)
        for p in found:
            print(f"[check-diag] {path.name}: {p}")
        bad = bad or bool(found)
        if not found:
            print(f"[check-diag] OK {path.name}")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
