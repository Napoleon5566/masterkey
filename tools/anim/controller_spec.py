"""把提取的 launcher AnimatorController 轉成 Unity 建置用的 JSON 規格。

輸出 `unity/MasterkeyAssets/Assets/Masterkey/Editor/AnimControllerSpec.json` 的 `base`：參數、層、狀態、轉換、
blend tree、每個狀態的事件元件（FullName、FullNameHash、事件清單）。clip 只記名稱與長度，由 Unity 的
AnimControllerBuilder 換成 Masterkey 自製 clip 或佔位 clip（relink 時指回遊戲）。不含任何遊戲資產內容。

結束碼：0 成功 / 2 參數錯誤或檔案無法讀取。
用法（repo 根目錄）：
  & .venv\\Scripts\\python.exe tools/anim/controller_spec.py --m203 <controller> <StaticData.asset> --project <ExportedProject 的子資料夾> --out <json>
"""
from __future__ import annotations

import argparse
import json
import re
import sys
import zlib
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from anim_state_events import blocks, clip_index, field, parse_event_lists  # noqa: E402

LEGACY_WEIGHT_LAYER = 2
REF = re.compile(r"\{fileID: (\d+)(?:, guid: ([0-9a-f]{32}))?")


def _ref(body: str, name: str) -> tuple[str, str | None]:
    m = REF.search(field(body, name) or "")
    return (m.group(1), m.group(2)) if m else ("0", None)


def _refs(body: str, name: str) -> list[str]:
    """`name:` 底下的 `- {fileID: …}` 清單（空清單寫成 `name: []`）。"""
    m = re.search(rf"^  {re.escape(name)}:[ \t]*\n((?:  - .*\n|    .*\n)*)", body, re.M)
    return re.findall(r"\{fileID: (\d+)", m.group(1)) if m else []


def _num(body: str, name: str, default: float = 0.0) -> float:
    v = field(body, name)
    return float(v) if v not in (None, "") else default


def _flag(body: str, name: str) -> bool:
    return (field(body, name) or "0").strip() == "1"


def _clip(guid: str | None, clips: dict) -> dict:
    if guid and guid in clips:
        return {"clip": clips[guid][0], "lengthSec": clips[guid][1]}
    return {"clip": f"(missing {guid})", "lengthSec": None}


def _motion(body: str, ctrl: dict, clips: dict) -> dict | None:
    fid, guid = _ref(body, "m_Motion")
    if guid:
        return _clip(guid, clips)
    tree = ctrl.get(fid)
    if not tree or tree[0] != "206":
        return None
    tb = tree[1]
    children = []
    for child in re.split(r"^  - serializedVersion: \d+\n", tb.split("m_Childs:", 1)[1].split("m_BlendParameter:", 1)[0], flags=re.M)[1:]:
        _, cguid = _ref(child, "m_Motion")
        children.append(dict(_clip(cguid, clips), threshold=_num(child, "m_Threshold"), timeScale=_num(child, "m_TimeScale", 1)))
    return {"blendTree": {
        "parameter": field(tb, "m_BlendParameter") or "",
        "parameterY": field(tb, "m_BlendParameterY") or "",
        "type": int(_num(tb, "m_BlendType")),
        "minThreshold": _num(tb, "m_MinThreshold"),
        "maxThreshold": _num(tb, "m_MaxThreshold"),
        "useAutomaticThresholds": _flag(tb, "m_UseAutomaticThresholds"),
        "children": children,
    }}


def _transition(body: str, names: dict) -> dict:
    conds = [{"mode": int(m), "parameter": p, "threshold": float(t)}
             for m, p, t in re.findall(r"- m_ConditionMode: (\d+)\s*\n\s*m_ConditionEvent: (\S+)\s*\n\s*m_EventTreshold: (\S+)", body)]
    dst, _ = _ref(body, "m_DstState")
    return {
        "to": "exit" if _flag(body, "m_IsExit") else names.get(dst, f"(state {dst})"),
        "conditions": conds,
        "hasExitTime": _flag(body, "m_HasExitTime"),
        "exitTime": _num(body, "m_ExitTime"),
        "duration": _num(body, "m_TransitionDuration"),
        "offset": _num(body, "m_TransitionOffset"),
        "hasFixedDuration": _flag(body, "m_HasFixedDuration"),
        "interruptionSource": int(_num(body, "m_InterruptionSource")),
        "orderedInterruption": _flag(body, "m_OrderedInterruption"),
        "canTransitionToSelf": _flag(body, "m_CanTransitionToSelf"),
        "mute": _flag(body, "m_Mute"),
        "solo": _flag(body, "m_Solo"),
    }


