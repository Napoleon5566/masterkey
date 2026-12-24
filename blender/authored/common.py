"""Shared helpers for the authored part scripts.

Units are metres in Blender and millimetres in the part scripts. -Y is the muzzle
direction, Z is up, matching the imported 870.
"""
from __future__ import annotations

import math
from pathlib import Path

import bpy  # must precede bmesh when running from the bpy wheel
import bmesh  # noqa: E402,I001

MM = 0.001
UV_SCALE = 1 / 400  # UV units per millimetre; parts stay inside 0-1 at this density
EXPORT = "EXPORT"
METAL = "mk_metal"  # 磷化鋼：後蓋、槍口環
ANODIZED = "mk_anodized"  # 黑色陽極鋁：轉接座屬於 KAC 固定架
POLYMER = "mk_polymer"  # 護木


def new_scene() -> bpy.types.Collection:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    collection = bpy.data.collections.new(EXPORT)
    bpy.context.scene.collection.children.link(collection)
    return collection


def _box_uv(bm) -> None:
    """Project each face along its dominant axis. Enough for a flat metal texture."""
    layer = bm.loops.layers.uv.new("UVMap")
    for face in bm.faces:
        n = face.normal
        drop = max(range(3), key=lambda i: abs(n[i]))
        keep = [i for i in range(3) if i != drop]
        for loop in face.loops:
            loop[layer].uv = (0.5 + loop.vert.co[keep[0]] / MM * UV_SCALE, 0.5 + loop.vert.co[keep[1]] / MM * UV_SCALE)


def finish_mesh(bm, name: str, collection, material: str, parent=None, location=(0, 0, 0)):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.normal_update()
    _box_uv(bm)
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    mesh.materials.append(bpy.data.materials.get(material) or bpy.data.materials.new(material))
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.parent = parent
    obj.location = location
    return obj


def add_node(name: str, collection, parent, location_mm) -> bpy.types.Object:
    node = bpy.data.objects.new(name, None)
    collection.objects.link(node)
    node.parent = parent
    node.location = [v * MM for v in location_mm]
    return node


def lathe(profile_mm: list[tuple[float, float]], segments: int = 32):
    """Revolve closed (radius, y) points around the Y axis."""
    bm = bmesh.new()
    rings = []
    for radius, y in profile_mm:
        rings.append([bm.verts.new((radius * MM * math.cos(2 * math.pi * s / segments), y * MM,
                                    radius * MM * math.sin(2 * math.pi * s / segments))) for s in range(segments)])
    for i, ring in enumerate(rings):
        other = rings[(i + 1) % len(rings)]
        for s in range(segments):
            t = (s + 1) % segments
            bm.faces.new((ring[s], ring[t], other[t], other[s]))
    return bm


def loft(sections, segments: int = 32):
    """Skin (y, half_width, z_top, z_bottom, squareness) sections, capped at both ends.

    squareness 2 is an ellipse; larger values approach a rectangle.
    """
    bm = bmesh.new()
    rings = []
    for y, half_width, z_top, z_bottom, power in sections:
        centre, half_height = (z_top + z_bottom) / 2, (z_top - z_bottom) / 2
        ring = []
        for s in range(segments):
            angle = 2 * math.pi * s / segments
            c, n = math.cos(angle), math.sin(angle)
            x = math.copysign(abs(c) ** (2 / power), c) * half_width
            z = math.copysign(abs(n) ** (2 / power), n) * half_height + centre
            ring.append(bm.verts.new((x * MM, y * MM, z * MM)))
        rings.append(ring)
    for ring, other in zip(rings, rings[1:]):
        for s in range(segments):
            t = (s + 1) % segments
            bm.faces.new((ring[s], ring[t], other[t], other[s]))
    bm.faces.new(rings[0])
    bm.faces.new(rings[-1])
    return bm


def merge(*parts):
    """Join separate bmeshes into one. The pieces may overlap: they are one solid-looking part."""
    joined = bmesh.new()
    for bm in parts:
        mesh = bpy.data.meshes.new("_merge")
        bm.to_mesh(mesh)
        bm.free()
        joined.from_mesh(mesh)
        bpy.data.meshes.remove(mesh)
    return joined


def extrude_y(outline_mm: list[tuple[float, float]], y0: float, y1: float):
    """Extrude a closed (x, z) outline along Y, in millimetres."""
    bm = bmesh.new()
    front = [bm.verts.new((x * MM, y0 * MM, z * MM)) for x, z in outline_mm]
    back = [bm.verts.new((x * MM, y1 * MM, z * MM)) for x, z in outline_mm]
    bm.faces.new(front)
    bm.faces.new(back)
    for i in range(len(outline_mm)):
        j = (i + 1) % len(outline_mm)
        bm.faces.new((front[i], front[j], back[j], back[i]))
    return bm


def extrude_x(profile_mm: list[tuple[float, float]], half_width: float):
    """Extrude a closed (y, z) side profile along X, in millimetres."""
    bm = bmesh.new()
    left = [bm.verts.new((-half_width * MM, y * MM, z * MM)) for y, z in profile_mm]
    right = [bm.verts.new((half_width * MM, y * MM, z * MM)) for y, z in profile_mm]
    bm.faces.new(left)
    bm.faces.new(right)
    for i in range(len(profile_mm)):
        j = (i + 1) % len(profile_mm)
        bm.faces.new((left[i], left[j], right[j], right[i]))
    return bm


def save(name: str, out_dir: Path) -> Path:
    out_dir.mkdir(parents=True, exist_ok=True)
    path = out_dir / f"{name}.blend"
    bpy.context.preferences.filepaths.save_version = 0  # no .blend1 backups
    bpy.ops.wm.save_as_mainfile(filepath=str(path), compress=False)
    return path
