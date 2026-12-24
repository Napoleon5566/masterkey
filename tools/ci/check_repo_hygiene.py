"""Repo hygiene check.

Checks every path git tracks or has staged (`git ls-files`), so a file force-added with
`git add -f` is caught before it is committed:
  1. Forbidden locations: decompiled code, full game item templates, extracted/built assets,
     build output, local environments and settings.
  2. Forbidden file types: .fbx (except art/authored/export/), .blend/.blend1 (except
     art/authored/), Unity asset bundles.
  3. Decompiler fingerprints in tracked text files (compiler-generated identifiers that do not
     appear in hand-written code). Only "path:line" references to decompiled code are allowed.
  4. A tracked .blend must have a matching entry in art/authored/inspection.json. That file
     is written by tools/export_authored.py, which refuses packed or linked data, so a
     .blend changed after its last export fails here until it is exported again.

Exit 0 when clean, 1 on any violation, 2 when not run inside a git work tree. Stdlib only.
Usage (repo root):  & .venv\\Scripts\\python.exe tools/ci/check_repo_hygiene.py
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import subprocess
import sys
from pathlib import Path

FORBIDDEN_PREFIXES = {
    "research/": "local research notes, decompiled code and game data (kept out of the repository)",
    "assets_src/": "extracted or built game assets",
    "build/": "build output",
    ".venv/": "local Python environment",
    ".uv/": "local uv cache",
    ".nuget/": "local NuGet cache",
}
FORBIDDEN_FILES = {"local.settings.json": "machine-specific settings"}
FBX_ALLOWED_PREFIX = "art/authored/export/"
BLEND_ALLOWED_PREFIX = "art/authored/"
INSPECTION_RECORD = "art/authored/inspection.json"
PLAYER_BUILD = re.compile(r"BuildPlayer|-build\w*Player", re.I)
LFS_OID = re.compile(rb"oid sha256:([0-9a-f]{64})")
BUNDLE_SUFFIXES = (".bundle",)

TEXT_SUFFIXES = {".cs", ".py", ".ps1", ".md", ".json", ".jsonc", ".txt", ".yml", ".yaml", ".cmd", ".xml", ".csproj", ".props"}
DECOMPILER_FINGERPRINTS = [
    re.compile(r"<>c__DisplayClass\d"),
    re.compile(r"<PrivateImplementationDetails>"),
    re.compile(r"<>[0-9a-z]__\w+"),
    re.compile(r"\bd__\d+`?\d*\b.*\bIAsyncStateMachine\b"),
]
SELF = "tools/ci/check_repo_hygiene.py"
SELF_TESTS = "tools/ci/tests/test_check_repo_hygiene.py"
STUB_TOOL = "tools/unity/StubGen/Program.cs"
STUB_MARKER = "MK-STUB generated"


def git_files(root: Path) -> list[str]:
    r = subprocess.run(["git", "-C", str(root), "ls-files", "-z", "--cached"],
                       capture_output=True, check=False)
    if r.returncode != 0:
        raise RuntimeError(r.stderr.decode(errors="replace").strip() or "git ls-files failed")
    return [p for p in r.stdout.decode("utf-8", errors="replace").split("\0") if p]


def path_violations(paths: list[str]) -> list[str]:
    out = []
    for p in paths:
        low = p.lower()
        for prefix, why in FORBIDDEN_PREFIXES.items():
            if low.startswith(prefix):
                out.append(f"{p}: {why}")
                break
        else:
            name = low.rsplit("/", 1)[-1]
            if name in FORBIDDEN_FILES and "/" not in low:
                out.append(f"{p}: {FORBIDDEN_FILES[name]}")
            elif low.endswith(".fbx") and not low.startswith(FBX_ALLOWED_PREFIX):
                out.append(f"{p}: .fbx outside {FBX_ALLOWED_PREFIX}")
            elif low.endswith(".blend1"):
                out.append(f"{p}: Blender backup file")
            elif low.endswith(".blend") and not low.startswith(BLEND_ALLOWED_PREFIX):
                out.append(f"{p}: .blend outside {BLEND_ALLOWED_PREFIX}")
            elif low.endswith(BUNDLE_SUFFIXES):
                out.append(f"{p}: asset bundle (build output or game asset)")
    return out


def _blend_sha256(path: Path) -> str | None:
    """SHA256 of the .blend, also when the working copy is still a Git LFS pointer."""
    if not path.is_file():
        return None
    data = path.read_bytes()
    match = LFS_OID.search(data[:300]) if data.startswith(b"version https://git-lfs") else None
    return match.group(1).decode() if match else hashlib.sha256(data).hexdigest()


def blend_violations(root: Path, paths: list[str]) -> list[str]:
    blends = [p for p in paths if p.lower().endswith(".blend")]
    if not blends:
        return []
    try:
        record = json.loads((root / INSPECTION_RECORD).read_text(encoding="utf-8"))
    except (OSError, ValueError):
        record = {}
    out = []
    for p in blends:
        entry = record.get(Path(p).name)
        if not isinstance(entry, dict) or entry.get("sha256") != _blend_sha256(root / p):
            out.append(f"{p}: not inspected; run tools/export_authored.py on this exact file")
    return out


def fingerprint_violations(root: Path, paths: list[str]) -> list[str]:
    out = []
    for p in paths:
        if p in (SELF, SELF_TESTS) or Path(p).suffix.lower() not in TEXT_SUFFIXES:
            continue
        f = root / p
        if not f.is_file():
            continue  # staged deletion or missing working copy
        try:
            text = f.read_text(encoding="utf-8", errors="ignore")
        except OSError:
            continue
        for n, line in enumerate(text.splitlines(), 1):
            if any(rx.search(line) for rx in DECOMPILER_FINGERPRINTS):
                out.append(f"{p}:{n}: decompiler fingerprint (reference decompiled code as path:line only)")
                break
    return out


def player_build_violations(root: Path, paths: list[str]) -> list[str]:
    """Unity only builds asset bundles."""
    out = []
    for p in paths:
        low = p.replace("\\", "/").lower()
        if not low.startswith(("unity/", "tools/unity/")) or Path(p).suffix.lower() not in TEXT_SUFFIXES and Path(p).suffix.lower() != ".ps1":
            continue
        f = root / p
        if not f.is_file():
            continue
        for n, line in enumerate(f.read_text(encoding="utf-8", errors="ignore").splitlines(), 1):
            if PLAYER_BUILD.search(line):
                out.append(f"{p}:{n}: Unity must only build asset bundles")
    return out


def stub_violations(root: Path, paths: list[str]) -> list[str]:
    """Stubs come from the game assembly, so they stay local."""
    out = []
    for p in paths:
        if ("/assets/sdk/" in "/" + p.replace("\\", "/").lower() or p.lower().endswith("/assets/sdk.meta")):
            out.append(f"{p}: generated Unity stub")
            continue
        if p in (SELF, SELF_TESTS, STUB_TOOL) or Path(p).suffix.lower() not in TEXT_SUFFIXES:
            continue
        f = root / p
        if f.is_file() and STUB_MARKER in f.read_text(encoding="utf-8", errors="ignore"):
            out.append(f"{p}: contains generated Unity stub code")
    return out


def devtrace_violations(root: Path, paths: list[str]) -> list[str]:
    """正式專案不得引用開發用 trace 外掛。"""
    out = []
    for p in paths:
        low = p.replace("\\", "/").lower()
        if not low.startswith(("client/", "server/")):
            continue
        if "devtrace" in low:
            out.append(f"{p}: production code must not include the trace plugin")
            continue
        f = root / p
        if Path(p).suffix.lower() not in TEXT_SUFFIXES or not f.is_file():
            continue
        if "devtrace" in f.read_text(encoding="utf-8", errors="ignore").lower():
            out.append(f"{p}: production code must not reference the trace plugin")
    return out


def main(argv: list[str] | None = None) -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    ap = argparse.ArgumentParser(description="repo hygiene")
    ap.add_argument("--root", default=str(Path(__file__).resolve().parents[2]))
    a = ap.parse_args(argv)
    root = Path(a.root)
    try:
        paths = git_files(root)
    except (RuntimeError, OSError) as e:
        print(f"[hygiene] error: {e}")
        return 2
    problems = (path_violations(paths) + blend_violations(root, paths) + fingerprint_violations(root, paths)
                + devtrace_violations(root, paths) + player_build_violations(root, paths)
                + stub_violations(root, paths))
    if problems:
        print(f"[hygiene] {len(problems)} problem(s):")
        for p in problems:
            print(f"  {p}")
        return 1
    print(f"[hygiene] OK: {len(paths)} tracked/staged files")
    return 0


if __name__ == "__main__":
    sys.exit(main())
