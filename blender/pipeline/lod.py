"""LOD generation via Decimate, evaluated without touching the source mesh."""
from __future__ import annotations

import bpy

from .config import LOD_GROUP_PREFIX, BuildConfig, LodNaming
from .errors import GeometryError
from .report import BuildReport


def tris(mesh) -> int:
    return sum(len(p.vertices) - 2 for p in mesh.polygons)


def target_ratio(base_tris: int, ratio: float, min_tris: int) -> tuple[float, bool]:
    """Return the ratio to use and whether min_tris raised it."""
    if base_tris * ratio >= min_tris:
        return ratio, False
    return min(1.0, min_tris / base_tris), True


def decimated_copy(src, ratio: float, name: str):
    """A new object beside src with a decimated copy of its mesh."""
    if bpy.data.objects.get(name) is not None:
        raise GeometryError(f"target name '{name}' already exists")
    depsgraph = bpy.context.evaluated_depsgraph_get()
    mod = src.modifiers.new(name="_decimate_tmp", type="DECIMATE")
    mod.ratio = ratio
    try:
        depsgraph.update()
        mesh = bpy.data.meshes.new_from_object(src.evaluated_get(depsgraph))
    finally:
        src.modifiers.remove(mod)
    mesh.name = name
    obj = bpy.data.objects.new(name, mesh)
    for coll in src.users_collection:
        coll.objects.link(obj)
    obj.parent = src.parent
    obj.matrix_world = src.matrix_world.copy()
    for mat in src.data.materials:
        if mat is not None and mat.name not in mesh.materials:
            mesh.materials.append(mat)
    depsgraph.update()
    return obj


def _lod_group(naming: LodNaming, src):
    if naming.parent == "same":
        return None
    name = naming.parent[len(LOD_GROUP_PREFIX):]
    group = bpy.data.objects.get(name)
    if group is None:
        group = bpy.data.objects.new(name, None)
        for coll in src.users_collection:
            coll.objects.link(group)
    return group


def build_lods(cfg: BuildConfig, report: BuildReport) -> None:
    if not cfg.lods:
        return
    for name in cfg.lod_objects:
        src = bpy.data.objects.get(name)
        if src is None or src.type != "MESH":
            raise GeometryError(f"LOD source '{name}' missing or not a mesh")
        base_tris = tris(src.data)
        counts = {"LOD0": base_tris}
        previous = base_tris
        group = _lod_group(cfg.lod_naming, src)
        for lod in cfg.lods:
            # The game names levels <part>_LOD0/_LOD1, so a _LOD0 source yields <part>_LOD1.
            target = cfg.lod_naming.pattern.format(name=name.removesuffix("_LOD0"), suffix=lod.suffix)
            ratio, raised = target_ratio(base_tris, lod.ratio, lod.min_tris)
            if raised:
                report.warn(f"LOD '{target}': ratio {lod.ratio} is below min_tris {lod.min_tris}; using {ratio:.3f}")
            obj = decimated_copy(src, ratio, target)
            if group is not None:
                world = obj.matrix_world.copy()
                obj.parent = group
                obj.matrix_world = world
            counts[lod.suffix] = tris(obj.data)
            if counts[lod.suffix] >= base_tris:
                report.warn(f"LOD '{target}' did not reduce triangles ({counts[lod.suffix]} >= {base_tris})")
            if counts[lod.suffix] > previous:
                raise GeometryError(f"LOD '{target}' has more triangles than the previous level")
            previous = counts[lod.suffix]
        report.measurements.setdefault("lods", {})[name] = counts
        report.step("lod", source=name, tris=counts)
