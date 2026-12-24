"""Synthetic stand-in for the extracted 870 parts.

Real EFT assets are never committed or used in CI. These fixtures reproduce the
*structure* that matters to the pipeline (named nodes, hollow barrel, offsets).
"""
from __future__ import annotations

import math
from pathlib import Path

import bpy  # must precede bmesh when running from the bpy wheel
import bmesh  # noqa: E402,I001


def _tube_mesh(name: str, length: float, r_out: float, r_in: float, segments: int = 24, rings: int = 6):
    """Hollow cylinder along +Y from y=0 to y=length, with UVs."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    def ring(radius: float, y: float):
        return [bm.verts.new((radius * math.cos(2 * math.pi * i / segments), y,
                              radius * math.sin(2 * math.pi * i / segments))) for i in range(segments)]
    ys = [length * k / rings for k in range(rings + 1)]
    outer = [ring(r_out, y) for y in ys]
    inner = [ring(r_in, y) for y in ys]
    for k in range(rings):
        for i in range(segments):
            j = (i + 1) % segments
            bm.faces.new((outer[k][i], outer[k][j], outer[k + 1][j], outer[k + 1][i]))
            bm.faces.new((inner[k][i], inner[k + 1][i], inner[k + 1][j], inner[k][j]))
    for end, flip in ((0, True), (rings, False)):
        for i in range(segments):
            j = (i + 1) % segments
            quad = (outer[end][i], inner[end][i], inner[end][j], outer[end][j])
            bm.faces.new(quad if flip else tuple(reversed(quad)))
    for f in bm.faces:
        for loop in f.loops:
            loop[uv].uv = (loop.vert.co.x, loop.vert.co.y)
    bm.normal_update()
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    return me


def _box_mesh(name: str, size: tuple[float, float, float]):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0, calc_uvs=True)
    bmesh.ops.scale(bm, vec=size, verts=bm.verts)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    if not me.uv_layers:
        me.uv_layers.new(name="UVMap")
    return me


def _obj(name, data=None, parent=None, loc=(0, 0, 0)):
    o = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(o)
    o.parent = parent
    o.location = loc
    return o


def _export(path: Path, root) -> None:
    for o in bpy.data.objects:
        o.select_set(False)
    for o in [root, *root.children_recursive]:
        o.select_set(True)
    bpy.context.view_layer.update()
    if path.suffix == ".glb":
        bpy.ops.export_scene.gltf(filepath=str(path), use_selection=True, export_format="GLB")
    else:
        bpy.ops.export_scene.fbx(filepath=str(path), use_selection=True, object_types={"MESH", "EMPTY"},
                                 add_leaf_bones=False, bake_anim=False)


def build_fixture_fbx(out_dir: Path, suffix: str = ".fbx", rig: bool = False) -> dict[str, Path]:
    out_dir.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)

    rec = _obj("receiver_root")
    _obj("receiver_mesh", _box_mesh("receiver_mesh", (0.06, 0.20, 0.07)), rec, (0, -0.10, 0))
    if rig:
        # A donor weapon's rig like the 870's: names the game looks up in the whole weapon.
        _obj("aim_camera", None, rec, (0, -0.04, 0.05))
        _obj("Camera_animated", None, rec, (0.01, 0.02, 0.03))
        root = _obj("Weapon_root", None, rec, (0, 0.01, 0))
        anim = _obj("Weapon_root_anim", None, root, (0, 0, 0))
        _obj("weapon_L_IK_marker", None, anim, (0.02, -0.05, -0.01))
        _obj("Bend_Goal_Left", None, anim, (0.06, -0.46, -0.38))
        prop = _obj("prop", None, anim)
        _obj("prop_bone_001", None, prop)
        collar = _obj("Base HumanLCollarbone", None, rec, (0.0, -0.07, -0.04))
        forearm = _obj("Base HumanLForearm1", None, collar, (0.04, -0.39, -0.25))
        palm = _obj("Base HumanLPalm", None, forearm, (-0.08, -0.55, -0.10))
        _obj("Base HumanLDigit11", None, palm, (-0.09, -0.57, -0.10))
    _obj("mod_barrel", None, rec, (0, 0.0, 0.02))
    _obj("mod_magazine", None, rec, (0, 0.0, -0.012))
    _obj("shellport", None, rec, (0.03, -0.06, 0.02))
    _obj("patron_in_weapon", None, rec, (0, -0.03, 0.02))
    stock = _obj("stock_mesh", _box_mesh("stock_mesh", (0.04, 0.30, 0.12)), rec, (0, -0.35, -0.02))
    _obj("stock_pad", _box_mesh("stock_pad", (0.045, 0.02, 0.13)), stock, (0, -0.16, 0))

    bar = _obj("barrel_root")
    _obj("barrel_mesh", _tube_mesh("barrel_mesh", 0.508, 0.0125, 0.0092), bar)  # 20" barrel
    _obj("fireport", None, bar, (0, 0.508, 0))

    tube = _obj("mag_tube_root")
    _obj("mag_tube_mesh", _tube_mesh("mag_tube_mesh", 0.40, 0.0135, 0.0120), tube)

    paths = {}
    for role, root in (("receiver", rec), ("barrel", bar), ("mag_tube", tube)):
        p = out_dir / f"{role}{suffix}"
        _export(p, root)
        paths[role] = p
    return paths


def build_m203_fbx(out_dir: Path) -> tuple[Path, Path, Path]:
    """A bracket and tube as separate objects, the same shapes in one mesh, and one split at seams."""
    def tube_at_z(me):
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.translate(bm, vec=(0, 0, -0.03), verts=bm.verts)
        bm.to_mesh(me)
        bm.free()
        return me

    root = _obj("m203_root")
    _obj("m203_bracket", _box_mesh("m203_bracket", (0.03, 0.12, 0.03)), root, (0, 0.06, 0.01))
    _obj("m203_tube", tube_at_z(_tube_mesh("m203_tube", 0.15, 0.02, 0.018)), root)
    separate = out_dir / "m203.fbx"
    _export(separate, root)

    merged = _box_mesh("m203_merged", (0.03, 0.12, 0.04))
    bm = bmesh.new()
    bm.from_mesh(merged)
    bmesh.ops.translate(bm, vec=(0, 0.06, 0.01), verts=bm.verts)
    layer = bm.loops.layers.uv.active
    for face in bm.faces:  # the cube UVs fill 0-1; shrink them so the cap fits a realistic island
        for loop in face.loops:
            loop[layer].uv *= 0.1
    bm.from_mesh(tube_at_z(_tube_mesh("tube_part", 0.15, 0.02, 0.018)))
    bm.to_mesh(merged)
    bm.free()
    merged_root = _obj("m203_merged_root")
    _obj("m203_merged", merged, merged_root)
    both = out_dir / "m203_merged.fbx"
    _export(both, merged_root)

    bm = bmesh.new()
    bm.from_mesh(merged)
    vertical = [e for e in bm.edges if abs(e.verts[0].co.z - e.verts[1].co.z) > 0.01 and e.verts[0].co.y > 0]
    bmesh.ops.split_edges(bm, edges=vertical)  # what a GLB does along UV seams
    bm.to_mesh(merged)
    bm.free()
    seams = out_dir / "m203_seams.glb"
    _export(seams, merged_root)
    return separate, both, seams


def build_authored_fbx(out_dir: Path) -> tuple[Path, Path]:
    """A small authored part with its mk_ node, with and without a UV map."""
    def part(uv: bool, path: Path) -> Path:
        mesh = _box_mesh("mk_bracket", (0.02, 0.05, 0.02))
        if not uv:
            mesh.uv_layers.remove(mesh.uv_layers[0])
        obj = _obj("mk_bracket", mesh)
        _obj("mk_bracket_attach", None, obj, (0, 0, 0.01))
        _export(path, obj)
        for o in (*obj.children, obj):
            bpy.data.objects.remove(o, do_unlink=True)
        return path

    return part(True, out_dir / "authored.fbx"), part(False, out_dir / "authored_no_uv.fbx")


def fixture_config(fbx: dict[str, Path], out_dir: Path) -> dict:
    return {
        "schema_version": 2,
        "alignment": {"node": "mod_barrel", "target_mm": [0, 0, 20], "target_euler_deg": [0, 0, 0],
                      "tolerance_mm": 0.5, "tolerance_deg": 0.1},
        "units": {"scene_unit_to_mm": 1000},
        "inputs": [{"role": r, "path": str(p)} for r, p in fbx.items()],
        "remove_objects": ["stock_*"],
        "attach": [
            {"child": "barrel_root", "parent": "receiver_root", "snap_to": "mod_barrel"},
            {"child": "mag_tube_root", "parent": "receiver_root", "snap_to": "mod_magazine"},
        ],
        "cuts": [
            {"name": "barrel", "object": "barrel_mesh", "axis": "Y", "direction": 1,
             "origin": {"node": "mod_barrel"}, "keep_length_mm": 240, "cap": "bridge",
             "move_nodes_to_end": ["fireport"]},
            {"name": "mag_tube", "object": "mag_tube_mesh", "axis": "Y", "direction": 1,
             "origin": {"node": "mod_magazine"}, "keep_length_mm": 245, "cap": "fill"},
        ],
        "required_nodes": ["receiver_root", "fireport", "shellport", "patron_in_weapon",
                           "mod_barrel", "mod_magazine"],
        "lod_objects": ["receiver_mesh", "barrel_mesh", "mag_tube_mesh"],
        "lods": [{"suffix": "_LOD1", "ratio": 0.5}, {"suffix": "_LOD2", "ratio": 0.2}],
        "export": {"path": str(out_dir / "masterkey.fbx")},
        "report_path": str(out_dir / "build_report.json"),
    }
