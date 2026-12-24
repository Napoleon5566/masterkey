"""M203 bracket extraction, alignment and reference checks on synthetic parts."""
import json
from pathlib import Path

import pytest

bpy = pytest.importorskip("bpy")

from pipeline.cli import run  # noqa: E402
from tests.fixtures import build_fixture_fbx, build_m203_fbx, fixture_config  # noqa: E402

TUBE_ZONE = {"name": "tube", "kind": "cylinder", "center_mm": [0, 60, -30], "axis": "Y", "radius_mm": 25, "length_mm": 200}
INTERFACE = {"node": "mk_bracket_interface", "point_mm": [0, 10, 10], "normal": [0, 0, -1]}


@pytest.fixture(scope="module")
def parts(tmp_path_factory):
    out = tmp_path_factory.mktemp("fixture")
    paths = build_fixture_fbx(out)
    paths["m203"], paths["m203_merged"], paths["m203_seams"] = build_m203_fbx(out)
    return paths


def build(parts, tmp_path, role, extract=None, mutate=None):
    fbx = {k: v for k, v in parts.items() if not k.startswith("m203")}
    fbx["m203"] = parts[role]
    cfg = fixture_config(fbx, tmp_path)
    cfg["m203_extract"] = extract
    if mutate:
        mutate(cfg)
    path = tmp_path / "build.json"
    path.write_text(json.dumps(cfg), encoding="utf-8")
    code = run(["--config", str(path)])
    return code, json.loads(Path(cfg["report_path"]).read_text(encoding="utf-8"))


def by_objects(**kw):
    return {"source_role": "m203", "method": "objects", "keep": ["m203_bracket"], "exclusion_zones": [TUBE_ZONE],
            "expected_bbox_mm": [30, 120, 30], "bbox_tolerance_mm": 1, "interface": INTERFACE, **kw}


def by_planes(**kw):
    return {"source_role": "m203", "method": "planes", "keep": ["m203_merged"],
            "planes": [{"point_mm": [0, 0, -5], "normal": [0, 0, -1]}], "cap_islands": {"m203_merged": [[0.6, 0.6, 0.95, 0.95]]},
            "exclusion_zones": [TUBE_ZONE], "expected_bbox_mm": [30, 120, 35], "bbox_tolerance_mm": 1,
            "interface": INTERFACE, **kw}


def test_objects_keep_only_the_bracket(parts, tmp_path):
    code, report = build(parts, tmp_path, "m203", by_objects())
    assert code == 0, report
    m = report["measurements"]["m203_extract"]
    assert "m203_tube" in m["removed"] and m["kept"] == ["m203_bracket"]
    assert m["max_vertex_drift_mm"] <= 0.01


def test_checks_and_interface(parts, tmp_path):
    code, report = build(parts, tmp_path, "m203", by_objects())
    assert code == 0, report
    m = report["measurements"]["m203_extract"]
    assert m["exclusion_vertices"] == {"tube": 0} and m["bbox_mm"] == pytest.approx([30, 120, 30], abs=1)
    assert m["interface_mm"] == pytest.approx([0, 10, 10], abs=0.01)


def test_vertices_inside_exclusion(parts, tmp_path):
    code, report = build(parts, tmp_path, "m203", by_objects(keep=["m203_bracket", "m203_tube"]))
    assert code == 5
    assert "inside exclusion 'tube'" in report["error"]["message"]


def test_missing_object_lists_real_names(parts, tmp_path):
    code, report = build(parts, tmp_path, "m203", by_objects(keep=["not_exist"]))
    assert code == 4
    assert "m203_bracket" in report["error"]["message"]


def test_bbox_mismatch_fails(parts, tmp_path):
    code, report = build(parts, tmp_path, "m203", by_objects(expected_bbox_mm=[30, 200, 30]))
    assert code == 5
    assert "bbox Y" in report["error"]["message"]


def test_planes_cut_and_cap(parts, tmp_path):
    code, report = build(parts, tmp_path, "m203_merged", by_planes())
    assert code == 0, report
    m = report["measurements"]["m203_extract"]
    assert m["cut_faces"] > 0 and m["exclusion_vertices"] == {"tube": 0}
    caps = report["measurements"]["uv_caps"]
    assert all(0.9 <= c["texel_ratio"] <= 1.1 for c in caps.values()) and caps


def test_cut_through_seam_split_vertices_is_capped(parts, tmp_path):
    """GLB files duplicate vertices along UV seams, so a naive cut leaves open chains."""
    code, report = build(parts, tmp_path, "m203_seams", by_planes())
    assert code == 0, report
    assert report["measurements"]["m203_extract"]["cut_faces"] > 0


def test_planes_that_miss_everything_fail(parts, tmp_path):
    plane = [{"point_mm": [0, 0, 500], "normal": [0, 0, 1]}]
    code, report = build(parts, tmp_path, "m203_merged", by_planes(planes=plane))
    assert code == 5
    assert "no cut faces" in report["error"]["message"]


def test_assembly_moves_and_bracket_stays(parts, tmp_path):
    def mutate(cfg):
        cfg["alignment"].update(node="mod_barrel", target_mm=[0, 0, 0])
    code, report = build(parts, tmp_path, "m203", by_objects(), mutate)
    assert code == 0, report
    assert report["measurements"]["alignment"]["offset_mm"] <= 0.5
    assert bpy.data.objects["mod_barrel"].matrix_world.translation.length == pytest.approx(0, abs=1e-6)
    z = [(bpy.data.objects["m203_bracket"].matrix_world @ v.co).z for v in bpy.data.objects["m203_bracket"].data.vertices]
    assert (min(z), max(z)) == pytest.approx((-0.005, 0.025), abs=1e-4)


def test_alignment_outside_tolerance(parts, tmp_path):
    def mutate(cfg):
        cfg["alignment"].update(target_mm=[12.3, 45.6, 78.9], target_euler_deg=[33.3, 17.1, 71.7], tolerance_mm=1e-9, tolerance_deg=1e-9)
    code, report = build(parts, tmp_path, "m203", by_objects(), mutate)
    assert code == 5
    assert "offset_mm" in report["error"]["message"]


def test_missing_alignment_node_fails(parts, tmp_path):
    def mutate(cfg):
        cfg["alignment"]["node"] = "not_here"
    code, _ = build(parts, tmp_path, "m203", by_objects(), mutate)
    assert code == 4


CHECK = {"overall_height": {"measure": "object_length:mag_tube_mesh", "target_mm": 245, "tolerance_mm": 1}}


def test_reference_passes(parts, tmp_path):
    def mutate(cfg):
        cfg["reference_checks"] = CHECK
    code, report = build(parts, tmp_path, "m203", by_objects(), mutate)
    assert code == 0, report
    assert report["measurements"]["reference"]["overall_height"]["pass"] is True


def test_reference_fails(parts, tmp_path):
    def mutate(cfg):
        cfg["reference_checks"] = {"overall_length": {"measure": "overall_length", "target_mm": 1, "tolerance_mm": 1}}
    code, report = build(parts, tmp_path, "m203", by_objects(), mutate)
    assert code == 5
    assert "overall_length" in report["error"]["message"]
