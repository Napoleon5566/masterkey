"""tools/anim/merge_weapon_motion.py（合成的 Unity YAML，不碰遊戲資產）。"""
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import merge_weapon_motion as mw  # noqa: E402

M203 = """AnimationClip:
  m_RotationCurves: []
  m_CompressedRotationCurves: []
  m_EulerCurves:
  - curve:
      m_Curve:
      - serializedVersion: 3
        time: 0
        value: {x: 0, y: 0, z: 0}
      - serializedVersion: 3
        time: 2
        value: {x: 0, y: 0, z: 90}
    path: Weapon_root_original_position/Weapon_anim_override
  m_PositionCurves:
  - curve:
      m_Curve:
      - serializedVersion: 3
        time: 0
        value: {x: 0, y: 0, z: 0}
      - serializedVersion: 3
        time: 2
        value: {x: 0, y: 0.02, z: 0}
    path: Weapon_root_original_position/Weapon_anim_override
  m_ScaleCurves: []
  m_FloatCurves: []
"""


def test_curve_is_scaled_to_the_clip_length():
    c = mw.curve_from(M203, [0.0, 0.25, 0.5], 0.5)
    assert c["path"] == mw.PATH and c["times"] == [0.0, 0.25, 0.5]
    assert c["py"] == pytest.approx([0.0, 0.01, 0.02])
    assert c["qz"][-1] == pytest.approx(0.7071068, abs=1e-6) and c["qw"][0] == 1.0


def test_merge_adds_the_curve_once(tmp_path):
    (tmp_path / "m203_x.anim").write_text(M203, encoding="utf-8")
    clips = {"clips": [{"name": "mk_a", "lengthSec": 0.5, "curves": [{"path": "p", "times": [0.0, 0.5]}]}, {"name": "mk_b", "lengthSec": 1, "curves": []}]}
    assert mw.merge(clips, {"mk_a": "m203_x"}, tmp_path) == ["mk_a<-m203_x"]
    assert [c["path"] for c in clips["clips"][0]["curves"]] == ["p", mw.PATH]
    with pytest.raises(ValueError, match="already animates"):
        mw.merge(clips, {"mk_a": "m203_x"}, tmp_path)


def test_a_clip_without_weapon_motion_is_an_error():
    with pytest.raises(ValueError, match="does not animate"):
        mw.curve_from("AnimationClip:\n  m_RotationCurves: []\n", [0.0], 1.0)


def test_pull_is_converted_to_the_local_frame():
    # 根座標往後 135、往下 30 → 本地 (0, 135, -30)
    assert mw.root_to_local_mm((0, -30, -135)) == (0, 135, -30)
    c = mw.pull_curve([[0, 0, 0, 0], [0.5, 0, -30, -135], [1, 0, 0, 0]], [0.0, 0.25, 0.5])  # clip 長 0.5 秒
    assert c["py"] == pytest.approx([0.0, 0.135, 0.0]) and c["pz"] == pytest.approx([0.0, -0.03, 0.0])
    assert c["qw"] == [1.0, 1.0, 1.0]


def test_pull_eases_in_and_out():
    c = mw.pull_curve([[0, 0, 0, 0], [1, 0, 0, -100]], [0.0, 0.25, 0.5, 0.75, 1.0])
    # smoothstep：0.25 → 0.15625，0.5 → 0.5
    assert c["py"] == pytest.approx([0.0, 0.015625, 0.05, 0.084375, 0.1])


def test_rest_clip_holds_the_weapon_at_the_origin():
    clips = {"clips": [{"name": "mk_a", "lengthSec": 0.5, "curves": []}]}
    assert mw.add_rest(clips, {"mk_sight": 0.0333}) == ["mk_sight<-rest"]
    rest = clips["clips"][-1]
    (c,) = rest["curves"]
    assert rest["name"] == "mk_sight" and c["path"] == mw.PATH and c["times"] == [0.0, 0.0333]
    assert c["py"] == [0.0, 0.0] and c["qw"] == [1.0, 1.0]
    with pytest.raises(ValueError, match="already"):
        mw.add_rest(clips, {"mk_a": 1.0})
