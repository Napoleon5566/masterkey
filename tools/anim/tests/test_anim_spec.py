"""tools/anim/anim_spec.py。"""
import json
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "tools" / "anim"))

import anim_spec  # noqa: E402
from anim_math import MARKER_NAMES  # noqa: E402

STATES = ROOT / "tools" / "anim" / "masterkey_states.json"
EVENTS = ROOT / "build" / "anim" / "anim_state_events.json"  # written by tools/unity/build-bundle.ps1
OUT = ROOT / "unity" / "MasterkeyAssets" / "Assets" / "Masterkey" / "Editor" / "AnimSpec.json"


def design():
    return json.loads(STATES.read_text(encoding="utf-8"))


@pytest.mark.skipif(not EVENTS.exists(), reason="build/anim/anim_state_events.json is created by the bundle build")
def test_committed_spec_is_up_to_date():
    built = anim_spec.build(design(), json.loads(EVENTS.read_text(encoding="utf-8")))
    assert json.loads(OUT.read_text(encoding="utf-8")) == built


def test_pump_and_shell_require_their_marks():
    spec = anim_spec.build(design(), {"states": []})
    req = {a["action"]: a["requires"] for a in spec["actions"]}
    assert req["泵動"] == ["PumpCommitted"] and req["逐發裝填"] == ["ShellInserted"]
    assert len(spec["actions"]) == 11


def test_state_key_events_hold_marks_and_sounds():
    spec = anim_spec.build(design(), {"states": []})
    pump = next(s for s in spec["states"] if s["state"] == "MK PUMP")
    assert [e["name"] for e in pump["keyEvents"]] == ["PumpBack", "EjectCasing", "PumpForward", "PumpCommitted"]
    check = next(s for s in spec["states"] if s["state"] == "CHECK")
    assert [e["name"] for e in check["keyEvents"]] == ["PumpBack", "PumpForward"]


def test_native_events_with_a_key_pose_are_added():
    native = {"states": [{"state": "Hands.FIRE", "events": [
        {"name": "FireEnd", "normalizedTime": 0.5, "keyPose": "", "enabled": True},
        {"name": "Recoil", "normalizedTime": 0.3, "keyPose": "Trigger", "enabled": True},
        {"name": "Off", "normalizedTime": 0.9, "keyPose": "HandOn", "enabled": False},
    ]}]}
    fire = next(s for s in anim_spec.build(design(), native)["states"] if s["state"] == "FIRE")
    assert [(e["name"], e["normalizedTime"]) for e in fire["keyEvents"]] == [("Trigger", 0.005), ("Trigger", 0.3)]


def test_sound_without_a_marker_name_is_an_error():
    d = design()
    d["states"][0]["events"].append({"name": "Sound", "param": "Nope", "normalizedTime": 0.5})
    with pytest.raises(ValueError, match="Nope"):
        anim_spec.build(d, {"states": []})


def test_every_sound_in_the_design_has_a_marker_name():
    d = design()
    params = {e["param"] for s in d["states"] for e in s["events"]} | {s["param"] for r in d["replace"] for s in r.get("sounds", [])}
    assert params <= set(MARKER_NAMES)


def test_missing_action_count_is_an_error():
    d = design()
    d["actions"]["list"].pop()
    with pytest.raises(ValueError, match="11 actions"):
        anim_spec.build(d, {"states": []})
