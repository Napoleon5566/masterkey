"""bundle 依賴清單與 AssetRipper 暫存區。

依 StreamingAssets/Windows/Windows.json（遊戲自己的 bundle 清單）的 Dependencies，
從目標 bundle 遞移展開，輸出完整清單；--stage 時把清單上的 bundle 與 Managed/*.dll 複製到暫存目錄，
讓 AssetRipper 用 Open Folder 一次載入。

SPT 安裝只讀：輸出路徑與暫存目錄都不可在 SPT 安裝內。
結束碼：0 OK / 2 參數錯誤、目標檔無法解析、輸出在 SPT 安裝內、暫存目錄非空 /
        50 目標或依賴不在 Windows.json、檔案不存在（不寫輸出）/ 51 複製後 SHA256 不符。

用法（repo 根目錄）：
  & .venv\\Scripts\\python.exe tools/assets/bundle_closure.py
  & .venv\\Scripts\\python.exe tools/assets/bundle_closure.py --stage assets_src/ar_input
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import sys
from pathlib import Path

EXIT_OK, EXIT_ARGS, EXIT_MISSING, EXIT_COPY = 0, 2, 50, 51
REPO = Path(__file__).resolve().parents[2]
BUNDLE_ROOT = Path("EscapeFromTarkov_Data/StreamingAssets/Windows")
MANAGED = Path("EscapeFromTarkov_Data/Managed")


class ClosureError(Exception):
    """目標或依賴不在清單中。"""


def closure(manifest: dict, targets: dict[str, list[str]]) -> dict[str, set[str]]:
    """回傳 {bundle: 需要它的群組}；缺少的 key 以 ClosureError 回報。"""
    used: dict[str, set[str]] = {}
    missing: set[str] = set()
    for group, keys in targets.items():
        stack = list(keys)
        seen: set[str] = set()
        while stack:
            k = stack.pop()
            if k in seen:
                continue
            seen.add(k)
            if k not in manifest:
                missing.add(k)
                continue
            used.setdefault(k, set()).add(group)
            stack.extend(manifest[k].get("Dependencies", []))
    if missing:
        raise ClosureError(", ".join(sorted(missing)))
    return used


def sha256(p: Path) -> str:
    h = hashlib.sha256()
    with p.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def build_report(root: Path, targets: dict[str, list[str]]) -> dict:
    base = root / BUNDLE_ROOT
    manifest_path = base / "Windows.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8-sig"))
    used = closure(manifest, targets)
    missing = [k for k in used if not (base / k).is_file()]
    if missing:
        raise ClosureError("not on disk: " + ", ".join(sorted(missing)))
    direct = {k for keys in targets.values() for k in keys}
    bundles = [{"path": k, "sizeBytes": (base / k).stat().st_size, "crc": manifest[k].get("Crc"),
                "role": "target" if k in direct else "dependency", "usedBy": sorted(used[k])}
               for k in sorted(used)]
    return {"windowsJsonSha256": sha256(manifest_path), "targets": targets,
            "bundleCount": len(bundles), "totalBytes": sum(b["sizeBytes"] for b in bundles), "bundles": bundles}


def stage(root: Path, report: dict, dest: Path) -> tuple[int, int]:
    """複製 bundle（維持相對路徑）與 Managed/*.dll，逐檔比對 SHA256。回傳（bundle 數、dll 數）。"""
    pairs = [(root / BUNDLE_ROOT / b["path"], dest / "bundles" / b["path"]) for b in report["bundles"]]
    dlls = sorted((root / MANAGED).glob("*.dll"))
    pairs += [(d, dest / "Managed" / d.name) for d in dlls]
    for src, dst in pairs:
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(src, dst)
        if sha256(src) != sha256(dst):
            raise OSError(f"sha256 mismatch: {dst}")
    return len(report["bundles"]), len(dlls)


def _inside(path: Path, parent: Path) -> bool:
    return path == parent or parent in path.parents


def main(argv: list[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--spt-root", default=os.environ.get("MK_SPT_ROOT", ""))
    ap.add_argument("--targets", default=str(REPO / "tools/assets/extract_targets.json"))
    ap.add_argument("--out", default=str(REPO / "build/bundle_closure.json"))
    ap.add_argument("--stage", help="暫存目錄（不存在或為空）")
    try:
        args = ap.parse_args(argv)
    except SystemExit:
        return EXIT_ARGS
    root, out = Path(args.spt_root).resolve() if args.spt_root else None, Path(args.out).resolve()
    if root is None or not (root / BUNDLE_ROOT / "Windows.json").is_file():
        print(f"[closure] not an SPT install: {args.spt_root!r}", file=sys.stderr)
        return EXIT_ARGS
    dest = Path(args.stage).resolve() if args.stage else None
    for p in filter(None, (out, dest)):
        if _inside(p, root):
            print(f"[closure] refusing to write inside the SPT install: {p}", file=sys.stderr)
            return EXIT_ARGS
    if dest and dest.exists() and any(dest.iterdir()):
        print(f"[closure] stage directory not empty: {dest}", file=sys.stderr)
        return EXIT_ARGS
    try:
        targets = json.loads(Path(args.targets).read_text(encoding="utf-8"))["targets"]
        report = build_report(root, targets)
    except (OSError, ValueError, KeyError, TypeError, AttributeError) as e:
        print(f"[closure] bad targets or manifest: {e}", file=sys.stderr)
        return EXIT_ARGS
    except ClosureError as e:
        print(f"[closure] missing: {e}", file=sys.stderr)
        return EXIT_MISSING
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(report, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    print(f"[closure] {report['bundleCount']} bundles, {report['totalBytes'] / 1e6:.2f} MB -> {out}")
    if dest:
        try:
            n, d = stage(root, report, dest)
        except OSError as e:
            print(f"[closure] copy failed: {e}", file=sys.stderr)
            return EXIT_COPY
        print(f"[closure] staged {n} bundles and {d} dlls -> {dest}")
    return EXIT_OK


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
