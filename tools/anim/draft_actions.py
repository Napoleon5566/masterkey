"""以關鍵影格產生 Masterkey 動作初稿，只把 Action 存成 art/authored/anim/masterkey_actions.blend。

在建好的模型上執行（模型本身不存）：
  & $env:MK_BLENDER_EXE -b assets_src/built/masterkey.blend -P tools/anim/draft_actions.py -- --states tools/anim/masterkey_states.json --m203 <提取的 m203 資料夾> --out art/authored/anim/masterkey_actions.blend

姿勢：
- G：握 Masterkey 護木＝模型的靜止姿勢（建模時取自原廠護木的一般握點，blender grip_source）。
- RIFLE：握主槍護木＝M203 m203_idle_grip_mode 的第一格（launcher 模型根與 M203 相同，直接換到 870 節點座標）。
- LOAD：握彈＝M203 m203_ammo_in_wpn 塞彈（MagIn）那一刻的手掌方向與手指，位置放在 Masterkey 裝填口下方。
M203 clip 只在這裡讀取（assets_src，唯讀），不提交。位移單位 mm，座標為 870 模型節點的 Unity 本地軸（+Z 槍口、+Y 上）。
時間為 state 的標準化時間（0～1），長度取自 masterkey_states.json；關鍵姿勢存成 pose marker（key_markers）。
結束碼：0 成功 / 4 資料錯誤 / 6 存檔失敗。
"""
from __future__ import annotations

import argparse
import hashlib
import json
import math
import sys
from pathlib import Path

import bpy
from mathutils import Matrix, Quaternion, Vector

sys.path.insert(0, str(Path(__file__).resolve().parent))

import m203_pose  # noqa: E402
from anim_math import FPS, finger_keys  # noqa: E402

PALM = "Base HumanLPalm"
ELBOW = "Bend_Goal_Left"
FOREND = "mk_forend"
BOLT = "weapon_bolt"
FEEDER = "weapon_feeder"
TRIGGER = "weapon_trigger"
# M203 的扳機在下掛根座標的位置（mm）：M203 model GLB 的 weapon_trigger (0.00, 13.70, -62.53) 換到 Unity (x→-x, y→z, z→-y)。
M203_TRIGGER_ROOT_MM = (0.0, -62.53, -13.70)
# M203 管身軸線在下掛根座標的位置（mm）：M203 model GLB 的 weapon_tube (0.02, -166.71, -56.03) 換到 Unity。
M203_TUBE_AXIS_ROOT_MM = (-0.02, -56.03, 0.0)
# 泵動握護木時手掌骨的前後位置（下掛根座標 mm）：護木在 294.5～399.5。
# 手掌骨在手的後端，手指往前約 146 mm；270 時手指涵蓋 270～416，包住整支護木，收槍量也最少。
PUMP_PALM_Z_ROOT_MM = 270.0
# 手指環繞的圓心（擬合手掌與指節位置）對準護木軸線的修正：以管身軸線平移後，圓心在護木軸線左 14 mm、下 14 mm。
GRIP_CENTER_FIX_MM = (13.8, 13.5, 0.0)
# 左肩在下掛根座標的位置（mm，不收槍、不開鏡時實測）與可達距離（514 mm 握得到、540 mm 伸直）。
SHOULDER_ROOT_MM = (-153.1, 8.9, -365.6)
REACH_MM = 520.0
DIGITS = [f"Base HumanLDigit{f}{j}" for f in range(1, 6) for j in range(1, 4)]
STROKE_MM = 89.0
CHECK_PULL_MM = 40.0
CHECK_HOOK_BACK_MM = 80.0
FETCH_FROM_MAG = (-20.0, -150.0, 0.0)  # 裝填時手離開彈匣一帶後的位置（相對 MAG）：往下，離開畫面下緣
PORT_PALM = (-50.0, -110.0, 20.0)      # 塞彈時手腕相對裝填口（weapon_feeder）的位置：左下方，拇指向上推
MAG_IN = 0.654                          # m203_ammo_in_wpn 的 MagIn 標準化時間
# 換握途中張開的手形：M203 從握主槍換到握下掛（m203_grip_to_weapon_mode，0.667 秒）的 20% 處，手指和兩種握法各差約 25°、33°，
# 是整段張得最開的一格（2026-11-10 量測）。
OPEN_HAND = ("m203_grip_to_weapon_mode", 0.2 * 0.6666666)


