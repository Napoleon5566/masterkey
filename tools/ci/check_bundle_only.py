"""Unity 只能建置 AssetBundle。

靜態檢查 unity/ 與 tools/unity/ 不得出現建置 player 的呼叫或參數。
指定 --output 時，另外檢查建置輸出沒有 player 檔案。

結束碼：0 OK / 1 違規 / 2 參數錯誤。
用法：
  & .venv\\Scripts\\python.exe tools/ci/check_bundle_only.py
  & .venv\\Scripts\\python.exe tools/ci/check_bundle_only.py --output build/bundles
"""
from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path

SCANNED = ("unity", "tools/unity")
TEXT_SUFFIXES = {".cs", ".ps1", ".py", ".json", ".asmdef", ".cmd", ".bat", ".sh", ".yml", ".yaml", ".txt"}
SKIPPED_DIRS = {"Library", "Temp", "Logs", "obj", "bin", "Packages"}
FORBIDDEN = re.compile(r"BuildPlayer|BuildPlayerOptions|-buildWindows64Player|-buildWindowsPlayer|-buildLinux64Player|-buildOSXUniversalPlayer|-buildTarget\s+\S*Player", re.I)
PLAYER_FILES = {"unityplayer.dll", "unitycrashhandler64.exe", "globalgamemanagers", "data.unity3d"}


def scan_sources(root: Path) -> list[str]:
    out = []
    for name in SCANNED:
        folder = root / name
        if not folder.is_dir():
            continue
        for path in folder.rglob("*"):
            if not path.is_file() or path.suffix.lower() not in TEXT_SUFFIXES or SKIPPED_DIRS & set(path.relative_to(folder).parts):
                continue
            for n, line in enumerate(path.read_text(encoding="utf-8", errors="ignore").splitlines(), 1):
                if FORBIDDEN.search(line):
                    out.append(f"{path.relative_to(root).as_posix()}:{n}: player build call")
    return out


def scan_output(folder: Path) -> list[str]:
    out = []
    for path in folder.rglob("*"):
        low = path.name.lower()
        if path.is_dir():
            if low.endswith("_data"):
                out.append(f"{path}: player data folder")
        elif path.suffix.lower() == ".exe" or low in PLAYER_FILES:
            out.append(f"{path}: player output")
    return out


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument("--output", type=Path)
    args = parser.parse_args(argv)
    if args.output is not None and not args.output.is_dir():
        print(f"[bundle-only] ERROR: not a folder: {args.output}")
        return 2
    problems = scan_sources(args.root)
    if args.output is not None:
        problems += scan_output(args.output)
    if problems:
        print(f"[bundle-only] {len(problems)} problem(s):")
        for p in problems:
            print(f"  {p}")
        return 1
    print("[bundle-only] OK")
    return 0


if __name__ == "__main__":
    sys.exit(main())
