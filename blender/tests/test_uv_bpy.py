"""Cap UVs after a cut. Runs through the real CLI on synthetic parts."""
import json
from pathlib import Path

import pytest

bpy = pytest.importorskip("bpy")

from pipeline.cli import run  # noqa: E402
from tests.fixtures import build_fixture_fbx, fixture_config  # noqa: E402

FREE_ISLAND = [0.6, 0.6, 0.9, 0.9]


@pytest.fixture(scope="module")
def fbx(tmp_path_factory):
    return build_fixture_fbx(tmp_path_factory.mktemp("fixture"))


def build(fbx, tmp_path, caps):
    cfg = fixture_config(fbx, tmp_path)
    cfg["uv_caps"] = caps
    path = tmp_path / "build.json"
    path.write_text(json.dumps(cfg), encoding="utf-8")
    code = run(["--config", str(path)])
    return code, json.loads(Path(cfg["report_path"]).read_text(encoding="utf-8"))


def cap(cut="barrel", island=FREE_ISLAND, ref="barrel_mesh"):
    return {"cut": cut, "island_rect": island, "texel_ref_object": ref}


def test_bridge_cap_matches_neighbouring_density(fbx, tmp_path):
    code, report = build(fbx, tmp_path, [cap()])
    assert code == 0, report
    result = report["measurements"]["uv_caps"]["barrel"]
    assert 0.9 <= result["texel_ratio"] <= 1.1 and result["overlap"] is False and result["faces"] > 0
    assert not any("interpolated UVs" in w and "barrel" in w for w in report["warnings"])


def test_fill_cap_on_another_object(fbx, tmp_path):
    code, report = build(fbx, tmp_path, [cap("mag_tube", ref="mag_tube_mesh")])
    assert code == 0, report
    assert 0.9 <= report["measurements"]["uv_caps"]["mag_tube"]["texel_ratio"] <= 1.1


def test_cuts_without_uv_caps_still_warn(fbx, tmp_path):
    code, report = build(fbx, tmp_path, [])
    assert code == 0
    assert any("interpolated UVs" in w for w in report["warnings"])


def test_island_too_small(fbx, tmp_path):
    code, report = build(fbx, tmp_path, [cap(island=[0, 0, 0.001, 0.001])])
    assert code == 5 and report["status"] == "failed"


def test_overlap_with_an_existing_island_fails(fbx, tmp_path):
    code, report = build(fbx, tmp_path, [cap(island=[0.0, 0.1, 0.04, 0.2])])
    assert code == 5
    assert "overlaps" in json.dumps(report)


def test_missing_reference_object_fails(fbx, tmp_path):
    code, _ = build(fbx, tmp_path, [cap(ref="not_here")])
    assert code == 5
