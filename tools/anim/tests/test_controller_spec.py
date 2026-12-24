"""tools/anim/controller_spec.py（合成的 Unity YAML，不碰遊戲資產）。"""
import json
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import controller_spec as cs  # noqa: E402

CONTROLLER = """%YAML 1.1
--- !u!91 &9100000
AnimatorController:
  m_Name: test_controller
  m_AnimatorParameters:
  - m_Name: Active
    m_Type: 4
    m_DefaultFloat: 0
    m_DefaultInt: 0
    m_DefaultBool: 0
    m_Controller: {fileID: 9100000}
  - m_Name: Range
    m_Type: 1
    m_DefaultFloat: 100
    m_DefaultInt: 0
    m_DefaultBool: 0
    m_Controller: {fileID: 9100000}
  m_AnimatorLayers:
  - serializedVersion: 5
    m_Name: Hands
    m_StateMachine: {fileID: 1107000000000000001}
    m_Mask: {fileID: 0}
    m_BlendingMode: 0
    m_SyncedLayerIndex: -1
    m_DefaultWeight: 1
    m_IKPass: 1
--- !u!1107 &1107000000000000001
AnimatorStateMachine:
  m_Name: Hands
  m_ChildStates:
  - m_State: {fileID: 1102000000000000001}
    m_Position: {x: 0, y: 0, z: 0}
  - m_State: {fileID: 1102000000000000002}
    m_Position: {x: 250, y: 0, z: 0}
  m_ChildStateMachines: []
  m_AnyStateTransitions:
  - {fileID: 1101000000000000002}
  m_EntryTransitions: []
  m_DefaultState: {fileID: 1102000000000000001}
--- !u!1102 &1102000000000000001
AnimatorState:
  m_Name: IDLE
  m_Speed: 1
  m_CycleOffset: 0
  m_Transitions:
  - {fileID: 1101000000000000001}
  m_StateMachineBehaviours:
  - {fileID: 114000000000000001}
  m_WriteDefaultValues: 1
  m_Mirror: 0
  m_SpeedParameterActive: 0
  m_Motion: {fileID: 7400000, guid: aaaa0000000000000000000000000001, type: 2}
  m_Tag: idle
  m_SpeedParameter:
--- !u!114 &114000000000000001
MonoBehaviour:
  FullName: Hands.IDLE
  FullNameHash: 42
  EventsListId: 0
--- !u!1101 &1101000000000000001
AnimatorStateTransition:
  m_Conditions:
  - m_ConditionMode: 1
    m_ConditionEvent: Active
    m_EventTreshold: 0
  m_DstStateMachine: {fileID: 0}
  m_DstState: {fileID: 1102000000000000002}
  m_Solo: 0
  m_Mute: 0
  m_IsExit: 0
  m_TransitionDuration: 0.1
  m_TransitionOffset: 0
  m_ExitTime: 0.9
  m_HasExitTime: 1
  m_HasFixedDuration: 1
  m_InterruptionSource: 2
  m_OrderedInterruption: 1
  m_CanTransitionToSelf: 0
--- !u!1101 &1101000000000000002
AnimatorStateTransition:
  m_Conditions: []
  m_DstStateMachine: {fileID: 0}
  m_DstState: {fileID: 1102000000000000001}
  m_Solo: 0
  m_Mute: 0
  m_IsExit: 0
  m_TransitionDuration: 0
  m_TransitionOffset: 0
  m_ExitTime: 1
  m_HasExitTime: 0
  m_HasFixedDuration: 0
  m_InterruptionSource: 0
  m_OrderedInterruption: 1
  m_CanTransitionToSelf: 1
--- !u!1102 &1102000000000000002
AnimatorState:
  m_Name: RANGE
  m_Speed: 2
  m_CycleOffset: 0
  m_Transitions: []
  m_StateMachineBehaviours: []
  m_WriteDefaultValues: 1
  m_Mirror: 0
  m_SpeedParameterActive: 0
  m_Motion: {fileID: 206000000000000001}
  m_Tag:
  m_SpeedParameter:
--- !u!206 &206000000000000001
BlendTree:
  m_Name: Blend Tree
  m_Childs:
  - serializedVersion: 2
    m_Motion: {fileID: 7400000, guid: aaaa0000000000000000000000000001, type: 2}
    m_Threshold: 100
    m_TimeScale: 1
  - serializedVersion: 2
    m_Motion: {fileID: 7400000, guid: aaaa0000000000000000000000000002, type: 2}
    m_Threshold: 200
    m_TimeScale: 1
  m_BlendParameter: Range
  m_BlendParameterY: Blend
  m_MinThreshold: 100
  m_MaxThreshold: 200
  m_UseAutomaticThresholds: 0
  m_BlendType: 0
"""

