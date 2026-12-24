"""Pure-Python config tests (no Blender required)."""
import copy
import json
from pathlib import Path

import pytest

from pipeline.config import load_config, parse_config
from pipeline.errors import ConfigError

REPO_CONFIG = Path(__file__).resolve().parents[1] / "config" / "masterkey_build.json"

ALIGNMENT = {"node": "mk_mount_point", "target_mm": [0.05, -126.2, -35.2], "target_euler_deg": [0, 0, 0],
             "tolerance_mm": 0.5, "tolerance_deg": 0.1}
EXTRACT = {"source_role": "r", "method": "planes", "keep": ["launcher_LOD0"],
           "planes": [{"point_mm": [0, 0, -35.2], "normal": [0, 0, 1]}], "cap_islands": {"launcher_LOD0": [[0.6, 0.6, 0.9, 0.9]]},
           "exclusion_zones": [{"name": "tube", "kind": "cylinder", "center_mm": [0, 0, -40], "axis": "y",
                                "radius_mm": 25, "length_mm": 300},
                               {"name": "trigger", "kind": "box", "center_mm": [0, 0, 0], "size_mm": [1, 2, 3]}],
           "expected_bbox_mm": [60, 120, 30], "bbox_tolerance_mm": 2,
           "interface": {"node": "mk_bracket_interface", "point_mm": [0.05, -126.2, -35.2], "normal": [0, 0, -1]}}

BASE = {
    "schema_version": 2,
    "alignment": ALIGNMENT,
    "inputs": [{"role": "r", "path": "a.fbx"}],
    "cuts": [{"name": "barrel", "object": "barrel_mesh", "axis": "y", "direction": 1,
              "origin": {"node": "mod_barrel"}, "keep_length_mm": 240,
              "move_nodes_to_end": ["fireport"]}],
    "required_nodes": ["fireport"],
    "lods": [{"suffix": "_LOD1", "ratio": 0.5}],
    "export": {"path": "out.fbx"},
}


def parse(raw):
    return parse_config(raw, Path("/tmp/cfg/build.json"))


def mutate(**kw):
    raw = copy.deepcopy(BASE)
    for path, value in kw.items():
        node = raw
        keys = path.split("__")
        for k in keys[:-1]:
            node = node[int(k)] if k.isdigit() else node[k]
        last = keys[-1]
        if value is ...:
            del node[last]
        else:
            node[last] = value
    return raw


def test_repo_config_is_valid():
    cfg = load_config(REPO_CONFIG)
    assert {c.name: c.keep_length_mm for c in cfg.cuts} == {"barrel": 240, "mag_tube": 245, "pump_bars": 205}


def test_base_parses_and_normalises():
    cfg = parse(BASE)
    assert cfg.cuts[0].axis == "Y" and cfg.cuts[0].axis_index == 1
    # Resolve the expectation the same way the parser does, so the test holds on Windows
    # (where "/tmp/cfg" has no drive letter and resolves onto the current drive) and POSIX.
    assert cfg.inputs[0].path == (Path("/tmp/cfg") / "a.fbx").resolve()
    assert cfg.mm_to_scene(240) == pytest.approx(0.24)


@pytest.mark.parametrize("raw, msg", [
    (mutate(schema_version=9), "schema_version"),
    (mutate(inputs=[]), "at least one"),
    (mutate(inputs__0__path="a.obj"), ".fbx"),
    (mutate(cuts__0__axis="W"), "axis"),
    (mutate(cuts__0__direction=0), "direction"),
    (mutate(cuts__0__direction=True), "bool"),
    (mutate(cuts__0__keep_length_mm=-1), "> 0"),
    (mutate(cuts__0__cap="weld"), "cap"),
    (mutate(cuts__0__origin={"node": "a", "value_mm": 1}), "exactly one"),
    (mutate(cuts__0__origin={}), "exactly one"),
    (mutate(lods=[{"suffix": "_a", "ratio": 1.0}]), "< 1"),
    (mutate(lods=[{"suffix": "_a", "ratio": 0.2}, {"suffix": "_b", "ratio": 0.5}]), "decreasing"),
    (mutate(export__axis_forward="Y", export__axis_up="-Y"), "different axes"),
    (mutate(export=...), "export"),
])
def test_rejects_invalid(raw, msg):
    with pytest.raises(ConfigError, match=msg):
        parse(raw)


