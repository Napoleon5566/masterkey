"""tools/anim/anim_state_events.py（合成的 Unity YAML，不碰遊戲資產）。"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import anim_state_events as ase  # noqa: E402

CONTROLLER = """%YAML 1.1
--- !u!1102 &1102000000000000001
AnimatorState:
  m_Name: AMMO IN
  m_Speed: 1
  m_StateMachineBehaviours:
  - {fileID: 114000000000000001}
  m_Motion: {fileID: 7400000, guid: aaaa0000000000000000000000000001, type: 2}
--- !u!114 &114000000000000001
MonoBehaviour:
  m_Script: {fileID: 11500000, guid: 0ca91b1d730e4b79aa34eed60fd2bf3b, type: 3}
  FullName: Hands.AMMO IN
  FullNameHash: 1
  EventsListId: 1
--- !u!1102 &1102000000000000002
AnimatorState:
  m_Name: IDLE
  m_Speed: 1
  m_StateMachineBehaviours: []
  m_Motion: {fileID: 7400000, guid: aaaa0000000000000000000000000002, type: 2}
--- !u!1102 &1102000000000000003
AnimatorState:
  m_Name: AIM
  m_Speed: 1
  m_StateMachineBehaviours:
  - {fileID: 114000000000000003}
  m_Motion: {fileID: 20600000000000001}
--- !u!114 &114000000000000003
MonoBehaviour:
  FullName: Hands.AIM
  EventsListId: 0
"""

STATIC = """%YAML 1.1
--- !u!114 &11400000
MonoBehaviour:
  m_Name: test_StaticData
  _stateHashToEventsCollection:
  - _animationEvents:
    - Parameter:
        StringParam:
        ParamType: 0
      _functionName: ModChanged
      _functionNameHash: 1
      Enabled: 1
      _time: 0.5
      EventConditions: []
  - _animationEvents:
    - Parameter:
        StringParam: MagIn
        ParamType: 3
      _functionName: Sound
      _functionNameHash: 2
      Enabled: 1
      _time: 0.66
      EventConditions: []
    - Parameter:
        StringParam:
        ParamType: 0
      _functionName: AddAmmoInChamber
      _functionNameHash: 3
      Enabled: 0
      _time: 0.8164
      EventConditions:
      - ParameterName: AmmoInChamber
        ConditionMode: 2
"""

ANIM = """%YAML 1.1
--- !u!74 &7400000
AnimationClip:
  m_Name: {name}
  m_AnimationClipSettings:
    serializedVersion: 2
    m_StartTime: 0
    m_StopTime: {stop}
"""


def project(tmp_path: Path) -> Path:
    (tmp_path / "c.controller").write_text(CONTROLLER, encoding="utf-8")
    (tmp_path / "s.asset").write_text(STATIC, encoding="utf-8")
    for guid, name, stop in (("aaaa0000000000000000000000000001", "m203_ammo_in_wpn", 3.6666667),
                             ("aaaa0000000000000000000000000002", "m203_idle", 0.3333333)):
        (tmp_path / f"{name}.anim").write_text(ANIM.format(name=name, stop=stop), encoding="utf-8")
        (tmp_path / f"{name}.anim.meta").write_text(f"fileFormatVersion: 2\nguid: {guid}\n", encoding="utf-8")
    return tmp_path


def test_event_lists_keep_order_and_fields():
    lists = ase.parse_event_lists(STATIC)
    assert [e["name"] for e in lists[1]] == ["Sound", "AddAmmoInChamber"]
    first = lists[1][0]
    assert (first["name"], first["nameHash"], first["normalizedTime"], first["param"], first["paramType"]) == ("Sound", 2, 0.66, "MagIn", 3)
    assert first["enabled"] is True and first["conditions"] == [] and first["conditionList"] == []
    assert lists[1][1]["enabled"] is False
    assert lists[1][1]["conditions"] == ["AmmoInChamber mode 2"]
    assert lists[1][1]["conditionList"][0]["parameter"] == "AmmoInChamber" and lists[1][1]["conditionList"][0]["mode"] == 2


def test_states_join_behaviour_clip_and_events(tmp_path):
    root = project(tmp_path)
    rows = ase.build(root / "c.controller", root / "s.asset", root)
    by = {r["state"]: r for r in rows}
    ammo = by["Hands.AMMO IN"]
    assert ammo["baseClip"] == "m203_ammo_in_wpn"
    assert abs(ammo["baseLengthSec"] - 3.6666667) < 1e-6
    assert ammo["replacedBy"] == ""
    assert [e["name"] for e in ammo["events"]] == ["Sound", "AddAmmoInChamber"]
    assert all(e["keyPose"] == "" for e in ammo["events"])


def test_state_without_behaviour_has_no_events_and_blend_tree_is_named(tmp_path):
    root = project(tmp_path)
    by = {r["state"]: r for r in ase.build(root / "c.controller", root / "s.asset", root)}
    assert by["IDLE"]["events"] == [] and by["IDLE"]["baseClip"] == "m203_idle"
    assert by["Hands.AIM"]["baseClip"] == "(blend tree)" and by["Hands.AIM"]["baseLengthSec"] is None
    assert [e["name"] for e in by["Hands.AIM"]["events"]] == ["ModChanged"]


def test_main_writes_json_and_rejects_missing_files(tmp_path):
    root = project(tmp_path)
    out = tmp_path / "out.json"
    assert ase.main([str(root / "c.controller"), str(root / "s.asset"), str(root), "--out", str(out)]) == 0
    data = json.loads(out.read_text(encoding="utf-8"))
    assert data["source"]["controller"] == "c.controller" and len(data["states"]) == 3
    assert ase.main([str(root / "missing.controller"), str(root / "s.asset"), str(root), "--out", str(out)]) == 2
