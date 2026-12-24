"""Authored part scripts produce valid, exportable parts."""
import pytest

bpy = pytest.importorskip("bpy")

from authored.common import save  # noqa: E402
from authored.parts import FOREND_LENGTH, PARTS, RING_BARREL_Z  # noqa: E402
from pipeline.authored import check_part, export_part  # noqa: E402


@pytest.mark.parametrize("name", list(PARTS))
def test_part_passes_the_export_checks(name, tmp_path):
    PARTS[name]()
    objects = check_part()
    assert any(o.name.startswith("mk_") for o in objects)
    meshes = [o for o in objects if o.type == "MESH"]
    assert meshes and all(m.data.materials[0].name.startswith("mk_") for m in meshes)
    save(name, tmp_path)
    export_part(tmp_path / f"{name}.fbx")
    assert (tmp_path / f"{name}.fbx").is_file()


@pytest.mark.parametrize("name", list(PARTS))
def test_uvs_stay_inside_the_texture(name):
    PARTS[name]()
    for obj in check_part():
        if obj.type == "MESH":
            uvs = [d.vector for d in obj.data.uv_layers[0].uv]
            assert all(0 <= v.x <= 1 and 0 <= v.y <= 1 for v in uvs)


def test_adapter_top_is_the_mount_point():
    PARTS["bracket_adapter"]()
    top = max((bpy.data.objects["mk_bracket_adapter"].matrix_world @ v.co).z for v in bpy.data.objects["mk_bracket_adapter"].data.vertices)
    assert bpy.data.objects["mk_mount_point"].location.z == pytest.approx(top)


def test_ring_encloses_barrel_and_tube_and_has_the_hook():
    PARTS["muzzle_ring"]()
    points = [v.co * 1000 for v in bpy.data.objects["mk_muzzle_ring"].data.vertices]
    z = [p.z for p in points]
    assert max(z) >= RING_BARREL_Z + 11.8 and min(z) == pytest.approx(-41, abs=0.01)
    assert max(abs(p.x) for p in points) >= 13.2
    ring = [p.y for p in points if p.z > -14]
    assert max(ring) - min(ring) == pytest.approx(20, abs=0.01)


def test_forend_length_matches_the_photo():
    PARTS["forend"]()
    ys = [v.co.y for v in bpy.data.objects["mk_forend"].data.vertices]
    assert (max(ys) - min(ys)) * 1000 == pytest.approx(FOREND_LENGTH, abs=0.01)
