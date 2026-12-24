"""tools/anim/anim_math.py。"""
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import anim_math as am  # noqa: E402


def test_conversion_matches_the_bundle():
    # Base HumanLDigit11：masterkey.blend 的本地值與 bundle 內 Unity 的本地值（2026-11-09 實測）
    assert am.unity_position((0.04128, -0.02087, 0.04004)) == (-0.04128, -0.02087, 0.04004)
    assert am.unity_rotation((0.82865, 0.52094, -0.16468, -0.12179)) == (0.52094, 0.16468, 0.12179, 0.82865)


def test_quaternions_stay_on_one_side():
    q = am.continuous([(0, 0, 0, 1), (0, 0, 0, -1), (0.1, 0, 0, -0.99)])
    assert q[1] == (0, 0, 0, 1) and q[2][3] > 0


def test_reference_fixes_the_first_side():
    q = am.continuous([(0, 0, 0, -1), (0, 0, 0.1, -0.99)], reference=(0, 0, 0, 1))
    assert q[0] == (0, 0, 0, 1) and q[1][3] > 0


def test_frame_times_end_on_the_length():
    t = am.frame_times(0.55)
    assert t[0] == 0 and t[-1] == pytest.approx(0.55) and t[1] == pytest.approx(1 / 30) and len(t) == 18
    assert am.frame_times(1.0)[-1] == pytest.approx(1.0) and len(am.frame_times(1.0)) == 31


def test_clip_entry_converts_and_sorts():
    tracks = {"a/b": {"times": [0, 0.5], "position": [(0.1, 0.2, 0.3)] * 2, "rotation": [(1, 0, 0, 0), (-1, 0, 0, 0)]}}
    c = am.clip_entry("mk_pump", 0.5, tracks, [("PumpCommitted", 0.35), ("EjectCasing", 0.2)])
    (curve,) = c["curves"]
    assert (curve["px"][0], curve["py"][0], curve["pz"][0]) == (-0.1, 0.2, 0.3)
    assert curve["qw"] == [1, 1] and curve["qx"] == [0, 0]
    assert [e["name"] for e in c["events"]] == ["EjectCasing", "PumpCommitted"]


def test_unknown_marker_is_rejected():
    with pytest.raises(ValueError, match="not allowed"):
        am.clip_entry("x", 1.0, {}, [("FixCompleted", 0.5)])


def _q(deg):
    import math as m
    return (m.sin(m.radians(deg) / 2), 0.0, 0.0, m.cos(m.radians(deg) / 2))


def test_quat_angle_ignores_the_sign():
    assert am.quat_angle_deg(_q(30), _q(0)) == pytest.approx(30.0)
    assert am.quat_angle_deg(_q(30), tuple(-c for c in _q(30))) == pytest.approx(0.0, abs=1e-4)


def test_fingers_open_only_when_the_grip_changes():
    grip_a, grip_b, opened = {"d": _q(0)}, {"d": _q(20)}, {"d": _q(-30)}
    hand = [(0.0, (0, 0, 0), grip_a), (0.5, (0, 0, 100), grip_b),   # 換握：張開
            (0.6, (0, 0, 200), grip_b),                              # 同一手形移動：不張開
            (0.7, (0, 0, 210), grip_a),                              # 手形不同但幾乎沒移動：不張開
            (1.0, (0, 0, 300), grip_a)]
    assert am.finger_keys(hand, opened) == [(0.2, opened)]
