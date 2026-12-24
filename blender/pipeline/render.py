"""Orthographic reference renders at a fixed scale.

Width runs along Y in both views. Workbench needs no lights or materials, so the image
only depends on the geometry.
"""
from __future__ import annotations

import math
import os
from pathlib import Path

import bpy
from mathutils import Euler, Vector

from .config import BuildConfig
from .errors import ExportError
from .report import BuildReport

MARGIN_PX = 20
Y, Z, X = 1, 2, 0
VIEWS = {
    # view: (height axis, camera direction from the model, camera rotation in degrees)
    "side": (Z, Vector((1, 0, 0)), (90, 0, 90)),
    "top": (X, Vector((0, 0, 1)), (0, 0, 90)),
}


def image_size(length_mm: float, height_mm: float, px_per_mm: float) -> tuple[int, int]:
    return round(length_mm * px_per_mm) + 2 * MARGIN_PX, round(height_mm * px_per_mm) + 2 * MARGIN_PX


def _lod_objects(cfg: BuildConfig) -> list:
    """LOD1 and below sit on top of LOD0 in the scene; the game only ever shows one level."""
    suffixes = tuple(lod.suffix for lod in cfg.lods)
    return [o for o in bpy.data.objects if suffixes and o.name.endswith(suffixes)]


def _world_bounds(cfg: BuildConfig) -> tuple[Vector, Vector]:
    hidden = set(_lod_objects(cfg))
    points = [o.matrix_world @ v.co for o in bpy.data.objects if o.type == "MESH" and o not in hidden for v in o.data.vertices]
    if not points:
        raise ExportError("nothing to render", step="render")
    return (Vector([min(p[i] for p in points) for i in range(3)]),
            Vector([max(p[i] for p in points) for i in range(3)]))


def _setup_scene(scene) -> None:
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.render.image_settings.file_format = "PNG"
    scene.render.resolution_percentage = 100
    scene.display.shading.light = "STUDIO"
    scene.display.shading.show_shadows = False


def _render_view(cfg: BuildConfig, scene, camera, view: str, low: Vector, high: Vector, out: Path) -> tuple[int, int]:
    height_axis, direction, rotation = VIEWS[view]
    size = high - low
    width_px, height_px = image_size(cfg.scene_to_mm(size[Y]), cfg.scene_to_mm(size[height_axis]), cfg.renders.px_per_mm)
    scene.render.resolution_x, scene.render.resolution_y = width_px, height_px
    # With automatic sensor fit, ortho_scale spans the longer image side.
    camera.data.ortho_scale = cfg.mm_to_scene(max(width_px, height_px) / cfg.renders.px_per_mm)
    camera.rotation_euler = Euler([math.radians(v) for v in rotation], "XYZ")
    camera.location = (low + high) / 2 + direction * (size.length + 1.0)
    camera.data.clip_end = (size.length + 1.0) * 3
    bpy.context.view_layer.update()

    scene.render.filepath = str(out.with_name(f".{out.stem}.partial.png"))
    bpy.ops.render.render(write_still=True)
    partial = Path(scene.render.filepath)
    if not partial.is_file():
        raise ExportError(f"render did not write {partial}", step="render")
    os.replace(partial, out)
    return width_px, height_px


def render_views(cfg: BuildConfig, report: BuildReport) -> None:
    spec = cfg.renders
    if spec is None:
        return
    spec.out_dir.mkdir(parents=True, exist_ok=True)
    scene = bpy.context.scene
    _setup_scene(scene)
    low, high = _world_bounds(cfg)
    hidden = _lod_objects(cfg)
    for obj in hidden:
        obj.hide_render = True
    data = bpy.data.cameras.new("_render_camera")
    data.type = "ORTHO"
    camera = bpy.data.objects.new("_render_camera", data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    results = {}
    try:
        for view in spec.views:
            out = spec.out_dir / f"{view}.png"
            width, height = _render_view(cfg, scene, camera, view, low, high, out)
            results[view] = {"path": str(out), "width_px": width, "height_px": height}
    except RuntimeError as exc:
        raise ExportError(f"render failed: {exc}", step="render") from exc
    finally:
        for obj in hidden:
            obj.hide_render = False
        bpy.data.objects.remove(camera, do_unlink=True)
        bpy.data.cameras.remove(data)
    report.measurements["renders"] = results
    report.step("render", views=list(results))
