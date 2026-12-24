"""Blender 本地座標 → Unity 本地座標，以及 clip JSON 的組裝（純邏輯，不需 bpy）。

換算規則以 masterkey.blend 與 bundle 內實際階層比對確認（2026-11-09，手掌、手指、手肘提示、護木、槍機全部吻合）：
非根節點的本地位置 Unity = (-x, y, z)，四元數 Unity (w, x, -y, -z)。根節點另有座標軸轉換，不在這裡處理（動作不驅動根節點）。
"""
from __future__ import annotations

import math

FPS = 30
MARK_NAMES = ("EjectCasing", "PumpCommitted", "ShellInserted")
# 會發聲的關鍵姿勢也標 marker（名稱＝Sound 事件的參數），驗證時與該 state 的事件時間比對。
KEY_POSE_NAMES = ("PumpBack", "PumpForward", "ShellOutRig", "ShellIn", "HandOn", "HandOff", "Trigger")
MARKER_NAMES = MARK_NAMES + KEY_POSE_NAMES


def unity_position(loc: tuple[float, float, float]) -> tuple[float, float, float]:
    return (-loc[0], loc[1], loc[2])


def unity_rotation(q_wxyz: tuple[float, float, float, float]) -> tuple[float, float, float, float]:
    """回傳 Unity 的 (x, y, z, w)。"""
    w, x, y, z = q_wxyz
    return (x, -y, -z, w)


def continuous(quats: list[tuple[float, float, float, float]], reference: tuple | None = None) -> list[tuple[float, float, float, float]]:
    """q 與 -q 是同一個旋轉；相鄰兩格取同一側，Unity 逐分量內插時才不會繞遠路。
    reference：第一格和它取同一側（每個節點用靜止姿勢），不同 clip 的同一個姿勢才會同號，狀態交叉淡化時不繞遠路。"""
    out: list[tuple[float, float, float, float]] = []
    for q in quats:
        prev = out[-1] if out else reference
        if prev is not None and sum(a * b for a, b in zip(prev, q)) < 0:
            q = tuple(-v for v in q)
        out.append(q)
    return out


def frame_times(length_sec: float, fps: int = FPS) -> list[float]:
    """0 到 length_sec 的取樣時間，每格 1/fps，最後一格剛好是長度。"""
    if length_sec <= 0:
        raise ValueError("clip length must be > 0")
    n = math.floor(length_sec * fps + 1e-6)
    times = [i / fps for i in range(n + 1)]
    if length_sec - times[-1] > 1e-6:
        times.append(length_sec)
    return times


def clip_entry(name: str, length_sec: float, tracks: dict[str, dict[str, list]], markers: list[tuple[str, float]]) -> dict:
    """tracks：路徑 → {"times": [...], "position": [(x,y,z) Blender], "rotation": [(w,x,y,z) Blender], "reference": (w,x,y,z) 靜止姿勢（可省略）}。"""
    bad = [m for m, _ in markers if m not in MARKER_NAMES]
    if bad:
        raise ValueError(f"{name}: marker names not allowed: {bad}")
    curves = []
    for path in sorted(tracks):
        t = tracks[path]
        pos = [unity_position(p) for p in t["position"]]
        ref = unity_rotation(t["reference"]) if t.get("reference") else None
        rot = continuous([unity_rotation(r) for r in t["rotation"]], ref)
        # Unity 的 JsonUtility 不支援巢狀陣列：每個分量一個陣列。
        entry = {"path": path, "times": [round(v, 6) for v in t["times"]]}
        for i, k in enumerate("xyz"):
            entry["p" + k] = [round(p[i], 7) for p in pos]
        for i, k in enumerate("xyzw"):
            entry["q" + k] = [round(q[i], 7) for q in rot]
        curves.append(entry)
    return {"name": name, "lengthSec": round(length_sec, 6), "curves": curves,
            "events": [{"name": m, "timeSec": round(s, 6)} for m, s in sorted(markers, key=lambda m: m[1])]}


def quat_angle_deg(a: tuple, b: tuple) -> float:
    """兩個單位四元數（同一格式）之間的旋轉角（度），q 與 -q 視為相同。"""
    dot = min(1.0, abs(sum(x * y for x, y in zip(a, b))))
    return 2.0 * math.degrees(math.acos(dot))


def finger_keys(hand: list[tuple[float, tuple, dict]], open_digits: dict, min_move_mm: float = 40.0,
                min_angle_deg: float = 5.0, at: float = 0.4) -> list[tuple[float, dict]]:
    """手指動作：手在兩種握法之間移動時，中途張開手指（形狀取自 M203 換握過程中張得最開的一格）。

    hand：[(標準化時間, 手掌位置 mm, 手指旋轉 {名稱: 四元數})]。相鄰兩格的手掌移動超過 min_move_mm，而且兩端手形平均
    相差超過 min_angle_deg（換握）時，在兩格之間 at 的位置加一格張開的手指。手形相同的移動（握著彈殼、沿護木拉動）不張開。
    回傳要加的 [(標準化時間, 手指旋轉)]。
    """
    out = []
    for (t0, p0, d0), (t1, p1, d1) in zip(hand, hand[1:]):
        move = math.dist(p0, p1)
        change = sum(quat_angle_deg(d0[n], d1[n]) for n in d0) / max(1, len(d0))
        if t1 > t0 and move > min_move_mm and change > min_angle_deg:
            out.append((round(t0 + (t1 - t0) * at, 6), dict(open_digits)))
    return out