# ---- 座標換算（與 anim_math 相同的規則；這裡要反向：Unity → Blender） ----

def u2b_pos(p_mm):
    return Vector((-p_mm[0], p_mm[1], p_mm[2])) / 1000.0


def u2b_rot(q_xyzw):
    x, y, z, w = q_xyzw
    return Quaternion((w, x, -y, -z))


def b2u_pos(v):
    return (-v[0] * 1000.0, v[1] * 1000.0, v[2] * 1000.0)


def b2u_rot(q):
    return (q.x, -q.y, -q.z, q.w)


def _add(a, b):
    return tuple(x + y for x, y in zip(a, b))


def _sub(a, b):
    return tuple(x - y for x, y in zip(a, b))


class Pose:
    """手掌、手肘（位置 mm＋旋轉 xyzw）與手指旋轉，皆為 Unity 本地座標（手掌、手肘相對 870 節點）。"""

    def __init__(self, palm, palm_rot, elbow, elbow_rot, digits):
        self.palm, self.palm_rot, self.elbow, self.elbow_rot, self.digits = palm, palm_rot, elbow, elbow_rot, digits

    def moved(self, d):
        return Pose(_add(self.palm, d), self.palm_rot, _add(self.elbow, tuple(c * 0.5 for c in d)), self.elbow_rot, self.digits)


def _nlerp(a, b, f):
    if sum(x * y for x, y in zip(a, b)) < 0:
        b = tuple(-c for c in b)
    q = tuple(x + (y - x) * f for x, y in zip(a, b))
    n = math.sqrt(sum(c * c for c in q))
    return tuple(c / n for c in q)


def lerp_pose(a: Pose, b: Pose, f: float) -> Pose:
    """兩個姿勢之間：位置線性、旋轉（含手指）正規化線性內插。"""
    mix = lambda u, v: tuple(x + (y - x) * f for x, y in zip(u, v))  # noqa: E731
    return Pose(mix(a.palm, b.palm), _nlerp(a.palm_rot, b.palm_rot, f), mix(a.elbow, b.elbow), _nlerp(a.elbow_rot, b.elbow_rot, f),
                {n: _nlerp(a.digits[n], b.digits[n], f) for n in a.digits})


def _local(obj):
    loc, rot, _ = obj.matrix_local.decompose()
    return loc, rot


def rest_pose() -> Pose:
    palm, elbow = bpy.data.objects[PALM], bpy.data.objects[ELBOW]
    pl, pr = _local(palm)
    el, er = _local(elbow)
    digits = {n: b2u_rot(_local(bpy.data.objects[n])[1]) for n in DIGITS}
    return Pose(b2u_pos(pl), b2u_rot(pr), b2u_pos(el), b2u_rot(er), digits)


def node_offset_mm() -> tuple:
    """870 節點在 Unity 中相對模型根的位置。根節點的換算：Unity = (-x, z, -y)，旋轉須為單位（否則 M203 錨點不能直接平移）。"""
    node = bpy.data.objects[PALM].parent
    if node is None or node.parent is not None:
        raise ValueError(f"{PALM} must sit directly under a root node")
    loc, rot, _ = node.matrix_world.decompose()
    turned = Quaternion((math.sqrt(0.5), -math.sqrt(0.5), 0, 0)) @ rot
    if abs(abs(turned.w) - 1.0) > 1e-3:
        raise ValueError(f"{node.name} is rotated in Unity ({turned}); M203 anchors cannot be translated")
    return (-loc.x * 1000.0, loc.z * 1000.0, -loc.y * 1000.0)