def _layer_weight(body: str) -> dict:
    """`DefaultNamespace.LayerWeightStateController`：進入、更新、離開時設定某一層的權重。

    目標層對整個 controller 只有一個，以名稱記在 base 的 `layerWeightTarget`，builder 換成層索引。
    """
    keys = [{"time": float(t), "value": float(v), "inSlope": float(i), "outSlope": float(o), "weightedMode": int(w),
             "inWeight": float(iw), "outWeight": float(ow)}
            for t, v, i, o, w, iw, ow in re.findall(
                r"time: (\S+)\s*\n\s*value: (\S+)\s*\n\s*inSlope: (\S+)\s*\n\s*outSlope: (\S+)\s*\n\s*"
                r"weightedMode: (\S+)\s*\n\s*inWeight: (\S+)\s*\n\s*outWeight: (\S+)", body)]
    return {"start": _num(body, "StartValue"), "end": _num(body, "EndValue"), "keys": keys,
            "preInfinity": int(_num(body, "m_PreInfinity", 2)), "postInfinity": int(_num(body, "m_PostInfinity", 2))}


def masks_from_game(tree: dict, names: dict[int, str]) -> list[list[dict]]:
    """遊戲 bundle 內編譯好的 controller：每層的骨骼遮罩（路徑＋權重）。提取的 .controller 沒有遮罩（m_Mask 為 0）。

    遮罩的路徑是武器模型的階層路徑（CRC32），不一定在 m_TOS；`names` 是 CRC32 → 路徑。查不到的略過並回報。
    """
    names = dict(names)
    names[0] = ""
    out = []
    for layer in tree["m_Controller"]["m_LayerArray"]:
        entries = layer["data"]["m_SkeletonMask"]["data"]["m_Data"]
        missing = [m["m_PathHash"] for m in entries if m["m_PathHash"] not in names]
        if missing:
            raise ValueError(f"{len(missing)} mask paths could not be named")
        out.append([{"path": names[m["m_PathHash"]], "weight": float(m["m_Weight"])} for m in entries])
    return out


def layers_from_game(tree: dict, names: dict[int, str]) -> list[dict]:
    """編譯好的遊戲 controller 每一層的名稱、預設權重、IK pass、遮罩，依遊戲的層順序。"""
    masks = masks_from_game(tree, names)
    out = []
    for layer, mask in zip(tree["m_Controller"]["m_LayerArray"], masks):
        d = layer["data"]
        if d["m_Binding"] not in names:
            raise ValueError(f"layer name hash {d['m_Binding']} could not be named")
        out.append({"name": names[d["m_Binding"]], "defaultWeight": float(d["m_DefaultWeight"]),
                    "ikPass": bool(d["m_IKPass"]), "mask": mask})
    return out


def apply_game_layout(base: dict, game_layers: list[dict], weight_target: int | None) -> None:
    """照遊戲 controller 的層編排改寫 base（就地修改）。

    遊戲讀手部狀態用的是固定的層索引，層的順序必須和遊戲的同款 controller 相同：只留遊戲有的層、照遊戲順序，
    預設權重、IK pass、遮罩取遊戲的值。被拿掉的層不得有狀態。`weight_target` 是遊戲層權重元件的目標層索引
    （同一 controller 只有一個值；沒有這個欄位的版本傳 None，沿用提取時的目標）。
    """
    by_name = {l["name"]: l for l in base["layers"]}
    missing = [g["name"] for g in game_layers if g["name"] not in by_name]
    if missing:
        raise ValueError(f"game layers {missing} are not in the extracted controller")
    kept = {g["name"] for g in game_layers}
    dropped = [l["name"] for l in base["layers"] if l["name"] not in kept and l["states"]]
    if dropped:
        raise ValueError(f"extracted layers {dropped} have states but are not in the game controller")
    layers = []
    for g in game_layers:
        layer = by_name[g["name"]]
        layer.update(defaultWeight=g["defaultWeight"], ikPass=g["ikPass"], mask=g["mask"])
        layers.append(layer)
    base["layers"] = layers
    if weight_target is not None:
        if not 0 <= weight_target < len(layers):
            raise ValueError(f"layer weight target {weight_target} is outside the {len(layers)} game layers")
        base["layerWeightTarget"] = layers[weight_target]["name"]
    elif base.get("layerWeightTarget") and base["layerWeightTarget"] not in kept:
        raise ValueError(f"layer weight target {base['layerWeightTarget']} is not in the game controller")


