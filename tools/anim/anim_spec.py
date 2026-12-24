"""產生 AnimSpec（`unity/MasterkeyAssets/Assets/Masterkey/Editor/AnimSpec.json`），PrefabValidator 依它檢查動畫（exit 45）。

- actions：11 個動作 → 自製 clip、目標時長、必要時間點。
- states：每個使用自製 clip 的狀態，要和關鍵姿勢對齊的事件（標準化時間）。來源：Masterkey 狀態的 marks 與 Sound、
  被替換狀態的 Sound（masterkey_states.json），以及 AnimStateEvents 中有 keyPose 的原生事件。
  自製 clip 在關鍵姿勢上的 marker（名稱＝事件名稱或 Sound 參數，export_actions 寫進 clips.json）必須在 ±1 幀內。

用法（repo 根目錄）：
  & .venv\\Scripts\\python.exe tools/anim/anim_spec.py --states tools/anim/masterkey_states.json --state-events build/anim/anim_state_events.json --out unity/MasterkeyAssets/Assets/Masterkey/Editor/AnimSpec.json
結束碼：0 成功 / 2 資料錯誤。
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from anim_math import FPS, MARKER_NAMES  # noqa: E402

LENGTH_TOLERANCE = 0.10
ALIGN_FRAMES = 1.0


def _native(state_events: dict, state: str) -> list[dict]:
    for s in state_events.get("states", []):
        if s["state"] == state or s["state"].endswith("." + state):
            return s["events"]
    return []


def _event(name: str, t: float, where: str) -> dict:
    if name not in MARKER_NAMES:
        raise ValueError(f"{where}: {name} has no marker name in anim_math.MARKER_NAMES")
    return {"name": name, "normalizedTime": round(float(t), 6)}


def build(design: dict, state_events: dict) -> dict:
    states = []
    for d in design["states"]:
        events = [_event(m["name"], m["normalizedTime"], d["name"]) for m in d["marks"]]
        events += [_event(e["param"], e["normalizedTime"], d["name"]) for e in d["events"] if e["name"] == "Sound"]
        states.append({"state": d["name"], "clip": d["clip"], "lengthSec": float(d["lengthSec"]), "keyEvents": events})
    for r in design.get("replace", []):
        if "state" not in r:
            continue
        events = [_event(s["param"], s["normalizedTime"], r["state"]) for s in r.get("sounds", [])]
        events += [_event(e["keyPose"], e["normalizedTime"], r["state"]) for e in _native(state_events, r["state"])
                   if e.get("keyPose") and e.get("enabled", True)]
        states.append({"state": r["state"], "clip": r["clip"], "lengthSec": float(r["lengthSec"]), "keyEvents": events})
    for s in states:
        s["keyEvents"].sort(key=lambda e: (e["normalizedTime"], e["name"]))
    clips = {s["clip"] for s in states}
    actions = []
    for a in design["actions"]["list"]:
        if a["clip"] not in clips:
            raise ValueError(f"action {a['action']}: clip {a['clip']} is not used by any state")
        bad = [m for m in a["requires"] if m not in MARKER_NAMES]
        if bad:
            raise ValueError(f"action {a['action']}: unknown required events {bad}")
        actions.append({"action": a["action"], "clip": a["clip"], "targetSec": float(a["targetSec"]), "requires": list(a["requires"])})
    if len(actions) != 11:
        raise ValueError(f"the design lists 11 actions, found {len(actions)}")
    return {"fps": FPS, "lengthTolerance": LENGTH_TOLERANCE, "alignFrames": ALIGN_FRAMES, "actions": actions, "states": states}


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="anim_spec")
    parser.add_argument("--states", required=True, type=Path)
    parser.add_argument("--state-events", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args(argv)
    try:
        spec = build(json.loads(args.states.read_text(encoding="utf-8")), json.loads(args.state_events.read_text(encoding="utf-8")))
    except (OSError, ValueError, KeyError) as exc:
        print(f"[anim-spec] {exc}", file=sys.stderr)
        return 2
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps(spec, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"[anim-spec] {len(spec['actions'])} actions, {len(spec['states'])} states -> {args.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