def m203_anchor(m203_dir: Path, clip: str, t: float, node_mm) -> Pose:
    p = m203_pose.pose((m203_dir / f"{clip}.anim").read_text(encoding="utf-8"), t)
    def pos(path):
        return _sub(tuple(c * 1000.0 for c in p[path]["position"]), node_mm)
    digits = {}
    for n in DIGITS:
        path = next((k for k in p if k.endswith("/" + n)), None)
        if path is None or p[path]["rotation"] is None:
            raise LookupError(f"{clip}: no rotation for {n}")
        digits[n] = p[path]["rotation"]
    return Pose(pos(PALM), p[PALM]["rotation"], pos(ELBOW), p[ELBOW]["rotation"], digits)


def object_unity_pos(name) -> tuple:
    """模型中物件在 870 節點座標的 Unity 位置（mm）。"""
    obj = bpy.data.objects[name]
    node = bpy.data.objects[PALM].parent
    rel = node.matrix_world.inverted() @ obj.matrix_world.translation
    return b2u_pos(rel)


# ---- 動作 ----

# 護木行程的標準化時間：(拉動開始, 拉到底), 推回開始, 回到最前。
# 泵動 0.8 秒：0～0.275 手伸到護木（槍同時收後），拉到底 0.447、推回 0.481～0.653，0.663 起手回彈匣。
# 拉、推的秒數與原本 0.55 秒版相同（0.1375 秒）。
STROKE_TIMES = ((0.275, 0.447), 0.481, 0.653)
RETURN_FROM = 0.663
# 擊發時就開始伸手：擊發動作結束時手已從彈匣一帶往護木移動這個比例，擊發後直接進泵動（masterkey_states.json entries）。
FIRE_REACH = 0.3
# 這些動作的伸手、收手改為接近等速（貝茲緩動的中段速度是平均的 1.5 倍，手每幀移動超過 3 cm）：
# 移動超過 EASE_MIN_MM 的兩格之間，前後各 EASE_T 的時間只走 EASE_D 的距離，其餘等速，關鍵影格之間線性內插。
LINEAR_CLIPS = ("mk_fire", "mk_pump", "mk_pump_ads")
EASE_MIN_MM, EASE_T, EASE_D = 40.0, 0.15, 0.05
CHECK_TIMES = ((0.15, 0.30), 0.75, 0.88)
# 拖出膛內那發（DISCHARGE、DISCHARGE INV，3.7 秒）：拉到底時對上原生 ShellEject（0.603）。
DISCHARGE_TIMES = ((0.45, 0.60), 0.70, 0.80)
# 拖入一發（LOAD ONE、RELOAD，3.7 秒）：取彈對上 MagShow（0.385），塞進裝填口對上 MagIn（0.654）。
LOAD_FETCH, LOAD_IN = 0.385, 0.654


def stroke(pull_mm, t_back, t_hold, t_fwd):
    back = (0.0, 0.0, -pull_mm)
    zero = (0.0, 0.0, 0.0)
    return [(0.0, zero), (t_back[0], zero), (t_back[1], back), (t_hold, back), (t_fwd, zero), (1.0, zero)]


