"""End-to-end pipeline tests against a synthetic 870 (needs the bpy module or Blender)."""
import json
import math
from dataclasses import replace
from pathlib import Path

import pytest

bpy = pytest.importorskip("bpy")

from pipeline.cli import run  # noqa: E402
from pipeline.config import load_config  # noqa: E402
from pipeline.lod import build_lods  # noqa: E402
from pipeline.report import BuildReport  # noqa: E402
from pipeline.scene import attach_parts  # noqa: E402
from tests.fixtures import build_fixture_fbx, fixture_config  # noqa: E402

TOL = 0.0006  # 0.6 mm in metres


@pytest.fixture(scope="module")
def fbx(tmp_path_factory):
    return build_fixture_fbx(tmp_path_factory.mktemp("fixture"))


def _write(cfg: dict, tmp_path: Path) -> Path:
    p = tmp_path / "build.json"
    p.write_text(json.dumps(cfg), encoding="utf-8")
    return p


def _report(cfg: dict) -> dict:
    return json.loads(Path(cfg["report_path"]).read_text(encoding="utf-8"))


def _y_extent(obj):
    ys = [(obj.matrix_world @ v.co).y for v in obj.data.vertices]
    return min(ys), max(ys)


def test_attach_can_keep_the_child_orientation(tmp_path):
    """Slot nodes inherit Weapon_root's -90 deg; extracted parts must snap position only."""
    glb = build_fixture_fbx(tmp_path / "rot", ".glb")
    cfg = fixture_config(glb, tmp_path)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    for f in glb.values():
        bpy.ops.import_scene.gltf(filepath=str(f))
    slot = bpy.data.objects["mod_barrel"]
    slot.rotation_mode = "XYZ"
    slot.rotation_euler = (math.radians(-90), 0, 0)
    bpy.context.view_layer.update()
    barrel = bpy.data.objects["barrel_root"]
    before = barrel.matrix_world.to_quaternion().copy()
    cfg["attach"] = [{"child": "barrel_root", "parent": "receiver_root", "snap_to": "mod_barrel",
                      "snap_rotation": False}]
    attach_parts(load_config(_write(cfg, tmp_path)), BuildReport())
    assert (barrel.matrix_world.translation - slot.matrix_world.translation).length < 1e-6
    assert barrel.matrix_world.to_quaternion().rotation_difference(before).angle < 1e-5


def test_full_build_from_glb(tmp_path):
    """Extracted assets are triangulated GLB: cuts, caps and LODs must work on that too."""
    glb = build_fixture_fbx(tmp_path / "glb", ".glb")
    cfg = fixture_config(glb, tmp_path)
    code = run(["--config", str(_write(cfg, tmp_path))])
    rep = _report(cfg)
    assert code == 0, rep
    assert abs(rep["measurements"]["barrel"]["after_mm"] - 240) <= 0.5
    assert abs(rep["measurements"]["mag_tube"]["after_mm"] - 245) <= 0.5


def test_lod0_source_uses_the_game_naming(tmp_path):
    """A source named <part>_LOD0 produces <part>_LOD1, not <part>_LOD0_LOD1."""
    glb = build_fixture_fbx(tmp_path / "fx", ".fbx")
    cfg = fixture_config(glb, tmp_path)
    cfg["lod_objects"] = ["barrel_mesh"]
    assert run(["--config", str(_write(cfg, tmp_path))]) == 0
    bpy.data.objects["barrel_mesh"].name = "part_LOD0"
    bpy.data.objects.remove(bpy.data.objects["barrel_mesh_LOD1"])
    bpy.data.objects.remove(bpy.data.objects["barrel_mesh_LOD2"])
    conf = replace(load_config(tmp_path / "build.json"), lod_objects=("part_LOD0",))
    build_lods(conf, BuildReport())
    assert bpy.data.objects.get("part_LOD1") is not None
    assert bpy.data.objects.get("part_LOD0_LOD1") is None


