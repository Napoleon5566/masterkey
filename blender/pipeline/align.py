"""Move the assembly so its mount point sits on the M203 bracket."""
from __future__ import annotations

import math

import bpy
from mathutils import Euler, Matrix, Vector

from .config import BuildConfig
from .errors import GeometryError, ValidationError
from .report import BuildReport

STEP = "align"


def _rigid(matrix: Matrix) -> Matrix:
    location, rotation, _ = matrix.decompose()
    return Matrix.LocRotScale(location, rotation, None)


def _roots(fixed: set[str]) -> list:
    return [o for o in bpy.data.objects if o.parent is None and o.name not in fixed]


def align_assembly(cfg: BuildConfig, fixed: set[str], report: BuildReport) -> None:
    """`fixed` names the root objects that must not move: the bracket and its interface node."""
    spec = cfg.alignment
    node = bpy.data.objects.get(spec.node)
    if node is None:
        raise ValidationError(f"alignment node '{spec.node}' not found", step=STEP)
    location = Vector([cfg.mm_to_scene(v) for v in spec.target_mm])
    euler = Euler([math.radians(v) for v in spec.target_euler_deg], "XYZ")
    target = Matrix.LocRotScale(location, euler, None)

    delta = target @ _rigid(node.matrix_world).inverted()
    for root in _roots(fixed):
        root.matrix_world = delta @ root.matrix_world
    bpy.context.view_layer.update()

    actual = _rigid(node.matrix_world)
    offset_mm = cfg.scene_to_mm((actual.translation - location).length)
    angle_deg = math.degrees(actual.to_quaternion().rotation_difference(target.to_quaternion()).angle)
    angle_deg = min(angle_deg, 360 - angle_deg)
    report.measurements["alignment"] = {"offset_mm": round(offset_mm, 5), "angle_deg": round(angle_deg, 5)}
    if offset_mm > spec.tolerance_mm or angle_deg > spec.tolerance_deg:
        raise GeometryError(f"alignment failed: offset_mm {offset_mm:.6f} (max {spec.tolerance_mm}), "
                            f"angle_deg {angle_deg:.6f} (max {spec.tolerance_deg})", step=STEP)
    report.step(STEP, node=spec.node, offset_mm=round(offset_mm, 5), angle_deg=round(angle_deg, 5))