def build_keys(G: Pose, RIFLE: Pose, LOAD: Pose, MAG: Pose, feeder_mm, node_mm=(0.0, 0.0, 0.0)) -> dict:
    """G：握護木（只在泵動、檢查時；整把槍同時往後收，weaponPull）。MAG：待機握在 M4 彈匣與 Masterkey 扳機一帶（真品用法）。"""
    fetch = MAG.moved(FETCH_FROM_MAG)
    fetch = Pose(fetch.palm, LOAD.palm_rot, fetch.elbow, fetch.elbow_rot, LOAD.digits)
    port = Pose(_add(feeder_mm, PORT_PALM), LOAD.palm_rot, _add(LOAD.elbow, _sub(_add(feeder_mm, PORT_PALM), LOAD.palm)), LOAD.elbow_rot, LOAD.digits)

    def at(pose, d):
        return Pose(_add(pose.palm, d), pose.palm_rot, _add(pose.elbow, tuple(c * 0.5 for c in d)), pose.elbow_rot, pose.digits)

    pump = stroke(STROKE_MM, *STROKE_TIMES)
    reach = lerp_pose(MAG, G, FIRE_REACH)
    check = stroke(CHECK_PULL_MM, *CHECK_TIMES)

    # 檢查只把護木輕拉 40 mm：手指勾住護木後緣即可，手腕比整手握護木（G）再往後 70 mm，收槍量可以少一半。
    HOOK = at(G, (0.0, 0.0, -CHECK_HOOK_BACK_MM))

    def with_reach(stroke_keys, back_by, grip, start=None):
        hand = [(0.0, start or MAG)] + [(t, at(grip, d)) for t, d in stroke_keys if 0.0 < t < 1.0 and t >= stroke_keys[1][0]]
        hand += [(back_by, grip), (1.0, MAG)]
        return hand

    def clamp(pose):
        """開鏡泵動不收槍：手掌骨離肩膀超過可達距離時，沿肩膀→目標方向拉回到可達處（手腕、手形不變）。"""
        root = _add(pose.palm, node_mm)
        d = _sub(root, SHOULDER_ROOT_MM)
        n = sum(c * c for c in d) ** 0.5
        if n <= REACH_MM:
            return pose
        back = tuple(-c * (1 - REACH_MM / n) for c in d)
        return Pose(_add(pose.palm, back), pose.palm_rot, _add(pose.elbow, back), pose.elbow_rot, pose.digits)

    discharge = stroke(STROKE_MM, *DISCHARGE_TIMES)
    still = [(0.0, MAG), (1.0, MAG)]

    ads_hand = [(0.0, reach)] + [(t, clamp(at(G, d))) for t, d in pump if 0.0 < t < 1.0 and t >= pump[1][0]] +                [(RETURN_FROM, clamp(G)), (1.0, MAG)]

    return {
        "mk_pump": {"hand": with_reach(pump, RETURN_FROM, G, start=reach), FOREND: pump, BOLT: pump},
        "mk_pump_ads": {"hand": ads_hand, FOREND: pump, BOLT: pump},
        "mk_check": {"hand": with_reach(check, 0.9, HOOK), FOREND: check, BOLT: check},
        "mk_idle": {"hand": [(0.0, MAG), (0.5, at(MAG, (0, 1.0, 0))), (1.0, MAG)]},
        "mk_idle_rifle": {"hand": [(0.0, RIFLE), (0.5, at(RIFLE, (0, 1.0, 0))), (1.0, RIFLE)]},
        # 後座把手往後上推一下，接著往護木伸出 FIRE_REACH（泵動從這裡接手）。
        "mk_fire": {"hand": [(0.0, MAG), (0.3, at(MAG, (0, 4.0, -10.0))), (1.0, reach)]},
        "mk_switch_in": {"hand": [(0.0, RIFLE), (0.8, MAG), (1.0, MAG)]},
        "mk_switch_out": {"hand": [(0.0, MAG), (0.2, MAG), (1.0, RIFLE)]},
        "mk_reload_start": {"hand": [(0.0, MAG), (0.116, MAG), (0.25, at(MAG, (-10.0, -30.0, 0.0))), (1.0, fetch)]},
        "mk_shell_in": {"hand": [
            (0.0, fetch),
            (0.076, fetch),                    # ShellOutRig：從彈掛取出彈殼
            (0.25, at(port, (0, -40.0, 0))),   # 拿著彈殼到裝填口下方
            (0.307, at(port, (0, -15.0, 0))),  # ShellIn：彈殼進入裝填口
            (0.579, port),                     # ShellInserted：拇指把彈殼推到底
            (0.75, at(port, (0, -40.0, 0))),
            (1.0, fetch),
        ]},
        "mk_reload_end": {"hand": [(0.0, fetch), (0.7, MAG), (1.0, MAG)]},
        # 檢視武器、物品欄：手留在彈匣一帶，整把槍照 M203 的動作移動（weaponMotion）。
        "mk_look": {"hand": [(0.0, MAG), (0.5, at(MAG, (0, 1.0, 0))), (1.0, MAG)]},
        "mk_hands_out": {"hand": still},
        "mk_hands_in": {"hand": still},
        "mk_hands_off": {"hand": still},
        "mk_load_one": {"hand": [
            (0.0, MAG),
            (0.30, fetch),
            (LOAD_FETCH, fetch),               # 取出彈殼
            (0.55, at(port, (0, -40.0, 0))),
            (0.62, at(port, (0, -15.0, 0))),
            (LOAD_IN, port),                   # 塞到底
            (0.75, at(port, (0, -40.0, 0))),
            (0.95, MAG),
            (1.0, MAG),
        ]},
        # 拉一次護木退出膛內那發：先握到護木（槍同時往後收，weaponPull），拉、推，再回彈匣。
        "mk_discharge": {"hand": [(0.0, MAG), (0.30, G)] + with_reach(discharge, 0.85, G)[1:], FOREND: discharge, BOLT: discharge},
    }


