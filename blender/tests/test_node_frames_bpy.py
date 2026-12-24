"""Game node frames."""
import json
import math
from pathlib import Path

import pytest

bpy = pytest.importorskip("bpy")

from pipeline.cli import run  # noqa: E402
from tests.fixtures import build_fixture_fbx, fixture_config  # noqa: E402


@pytest.fixture(scope="module")
def fbx(tmp_path_factory):
    return build_fixture_fbx(tmp_path_factory.mktemp("fixture"))


def build(fbx, tmp_path, node_frames):
    tmp_path.mkdir(parents=True, exist_ok=True)
    cfg = fixture_config(fbx, tmp_path)
    if node_frames is not None:
        cfg["node_frames"] = node_frames
    path = tmp_path / "build.json"
    path.write_text(json.dumps(cfg), encoding="utf-8")
    code = run(["--config", str(path)])
    report = json.loads(Path(cfg["report_path"]).read_text(encoding="utf-8"))
    return code, report, {o.name: o.matrix_world.copy() for o in bpy.data.objects}


def test_empties_turn_and_children_stay(fbx, tmp_path):
    code, _, before = build(fbx, tmp_path / "a", None)
    assert code == 0
    code, report, after = build(fbx, tmp_path / "b", {"axis": "X", "angle_deg": 90})
    assert code == 0, report
    empties = {o.name for o in bpy.data.objects if o.type == "EMPTY"}
    meshes = {o.name for o in bpy.data.objects if o.type == "MESH"}
    assert "patron_in_weapon" in empties
    for name in ("patron_in_weapon", "fireport", "shellport"):
        a, b = before[name], after[name]
        assert (a.translation - b.translation).length < 1e-6, name
        y_before, z_before = a.col[1].xyz.normalized(), a.col[2].xyz.normalized()
        assert b.col[1].xyz.normalized().dot(z_before) == pytest.approx(1, abs=1e-5), name
        assert b.col[2].xyz.normalized().dot(-y_before) == pytest.approx(1, abs=1e-5), name
    for name in meshes & before.keys():
        assert all(abs(x - y) < 1e-5 for ra, rb in zip(before[name], after[name]) for x, y in zip(ra, rb)), name
    step = next(s for s in report["steps"] if s["step"] == "node_frames")
    assert "patron_in_weapon" in step["nodes"]


def test_without_the_setting_nothing_turns(fbx, tmp_path):
    code, report, _ = build(fbx, tmp_path, None)
    assert code == 0
    assert not any(s["step"] == "node_frames" for s in report["steps"])
