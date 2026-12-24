"""把 M203 原生動作的武器晃動（Weapon_anim_override）併進 Masterkey 自製 clip。

自製動作只驅動支撐手與護木，整把槍不會傾斜、晃動，看起來僵硬。M203 的切換、擊發、檢查動作都有武器晃動；
建置時從提取的 M203 clip（assets_src，唯讀、不提交）取樣，依自製 clip 的長度等比縮放後加進 build/anim/clips.json。
對應關係在 tools/anim/masterkey_states.json 的 weaponMotion（自製 clip → M203 clip）。
用法：.venv/Scripts/python.exe tools/anim/merge_weapon_motion.py --clips build/anim/clips.json --states tools/anim/masterkey_states.json --m203 <m203 資料夾>
結束碼：0 成功 / 2 輸入錯誤。
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

import m203_pose  # noqa: E402
from anim_math import continuous, frame_times  # noqa: E402

PATH = "Weapon_root_original_position/Weapon_anim_override"


def curve_from(clip_text: str, times: list[float], length_sec: float) -> dict:
    """M203 clip 的武器晃動，依長度比例取樣在 times 上（Unity 本地座標，位置公尺、四元數 xyzw）。"""
    c = m203_pose.parse_clip(clip_text)
    pos = c["position"].get(PATH)
    rot = c["rotation"].get(PATH) or None
    eul = c["euler"].get(PATH)
    if pos is None or (rot is None and eul is None):
        raise ValueError(f"the M203 clip does not animate {PATH}")
    src_len = max(k[0] for k in pos)
    entry = {"path": PATH, "times": [round(t, 6) for t in times]}
    ps, qs = [], []
    for t in times:
        s = t / length_sec * src_len
        ps.append(m203_pose.sample(pos, s))
        q = m203_pose.sample(rot, s) if rot else m203_pose.euler_to_quat(*m203_pose.sample(eul, s))
        qs.append(m203_pose.normalize(q))
    qs = continuous(qs, (0.0, 0.0, 0.0, 1.0))
    for i, k in enumerate("xyz"):
        entry["p" + k] = [round(p[i], 7) for p in ps]
    for i, k in enumerate("xyzw"):
        entry["q" + k] = [round(q[i], 7) for q in qs]
    return entry


def root_to_local_mm(v):
    """下掛根座標的位移 → Weapon_anim_override 的本地座標（父節點 Weapon_root_original_position 相對根轉 -90 度 X）。
    Rx(-90) 把本地 (x, y, z) 轉成根座標 (x, z, -y)，反過來根座標 (x, y, z) 是本地 (x, -z, y)。"""
    x, y, z = v
    return (x, -z, y)


def _smooth(pts, u):
    """關鍵影格之間用 smoothstep（漸入漸出）：收槍不會在一瞬間跳到位（否則開鏡泵動時瞄準鏡抽動）。"""
    if u <= pts[0][0]:
        return pts[0][1]
    for (t0, v0), (t1, v1) in zip(pts, pts[1:]):
        if u <= t1:
            f = 0.0 if t1 == t0 else (u - t0) / (t1 - t0)
            f = f * f * (3 - 2 * f)
            return tuple(a + (b - a) * f for a, b in zip(v0, v1))
    return pts[-1][1]


def pull_curve(keys: list, times: list[float]) -> dict:
    """weaponPull 的關鍵影格（[標準化時間, x, y, z] mm，根座標）線性內插到 times（clip 長度 = 1）。"""
    pts = sorted((float(k[0]), root_to_local_mm(k[1:4])) for k in keys)
    length = times[-1]
    entry = {"path": PATH, "times": [round(t, 6) for t in times]}
    vals = [_smooth(pts, t / length) for t in times]
    for i, k in enumerate("xyz"):
        entry["p" + k] = [round(v[i] / 1000.0, 7) for v in vals]
    for k, c in zip("xyzw", (0.0, 0.0, 0.0, 1.0)):
        entry["q" + k] = [c] * len(times)
    return entry


def merge_pull(clips: dict, pulls: dict[str, list]) -> list[str]:
    done = []
    for clip in clips["clips"]:
        keys = pulls.get(clip["name"])
        if not keys:
            continue
        if any(c["path"] == PATH for c in clip["curves"]):
            raise ValueError(f"{clip['name']} already animates {PATH}")
        clip["curves"].append(pull_curve(keys, clip["curves"][0]["times"]))
        done.append(f"{clip['name']}<-pull")
    return done


def add_rest(clips: dict, rest: dict[str, float]) -> list[str]:
    """weaponRest：只把 Weapon_anim_override 固定在原點的自製 clip（瞄具距離層，replaceTrees）。
    M203 的距離 clip 在這一層只控制這個節點，每個距離都是原點（刻度在 Sight 層的 levering_bone，Masterkey 沒有）。"""
    have = {c["name"] for c in clips["clips"]}
    done = []
    for name, length in rest.items():
        if name in have:
            raise ValueError(f"{name} is already an authored clip")
        clips["clips"].append({"name": name, "lengthSec": float(length), "loop": False, "events": [],
                               "curves": [pull_curve([[0, 0, 0, 0], [1, 0, 0, 0]], frame_times(float(length)))]})
        done.append(f"{name}<-rest")
    return done


def merge(clips: dict, mapping: dict[str, str], m203_dir: Path) -> list[str]:
    done = []
    for clip in clips["clips"]:
        src = mapping.get(clip["name"])
        if not src:
            continue
        if any(c["path"] == PATH for c in clip["curves"]):
            raise ValueError(f"{clip['name']} already animates {PATH}")
        times = clip["curves"][0]["times"]
        clip["curves"].append(curve_from((m203_dir / f"{src}.anim").read_text(encoding="utf-8"), times, clip["lengthSec"]))
        done.append(f"{clip['name']}<-{src}")
    return done


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--clips", required=True, type=Path)
    parser.add_argument("--states", required=True, type=Path)
    parser.add_argument("--m203", required=True, type=Path)
    args = parser.parse_args(argv)
    try:
        clips = json.loads(args.clips.read_text(encoding="utf-8"))
        design = json.loads(args.states.read_text(encoding="utf-8"))
        mapping = {k: v for k, v in design.get("weaponMotion", {}).items() if not k.startswith("_")}
        pulls = {k: v for k, v in design.get("weaponPull", {}).items() if not k.startswith("_")}
        if set(mapping) & set(pulls):
            raise ValueError(f"clips with both weaponMotion and weaponPull: {sorted(set(mapping) & set(pulls))}")
        rest = {k: v for k, v in design.get("weaponRest", {}).items() if not k.startswith("_")}
        done = merge(clips, mapping, args.m203) + merge_pull(clips, pulls) + add_rest(clips, rest)
    except (OSError, ValueError, KeyError) as exc:
        print(f"[weapon-motion] {exc}")
        return 2
    args.clips.write_text(json.dumps(clips, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    print(f"[weapon-motion] {len(done)} clips: {', '.join(done)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