def key_markers() -> dict:
    """每個 clip 的關鍵姿勢時間（標準化），與 build_keys 的關鍵影格相同。marker 放在關鍵影格上，
    不照抄設計檔的時間，建置時（PrefabValidator，exit 45）才比得出關鍵影格與 state 事件是否對齊。
    名稱：client 的時間點（EjectCasing 等）或 Sound 參數（拉動開始 PumpBack、推回開始 PumpForward）。"""
    (pull, back), fwd, home = STROKE_TIMES
    pump = {"PumpBack": pull, "EjectCasing": back, "PumpForward": fwd, "PumpCommitted": home}
    (c_pull, _), c_fwd, _ = CHECK_TIMES
    return {
        "mk_pump": pump,
        "mk_pump_ads": dict(pump),
        "mk_check": {"PumpBack": c_pull, "PumpForward": c_fwd},
        "mk_switch_in": {"HandOn": 0.8},
        "mk_switch_out": {"HandOff": 0.2},
        "mk_reload_start": {"HandOff": 0.116},
        "mk_shell_in": {"ShellOutRig": 0.076, "ShellIn": 0.307, "ShellInserted": 0.579},
        "mk_reload_end": {"HandOn": 0.7},
        "mk_fire": {"Trigger": 0.0},
        "mk_load_one": {"ShellOutRig": LOAD_FETCH, "ShellIn": LOAD_IN},
        "mk_discharge": {"PumpBack": DISCHARGE_TIMES[0][0], "PumpForward": DISCHARGE_TIMES[1]},
    }


# 每個物件上一個關鍵影格的 rotation_quaternion（basis 空間）。設定 matrix_basis 時 Blender 自己挑四元數的號，
# 相鄰關鍵影格一正一反時逐分量內插會繞遠路，所以直接寫 rotation_quaternion 並保持同號。
LAST_BASIS: dict[str, Quaternion] = {}


def _set_local(obj, pos_mm_u, rot_u=None):
    current = obj.matrix_parent_inverse @ obj.matrix_basis
    loc = u2b_pos(pos_mm_u) if pos_mm_u is not None else current.to_translation()
    rot = u2b_rot(rot_u) if rot_u is not None else current.to_quaternion()
    m_local = Matrix.Translation(loc) @ rot.to_matrix().to_4x4()
    b_loc, b_rot, _ = (obj.matrix_parent_inverse.inverted() @ m_local).decompose()
    prev = LAST_BASIS.get(obj.name)
    if prev is not None and prev.dot(b_rot) < 0:
        b_rot.negate()
    LAST_BASIS[obj.name] = b_rot.copy()
    obj.location = b_loc
    obj.rotation_quaternion = b_rot


# 每個節點的四元數都和靜止姿勢取同一側：clip 之間交叉淡化時逐分量混合，兩側相反會繞遠路。
CANON: dict[str, tuple] = {}


def _continuous(prev, q):
    if prev is None:
        prev = CANON.get("_")
    if prev is not None and sum(a * b for a, b in zip(prev, q)) < 0:
        return tuple(-c for c in q)
    return q


def eased(hand: list) -> list:
    """長距離的兩格之間加兩格，讓線性內插的速度頭尾慢、中段等速（峰值約平均的 1.1 倍）。"""
    out = [hand[0]]
    for (t0, p0), (t1, p1) in zip(hand, hand[1:]):
        if math.dist(p0.palm, p1.palm) > EASE_MIN_MM and t1 > t0:
            out.append((t0 + (t1 - t0) * EASE_T, lerp_pose(p0, p1, EASE_D)))
            out.append((t1 - (t1 - t0) * EASE_T, lerp_pose(p0, p1, 1.0 - EASE_D)))
        out.append((t1, p1))
    return out