STATIC = """--- !u!114 &11400000
MonoBehaviour:
  _stateHashToEventsCollection:
  - _animationEvents:
    - Parameter:
        BoolParam: 0
        FloatParam: 0
        IntParam: 0
        StringParam:
        ParamType: 0
      _functionName: IdleStart
      _functionNameHash: 7
      Enabled: 1
      _time: 0
      EventConditions: []
"""


def clips() -> dict:
    return {"aaaa0000000000000000000000000001": ("clip_idle", 0.333), "aaaa0000000000000000000000000002": ("clip_far", 1.0)}


def spec() -> dict:
    return cs.controller(CONTROLLER, STATIC, clips())


def test_parameters_keep_type_and_default():
    assert spec()["parameters"] == [
        {"name": "Active", "type": 4, "defaultFloat": 0.0, "defaultInt": 0, "defaultBool": False},
        {"name": "Range", "type": 1, "defaultFloat": 100.0, "defaultInt": 0, "defaultBool": False},
    ]


def test_layer_states_motion_and_behaviour():
    layer = spec()["layers"][0]
    assert (layer["name"], layer["defaultWeight"], layer["ikPass"], layer["defaultState"]) == ("Hands", 1.0, True, "IDLE")
    idle = layer["states"][0]
    assert idle["motion"] == {"clip": "clip_idle", "lengthSec": 0.333}
    assert idle["behaviour"]["fullName"] == "Hands.IDLE" and idle["behaviour"]["fullNameHash"] == 42
    assert idle["behaviour"]["events"][0]["name"] == "IdleStart" and idle["tag"] == "idle"


def test_transitions_resolve_state_names():
    layer = spec()["layers"][0]
    t = layer["states"][0]["transitions"][0]
    assert t["to"] == "RANGE" and t["hasExitTime"] and t["exitTime"] == 0.9 and t["duration"] == 0.1
    assert t["conditions"] == [{"mode": 1, "parameter": "Active", "threshold": 0.0}]
    assert t["interruptionSource"] == 2 and t["canTransitionToSelf"] is False
    assert layer["anyStateTransitions"][0]["to"] == "IDLE"


def test_blend_tree_children():
    rng = spec()["layers"][0]["states"][1]
    assert rng["speed"] == 2.0 and rng["behaviour"] is None
    tree = rng["motion"]["blendTree"]
    assert tree["parameter"] == "Range" and tree["type"] == 0 and tree["useAutomaticThresholds"] is False
    assert [(c["clip"], c["threshold"]) for c in tree["children"]] == [("clip_idle", 100.0), ("clip_far", 200.0)]


WEIGHT = """--- !u!114 &114000000000000009
MonoBehaviour:
  StartValue: 1
  EndValue: 0
  LayerWeight:
    serializedVersion: 2
    m_Curve:
    - serializedVersion: 3
      time: 0
      value: 1
      inSlope: 0
      outSlope: 0
      weightedMode: 0
      inWeight: 0.33333334
      outWeight: 0.33333334
    - serializedVersion: 3
      time: 1
      value: 0
      inSlope: 0
      outSlope: 0
      weightedMode: 0
      inWeight: 0.33333334
      outWeight: 0.33333334
    m_PreInfinity: 2
    m_PostInfinity: 2
"""


