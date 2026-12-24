"""build/baseline.json 的共用寫入程式。

check-env與 inventory_daily.py都經由本模組寫入 baseline，
格式統一，git diff 只顯示內容變動：
  - json.dumps(indent=2, ensure_ascii=False)，UTF-8 無 BOM，換行為 LF，檔尾一個換行。
  - 頂層欄位依 Baseline 的順序；表中沒有的欄位接在後面，維持原本順序。
  - dailyInstall 與 dailyInstall.coreFiles 的欄位也依 Baseline 的順序。
  - map 型欄位（tools）維持寫入者給的順序，不重新排序。
  - 每個工具只更新自己的區塊，其他區塊原樣保留。

CLI（只用標準函式庫，以 repo 內 .venv 的 Python 執行）：
  python baseline_io.py update   --baseline <path> --payload <json> [--ensure-null <field> ...]
  python baseline_io.py reformat --baseline <path>

exit code：
  0  OK
  2  參數或輸入錯誤（payload 或 baseline 無法解析、payload 不是物件、reformat 會改變內容）
"""
from __future__ import annotations

import argparse
import json
import os
import sys
from pathlib import Path

EXIT_OK = 0
EXIT_ARGS = 2

# 02 Baseline 的欄位順序
FIELD_ORDER = (
    "schemaVersion", "createdUtc", "sptRoot", "sptVersion", "clientBuild", "clientVersionRaw",
    "unityVersion", "assemblyCSharpSha256", "itemsJsonPath", "itemsJsonSha256", "tools",
    "assetRipper", "dailyInstall", "gameBundles",
)
DAILY_ORDER = (
    "root", "inventoriedUtc", "sptVersion", "clientBuild", "clientVersionRaw",
    "serverModCount", "pluginCount", "patcherCount", "coreFiles",
)
CORE_ORDER = ("status", "compared", "onlyInDaily", "onlyInTest", "different")


class BaselineError(Exception):
    pass


def _ordered(d: dict, order: tuple[str, ...]) -> dict:
    out = {k: d[k] for k in order if k in d}
    out.update((k, v) for k, v in d.items() if k not in out)
    return out


def normalize(doc: dict) -> dict:
    """依 Baseline 排列欄位；不改任何值。"""
    out = _ordered(doc, FIELD_ORDER)
    daily = out.get("dailyInstall")
    if isinstance(daily, dict):
        daily = _ordered(daily, DAILY_ORDER)
        if isinstance(daily.get("coreFiles"), dict):
            daily["coreFiles"] = _ordered(daily["coreFiles"], CORE_ORDER)
        out["dailyInstall"] = daily
    return out


def dumps(doc: dict) -> str:
    return json.dumps(normalize(doc), indent=2, ensure_ascii=False) + "\n"


def load(path: Path) -> dict:
    try:
        doc = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError) as e:
        raise BaselineError(f"cannot parse {path}: {e}") from e
    if not isinstance(doc, dict):
        raise BaselineError(f"{path}: top level is not an object")
    return doc


def write(path: Path, doc: dict) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_name(path.name + ".tmp")
    tmp.write_bytes(dumps(doc).encode("utf-8"))
    os.replace(tmp, path)


def update_sections(path: Path, sections: dict, ensure_null: tuple[str, ...] = ()) -> list[str]:
    """只替換 sections 中的欄位，其他欄位原樣保留；回傳保留的欄位名稱（原順序）。"""
    doc = load(path) if path.is_file() else {}
    kept = [k for k in doc if k not in sections]
    doc.update(sections)
    for k in ensure_null:
        doc.setdefault(k, None)
    write(path, doc)
    return kept


def reformat(path: Path) -> bool:
    """以統一格式重寫；內容（解析後的值）必須不變。回傳是否有改寫。"""
    raw = path.read_bytes()
    doc = load(path)
    text = dumps(doc)
    if json.loads(text) != doc:
        raise BaselineError("reformat would change content; refusing")
    if raw == text.encode("utf-8"):
        return False
    write(path, doc)
    return True


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    sub = ap.add_subparsers(dest="cmd", required=True)
    up = sub.add_parser("update")
    up.add_argument("--baseline", required=True)
    up.add_argument("--payload", required=True)
    up.add_argument("--ensure-null", nargs="*", default=[])
    rf = sub.add_parser("reformat")
    rf.add_argument("--baseline", required=True)
    try:
        a = ap.parse_args(argv)
    except SystemExit as e:
        return EXIT_ARGS if e.code else EXIT_OK
    try:
        baseline = Path(a.baseline)
        if a.cmd == "update":
            payload = load(Path(a.payload))
            kept = update_sections(baseline, payload, tuple(a.ensure_null))
            print(f"[baseline_io] updated {', '.join(payload)}; kept: {', '.join(kept)}")
        else:
            if not baseline.is_file():
                raise BaselineError(f"baseline missing: {baseline}")
            changed = reformat(baseline)
            print(f"[baseline_io] {'reformatted' if changed else 'already normalized'}: {baseline}")
    except BaselineError as e:
        print(f"[baseline_io] error: {e}", file=sys.stderr)
        return EXIT_ARGS
    return EXIT_OK


if __name__ == "__main__":
    sys.exit(main())
