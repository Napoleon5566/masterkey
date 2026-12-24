"""tools/anim/clip_bindings.py（合成 .anim）。"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import clip_bindings as cb  # noqa: E402

ANIM = """--- !u!74 &7400000
AnimationClip:
  m_Name: test_fire
  m_RotationCurves:
  - curve:
      m_Curve: []
    path: Weapon_root/hand
  - curve:
      m_Curve: []
    path: Weapon_root/hand
  m_CompressedRotationCurves: []
  m_EulerCurves:
  - curve:
      m_Curve: []
    path: Weapon_root/bolt
  m_PositionCurves:
  - curve:
      m_Curve: []
    path:
  - curve:
      m_Curve: []
    path: Weapon_root/hand
  m_ScaleCurves: []
  m_FloatCurves: []
  m_AnimationClipSettings:
    serializedVersion: 2
    m_StartTime: 0
    m_StopTime: 0.2
"""


def test_paths_per_property_without_duplicates():
    b = cb.bindings(ANIM)
    assert b["name"] == "test_fire" and b["lengthSec"] == 0.2
    assert b["rotation"] == ["Weapon_root/hand"]
    assert b["euler"] == ["Weapon_root/bolt"]
    assert b["position"] == ["", "Weapon_root/hand"]
    assert b["scale"] == []


def test_main_writes_all_clips(tmp_path):
    (tmp_path / "a.anim").write_text(ANIM, encoding="utf-8")
    out = tmp_path / "o" / "b.json"
    assert cb.main([str(tmp_path), "--out", str(out)]) == 0
    assert json.loads(out.read_text(encoding="utf-8"))["clips"][0]["name"] == "test_fire"
    assert cb.main([str(tmp_path / "missing"), "--out", str(out)]) == 2