def test_layer_weight_behaviour_is_kept():
    text = CONTROLLER.replace("  - {fileID: 114000000000000001}\n", "  - {fileID: 114000000000000001}\n  - {fileID: 114000000000000009}\n") + WEIGHT
    idle = cs.controller(text, STATIC, clips())["layers"][0]["states"][0]
    (w,) = idle["layerWeights"]
    assert (w["start"], w["end"], w["preInfinity"]) == (1.0, 0.0, 2)
    assert [(k["time"], k["value"]) for k in w["keys"]] == [(0.0, 1.0), (1.0, 0.0)]
    assert idle["behaviour"]["fullName"] == "Hands.IDLE"


def test_masks_from_the_compiled_game_controller():
    tree = {"m_Controller": {"m_LayerArray": [
        {"data": {"m_SkeletonMask": {"data": {"m_Data": []}}}},
        {"data": {"m_SkeletonMask": {"data": {"m_Data": [{"m_PathHash": 0, "m_Weight": 1.0}, {"m_PathHash": 22, "m_Weight": 0.0}]}}}},
    ]}}
    assert cs.masks_from_game(tree, {22: "Weapon_root/hand"}) == [[], [{"path": "", "weight": 1.0}, {"path": "Weapon_root/hand", "weight": 0.0}]]


def test_unnamed_mask_path_is_an_error():
    tree = {"m_Controller": {"m_LayerArray": [{"data": {"m_SkeletonMask": {"data": {"m_Data": [{"m_PathHash": 99, "m_Weight": 1.0}]}}}}]}}
    try:
        cs.masks_from_game(tree, {})
    except ValueError as e:
        assert "could not be named" in str(e)
    else:
        raise AssertionError("expected ValueError")


def test_main_rejects_missing_input(tmp_path):
    assert cs.main(["--m203", str(tmp_path / "x.controller"), str(tmp_path / "x.asset"), "--project", str(tmp_path),
                    "--out", str(tmp_path / "o.json")]) == 2


def test_main_writes_spec(tmp_path):
    (tmp_path / "m.controller").write_text(CONTROLLER, encoding="utf-8")
    (tmp_path / "m.asset").write_text(STATIC, encoding="utf-8")
    for guid, (name, stop) in clips().items():
        (tmp_path / f"{name}.anim").write_text(f"--- !u!74 &7400000\nAnimationClip:\n  m_Name: {name}\n  m_StopTime: {stop}\n", encoding="utf-8")
        (tmp_path / f"{name}.anim.meta").write_text(f"guid: {guid}\n", encoding="utf-8")
    out = tmp_path / "o.json"
    assert cs.main(["--m203", str(tmp_path / "m.controller"), str(tmp_path / "m.asset"), "--project", str(tmp_path), "--out", str(out)]) == 0
    data = json.loads(out.read_text(encoding="utf-8"))
    assert data["base"]["name"] == "test_controller" and data["base"]["layers"][0]["states"][1]["name"] == "RANGE"


def design() -> dict:
    return {
        "layer": "Hands", "idleState": "IDLE", "parameters": ["MK_Pump"],
        "states": [{
            "name": "MK PUMP", "clip": "mk_pump", "lengthSec": 0.55, "placeholder": "clip_idle", "layerWeightFrom": None,
            "events": [{"name": "IdleStart", "param": "PumpBack", "normalizedTime": 0.05}],
            "marks": [{"name": "PumpCommitted", "normalizedTime": 0.7}, {"name": "EjectCasing", "normalizedTime": 0.4}],
            "transitions": [{"to": "IDLE", "trigger": None, "hasExitTime": True, "exitTime": 1, "duration": 0.1}],
        }],
        "entries": [{"from": "IDLE", "to": "MK PUMP", "trigger": "MK_Pump", "duration": 0.05}],
    }


