"""從提取的 M203 clip（assets_src，唯讀、不提交）讀出某個時間的手部姿勢，作為自製動作的錨點。

只在產生動作初稿時讀取（draft_actions.py）；repo 內不保存 M203 的 clip。座標為 Unity、相對 launcher 模型根。
- 四元數曲線（m_RotationCurves）：value {x,y,z,w}
- Euler 曲線（m_EulerCurves，localEulerAnglesRaw，度）：XYZ 順序（見 euler_to_quat）
- 位置曲線（m_PositionCurves）：value {x,y,z}，公尺
"""
from __future__ import annotations

import math
import re

_SECTIONS = ("m_RotationCurves", "m_CompressedRotationCurves", "m_EulerCurves", "m_PositionCurves", "m_ScaleCurves", "m_FloatCurves")
_KEY = re.compile(r"time: (\S+)\s*\n\s*value: \{([^}]*)\}")
_CURVE = re.compile(r"^  - curve:\n(.*?)^    path: ([^\n]*)$", re.M | re.S)


def _section(text: str, name: str) -> str:
    start = text.find(f"  {name}:")
    if start < 0:
        return ""
    end = min((i for i in (text.find(f"  {n}:", start + 1) for n in _SECTIONS if n != name) if i > start), default=len(text))
    return text[start:end]


def _values(body: str) -> dict[str, float]:
    return {k.strip(): float(v) for k, v in (p.split(":") for p in body.split(","))}


def parse_clip(text: str) -> dict[str, dict[str, list[tuple[float, tuple]]]]:
    """回傳 {"rotation"|"euler"|"position": {path: [(time, value tuple)]}}。"""
    out: dict[str, dict] = {}
    for kind, name, axes in (("rotation", "m_RotationCurves", "xyzw"), ("euler", "m_EulerCurves", "xyz"), ("position", "m_PositionCurves", "xyz")):
        curves = {}
        for body, path in _CURVE.findall(_section(text, name)):
            keys = []
            for t, v in _KEY.findall(body):
                d = _values(v)
                keys.append((float(t), tuple(d[a] for a in axes)))
            curves[path.strip()] = keys
        out[kind] = curves
    return out


def sample(keys: list[tuple[float, tuple]], t: float) -> tuple:
    """關鍵影格之間線性內插（M203 clip 每 1/30 秒一格，足夠作為錨點）。"""
    if t <= keys[0][0]:
        return keys[0][1]
    for (t0, v0), (t1, v1) in zip(keys, keys[1:]):
        if t <= t1:
            f = 0.0 if t1 == t0 else (t - t0) / (t1 - t0)
            return tuple(a + (b - a) * f for a, b in zip(v0, v1))
    return keys[-1][1]


def _qmul(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (aw * bx + ax * bw + ay * bz - az * by,
            aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw,
            aw * bw - ax * bx - ay * by - az * bz)


def euler_to_quat(x: float, y: float, z: float) -> tuple[float, float, float, float]:
    """clip 的 localEulerAnglesRaw（度，M203 的 Euler 曲線 m_RotationOrder 全為 0＝XYZ）：先 X、再 Y、再 Z，q = qZ · qY · qX。
    以 M203 model prefab 的 Base HumanLDigit11 驗證：clip 的 (56.466, 12.834, 6.778) 等於 prefab 的 m_LocalRotation。回傳 (x, y, z, w)。"""
    def axis(i, deg):
        h = math.radians(deg) / 2
        v = [0.0, 0.0, 0.0]
        v[i] = math.sin(h)
        return (v[0], v[1], v[2], math.cos(h))
    return _qmul(_qmul(axis(2, z), axis(1, y)), axis(0, x))


def normalize(q):
    n = math.sqrt(sum(c * c for c in q))
    return tuple(c / n for c in q)


def pose(text: str, t: float) -> dict[str, dict[str, tuple | None]]:
    """{path: {"position": (x,y,z) | None, "rotation": (x,y,z,w) | None}}，Unity 本地座標。"""
    c = parse_clip(text)
    out: dict[str, dict] = {}
    for path, keys in c["position"].items():
        out.setdefault(path, {"position": None, "rotation": None})["position"] = sample(keys, t)
    for path, keys in c["rotation"].items():
        out.setdefault(path, {"position": None, "rotation": None})["rotation"] = normalize(sample(keys, t))
    for path, keys in c["euler"].items():
        out.setdefault(path, {"position": None, "rotation": None})["rotation"] = normalize(euler_to_quat(*sample(keys, t)))
    return out