def test_duplicate_cut_names_rejected():
    raw = copy.deepcopy(BASE)
    raw["cuts"].append(copy.deepcopy(raw["cuts"][0]))
    with pytest.raises(ConfigError, match="unique"):
        parse(raw)


@pytest.mark.parametrize("pattern", ["fire*", "barrel_mesh", "mod_*", "*"])
def test_remove_pattern_cannot_delete_protected_nodes(pattern):
    with pytest.raises(ConfigError, match="protected"):
        parse(mutate(remove_objects=[pattern]))


def test_load_config_errors(tmp_path):
    with pytest.raises(ConfigError, match="not found"):
        load_config(tmp_path / "nope.json")
    bad = tmp_path / "bad.json"
    bad.write_text("{oops", encoding="utf-8")
    with pytest.raises(ConfigError, match="valid JSON"):
        load_config(bad)
    ok = tmp_path / "ok.json"
    ok.write_text(json.dumps(BASE), encoding="utf-8")
    assert load_config(ok).export.path == tmp_path / "out.fbx"


@pytest.mark.parametrize("name", ["a.glb", "a.gltf", "a.fbx"])
def test_input_suffixes(name):
    assert parse(mutate(inputs__0__path=name)).inputs[0].path.name == name


def test_attach_snap_rotation():
    raw = copy.deepcopy(BASE)
    raw["attach"] = [{"child": "a", "parent": "b"}, {"child": "c", "parent": "d", "snap_rotation": False}]
    assert [a.snap_rotation for a in parse(raw).attach] == [True, False]
    raw["attach"][1]["snap_rotation"] = "no"
    with pytest.raises(ConfigError, match="snap_rotation"):
        parse(raw)


def test_v2_defaults():
    cfg = parse(BASE)
    assert cfg.warnings == () and cfg.inputs[0].source == "extracted" and cfg.lods[0].min_tris == 0
    assert (cfg.lod_naming.pattern, cfg.lod_naming.parent) == ("{name}{suffix}", "same")
    assert cfg.uv_caps == () and cfg.reference_checks == {} and cfg.colliders is None
    assert cfg.renders is None and cfg.m203_extract is None


def test_v1_is_upgraded_with_a_warning():
    cfg = parse(mutate(schema_version=1))
    assert cfg.warnings == ("config schema v1 upgraded",)
    assert cfg.inputs[0].source == "extracted" and cfg.lods[0].min_tris == 0


@pytest.mark.parametrize("version", [1, 2])
def test_alignment_is_required(version):
    with pytest.raises(ConfigError, match="alignment"):
        parse(mutate(schema_version=version, alignment=...))


def test_alignment_node_is_protected():
    cfg = parse(BASE)
    assert "mk_mount_point" in cfg.protected_nodes
    with pytest.raises(ConfigError, match="protected"):
        parse(mutate(remove_objects=["mk_*"]))


def test_new_blocks_parse():
    raw = mutate(uv_caps=[{"cut": "barrel", "island_rect": [0, 0, 0.5, 0.5], "texel_ref_object": "barrel_mesh"}],
                 reference_checks={"overall": {"measure": "overall_length", "target_mm": 400, "tolerance_mm": 2},
                                   "tube": {"measure": "object_length:tube", "target_mm": 245, "tolerance_mm": 1}},
                 colliders={"source_pattern": "*_LOD1", "output_suffix": "_col", "max_tris": 12},
                 lod_naming={"pattern": "{name}{suffix}", "parent": "lod_group:LODGroup"},
                 renders={"out_dir": "renders", "px_per_mm": 4, "views": ["side"]},
                 m203_extract=EXTRACT)
    raw["inputs"][0]["source"] = "authored"
    raw["lods"][0]["min_tris"] = 300
    cfg = parse(raw)
    assert cfg.inputs[0].source == "authored" and cfg.lods[0].min_tris == 300
    assert cfg.uv_caps[0].island_rect == (0, 0, 0.5, 0.5)
    assert cfg.reference_checks["tube"].target_mm == 245
    assert cfg.colliders.max_tris == 12 and cfg.lod_naming.parent == "lod_group:LODGroup"
    assert cfg.renders.views == ("side",)
    e = cfg.m203_extract
    assert e.planes[0].normal == (0, 0, 1) and e.exclusion_zones[0].axis == "Y" and e.exclusion_zones[1].size_mm == (1, 2, 3)
    assert "mk_bracket_interface" in cfg.required_nodes and "mk_bracket_interface" in cfg.protected_nodes