def build_action(name: str, length_sec: float, keys: dict, marks: dict[str, float], loop: bool, open_digits: dict | None = None) -> bpy.types.Action:
    linear = name in LINEAR_CLIPS
    edit = bpy.context.preferences.edit
    before = edit.keyframe_new_interpolation_type
    edit.keyframe_new_interpolation_type = "LINEAR" if linear else before
    try:
        if linear:
            keys = dict(keys, hand=eased(keys["hand"]))
        return _build_action(name, length_sec, keys, marks, loop, open_digits)
    finally:
        edit.keyframe_new_interpolation_type = before


def _build_action(name: str, length_sec: float, keys: dict, marks: dict[str, float], loop: bool, open_digits: dict | None = None) -> bpy.types.Action:
    old = bpy.data.actions.get(name)
    if old is not None:
        bpy.data.actions.remove(old)
    action = bpy.data.actions.new(name)
    action.use_fake_user = True
    action["mk_length_sec"] = length_sec
    action["mk_loop"] = loop
    users = {}

    def user(n):
        obj = bpy.data.objects.get(n)
        if obj is None:
            raise LookupError(f"{name}: node {n} not in the model")
        if n not in users:
            users[n] = (obj, obj.matrix_basis.copy(), obj.rotation_mode)
            LAST_BASIS[n] = obj.matrix_basis.to_quaternion()  # 第一格與靜止姿勢同號
            obj.rotation_mode = "QUATERNION"
            ad = obj.animation_data_create()
            ad.action = action
            if ad.action_slot is None:
                ad.action_slot = action.slots.new(id_type="OBJECT", name=obj.name)
        return obj

    def key(obj, frame):
        obj.keyframe_insert("location", frame=frame)
        obj.keyframe_insert("rotation_quaternion", frame=frame)

    for node, frames in keys.items():
        if node == "hand":
            last = {}
            # 換握途中張開手指（anim_math.finger_keys）：只加手指的關鍵影格，依時間排進去，四元數同號才連續。
            fingers = finger_keys([(t, p.palm, p.digits) for t, p in frames], open_digits) if open_digits else []
            entries = sorted([(t, p, None) for t, p in frames] + [(t, None, d) for t, d in fingers], key=lambda e: e[0])
            for t, pose, digits in entries:
                f = t * length_sec * FPS
                if pose is None:
                    nodes = [(d, None, digits[d]) for d in DIGITS]
                else:
                    nodes = [(PALM, pose.palm, pose.palm_rot), (ELBOW, pose.elbow, pose.elbow_rot)] + \
                            [(d, None, pose.digits[d]) for d in DIGITS]
                for n, pos, rot in nodes:
                    rot = _continuous(last.get(n) or CANON.get(n), rot)
                    last[n] = rot
                    obj = user(n)
                    _set_local(obj, pos, rot)
                    key(obj, f)
        else:
            obj = user(node)
            rest = users[node][1]
            for t, delta in frames:
                obj.matrix_basis = rest.copy()
                rest_local = obj.matrix_local.copy()
                d = u2b_pos(delta)
                obj.matrix_basis = obj.matrix_parent_inverse.inverted() @ (Matrix.Translation(d) @ rest_local)
                obj.keyframe_insert("location", frame=t * length_sec * FPS)
    for obj, basis, mode in users.values():
        obj.animation_data.action = None
        obj.matrix_basis = basis
        obj.rotation_mode = mode
    for m, t in sorted(marks.items(), key=lambda kv: kv[1]):
        marker = action.pose_markers.new(m)
        marker.frame = round(t * length_sec * FPS)
    return action


