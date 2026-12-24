"""Keep only the M203 bracket from the imported launcher."""
from __future__ import annotations

import bpy  # must precede bmesh when running from the bpy wheel
import bmesh  # noqa: E402,I001
from mathutils import Vector

from .config import BuildConfig, CutPlane, ExclusionZone, M203ExtractSpec
from .errors import GeometryError, ValidationError
from .geometry import ON_PLANE_MM, WELD_MM, weld_cut_boundary
from .report import BuildReport
from .uv import plane_axes, project_faces

STEP = "m203_extract"
MAX_DRIFT_MM = 0.01


def _kept_objects(spec: M203ExtractSpec, source: list[str]) -> list:
    missing = [n for n in spec.keep if n not in source]
    if missing:
        raise ValidationError(f"m203 extract: {missing} not found; objects in '{spec.source_role}': {sorted(source)}", step=STEP)
    kept = [bpy.data.objects[n] for n in spec.keep]
    wrong = [o.name for o in kept if o.type != "MESH"]
    if wrong:
        raise ValidationError(f"m203 extract: {wrong} are not meshes", step=STEP)
    return kept


def _remove_others(kept: list, source: list[str]) -> list[str]:
    ancestors = {p.name for o in kept for p in _parents(o)}
    keep = {o.name for o in kept} | ancestors
    removed = sorted(n for n in source if n not in keep)
    for name in removed:
        bpy.data.objects.remove(bpy.data.objects[name], do_unlink=True)
    return removed


def _parents(obj):
    while obj.parent is not None:
        obj = obj.parent
        yield obj


def _world(obj) -> list[Vector]:
    return [obj.matrix_world @ v.co for v in obj.data.vertices]


def _cut_plane(cfg: BuildConfig, obj, plane: CutPlane, index: int, cell: tuple[float, float, float, float], report: BuildReport) -> int:
    co_world = Vector([cfg.mm_to_scene(v) for v in plane.point_mm])
    n_world = Vector(plane.normal).normalized()
    co_local = obj.matrix_world.inverted_safe() @ co_world
    n_local = (obj.matrix_world.to_3x3().transposed() @ n_world).normalized()
    bm = bmesh.new()
    try:
        bm.from_mesh(obj.data)
        res = bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=co_local,
                                     plane_no=n_local, dist=1e-6, clear_outer=True)
        if not any(isinstance(e, bmesh.types.BMEdge) for e in res["geom_cut"]):
            return 0
        scale = max(abs(s) for s in obj.matrix_world.to_scale())
        cut_edges = weld_cut_boundary(bm, co_local, n_local, cfg.mm_to_scene(WELD_MM) / scale, cfg.mm_to_scene(ON_PLANE_MM) / scale)
        faces = bmesh.ops.holes_fill(bm, edges=cut_edges, sides=0)["faces"]
        still_open = sum(1 for e in cut_edges if e.is_valid and e.is_boundary)
        stats = report.measurements.setdefault("m203_cap_edges", {}).setdefault(obj.name, [])
        stats.append({"cut_edges": len(cut_edges), "open_edges": still_open, "faces": len(faces)})
        if still_open:
            report.warn(f"m203 extract: {obj.name}: {still_open} of {len(cut_edges)} cut edges are still open")
        bm.normal_update()
        bm.faces.index_update()
        indices = [f.index for f in faces]
        bm.to_mesh(obj.data)
    finally:
        bm.free()
    obj.data.update()
    if indices:
        project_faces(cfg, f"{STEP} {obj.name} plane {index}", obj, obj.name, indices, cell, plane_axes(n_world), report)
    return len(indices)


def _cut_planes(cfg: BuildConfig, spec: M203ExtractSpec, kept: list, report: BuildReport) -> int:
    total = 0
    for obj in kept:
        if obj.data.users > 1:
            obj.data = obj.data.copy()
        for i, plane in enumerate(spec.planes):
            total += _cut_plane(cfg, obj, plane, i, spec.cap_islands[obj.name][i], report)
    if not total:
        raise GeometryError("m203 extract: planes made no cut faces", step=STEP)
    return total