def extract(**kw):
    raw = copy.deepcopy(EXTRACT)
    for k, v in kw.items():
        if v is ...:
            del raw[k]
        else:
            raw[k] = v
    return raw


CAP = {"cut": "barrel", "island_rect": [0, 0, 1, 1], "texel_ref_object": "x"}


@pytest.mark.parametrize("raw, msg", [
    (mutate(uv_caps=[{**CAP, "island_rect": [0.5, 0, 0.5, 1]}]), r"uv_caps\[0\].island_rect invalid"),
    (mutate(uv_caps=[{**CAP, "island_rect": [0, 0, 1.5, 1]}]), r"uv_caps\[0\].island_rect invalid"),
    (mutate(uv_caps=[{**CAP, "island_rect": [0, 0, 1]}]), r"uv_caps\[0\].island_rect invalid"),
    (mutate(uv_caps=[{**CAP, "cut": "nope"}]), r"uv_caps\[0\].cut unknown"),
    (mutate(reference_checks={"a": {"measure": "width", "target_mm": 1, "tolerance_mm": 1}}), "unknown measure"),
    (mutate(reference_checks={"a": {"measure": "object_length:", "target_mm": 1, "tolerance_mm": 1}}), "unknown measure"),
    (mutate(m203_extract=extract(source_role="nope")), "m203_extract.source_role unknown"),
    (mutate(m203_extract=extract(keep=[])), "m203_extract.keep must not be empty"),
    (mutate(m203_extract=extract(planes=[])), "m203_extract.planes invalid"),
    (mutate(m203_extract=extract(planes=[{"point_mm": [0, 0, 0], "normal": [0, 0, 0]}])), "m203_extract.planes invalid"),
    (mutate(m203_extract=extract(method="magic")), "method"),
    (mutate(m203_extract=extract(cap_islands=...)), "m203_extract.cap_islands invalid"),
    (mutate(m203_extract=extract(cap_islands={"other": [[0, 0, 1, 1]]})), "m203_extract.cap_islands invalid"),
    (mutate(m203_extract=extract(cap_islands={"launcher_LOD0": []})), "m203_extract.cap_islands invalid"),
    (mutate(m203_extract=extract(cap_islands={"launcher_LOD0": [[0, 0, 2, 1]]})), r"cap_islands.launcher_LOD0\[0\] invalid"),
    (mutate(colliders={"source_pattern": "x", "output_suffix": "_c", "max_tris": 11}), "max_tris"),
    (mutate(lod_naming={"pattern": "{name}"}), "lod_naming.pattern"),
    (mutate(lod_naming={"parent": "other"}), "lod_naming.parent"),
    (mutate(renders={"out_dir": "r", "px_per_mm": 0}), "px_per_mm"),
    (mutate(renders={"out_dir": "r", "px_per_mm": 1, "views": ["front"]}), "renders.views"),
    (mutate(alignment={**ALIGNMENT, "tolerance_mm": 0}), "tolerance_mm"),
])
def test_v2_rejects_invalid(raw, msg):
    with pytest.raises(ConfigError, match=msg):
        parse(raw)


def test_input_source_is_validated():
    raw = mutate()
    raw["inputs"][0]["source"] = "other"
    with pytest.raises(ConfigError, match="source"):
        parse(raw)
