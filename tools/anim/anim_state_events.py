"""從提取的 M203 animator 資料列出每個 state 的事件與標準化時間。

遊戲的 launcher 動畫事件不在 clip 裡，而是 state 上的 behaviour 依標準化時間發出。
每個 state 的 behaviour 帶 `FullName` 與 `EventsListId`，事件清單在 `<controller>_StaticData.asset` 的
`_stateHashToEventsCollection[EventsListId]`；clip 長度取 `.anim` 的 `m_StopTime`（以 `.meta` 的 guid 對應）。
輸出只含 state、clip 名稱、長度、事件名稱與時間，不含遊戲資產內容。

結束碼：0 成功 / 2 參數錯誤或檔案無法讀取。
用法（repo 根目錄）：
  & .venv\\Scripts\\python.exe tools/anim/anim_state_events.py <controller> <StaticData.asset> <ExportedProject> --out build/anim/anim_state_events.json
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

BLOCK = re.compile(r"^--- !u!(\d+) &(\d+)\s*$", re.M)


def blocks(text: str) -> dict[str, tuple[str, str]]:
    """Unity YAML：fileID → (class id, 區塊內容)。"""
    out = {}
    marks = list(BLOCK.finditer(text))
    for i, m in enumerate(marks):
        end = marks[i + 1].start() if i + 1 < len(marks) else len(text)
        out[m.group(2)] = (m.group(1), text[m.end():end])
    return out


def field(body: str, name: str) -> str | None:
    m = re.search(rf"^\s*{re.escape(name)}:[ \t]*(.*)$", body, re.M)
    return m.group(1).strip() if m else None


def parse_event_lists(text: str) -> list[list[dict]]:
    """`_stateHashToEventsCollection` 的每一組 `_animationEvents`，保持原順序。"""
    start = text.index("_stateHashToEventsCollection:")
    lists: list[list[dict]] = []
    for group in re.split(r"^  - _animationEvents:", text[start:], flags=re.M)[1:]:
        events = []
        for ev in re.split(r"^    - Parameter:", group, flags=re.M)[1:]:
            head, _, cond_text = ev.partition("EventConditions:")
            conditions = []
            for c in re.split(r"^      - ", cond_text, flags=re.M)[1:]:
                c = "  " + c
                conditions.append({
                    "parameter": field(c, "ParameterName") or "",
                    "paramType": int(field(c, "ConditionParamType") or 0),
                    "mode": int(field(c, "ConditionMode") or 0),
                    "bool": (field(c, "BoolValue") or "0") == "1",
                    "float": float(field(c, "FloatValue") or 0),
                    "int": int(field(c, "IntValue") or 0),
                })
            events.append({
                "name": field(head, "_functionName") or "",
                "nameHash": int(field(head, "_functionNameHash") or 0),
                "normalizedTime": float(field(head, "_time") or 0),
                "param": field(head, "StringParam") or "",
                "paramType": int(field(head, "ParamType") or 0),
                "paramBool": (field(head, "BoolParam") or "0") == "1",
                "paramFloat": float(field(head, "FloatParam") or 0),
                "paramInt": int(field(head, "IntParam") or 0),
                "enabled": (field(head, "Enabled") or "1") == "1",
                "conditions": [f"{c['parameter']} mode {c['mode']}" for c in conditions],
                "conditionList": conditions,
            })
        lists.append(events)
    return lists


def clip_index(project: Path) -> dict[str, tuple[str, float]]:
    """guid → (clip 名稱, 長度秒)。"""
    out = {}
    for meta in project.rglob("*.anim.meta"):
        guid = field(meta.read_text(encoding="utf-8", errors="ignore"), "guid")
        anim = meta.with_suffix("")
        if not guid or not anim.exists():
            continue
        body = anim.read_text(encoding="utf-8", errors="ignore")
        out[guid] = (field(body, "m_Name") or anim.stem, float(field(body, "m_StopTime") or 0))
    return out


def build(controller: Path, static_data: Path, project: Path) -> list[dict]:
    ctrl = blocks(controller.read_text(encoding="utf-8", errors="ignore"))
    lists = parse_event_lists(static_data.read_text(encoding="utf-8", errors="ignore"))
    clips = clip_index(project)
    rows = []
    for _, (cls, body) in ctrl.items():
        if cls != "1102":
            continue
        name = field(body, "m_Name") or ""
        motion = field(body, "m_Motion") or ""
        guid = re.search(r"guid:\s*([0-9a-f]{32})", motion)
        if guid and guid.group(1) in clips:
            clip, length = clips[guid.group(1)]
        elif guid:
            clip, length = f"(missing {guid.group(1)})", None
        else:
            clip, length = "(blend tree)" if "fileID: 206" in motion else "(none)", None
        state, events = name, []
        for ref in re.findall(r"^  - \{fileID: (\d+)\}", body.split("m_StateMachineBehaviours:", 1)[-1].split("m_Motion:", 1)[0], re.M):
            beh = ctrl.get(ref, ("", ""))[1]
            full, idx = field(beh, "FullName"), field(beh, "EventsListId")
            if full:
                state = full
            if idx is not None and int(idx) < len(lists):
                events += [dict(e, keyPose="") for e in lists[int(idx)]]
        rows.append({"state": state, "baseClip": clip, "baseLengthSec": length, "replacedBy": "", "events": events})
    return sorted(rows, key=lambda r: r["state"])


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("controller", type=Path)
    parser.add_argument("static_data", type=Path)
    parser.add_argument("project", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args(argv)
    try:
        rows = build(args.controller, args.static_data, args.project)
    except (OSError, ValueError) as exc:
        print(f"[anim-state-events] cannot read input: {exc}")
        return 2
    data = {"source": {"controller": args.controller.name, "staticData": args.static_data.name}, "states": rows}
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"[anim-state-events] {len(rows)} states, {sum(len(r['events']) for r in rows)} events -> {args.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
