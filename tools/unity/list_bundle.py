"""列出 bundle 的資產。只讀檔。

自製零件的貼圖（tools/unity/make_textures.py 產生，名稱以 mk_ 開頭）可以在 bundle 裡；遊戲貼圖一律以依賴引用。
結束碼：0 OK / 1 含不允許的 Texture2D / 2 檔案無法讀取。
用法：& .venv\\Scripts\\python.exe tools/unity/list_bundle.py <bundle> [--no-textures | --own-textures mk_]
"""
from __future__ import annotations

import argparse
import json
import sys
from collections import Counter
from pathlib import Path

import UnityPy


def summarize(types: list[str]) -> dict[str, int]:
    return dict(sorted(Counter(types).items()))


def foreign_textures(names: list[str], prefix: str | None) -> list[str]:
    """不是本專案產生的貼圖。prefix 為 None 時任何貼圖都不允許。"""
    return sorted(n for n in names if prefix is None or not n.startswith(prefix))


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("bundle", type=Path)
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--no-textures", action="store_true")
    group.add_argument("--own-textures", metavar="PREFIX", help="只允許名稱以 PREFIX 開頭的 Texture2D")
    args = parser.parse_args(argv)
    if not args.bundle.is_file():
        print(f"[list] ERROR: not found: {args.bundle}")
        return 2
    objects = UnityPy.load(str(args.bundle)).objects
    counts = summarize([o.type.name for o in objects])
    print(json.dumps(counts))
    if args.no_textures or args.own_textures:
        textures = [o.read_typetree()["m_Name"] for o in objects if o.type.name == "Texture2D"]
        bad = foreign_textures(textures, None if args.no_textures else args.own_textures)
        if bad:
            print(f"[list] FAILED: {len(bad)} Texture2D not made by this project: {bad}")
            return 1
        if textures:
            print(f"[list] own textures: {sorted(textures)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