def test_masterkey_states_are_merged():
    base = spec()
    summary = cs.add_masterkey(base, design())
    layer = base["layers"][0]
    mk = layer["states"][-1]
    assert base["parameters"][-1] == {"name": "MK_Pump", "type": 9, "defaultFloat": 0.0, "defaultInt": 0, "defaultBool": False}
    assert mk["motion"] == {"clip": "mk_pump", "lengthSec": 0.55, "placeholder": "clip_idle"}
    assert mk["behaviour"]["fullName"] == "Hands.MK PUMP" and mk["behaviour"]["fullNameHash"] == cs.state_hash("Hands.MK PUMP")
    (ev,) = mk["behaviour"]["events"]
    assert (ev["name"], ev["nameHash"], ev["param"], ev["normalizedTime"]) == ("IdleStart", 7, "PumpBack", 0.05)
    # 設計的轉換在前，之後是 idle 的轉換（原生要求在新狀態照常可用）
    assert [t["to"] for t in mk["transitions"]] == ["IDLE", "RANGE"]
    assert mk["transitions"][1]["conditions"] == [{"mode": 1, "parameter": "Active", "threshold": 0.0}]
    entry = layer["states"][0]["transitions"][0]
    assert entry["to"] == "MK PUMP" and entry["conditions"][0]["parameter"] == "MK_Pump" and not entry["hasExitTime"]
    assert summary["states"][0]["marks"] == [{"name": "EjectCasing", "normalizedTime": 0.4}, {"name": "PumpCommitted", "normalizedTime": 0.7}]
    assert summary["states"][0]["shortNameHash"] == cs.state_hash("MK PUMP")


def test_state_hash_matches_unity():
    # Unity Animator.StringToHash("Hands.IDLE WEAPON")，取自遊戲 M203 controller 的 FullNameHash
    assert cs.state_hash("Hands.IDLE WEAPON") == -1381382468


def test_masterkey_rejects_unknown_targets():
    for change in (lambda d: d.update(idleState="NOPE"),
                   lambda d: d["states"][0]["transitions"].append({"to": "NOPE", "trigger": None, "hasExitTime": True, "exitTime": 1, "duration": 0}),
                   lambda d: d["states"][0]["events"].append({"name": "NotNative", "normalizedTime": 0.1}),
                   lambda d: d["entries"].append({"from": "IDLE", "to": "MK PUMP", "trigger": "MK_Other", "duration": 0})):
        d = design()
        change(d)
        try:
            cs.add_masterkey(spec(), d)
        except ValueError:
            continue
        raise AssertionError(f"expected ValueError for {d}")


def test_repo_design_is_consistent():
    d = json.loads((Path(__file__).resolve().parents[1] / "masterkey_states.json").read_text(encoding="utf-8"))
    for s in d["states"]:
        times = [m["normalizedTime"] for m in s["marks"]] + [e["normalizedTime"] for e in s["events"]]
        assert all(0.0 <= t <= 1.0 for t in times), s["name"]
        assert s["placeholder"] and s["clip"].startswith("mk_")


def test_self_transitions_are_rejected():
    d = design()
    d["states"][0]["transitions"].append({"to": "MK PUMP", "trigger": "MK_Pump", "hasExitTime": False, "exitTime": 0, "duration": 0.05})
    try:
        cs.add_masterkey(spec(), d)
    except ValueError as e:
        assert "self transitions" in str(e)
    else:
        raise AssertionError("expected ValueError")


def test_replace_swaps_the_clip_and_the_sounds():
    d = design()
    d["replace"] = [{"_comment": "x"}, {"state": "IDLE", "clip": "mk_idle", "lengthSec": 1.0, "loop": True,
                                        "sounds": []}]
    base = spec()
    summary = cs.add_masterkey(base, d)
    idle = base["layers"][0]["states"][0]
    assert idle["motion"] == {"clip": "mk_idle", "lengthSec": 1.0, "placeholder": "clip_idle", "loop": True}
    assert summary["replaced"] == [{"state": "IDLE", "clip": "mk_idle", "lengthSec": 1.0}]
    assert [e["name"] for e in idle["behaviour"]["events"]] == ["IdleStart"]  # 功能事件保留
    d["replace"][1]["sounds"] = [{"param": "HandOn", "normalizedTime": 0.5}]
    try:
        cs.add_masterkey(spec(), d)
    except ValueError as e:
        assert "no native Sound" in str(e)
    else:
        raise AssertionError("expected ValueError")


