"""產生 24 位小寫 hex 的物品 ID，並對資料庫檢查不重複。

前 8 位是目前的 Unix 時間（與 MongoId 相同的結構），其餘隨機。ID 寫進 ModIds.cs 後不得更改。
結束碼：0 OK / 2 參數錯誤或找不到資料庫。

用法（repo 根目錄）：
  & .venv\\Scripts\\python.exe tools/gen-id.py --names Masterkey MasterkeyTube
"""
from __future__ import annotations

import argparse
import json
import os
import re
import secrets
import sys
import time
from pathlib import Path

ITEMS = Path("SPT_Runtime/SPT_Data/database/templates/items.json")
EXIT_OK, EXIT_ARGS = 0, 2


def new_id(now: int) -> str:
    return f"{now & 0xFFFFFFFF:08x}" + secrets.token_hex(8)


def generate(names: list[str], taken: set[str], now: int) -> dict[str, str]:
    out: dict[str, str] = {}
    for name in names:
        value = new_id(now)
        while value in taken or value in out.values():
            value = new_id(now)
        out[name] = value
    return out


def main(argv: list[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--names", nargs="+", required=True)
    ap.add_argument("--spt-root", default=os.environ.get("MK_SPT_ROOT", ""))
    try:
        args = ap.parse_args(argv)
    except SystemExit:
        return EXIT_ARGS
    items = Path(args.spt_root) / ITEMS
    if not args.spt_root or not items.is_file():
        print(f"[gen-id] items.json not found under {args.spt_root!r}", file=sys.stderr)
        return EXIT_ARGS
    bad = [n for n in args.names if not re.fullmatch(r"[A-Za-z][A-Za-z0-9]*", n)]
    if bad or len(set(args.names)) != len(args.names):
        print(f"[gen-id] bad or duplicate names: {bad or args.names}", file=sys.stderr)
        return EXIT_ARGS
    taken = set(json.loads(items.read_text(encoding="utf-8-sig")))
    for name, value in generate(args.names, taken, int(time.time())).items():
        print(f'    public const string {name} = "{value}";')
    return EXIT_OK


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
