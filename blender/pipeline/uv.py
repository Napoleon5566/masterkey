"""Planar UVs for the faces created when a cut is capped."""
from __future__ import annotations

import math

import bpy  # must precede bmesh when running from the bpy wheel
import bmesh  # noqa: E402,I001
from mathutils import Vector

from .config import BuildConfig, CutSpec, UvCapSpec
from .errors import GeometryError
from .report import BuildReport

TEXEL_TOLERANCE = 0.1


def _uv_layer(bm, name: str):
    layer = bm.loops.layers.uv.active
    if layer is None:
        raise GeometryError(f"'{name}' has no UV map")
    return layer


def _triangle_fan_area(points: list) -> float:
    area = 0.0
    for i in range(1, len(points) - 1):
        area += (points[i] - points[0]).cross(points[i + 1] - points[0]).length / 2
    return area


def _uv_area(face, layer) -> float:
    uvs = [loop[layer].uv for loop in face.loops]
    twice = 0.0
    for i, a in enumerate(uvs):
        b = uvs[(i + 1) % len(uvs)]
        twice += a.x * b.y - b.x * a.y
    return abs(twice) / 2


def _density(faces, layer, matrix, to_mm) -> float:
    """UV area per square millimetre of surface."""
    uv_area = sum(_uv_area(f, layer) for f in faces)
    world_area = sum(_triangle_fan_area([matrix @ v.co for v in f.verts]) for f in faces) * to_mm ** 2
    return uv_area / world_area if world_area > 0 else 0.0


def _reference_density(cfg: BuildConfig, label: str, ref_name: str, skip: set[int], owner) -> float:
    ref = bpy.data.objects.get(ref_name)
    if ref is None or ref.type != "MESH":
        raise GeometryError(f"uv_caps '{label}': reference object '{ref_name}' not found")
    bm = bmesh.new()
    try:
        bm.from_mesh(ref.data)
        layer = _uv_layer(bm, ref.name)
        bm.faces.ensure_lookup_table()
        faces = [f for f in bm.faces if ref is not owner or f.index not in skip]
        density = _density(faces, layer, ref.matrix_world, cfg.scene_to_mm(1.0))
    finally:
        bm.free()
    if density <= 0:
        raise GeometryError(f"uv_caps '{label}': reference object '{ref.name}' has no UV area")
    return density


def _overlaps(bm, layer, skip: set[int], box: tuple[float, float, float, float]) -> bool:
    u0, v0, u1, v1 = box
    for face in bm.faces:
        if face.index in skip:
            continue
        uvs = [loop[layer].uv for loop in face.loops]
        if min(p.x for p in uvs) < u1 and max(p.x for p in uvs) > u0 and min(p.y for p in uvs) < v1 and max(p.y for p in uvs) > v0:
            return True
    return False


def plane_axes(normal: Vector) -> tuple[Vector, Vector]:
    """Two world directions spanning the plane with this unit normal."""
    helper = Vector((1, 0, 0)) if abs(normal.x) < 0.9 else Vector((0, 1, 0))
    u = normal.cross(helper).normalized()
    return u, normal.cross(u).normalized()


def project_cap(cfg: BuildConfig, cap: UvCapSpec, spec: CutSpec, obj, cap_faces: list[int], report: BuildReport) -> None:
    normal = Vector((0.0, 0.0, 0.0))
    normal[spec.axis_index] = 1.0
    project_faces(cfg, cap.cut, obj, cap.texel_ref_object, cap_faces, cap.island_rect, plane_axes(normal), report)


def project_faces(cfg: BuildConfig, label: str, obj, ref_name: str, cap_faces: list[int],
                  island: tuple[float, float, float, float], axes: tuple[Vector, Vector], report: BuildReport) -> None:
    if not cap_faces:
        raise GeometryError(f"uv_caps '{label}': cut made no cap faces")
    skip = set(cap_faces)
    ref_density = _reference_density(cfg, label, ref_name, skip, obj)
    per_mm = math.sqrt(ref_density)
    to_mm = cfg.scene_to_mm(1.0)

    bm = bmesh.new()
    try:
        bm.from_mesh(obj.data)
        layer = _uv_layer(bm, obj.name)
        bm.faces.ensure_lookup_table()
        faces = [bm.faces[i] for i in cap_faces]
        matrix = obj.matrix_world
        points = {v: matrix @ v.co for f in faces for v in f.verts}
        lows = [min(p.dot(a) for p in points.values()) for a in axes]
        highs = [max(p.dot(a) for p in points.values()) for a in axes]
        size = [(hi - lo) * to_mm * per_mm for lo, hi in zip(lows, highs)]

        u0, v0, u1, v1 = island
        if size[0] > u1 - u0 or size[1] > v1 - v0:
            raise GeometryError(
                f"uv_caps '{label}': cap needs {size[0]:.4f} x {size[1]:.4f} UV, "
                f"island is {u1 - u0:.4f} x {v1 - v0:.4f}"
            )
        start = (u0 + (u1 - u0 - size[0]) / 2, v0 + (v1 - v0 - size[1]) / 2)
        for face in faces:
            for loop in face.loops:
                p = points[loop.vert]
                loop[layer].uv = (start[0] + (p.dot(axes[0]) - lows[0]) * to_mm * per_mm,
                                  start[1] + (p.dot(axes[1]) - lows[1]) * to_mm * per_mm)

        box = (start[0], start[1], start[0] + size[0], start[1] + size[1])
        if _overlaps(bm, layer, skip, box):
            raise GeometryError(f"uv_caps '{label}': cap overlaps an existing UV island in {box}")
        ratio = math.sqrt(_density(faces, layer, matrix, to_mm) / ref_density)
        if abs(ratio - 1) > TEXEL_TOLERANCE:
            raise GeometryError(f"uv_caps '{label}': texel_ratio {ratio:.3f} is outside 0.9-1.1")
        bm.to_mesh(obj.data)
    finally:
        bm.free()
    obj.data.update()

    report.measurements.setdefault("uv_caps", {})[label] = {
        "faces": len(faces),
        "texel_ratio": round(ratio, 4),
        "overlap": False,
    }
    report.step("uv_cap", cut=label, texel_ratio=round(ratio, 4))