def test_replace_rejects_a_blend_tree_state():
    d = design()
    d["replace"] = [{"state": "RANGE", "clip": "mk_x", "lengthSec": 1.0, "sounds": []}]
    try:
        cs.add_masterkey(spec(), d)
    except ValueError as e:
        assert "single-clip" in str(e)
    else:
        raise AssertionError("expected ValueError")


def test_mask_paths_are_added_to_every_masked_layer():
    base = spec()
    base["layers"][0]["mask"] = [{"path": "", "weight": 1.0}]
    base["layers"].append({"name": "Other", "states": [], "mask": [{"path": "", "weight": 1.0}]})
    d = design()
    d["maskPaths"] = {"root": "gun", "nodes": ["palm", "palm/finger"]}
    cs.add_masterkey(base, d)
    assert [(m["path"], m["weight"]) for m in base["layers"][0]["mask"]] == [("", 1.0), ("gun", 1.0), ("gun/palm", 1.0), ("gun/palm/finger", 1.0)]
    assert [m["weight"] for m in base["layers"][1]["mask"]] == [1.0, 0.0, 0.0, 0.0]


def test_custom_layer_weight_curve():
    d = design()
    d["states"][0]["layerWeight"] = {"start": 1, "end": 1, "keys": [[0, 1], [0.1, 0], [1, 1]]}
    base = spec()
    cs.add_masterkey(base, d)
    (w,) = base["layers"][0]["states"][-1]["layerWeights"]
    assert (w["start"], w["end"]) == (1.0, 1.0) and [(k["time"], k["value"]) for k in w["keys"]] == [(0.0, 1.0), (0.1, 0.0), (1.0, 1.0)]


def test_replace_can_set_the_layer_weight():
    d = design()
    d["replace"] = [{"state": "IDLE", "clip": "mk_idle", "lengthSec": 1.0, "sounds": [],
                     "layerWeight": {"start": 1, "end": 1, "keys": [[0, 1], [0.2, 0], [1, 1]]}}]
    base = spec()
    cs.add_masterkey(base, d)
    (w,) = base["layers"][0]["states"][0]["layerWeights"]
    assert [(k["time"], k["value"]) for k in w["keys"]] == [(0.0, 1.0), (0.2, 0.0), (1.0, 1.0)]


def test_replace_trees_swap_every_child_clip():
    d = design()
    d["replaceTrees"] = [{"_comment": "x"}, {"layer": "Hands", "state": "RANGE", "clip": "mk_sight", "lengthSec": 0.0333}]
    base = spec()
    summary = cs.add_masterkey(base, d)
    tree = next(s for s in base["layers"][0]["states"] if s["name"] == "RANGE")["motion"]["blendTree"]
    assert {c["clip"] for c in tree["children"]} == {"mk_sight"} and len(tree["children"]) > 1
    assert summary["replaced"][-1] == {"state": "Hands.RANGE", "clip": "mk_sight", "lengthSec": 0.0333}
    d["replaceTrees"] = [{"layer": "Hands", "state": "IDLE", "clip": "mk_sight", "lengthSec": 0.0333}]
    with pytest.raises(ValueError, match="not a blend tree"):
        cs.add_masterkey(spec(), d)


def test_entries_can_wait_for_the_exit_time():
    d = design()
    d["entries"] = [{"from": "IDLE", "to": "MK PUMP", "trigger": "MK_Pump", "duration": 0.05, "hasExitTime": True, "exitTime": 0.95}]
    base = spec()
    cs.add_masterkey(base, d)
    t = base["layers"][0]["states"][0]["transitions"][0]
    assert t["to"] == "MK PUMP" and t["hasExitTime"] and t["exitTime"] == 0.95


def test_transition_tweak_changes_only_unconditional_transitions():
    d = design()
    d["transitionTweaks"] = [{"_comment": "x"}, {"from": "IDLE", "to": "RANGE", "duration": 0.12}]
    with pytest.raises(ValueError, match="no unconditional"):
        cs.add_masterkey(spec(), d)  # IDLE -> RANGE 有條件
    base = spec()
    idle = base["layers"][0]["states"][0]
    idle["transitions"][0]["conditions"] = []
    idle["transitions"][0]["hasFixedDuration"] = False
    cs.add_masterkey(base, d)
    t = next(t for t in idle["transitions"] if t["to"] == "RANGE")
    assert t["duration"] == 0.12 and t["hasFixedDuration"]  # 秒，不是來源狀態長度的比例