def write_actions(actions, out: Path) -> None:
    out.parent.mkdir(parents=True, exist_ok=True)
    bpy.data.libraries.write(str(out), set(actions), fake_user=True, compress=True)
    with bpy.data.libraries.load(str(out)) as (src, _):
        other = {k: list(getattr(src, k)) for k in dir(src) if not k.startswith("_") and k != "actions" and isinstance(getattr(src, k), list) and getattr(src, k)}
    if other:
        raise ValueError(f"the actions file must hold actions only, found {other}")
    record = out.parents[1] / "inspection.json" if out.parent.name == "anim" else out.parent / "inspection.json"
    data = json.loads(record.read_text(encoding="utf-8")) if record.is_file() else {}
    data[out.name] = {"sha256": hashlib.sha256(out.read_bytes()).hexdigest(), "embedded": []}
    record.write_text(json.dumps(data, indent=2, sort_keys=True) + "\n", encoding="utf-8", newline="\n")


def main() -> int:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(prog="draft_actions")
    parser.add_argument("--states", required=True, type=Path)
    parser.add_argument("--m203", required=True, type=Path, help="extracted m203 folder holding the .anim clips (read only)")
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args(argv)
    bpy.context.scene.render.fps = FPS
    try:
        design = json.loads(args.states.read_text(encoding="utf-8"))
        by_clip = {}
        for s in design["states"]:
            by_clip.setdefault(s["clip"], s)
        for r in design.get("replace", []):
            if "clip" in r:
                by_clip.setdefault(r["clip"], r)
        node = node_offset_mm()
        G = rest_pose()
        CANON.update({PALM: G.palm_rot, ELBOW: G.elbow_rot, **G.digits})
        RIFLE = m203_anchor(args.m203, "m203_idle_grip_mode", 0.0, node)
        LOAD = m203_anchor(args.m203, "m203_ammo_in_wpn", MAG_IN * 3.6666665, node)
        # MAG：M203 自己的下掛握法（握在 M203 扳機一帶，m203_idle_weapon_mode）平移到 Masterkey 的扳機。
        tube = m203_anchor(args.m203, "m203_idle_weapon_mode", 0.0, node)
        shift = _sub(object_unity_pos(TRIGGER), _sub(M203_TRIGGER_ROOT_MM, node))
        MAG = Pose(_add(tube.palm, shift), tube.palm_rot, _add(tube.elbow, shift), tube.elbow_rot, tube.digits)
        # 握護木（實測）：角色手掌骨精確落在目標上，手腕在其後約 80 mm。M203 的 RIFLE 姿勢在主槍模式
        # 其實是握著 M203 管身當前握把（手掌在管身軸線左下方），所以以「M203 管身軸線 → Masterkey 護木軸線」平移；
        # 前後把手掌中心放到護木後段（下掛根座標 z = PUMP_PALM_Z_ROOT_MM），手指才包得到護木。
        forend = object_unity_pos(FOREND)
        tube = _sub(M203_TUBE_AXIS_ROOT_MM, node)
        shift = (forend[0] - tube[0], forend[1] - tube[1], (PUMP_PALM_Z_ROOT_MM - node[2]) - RIFLE.palm[2])
        shift = _add(shift, GRIP_CENTER_FIX_MM)
        G = Pose(_add(RIFLE.palm, shift), RIFLE.palm_rot, _add(RIFLE.elbow, shift), RIFLE.elbow_rot, RIFLE.digits)
        keys = build_keys(G, RIFLE, LOAD, MAG, object_unity_pos(FEEDER), node)
        missing = sorted(set(by_clip) - set(keys))
        if missing:
            raise LookupError(f"no draft for clips {missing}")
        markers = key_markers()
        open_digits = m203_anchor(args.m203, OPEN_HAND[0], OPEN_HAND[1], node).digits
        actions = [build_action(c, float(by_clip[c]["lengthSec"]), keys[c], markers.get(c, {}), bool(by_clip[c].get("loop", False)), open_digits)
                   for c in sorted(by_clip)]
    except (KeyError, LookupError, ValueError, OSError) as exc:
        print(f"[draft-actions] bad data: {exc}", file=sys.stderr)
        return 4
    try:
        write_actions(actions, args.out.resolve())
    except (OSError, ValueError, RuntimeError) as exc:
        print(f"[draft-actions] save failed: {exc}", file=sys.stderr)
        return 6
    print(f"[draft-actions] {len(actions)} actions -> {args.out}")
    return 0


if __name__ == "__main__":
    code = main()
    sys.stdout.flush()
    import os
    os._exit(code)