def _inside(zone: ExclusionZone, p: Vector) -> bool:
    d = [p[i] - zone.center_mm[i] for i in range(3)]
    if zone.kind == "box":
        return all(abs(d[i]) <= zone.size_mm[i] / 2 for i in range(3))
    axis = "XYZ".index(zone.axis)
    radial = sum(d[i] ** 2 for i in range(3) if i != axis)
    return abs(d[axis]) <= zone.length_mm / 2 and radial <= zone.radius_mm ** 2


def _check_exclusions(cfg: BuildConfig, spec: M203ExtractSpec, kept: list) -> dict[str, int]:
    points = [Vector([cfg.scene_to_mm(c) for c in p]) for o in kept for p in _world(o)]
    result = {}
    for zone in spec.exclusion_zones:
        count = sum(1 for p in points if _inside(zone, p))
        if count:
            raise GeometryError(f"m203 extract: {count} vertices remain inside exclusion '{zone.name}'", step=STEP)
        result[zone.name] = 0
    return result


def _check_bbox(cfg: BuildConfig, spec: M203ExtractSpec, kept: list) -> list[float]:
    """Measure the first kept object: lower LODs are simplified and may stick out a little."""
    points = _world(kept[0])
    size = [cfg.scene_to_mm(max(p[i] for p in points) - min(p[i] for p in points)) for i in range(3)]
    for i, axis in enumerate("XYZ"):
        if abs(size[i] - spec.expected_bbox_mm[i]) > spec.bbox_tolerance_mm:
            raise GeometryError(f"m203 extract: bbox {axis} is {size[i]:.2f} mm, expected {spec.expected_bbox_mm[i]} "
                                f"(±{spec.bbox_tolerance_mm})", step=STEP)
    return [round(s, 3) for s in size]


def _signature(obj) -> tuple[int, tuple[str, ...]]:
    return len(obj.data.uv_layers), tuple(s.material.name if s.material else "" for s in obj.material_slots)


def _make_interface(cfg: BuildConfig, spec: M203ExtractSpec) -> list[float]:
    node = bpy.data.objects.new(spec.interface.node, None)
    bpy.context.scene.collection.objects.link(node)
    node.location = [cfg.mm_to_scene(v) for v in spec.interface.point_mm]
    node.rotation_mode = "QUATERNION"
    node.rotation_quaternion = Vector(spec.interface.normal).normalized().to_track_quat("Z", "Y")
    bpy.context.view_layer.update()
    return [round(cfg.scene_to_mm(c), 3) for c in node.matrix_world.translation]


def extract_bracket(cfg: BuildConfig, source: list[str], report: BuildReport) -> None:
    spec = cfg.m203_extract
    if spec.method not in ("objects", "planes"):
        raise ValidationError(f"m203 extract: method '{spec.method}' is not implemented; only 'planes' is supported", step=STEP)
    kept = _kept_objects(spec, source)
    signatures = {o.name: _signature(o) for o in kept}
    before = {o.name: _world(o) for o in kept}
    removed = _remove_others(kept, source)
    bpy.context.view_layer.update()

    cut_faces = 0
    drift = 0.0
    if spec.method == "planes":
        cut_faces = _cut_planes(cfg, spec, kept, report)
    else:
        for obj in kept:
            drift = max([drift, *(cfg.scene_to_mm((a - b).length) for a, b in zip(before[obj.name], _world(obj)))])
        if drift > MAX_DRIFT_MM:
            raise GeometryError(f"m203 extract: bracket moved {drift:.4f} mm", step=STEP)

    exclusions = _check_exclusions(cfg, spec, kept)
    bbox = _check_bbox(cfg, spec, kept)
    changed = [o.name for o in kept if _signature(o) != signatures[o.name]]
    if changed:
        raise GeometryError(f"m203 extract: UV maps or material slots changed on {changed}", step=STEP)
    interface = _make_interface(cfg, spec)
    report.measurements["m203_extract"] = {
        "removed": removed,
        "kept": [o.name for o in kept],
        "cut_faces": cut_faces,
        "max_vertex_drift_mm": round(drift, 5),
        "exclusion_vertices": exclusions,
        "bbox_mm": bbox,
        "interface_mm": interface,
    }
    report.step(STEP, method=spec.method, removed=len(removed), cut_faces=cut_faces)