def test_full_build(fbx, tmp_path):
    cfg = fixture_config(fbx, tmp_path)
    blend = tmp_path / "masterkey.blend"
    code = run(["--config", str(_write(cfg, tmp_path)), "--save-blend", str(blend)])
    rep = _report(cfg)
    assert code == 0, rep
    assert rep["status"] == "ok"
    assert rep["measurements"]["barrel"]["before_mm"] == pytest.approx(508, abs=0.5)
    assert rep["measurements"]["barrel"]["after_mm"] == pytest.approx(240, abs=0.5)
    assert rep["measurements"]["mag_tube"]["after_mm"] == pytest.approx(245, abs=0.5)
    assert blend.is_file()

    # Re-import the exported FBX the way Unity-side tooling would read it back.
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=cfg["export"]["path"], axis_forward="-Z", axis_up="Y")
    names = {o.name for o in bpy.data.objects}

    for n in cfg["required_nodes"]:
        assert n in names, f"missing {n}"
    assert not {"stock_mesh", "stock_pad"} & names, "stock and its children must be removed"

    mod_barrel_y = bpy.data.objects["mod_barrel"].matrix_world.translation.y
    lo, hi = _y_extent(bpy.data.objects["barrel_mesh"])
    assert hi - mod_barrel_y == pytest.approx(0.240, abs=TOL)
    assert bpy.data.objects["fireport"].matrix_world.translation.y == pytest.approx(hi, abs=TOL)

    # Barrel was snapped onto the receiver's barrel socket.
    assert bpy.data.objects["barrel_mesh"].matrix_world.translation.z == pytest.approx(0.02, abs=TOL)

    # Bore must stay open after a 'bridge' cap: inner-radius vertices exist at the muzzle.
    bm = bpy.data.objects["barrel_mesh"]
    muzzle = [bm.matrix_world @ v.co for v in bm.data.vertices
              if abs((bm.matrix_world @ v.co).y - hi) < TOL]
    radii = sorted({round(((p.x) ** 2 + (p.z - 0.02) ** 2) ** 0.5, 4) for p in muzzle})
    assert radii[0] == pytest.approx(0.0092, abs=2e-4) and radii[-1] == pytest.approx(0.0125, abs=2e-4)

    for src in cfg["lod_objects"]:
        tris = rep["measurements"]["lods"][src]
        assert f"{src}_LOD1" in names and f"{src}_LOD2" in names
        assert tris["LOD0"] >= tris["_LOD1"] >= tris["_LOD2"]


def test_v1_warning_reaches_the_report(fbx, tmp_path):
    cfg = fixture_config(fbx, tmp_path)
    cfg["schema_version"] = 1
    assert run(["--config", str(_write(cfg, tmp_path)), "--validate-only"]) == 0
    assert "config schema v1 upgraded" in _report(cfg)["warnings"]


def test_a_second_chamber_node_fails(fbx, tmp_path):
    cfg = fixture_config(fbx, tmp_path)
    cfg["cuts"] = cfg["cuts"][:1]
    extra = tmp_path / "extra.fbx"
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.object.empty_add()
    bpy.context.object.name = "patron_in_weapon_001"
    bpy.ops.export_scene.fbx(filepath=str(extra), object_types={"EMPTY"})
    cfg["inputs"].append({"role": "extra", "path": str(extra)})
    assert run(["--config", str(_write(cfg, tmp_path))]) == 4
    assert "exactly one patron_in_weapon" in _report(cfg)["error"]["message"]


def test_validate_only_does_not_export(fbx, tmp_path):
    cfg = fixture_config(fbx, tmp_path)
    assert run(["--config", str(_write(cfg, tmp_path)), "--validate-only"]) == 0
    assert not Path(cfg["export"]["path"]).exists()


def test_missing_input_fails_with_import_code(fbx, tmp_path):
    cfg = fixture_config(fbx, tmp_path)
    cfg["inputs"][0]["path"] = str(tmp_path / "missing.fbx")
    assert run(["--config", str(_write(cfg, tmp_path))]) == 3
    assert _report(cfg)["error"]["type"] == "InputError"


def test_missing_required_node_fails_validation(fbx, tmp_path):
    cfg = fixture_config(fbx, tmp_path)
    cfg["required_nodes"].append("mod_launcher_does_not_exist")
    assert run(["--config", str(_write(cfg, tmp_path))]) == 4
    assert not Path(cfg["export"]["path"]).exists(), "no output on failed validation"


def test_removing_parent_of_protected_node_fails(fbx, tmp_path):
    cfg = fixture_config(fbx, tmp_path)
    cfg["remove_objects"] = ["stock_mesh"]       # pattern itself doesn't name stock_pad...
    cfg["required_nodes"].append("stock_pad")    # ...but stock_pad is its child and is required
    assert run(["--config", str(_write(cfg, tmp_path))]) == 4
    assert "via their parent" in _report(cfg)["error"]["message"]


def test_cut_longer_than_mesh_fails(fbx, tmp_path):
    cfg = fixture_config(fbx, tmp_path)
    cfg["cuts"][0]["keep_length_mm"] = 600
    assert run(["--config", str(_write(cfg, tmp_path))]) == 5
    assert "cannot shorten" in _report(cfg)["error"]["message"]


def test_failed_run_keeps_previous_good_output(fbx, tmp_path):
    cfg = fixture_config(fbx, tmp_path)
    assert run(["--config", str(_write(cfg, tmp_path))]) == 0
    out = Path(cfg["export"]["path"])
    good = out.read_bytes()
    cfg["cuts"][0]["keep_length_mm"] = 600
    assert run(["--config", str(_write(cfg, tmp_path))]) == 5
    assert out.read_bytes() == good
