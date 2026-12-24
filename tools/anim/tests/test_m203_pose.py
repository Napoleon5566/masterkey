"""tools/anim/m203_pose.py（合成的 Unity YAML，不碰遊戲資產）。"""
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import m203_pose as mp  # noqa: E402

CLIP = """--- !u!74 &7400000
AnimationClip:
  m_RotationCurves:
  - curve:
      serializedVersion: 2
      m_Curve:
      - serializedVersion: 3
        time: 0
        value: {x: 0, y: 0, z: 0, w: 1}
        inSlope: {x: 0, y: 0, z: 0, w: 0}
      - serializedVersion: 3
        time: 1
        value: {x: 0, y: 0, z: 1, w: 0}
        inSlope: {x: 0, y: 0, z: 0, w: 0}
    path: palm
  m_CompressedRotationCurves: []
  m_EulerCurves:
  - curve:
      serializedVersion: 2
      m_Curve:
      - serializedVersion: 3
        time: 0
        value: {x: 90, y: 0, z: 0}
        inSlope: {x: 0, y: 0, z: 0}
    path: palm/finger
  m_PositionCurves:
  - curve:
      serializedVersion: 2
      m_Curve:
      - serializedVersion: 3
        time: 0
        value: {x: 0, y: 0, z: 0}
      - serializedVersion: 3
        time: 0.5
        value: {x: 1, y: 2, z: 3}
    path: palm
  m_ScaleCurves: []
  m_FloatCurves: []
"""


def test_parse_and_sample():
    c = mp.parse_clip(CLIP)
    assert list(c["rotation"]) == ["palm"] and list(c["euler"]) == ["palm/finger"]
    assert mp.sample(c["position"]["palm"], 0.25) == (0.5, 1.0, 1.5)
    assert mp.sample(c["position"]["palm"], 9) == (1, 2, 3)


def test_pose_combines_curves():
    p = mp.pose(CLIP, 0.0)
    assert p["palm"]["position"] == (0, 0, 0) and p["palm"]["rotation"] == (0, 0, 0, 1)
    x, y, z, w = p["palm/finger"]["rotation"]
    assert (x, w) == pytest.approx((0.7071068, 0.7071068)) and abs(y) < 1e-9 and abs(z) < 1e-9


def test_euler_matches_unity():
    # M203：m203_idle_grip_mode 的 Base HumanLDigit11 Euler 值，等於 model prefab 中同一節點的 m_LocalRotation
    q = mp.euler_to_quat(56.466137, 12.834445, 6.777569)
    assert q == pytest.approx((0.4634526, 0.12608631, -0.0010280098, 0.8771048), abs=1e-5)
