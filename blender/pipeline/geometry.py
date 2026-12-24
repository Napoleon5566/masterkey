"""Precise, measurable mesh edits (barrel / magazine tube shortening)."""
from __future__ import annotations

import bpy  # must precede bmesh when running from the bpy wheel
import bmesh  # noqa: E402,I001
from mathutils import Vector

from .config import BuildConfig, CutSpec
from .errors import GeometryError, ValidationError
from .report import BuildReport
from .uv import project_cap

WELD_MM = 0.05  # the seam duplicates in the game assets coincide within this
ON_PLANE_MM = 0.01


def _world_extent(obj, axis: int) -> tuple[float, float]:
    mw = obj.matrix_world
    coords = [(mw @ v.co)[axis] for v in obj.data.vertices]
    if not coords:
        raise GeometryError(f"'{obj.name}' has no vertices")
    return min(coords), max(coords)


def _origin_value(cfg: BuildConfig, spec: CutSpec) -> float:
    if spec.origin.node is not None:
        node = bpy.data.objects.get(spec.origin.node)
        if node is None:
            raise ValidationError(f"cut '{spec.name}': origin node '{spec.origin.node}' not found", step="geometry")
        return node.matrix_world.translation[spec.axis_index]
    return cfg.mm_to_scene(spec.origin.value_mm)


def weld_cut_boundary(bm, plane_co, plane_no, weld_dist: float, on_plane: float) -> list:
    """Join the open chains a cut leaves on meshes split at UV seams, and return the boundary edges.

    GLB exports duplicate vertices along UV seams, so the cut edges form open chains that
    no hole fill can close. Only vertices on the cut are merged. Loop UVs live on the
    faces, so the existing UVs do not change.
    """
    near = [v for v in bm.verts if abs((v.co - plane_co).dot(plane_no)) <= on_plane]
    bmesh.ops.remove_doubles(bm, verts=near, dist=weld_dist)
    return [e for e in bm.edges if e.is_boundary and all(abs((v.co - plane_co).dot(plane_no)) <= on_plane for v in e.verts)]


def apply_cut(cfg: BuildConfig, spec: CutSpec, report: BuildReport) -> list[int]:
    """Cut one mesh and return the indices of the new cap faces."""
    obj = bpy.data.objects.get(spec.object)
    if obj is None:
        raise ValidationError(f"cut '{spec.name}': object '{spec.object}' not found", step="geometry")
    if obj.type != "MESH":
        raise GeometryError(f"cut '{spec.name}': '{obj.name}' is {obj.type}, expected MESH")
    if obj.modifiers:
        report.warn(f"cut '{spec.name}': '{obj.name}' has modifiers; cut is applied to base mesh only")

    ax, d = spec.axis_index, spec.direction
    tol = cfg.mm_to_scene(spec.tolerance_mm)
    origin = _origin_value(cfg, spec)
    plane = origin + d * cfg.mm_to_scene(spec.keep_length_mm)
    lo, hi = _world_extent(obj, ax)
    far_end = hi if d == 1 else lo
    near_end = lo if d == 1 else hi
    before_len_mm = cfg.scene_to_mm(abs(far_end - origin))

    if d * (far_end - plane) <= tol:
        raise GeometryError(
            f"cut '{spec.name}': mesh is only {before_len_mm:.1f} mm from origin, "
            f"cannot shorten to {spec.keep_length_mm} mm"
        )
    if d * (near_end - origin) > tol:
        report.warn(f"cut '{spec.name}': mesh starts {cfg.scene_to_mm(abs(near_end - origin)):.1f} mm past origin")

    if obj.data.users > 1:
        obj.data = obj.data.copy()
        report.warn(f"cut '{spec.name}': mesh data was shared; made single-user before editing")

    # Plane in world space -> object local space. Normal points at the side to delete.
    co_world = obj.matrix_world.translation.copy()
    co_world[ax] = plane
    n_world = Vector((0.0, 0.0, 0.0))
    n_world[ax] = float(d)
    mw_inv = obj.matrix_world.inverted_safe()
    co_local = mw_inv @ co_world
    n_local = (obj.matrix_world.to_3x3().transposed() @ n_world).normalized()

    bm = bmesh.new()
    try:
        bm.from_mesh(obj.data)
        res = bmesh.ops.bisect_plane(
            bm,
            geom=bm.verts[:] + bm.edges[:] + bm.faces[:],
            plane_co=co_local,
            plane_no=n_local,
            dist=1e-6,
            clear_outer=True,
        )
        if not any(isinstance(e, bmesh.types.BMEdge) for e in res["geom_cut"]):
            raise GeometryError(f"cut '{spec.name}': plane did not intersect '{obj.name}'")
        scale = max(abs(s) for s in obj.matrix_world.to_scale())
        cut_edges = weld_cut_boundary(bm, co_local, n_local, cfg.mm_to_scene(WELD_MM) / scale, cfg.mm_to_scene(ON_PLANE_MM) / scale)
        cap_faces = []
        if spec.cap == "fill":
            cap_faces = bmesh.ops.holes_fill(bm, edges=cut_edges, sides=0)["faces"]
        elif spec.cap == "bridge":
            try:
                cap_faces = bmesh.ops.bridge_loops(bm, edges=cut_edges)["faces"]
            except RuntimeError as exc:
                raise GeometryError(
                    f"cut '{spec.name}': bridge cap needs exactly two loops (outer + bore): {exc}"
                ) from exc
        bm.normal_update()
        bm.faces.index_update()  # to_mesh keeps this order, so the indices stay valid on the mesh
        cap_indices = [f.index for f in cap_faces]
        bm.to_mesh(obj.data)
    finally:
        bm.free()
    obj.data.update()

    lo, hi = _world_extent(obj, ax)
    after_len_mm = cfg.scene_to_mm(abs((hi if d == 1 else lo) - origin))
    if abs(after_len_mm - spec.keep_length_mm) > spec.tolerance_mm:
        raise GeometryError(
            f"cut '{spec.name}': measured {after_len_mm:.2f} mm after cut, expected {spec.keep_length_mm} mm "
            f"(±{spec.tolerance_mm})"
        )

    moved = []
    for name in spec.move_nodes_to_end:
        node = bpy.data.objects.get(name)
        if node is None:
            raise ValidationError(f"cut '{spec.name}': node '{name}' to move not found", step="geometry")
        mw = node.matrix_world.copy()
        mw.translation[ax] = plane
        node.matrix_world = mw
        moved.append(name)
    bpy.context.view_layer.update()

    if spec.cap != "none" and not any(c.cut == spec.name for c in cfg.uv_caps):
        report.warn(f"cut '{spec.name}': cap faces have interpolated UVs — review texturing")
    report.measurements[spec.name] = {
        "object": obj.name,
        "before_mm": round(before_len_mm, 3),
        "after_mm": round(after_len_mm, 3),
        "target_mm": spec.keep_length_mm,
        "moved_nodes": moved,
    }
    report.step("cut", name=spec.name, after_mm=round(after_len_mm, 3))
    return cap_indices


def apply_cuts(cfg: BuildConfig, report: BuildReport) -> None:
    for spec in cfg.cuts:
        cap_faces = apply_cut(cfg, spec, report)
        # Project now: a later cut on the same mesh would renumber these faces.
        for cap in cfg.uv_caps:
            if cap.cut == spec.name:
                project_cap(cfg, cap, spec, bpy.data.objects[spec.object], cap_faces, report)
