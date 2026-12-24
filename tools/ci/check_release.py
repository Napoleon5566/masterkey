"""發佈包檢查：發佈 zip 不得含開發用 trace 外掛。

檔名與檔案內容都檢查，內容同時比對 UTF-8 與 UTF-16（.NET 字串常數是 UTF-16）。

結束碼：0 OK / 1 發佈包含有外掛 / 2 參數錯誤或 zip 無法讀取。
用法：& .venv\\Scripts\\python.exe tools/ci/check_release.py build/release/<zip>
"""
from __future__ import annotations

import argparse
import sys
import zipfile
from pathlib import Path

MARKERS = ("devtrace", "local.masterkey.devtrace", "mk-dev-trace")


def contains_marker(data: bytes) -> str | None:
    low = data.lower()
    for marker in MARKERS:
        if marker.encode("utf-8") in low or marker.encode("utf-16-le") in low:
            return marker
    return None


def check(path: Path) -> list[str]:
    problems = []
    with zipfile.ZipFile(path) as z:
        for info in z.infolist():
            if info.is_dir():
                continue
            if any(m in info.filename.lower() for m in MARKERS):
                problems.append(f"{info.filename}: file name matches the trace plugin")
                continue
            marker = contains_marker(z.read(info))
            if marker:
                problems.append(f"{info.filename}: content contains {marker}")
    return problems


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("zip", type=Path)
    args = parser.parse_args(argv)
    try:
        problems = check(args.zip)
    except (OSError, zipfile.BadZipFile) as e:
        print(f"[release] ERROR: {e}")
        return 2
    if problems:
        print(f"[release] {len(problems)} problem(s):")
        for p in problems:
            print(f"  {p}")
        return 1
    print("[release] OK: no trace plugin in the package")
    return 0


if __name__ == "__main__":
    sys.exit(main())
