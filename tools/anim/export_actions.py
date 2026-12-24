"""把 art/authored/anim/masterkey_actions.blend 的動作逐幀取樣，換算成 Unity 本地座標寫成 JSON。

  & $env:MK_BLENDER_EXE -b assets_src/built/masterkey.blend -P tools/anim/export_actions.py -- --actions art/authored/anim/masterkey_actions.blend --out build/anim/clips.json

每個 Action 是一個 clip（名稱與 masterkey_states.json 的 clip 相同），每個 slot 對應模型中同名的物件。
路徑是從 Blender 根物件到該物件的名稱鏈，等於 Unity 中相對 Animator（模型根）的路徑。
pose marker 轉成事件（只允許 EjectCasing、PumpCommitted、ShellInserted）。
結束碼：0 成功 / 4 marker 名稱不在允許清單或資料錯誤 / 6 匯出失敗。
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

import bpy

sys.path.insert(0, str(Path(__file__).resolve().parent))

from anim_math import FPS, clip_entry, frame_times  # noqa: E402


def object_path(obj) -> str:
    names = []
    while obj is not None:
        names.append(obj.name)
        obj = obj.parent
    return "/".join(reversed(names))


def sample(action) -> dict:
    length = float(action.get("mk_length_sec") or (action.frame_range[1] / FPS))
    scene = bpy.context.scene
    scene.render.fps = FPS
    users = []
    rest = {}
    basis = {}
    for slot in action.slots:
        obj = bpy.data.objects.get(slot.name_display)
        if obj is None:
            raise LookupError(f"{action.name}: no object named {slot.name_display}")
        # matrix_local 要等 depsgraph 更新才會變；直接由 parent inverse 與 basis 計算。
        rest[obj.name] = tuple((obj.matrix_parent_inverse @ obj.matrix_basis).decompose()[1])
        basis[obj.name] = (obj.matrix_basis.copy(), obj.rotation_mode)  # 指定動作前的靜止姿勢，作為四元數取側的參考
        obj.rotation_mode = "QUATERNION"  # 動作的旋轉是 rotation_quaternion 曲線
        ad = obj.animation_data_create()
        ad.action = action
        ad.action_slot = slot
        users.append(obj)
    times = frame_times(length)
    tracks = {object_path(o): {"times": times, "position": [], "rotation": [], "reference": rest[o.name]} for o in users}
    for t in times:
        f = t * FPS
        scene.frame_set(int(f), subframe=f - int(f))
        for o in users:
            loc, rot, _ = o.matrix_local.decompose()
            tr = tracks[object_path(o)]
            tr["position"].append(tuple(loc))
            tr["rotation"].append(tuple(rot))
    for o in users:
        o.animation_data.action = None
        o.rotation_mode = basis[o.name][1]
        o.matrix_basis = basis[o.name][0]  # 回到靜止姿勢，下一個 clip 的參考才正確
    bpy.context.view_layer.update()
    markers = [(m.name, m.frame / FPS) for m in action.pose_markers]
    return dict(clip_entry(action.name, length, tracks, markers), loop=bool(action.get("mk_loop", False)))


def main() -> int:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(prog="export_actions")
    parser.add_argument("--actions", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args(argv)
    try:
        with bpy.data.libraries.load(str(args.actions.resolve())) as (src, dst):
            dst.actions = list(src.actions)
        clips = [sample(a) for a in dst.actions if a is not None]
    except (LookupError, ValueError) as exc:
        print(f"[export-actions] {exc}", file=sys.stderr)
        return 4
    except (OSError, RuntimeError) as exc:
        print(f"[export-actions] failed: {exc}", file=sys.stderr)
        return 6
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps({"fps": FPS, "clips": clips}, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    print(f"[export-actions] {len(clips)} clips -> {args.out}")
    return 0


if __name__ == "__main__":
    code = main()
    sys.stdout.flush()
    import os
    os._exit(code)
