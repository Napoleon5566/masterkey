"""列出提取的遊戲 clip 綁定了哪些 transform 路徑與屬性，給佔位 clip 使用。

AnimatorController 建置時把所有 clip 的綁定（路徑＋屬性種類）編進 controller；佔位 clip 若沒有同樣的綁定，
relink 換成遊戲 clip 後骨骼不會動（手不動）。只輸出路徑與屬性種類，不輸出關鍵影格；
輸出在 build/（本機），不提交。

結束碼：0 成功 / 2 參數錯誤或檔案無法讀取。
用法（repo 根目錄）：
  & .venv\\Scripts\\python.exe tools/anim/clip_bindings.py <含 .anim 的資料夾> --out build/anim/clip_bindings.json
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

SECTIONS = {"m_RotationCurves": "rotation", "m_EulerCurves": "euler", "m_PositionCurves": "position", "m_ScaleCurves": "scale"}


def bindings(text: str) -> dict:
    """{name, lengthSec, rotation/euler/position/scale: [path…]}；路徑保持出現順序、不重複。"""
    out = {"name": "", "lengthSec": 0.0, **{v: [] for v in SECTIONS.values()}}
    m = re.search(r"^  m_Name: (.*)$", text, re.M)
    out["name"] = m.group(1).strip() if m else ""
    m = re.search(r"^    m_StopTime: (\S+)", text, re.M)
    out["lengthSec"] = float(m.group(1)) if m else 0.0
    starts = [(mm.start(), mm.group(1)) for mm in re.finditer(r"^  (m_\w+):", text, re.M)]
    for i, (pos, key) in enumerate(starts):
        if key not in SECTIONS:
            continue
        end = starts[i + 1][0] if i + 1 < len(starts) else len(text)
        paths = out[SECTIONS[key]]
        for p in re.findall(r"^    path: ?(.*)$", text[pos:end], re.M):
            p = p.strip()
            if p not in paths:
                paths.append(p)
    return out


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("folder", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args(argv)
    if not args.folder.is_dir():
        print(f"[clip-bindings] not a folder: {args.folder}")
        return 2
    clips = {}
    for anim in sorted(args.folder.glob("*.anim")):
        b = bindings(anim.read_text(encoding="utf-8", errors="ignore"))
        clips[b["name"] or anim.stem] = b
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps({"clips": list(clips.values())}, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"[clip-bindings] {len(clips)} clips -> {args.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