def read_weight_targets(bundle: Path) -> set[int]:
    """遊戲 bundle 內層權重元件（有 TargetLayerIndex 欄位的 StateMachineBehaviour）的目標層索引。"""
    import UnityPy

    env = UnityPy.load(str(bundle))
    targets = set()
    for o in env.objects:
        if o.type.name != "MonoBehaviour":
            continue
        try:
            t = o.read_typetree()
        except Exception:  # noqa: BLE001 - 沒有型別樹的元件與本工具無關
            continue
        if "TargetLayerIndex" in t and "LayerWeight" in t:
            targets.add(int(t["TargetLayerIndex"]))
    return targets


def read_game_controller(bundle: Path, name: str) -> tuple[dict, dict[int, str]]:
    """回傳（controller typetree, CRC32 → 路徑）。路徑取自 m_TOS 與同一 bundle 內所有 Transform 的階層（每一段後綴）。"""
    import zlib

    import UnityPy

    env = UnityPy.load(str(bundle))
    tree = next((t for t in (o.read_typetree() for o in env.objects if o.type.name == "AnimatorController") if t["m_Name"] == name), None)
    if tree is None:
        raise ValueError(f"{name} not found in {bundle}")
    objects = {o.path_id: o.read_typetree()["m_Name"] for o in env.objects if o.type.name == "GameObject"}
    parents = {}
    for o in env.objects:
        if o.type.name == "Transform":
            t = o.read_typetree()
            parents[o.path_id] = (t["m_GameObject"]["m_PathID"], t["m_Father"]["m_PathID"])
    names = {h: p for h, p in tree["m_TOS"]}
    for pid in parents:
        parts = []
        while pid in parents:
            go, pid = parents[pid]
            parts.append(objects.get(go, ""))
        parts.reverse()
        for i in range(len(parts)):
            path = "/".join(parts[i:])
            names.setdefault(zlib.crc32(path.encode("utf-8")), path)
    return tree, names


def controller(text: str, static_text: str, clips: dict) -> dict:
    ctrl = blocks(text)
    lists = parse_event_lists(static_text)
    root = next(b for c, b in ctrl.values() if c == "91")
    names = {fid: field(b, "m_Name") or "" for fid, (c, b) in ctrl.items() if c == "1102"}
    params = [{"name": n, "type": int(t), "defaultFloat": float(f), "defaultInt": int(i), "defaultBool": b == "1"}
              for n, t, f, i, b in re.findall(
                  r"- m_Name: (.*)\n\s*m_Type: (\d+)\n\s*m_DefaultFloat: (\S+)\n\s*m_DefaultInt: (\S+)\n\s*m_DefaultBool: (\S+)", root)]
    layers = []
    for layer in re.split(r"^  - serializedVersion: \d+\n", root.split("m_AnimatorLayers:", 1)[1], flags=re.M)[1:]:
        sm_id, _ = _ref(layer, "m_StateMachine")
        sm = ctrl[sm_id][1]
        states = []
        for sid in re.findall(r"m_State: \{fileID: (\d+)\}", sm):
            body = ctrl[sid][1]
            beh, weights = None, []
            for bid in _refs(body, "m_StateMachineBehaviours"):
                bb = ctrl.get(bid, ("", ""))[1]
                if field(bb, "FullName") is not None:
                    idx = int(field(bb, "EventsListId") or -1)
                    beh = {"fullName": field(bb, "FullName"), "fullNameHash": int(field(bb, "FullNameHash") or 0),
                           "events": lists[idx] if 0 <= idx < len(lists) else []}
                elif field(bb, "StartValue") is not None:
                    weights.append(_layer_weight(bb))
            states.append({
                "name": names[sid],
                "speed": _num(body, "m_Speed", 1),
                "speedParameter": (field(body, "m_SpeedParameter") or "") if _flag(body, "m_SpeedParameterActive") else "",
                "cycleOffset": _num(body, "m_CycleOffset"),
                "mirror": _flag(body, "m_Mirror"),
                "writeDefaults": _flag(body, "m_WriteDefaultValues"),
                "tag": field(body, "m_Tag") or "",
                "motion": _motion(body, ctrl, clips),
                "behaviour": beh,
                "layerWeights": weights,
                "transitions": [_transition(ctrl[t][1], names) for t in _refs(body, "m_Transitions")],
            })
        default, _ = _ref(sm, "m_DefaultState")
        layers.append({
            "name": field(layer, "m_Name") or "",
            "defaultWeight": _num(layer, "m_DefaultWeight"),
            "blendingMode": int(_num(layer, "m_BlendingMode")),
            "syncedLayerIndex": int(_num(layer, "m_SyncedLayerIndex", -1)),
            "ikPass": _flag(layer, "m_IKPass"),
            "defaultState": names.get(default, ""),
            "states": states,
            "anyStateTransitions": [_transition(ctrl[t][1], names) for t in _refs(sm, "m_AnyStateTransitions")],
            "mask": [],
        })
    # 提取來源（舊版遊戲）的層權重元件固定設定第 2 層。
    target = layers[LEGACY_WEIGHT_LAYER]["name"] if len(layers) > LEGACY_WEIGHT_LAYER else ""
    return {"name": field(root, "m_Name") or "", "parameters": params, "layers": layers, "layerWeightTarget": target}


