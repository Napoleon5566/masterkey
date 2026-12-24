"""LOD floor, LOD naming and colliders."""
import json
from pathlib import Path

import pytest

bpy = pytest.importorskip("bpy")

from pipeline.cli import run  # noqa: E402
from pipeline.collider import NO_CONVENTION  # noqa: E402
from pipeline.lod import target_ratio  # noqa: E402
from tests.fixtures import build_fixture_fbx, fixture_config  # noqa: E402


@pytest.fixture(scope="module")
def fbx(tmp_path_factory):
    return build_fixture_fbx(tmp_path_factory.mktemp("fixture"))


def build(fbx, tmp_path, mutate):
    cfg = fixture_config(fbx, tmp_path)
    mutate(cfg)
    path = tmp_path / "build.json"
    path.write_text(json.dumps(cfg), encoding="utf-8")
    code = run(["--config", str(path)])
    return code, json.loads(Path(cfg["report_path"]).read_text(encoding="utf-8"))


def test_target_ratio_uses_the_requested_value_above_the_floor():
    assert target_ratio(1000, 0.5, 100) == (0.5, False)


def test_ratio_is_raised_to_the_floor():
    assert target_ratio(12, 0.2, 8) == (pytest.approx(8 / 12), True)
    assert target_ratio(4, 0.2, 8) == (1.0, True)


def test_build_respects_min_tris(fbx, tmp_path):
    def mutate(cfg):
        cfg["lod_objects"] = ["receiver_mesh"]
        cfg["lods"] = [{"suffix": "_LOD1", "ratio": 0.2, "min_tris": 8}]
    code, report = build(fbx, tmp_path, mutate)
    assert code == 0, report
    assert report["measurements"]["lods"]["receiver_mesh"]["_LOD1"] >= 8
    assert any("min_tris" in w for w in report["warnings"])


def test_lod_group_parent(fbx, tmp_path):
    def mutate(cfg):
        cfg["lod_naming"] = {"pattern": "{name}{suffix}", "parent": "lod_group:LODs"}
    code, report = build(fbx, tmp_path, mutate)
    assert code == 0, report
    assert bpy.data.objects["barrel_mesh_LOD1"].parent.name == "LODs"
    assert bpy.data.objects["barrel_mesh"].parent.name != "LODs"


def test_collider_under_the_limit(fbx, tmp_path):
    def mutate(cfg):
        cfg["colliders"] = {"source_pattern": "barrel_mesh", "output_suffix": "_col", "max_tris": 64}
    code, report = build(fbx, tmp_path, mutate)
    assert code == 0, report
    assert 0 < report["measurements"]["colliders"]["barrel_mesh_col"] <= 64
    assert bpy.data.objects.get("barrel_mesh_col") is not None


def test_no_collider_nodes(fbx, tmp_path):
    def mutate(cfg):
        cfg["colliders"] = {"source_pattern": "col_*", "output_suffix": "", "max_tris": 64}
    code, report = build(fbx, tmp_path, mutate)
    assert code == 0, report
    assert NO_CONVENTION in report["warnings"]
    assert "colliders" not in report["measurements"]