def _game_layer(binding: int, weight: float, ik: bool, mask: list) -> dict:
    return {"data": {"m_Binding": binding, "m_DefaultWeight": weight, "m_IKPass": ik, "m_SkeletonMask": {"data": {"m_Data": mask}}}}


def test_layers_from_the_compiled_game_controller():
    tree = {"m_Controller": {"m_LayerArray": [_game_layer(1, 1.0, False, [{"m_PathHash": 0, "m_Weight": 1.0}]),
                                              _game_layer(2, 0.5, True, [])]}}
    assert cs.layers_from_game(tree, {1: "Hands", 2: "Sight"}) == [
        {"name": "Hands", "defaultWeight": 1.0, "ikPass": False, "mask": [{"path": "", "weight": 1.0}]},
        {"name": "Sight", "defaultWeight": 0.5, "ikPass": True, "mask": []}]
    with pytest.raises(ValueError, match="could not be named"):
        cs.layers_from_game(tree, {1: "Hands"})


def _layered() -> dict:
    base = spec()
    hands = base["layers"][0]
    base["layers"] = [{"name": "Base Layer", "defaultWeight": 0.0, "ikPass": False, "states": [], "mask": []}, hands,
                      {"name": "Leveling", "defaultWeight": 1.0, "ikPass": True, "states": [], "mask": []}]
    base["layerWeightTarget"] = "Leveling"
    return base


def test_extracted_layer_weight_target_is_the_legacy_layer_2():
    assert cs.controller(CONTROLLER, STATIC, clips())["layerWeightTarget"] == ""  # 只有一層
    text = CONTROLLER.replace("  m_AnimatorLayers:\n", "  m_AnimatorLayers:\n" + "".join(
        f"  - serializedVersion: 5\n    m_Name: L{i}\n    m_StateMachine: {{fileID: 1107000000000000001}}\n" for i in range(2)))
    assert cs.controller(text, STATIC, clips())["layerWeightTarget"] == "Hands"


def test_game_layout_drops_empty_layers_and_follows_the_game_order():
    base = _layered()
    game = [{"name": "Hands", "defaultWeight": 1.0, "ikPass": False, "mask": [{"path": "", "weight": 1.0}]},
            {"name": "Leveling", "defaultWeight": 1.0, "ikPass": False, "mask": []}]
    cs.apply_game_layout(base, game, 1)
    assert [(l["name"], l["ikPass"]) for l in base["layers"]] == [("Hands", False), ("Leveling", False)]
    assert base["layers"][0]["states"][0]["name"] == "IDLE" and base["layers"][0]["mask"] == [{"path": "", "weight": 1.0}]
    assert base["layerWeightTarget"] == "Leveling"


def test_game_layout_keeps_the_extracted_target_without_a_game_value():
    base = _layered()
    cs.apply_game_layout(base, [{"name": n, "defaultWeight": 1.0, "ikPass": False, "mask": []} for n in ("Hands", "Leveling")], None)
    assert base["layerWeightTarget"] == "Leveling"
    base = _layered()
    with pytest.raises(ValueError, match="layer weight target Leveling"):
        cs.apply_game_layout(base, [{"name": "Hands", "defaultWeight": 1.0, "ikPass": False, "mask": []}], None)


def test_game_layout_rejects_mismatched_layers():
    with pytest.raises(ValueError, match="not in the extracted controller"):
        cs.apply_game_layout(_layered(), [{"name": "Other", "defaultWeight": 1.0, "ikPass": False, "mask": []}], None)
    with pytest.raises(ValueError, match="have states"):
        cs.apply_game_layout(_layered(), [{"name": "Leveling", "defaultWeight": 1.0, "ikPass": False, "mask": []}], 0)
    with pytest.raises(ValueError, match="outside"):
        cs.apply_game_layout(_layered(), [{"name": "Hands", "defaultWeight": 1.0, "ikPass": False, "mask": []}], 3)