def state_hash(full_name: str) -> int:
    """Animator.StringToHash：UTF-8 的 CRC32，轉成有號 32 位元（AnimControllerBuilder 會再自我檢查）。"""
    h = zlib.crc32(full_name.encode("utf-8"))
    return h - 2**32 if h >= 2**31 else h


def _mk_transition(to: str, trigger: str | None, has_exit: bool, exit_time: float, duration: float, self_name: str) -> dict:
    return {
        "to": to,
        "conditions": [{"mode": 1, "parameter": trigger, "threshold": 0.0}] if trigger else [],
        "hasExitTime": has_exit, "exitTime": float(exit_time), "duration": float(duration), "offset": 0.0,
        "hasFixedDuration": True, "interruptionSource": 0, "orderedInterruption": True,
        "canTransitionToSelf": to == self_name, "mute": False, "solo": False,
    }


def _layer_weights(lw: dict) -> list[dict]:
    """自訂層權重曲線（目標為 layerWeightTarget，瞄具距離層 Leveling；keys：[標準化時間, 權重]），格式同 LayerWeightStateController。"""
    return [{"start": float(lw["start"]), "end": float(lw["end"]),
             "keys": [{"time": float(k[0]), "value": float(k[1]), "inSlope": 0.0, "outSlope": 0.0, "weightedMode": 0,
                       "inWeight": 1 / 3, "outWeight": 1 / 3} for k in lw["keys"]],
             "preInfinity": 2, "postInfinity": 2}]


