"""Donor rig removal before export."""
import json
from pathlib import Path

import pytest

bpy = pytest.importorskip("bpy")

from pipeline.cli import run  # noqa: E402
from tests.fixtures import build_fixture_fbx, fixture_config  # noqa: E402

FORBID = ["aim_camera", "Camera_animated", "Weapon_root", "Weapon_root_anim", "weapon_*_marker",
          "prop", "prop_*", "Base Human*", "mod_*", "Bend_Goal_*"]
KEEP = ["Base HumanLPalm", "Bend_Goal_Left"]


@pytest.fixture(scope="module")
def fbx(tmp_path_factory):
    return build_fixture_fbx(tmp_path_factory.mktemp("fixture_rig"), rig=True)


def build(fbx, tmp_path, strip):
    tmp_path.mkdir(parents=True, exist_ok=True)
    cfg = fixture_config(fbx, tmp_path)
    if strip is not None:
        cfg["strip_rig"] = strip
    path = tmp_path / "build.json"
    path.write_text(json.dumps(cfg), encoding="utf-8")
    code = run(["--config", str(path)])
    report = json.loads(Path(cfg["report_path"]).read_text(encoding="utf-8"))
    return code, report, {o.name: o.matrix_world.copy() for o in bpy.data.objects}


def same(a, b):
    return all(abs(x - y) < 1e-5 for ra, rb in zip(a, b) for x, y in zip(ra, rb))


def test_rig_goes_and_kept_nodes_stay_in_place(fbx, tmp_path):
    code, _, before = build(fbx, tmp_path / "a", None)
    assert code == 0
    assert {"aim_camera", "Weapon_root", "Base HumanLDigit11", "mod_barrel"} <= before.keys()
    code, report, after = build(fbx, tmp_path / "b", {"forbid": FORBID, "keep": KEEP})
    assert code == 0, report
    for name in ("aim_camera", "Camera_animated", "Weapon_root", "Weapon_root_anim", "weapon_L_IK_marker",
                 "prop", "prop_bone_001", "Base HumanLCollarbone", "Base HumanLForearm1", "Base HumanLDigit11",
                 "mod_barrel", "mod_magazine"):
        assert name not in after, name
    for name in KEEP:
        assert same(before[name], after[name]), name
    # 其他節點與 mesh 不受影響
    for name in ("receiver_mesh", "fireport", "shellport", "patron_in_weapon"):
        assert same(before[name], after[name]), name
    step = next(s for s in report["steps"] if s["step"] == "strip_rig")
    assert {"Weapon_root", "Weapon_root_anim", "Base HumanLCollarbone", "Base HumanLForearm1"} <= set(step["dissolved"])
    assert {"aim_camera", "prop", "prop_bone_001", "Base HumanLDigit11"} <= set(step["deleted"])


def test_a_missing_kept_node_fails(fbx, tmp_path):
    code, report, _ = build(fbx, tmp_path, {"forbid": FORBID, "keep": [*KEEP, "no_such_node"]})
    assert code != 0
    assert report["status"] != "ok"
    assert "no_such_node" in json.dumps(report["error"])


def test_without_the_setting_nothing_is_stripped(fbx, tmp_path):
    code, report, after = build(fbx, tmp_path, None)
    assert code == 0
    assert "aim_camera" in after
    assert not any(s["step"] == "strip_rig" for s in report["steps"])