def add_masterkey(base: dict, design: dict) -> dict:
    """把 Masterkey 的泵動與逐發裝填狀態併入 base（就地修改），回傳 client 用的摘要。

    - 參數：觸發參數（type 9）。
    - 狀態：clip 為 Masterkey 自製名稱，沒有自製 clip 時由 builder 用 placeholder（M203 clip）並以速度對齊 lengthSec。
    - 事件：只放原生事件（Sound），雜湊取自 base 中同名事件；marks 不進 controller（client 讀 state 進度）。
    - 轉換：設計檔的轉換在前，之後複製 idle 狀態的所有轉換，讓原生要求（切出、擊發、物品欄等）在新狀態中照常可用。
    """
    layer = next((l for l in base["layers"] if l["name"] == design["layer"]), None)
    if layer is None:
        raise ValueError(f"layer {design['layer']} not found")
    names = {s["name"] for s in layer["states"]}
    idle = next((s for s in layer["states"] if s["name"] == design["idleState"]), None)
    if idle is None:
        raise ValueError(f"idle state {design['idleState']} not found")
    templates = {e["name"]: e for s in layer["states"] if s["behaviour"] for e in s["behaviour"]["events"]}
    existing = {p["name"] for p in base["parameters"]}
    for p in design["parameters"]:
        if p in existing:
            raise ValueError(f"parameter {p} already exists")
        base["parameters"].append({"name": p, "type": 9, "defaultFloat": 0.0, "defaultInt": 0, "defaultBool": False})
    new_names = {s["name"] for s in design["states"]}
    if new_names & names:
        raise ValueError(f"states already exist: {sorted(new_names & names)}")
    valid_to = names | new_names
    triggers = set(design["parameters"])
    summary = []
    for d in design["states"]:
        events = []
        for e in d["events"]:
            if e["name"] not in templates:
                raise ValueError(f"{d['name']}: event {e['name']} has no native template")
            events.append(dict(templates[e["name"]], param=e.get("param", ""), normalizedTime=float(e["normalizedTime"]), enabled=True,
                               conditions=[], conditionList=[]))
        weights = []
        if d.get("layerWeight"):
            # 自訂層權重曲線（[標準化時間, 權重]）。泵動要把整把槍往後收（Weapon_anim_override），
            # 瞄具距離層（Leveling）權重 1 時會蓋掉它；原生在檢查、裝填等狀態同樣把權重降為 0。
            weights = _layer_weights(d["layerWeight"])
        elif d.get("layerWeightFrom"):
            src = next((s for s in layer["states"] if s["name"] == d["layerWeightFrom"]), None)
            if src is None:
                raise ValueError(f"{d['name']}: layerWeightFrom {d['layerWeightFrom']} not found")
            weights = json.loads(json.dumps(src["layerWeights"]))
        transitions = []
        for t in d["transitions"]:
            if t["to"] not in valid_to or (t["trigger"] and t["trigger"] not in triggers):
                raise ValueError(f"{d['name']}: bad transition {t}")
            if t["to"] == d["name"]:
                # 每個狀態只有一個事件元件、只記一個上次進度；自我轉換時新舊兩輪交替更新，聲音重複觸發。
                raise ValueError(f"{d['name']}: self transitions repeat its sound events; alternate with a copy of the state")
            transitions.append(_mk_transition(t["to"], t["trigger"], t["hasExitTime"], t["exitTime"], t["duration"], d["name"]))
        transitions += json.loads(json.dumps(idle["transitions"]))
        full = f"{layer['name']}.{d['name']}"
        layer["states"].append({
            "name": d["name"], "speed": 1.0, "speedParameter": "", "cycleOffset": 0.0, "mirror": False,
            "writeDefaults": idle["writeDefaults"], "tag": "",
            "motion": {"clip": d["clip"], "lengthSec": float(d["lengthSec"]), "placeholder": d.get("placeholder") or ""},
            "behaviour": {"fullName": full, "fullNameHash": state_hash(full), "events": events},
            "layerWeights": weights, "transitions": transitions,
        })
        marks = sorted(({"name": m["name"], "normalizedTime": float(m["normalizedTime"])} for m in d["marks"]), key=lambda m: m["normalizedTime"])
        summary.append({"name": d["name"], "shortNameHash": state_hash(d["name"]), "lengthSec": float(d["lengthSec"]), "marks": marks})
    mask = design.get("maskPaths")
    if mask:
        # 遮罩只有 M203 的路徑時，自製 clip 的節點被濾掉。手部層啟用，其他有遮罩的層停用。
        paths = [mask["root"]] + [f"{mask['root']}/{n}" for n in mask["nodes"]]
        for other in base["layers"]:
            if not other["mask"]:
                continue
            have = {m["path"] for m in other["mask"]}
            weight = 1.0 if other is layer else 0.0
            other["mask"] += [{"path": p, "weight": weight} for p in paths if p not in have]
    replaced = []
    for r in design.get("replace", []):
        if "state" not in r:
            continue
        st = next((s for s in layer["states"] if s["name"] == r["state"]), None)
        if st is None or not st["motion"] or "clip" not in st["motion"]:
            raise ValueError(f"replace: {r['state']} is not a single-clip state of {layer['name']}")
        st["motion"] = {"clip": r["clip"], "lengthSec": float(r["lengthSec"]), "placeholder": st["motion"]["clip"],
                        "loop": bool(r.get("loop", False))}
        if r.get("layerWeight"):
            # 收槍（weaponPull）要瞄具距離層（Leveling）權重為 0 才生效；原生卸彈（DISCHARGE INV）沒有降權重。
            st["layerWeights"] = _layer_weights(r["layerWeight"])
        if r.get("sounds") and not st["behaviour"]:
            raise ValueError(f"replace: {r['state']} has no event component for its sounds")
        if st["behaviour"]:
            kept = [e for e in st["behaviour"]["events"] if e["name"] != "Sound"]
            if r.get("sounds") and "Sound" not in templates:
                raise ValueError(f"replace: {r['state']}: no native Sound event to copy")
            sounds = [dict(templates["Sound"], param=s["param"], normalizedTime=float(s["normalizedTime"]), enabled=True,
                           conditions=[], conditionList=[]) for s in r.get("sounds", [])]
            st["behaviour"]["events"] = sorted(kept + sounds, key=lambda e: e["normalizedTime"])
        replaced.append({"state": r["state"], "clip": r["clip"], "lengthSec": float(r["lengthSec"])})
    for r in design.get("replaceTrees", []):
        if "state" not in r:
            continue
        # 瞄具距離層的 blend tree：每個距離的 clip 都換成同一個自製 clip（Masterkey 沒有距離刻度）。
        tl = next((l for l in base["layers"] if l["name"] == r["layer"]), None)
        st = None if tl is None else next((s for s in tl["states"] if s["name"] == r["state"]), None)
        if st is None or not st["motion"] or not st["motion"].get("blendTree"):
            raise ValueError(f"replaceTrees: {r['layer']}.{r['state']} is not a blend tree state")
        for child in st["motion"]["blendTree"]["children"]:
            child["clip"] = r["clip"]
            child["lengthSec"] = float(r["lengthSec"])
        replaced.append({"state": f"{r['layer']}.{r['state']}", "clip": r["clip"], "lengthSec": float(r["lengthSec"])})
    for t in design["entries"]:
        if t["from"] not in names or t["to"] not in new_names or t["trigger"] not in triggers:
            raise ValueError(f"bad entry {t}")
        src = next(s for s in layer["states"] if s["name"] == t["from"])
        src["transitions"].insert(0, _mk_transition(t["to"], t["trigger"], bool(t.get("hasExitTime", False)),
                                                    float(t.get("exitTime", 0.0)), t["duration"], t["from"]))
    for tw in design.get("transitionTweaks", []):
        if "from" not in tw:
            continue
        # 原生的無條件轉換（例如 FIRE 結束回待機）改轉換時間：手不在待機位置時，0 秒的轉換會讓手瞬間跳回去。
        src = next((s for s in layer["states"] if s["name"] == tw["from"]), None)
        hits = [] if src is None else [x for x in src["transitions"] if x["to"] == tw["to"] and not x["conditions"]]
        if not hits:
            raise ValueError(f"transitionTweaks: no unconditional transition {tw['from']} -> {tw['to']}")
        for x in hits:
            # duration 是秒：原生轉換多半是比例時間（hasFixedDuration false，乘上來源狀態長度），
            # FIRE 只有 0.125 秒，0.12 會變成 15 ms（空擊時手 2 幀內彈回）。
            x["duration"] = float(tw["duration"])
            x["hasFixedDuration"] = True
    return {"layer": layer["name"], "parameters": list(design["parameters"]), "states": summary, "replaced": replaced}


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--m203", nargs=2, type=Path, required=True, metavar=("CONTROLLER", "STATIC_DATA"))
    parser.add_argument("--project", type=Path, required=True, help="folder searched for .anim clips")
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--game-bundle", type=Path, help="game bundle holding the compiled controller (layer masks)")
    parser.add_argument("--masterkey", type=Path, help="Masterkey state design (tools/anim/masterkey_states.json)")
    args = parser.parse_args(argv)
    masterkey = None
    try:
        base = controller(args.m203[0].read_text(encoding="utf-8", errors="ignore"),
                          args.m203[1].read_text(encoding="utf-8", errors="ignore"), clip_index(args.project))
        if args.game_bundle:
            targets = read_weight_targets(args.game_bundle)
            if len(targets) > 1:
                raise ValueError(f"game layer weight components target several layers {sorted(targets)}")
            apply_game_layout(base, layers_from_game(*read_game_controller(args.game_bundle, base["name"])),
                              next(iter(targets)) if targets else None)
        if args.masterkey:
            masterkey = add_masterkey(base, json.loads(args.masterkey.read_text(encoding="utf-8")))
    except (OSError, ValueError, KeyError, StopIteration) as exc:
        print(f"[controller-spec] cannot read input: {exc}")
        return 2
    data = {"source": {"controller": args.m203[0].name, "staticData": args.m203[1].name}, "base": base}
    if masterkey:
        data["masterkey"] = masterkey
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    states = sum(len(l["states"]) for l in base["layers"])
    print(f"[controller-spec] {len(base['parameters'])} parameters, {len(base['layers'])} layers, {states} states -> {args.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
