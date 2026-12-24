"""Measure the assembly against reference dimensions.

Length is along Y (the bore axis of the imported parts), height along Z.
"""
from __future__ import annotations

import bpy

from .config import OBJECT_MEASURE_PREFIX, BuildConfig
from .errors import GeometryError
from .report import BuildReport

STEP = "reference"
Y, Z = 1, 2


def _span(cfg: BuildConfig, objects: list, axis: int) -> float:
    values = [(o.matrix_world @ v.co)[axis] for o in objects for v in o.data.vertices]
    if not values:
        raise GeometryError("reference check: nothing to measure", step=STEP)
    return cfg.scene_to_mm(max(values) - min(values))


def _measure(cfg: BuildConfig, measure: str) -> float:
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if measure == "overall_length":
        return _span(cfg, meshes, Y)
    if measure == "overall_height":
        return _span(cfg, meshes, Z)
    name = measure[len(OBJECT_MEASURE_PREFIX):]
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        raise GeometryError(f"reference check: object '{name}' not found", step=STEP)
    return _span(cfg, [obj], Y)


def check_references(cfg: BuildConfig, report: BuildReport) -> None:
    results = report.measurements.setdefault("reference", {})
    for name, check in cfg.reference_checks.items():
        actual = _measure(cfg, check.measure)
        passed = abs(actual - check.target_mm) <= check.tolerance_mm
        results[name] = {"measure": check.measure, "actual_mm": round(actual, 3), "target_mm": check.target_mm,
                         "tolerance_mm": check.tolerance_mm, "pass": passed}
        if not passed:
            raise GeometryError(f"reference check '{name}' ({check.measure}): measured {actual:.2f} mm, "
                                f"expected {check.target_mm} (±{check.tolerance_mm})", step=STEP)
    if cfg.reference_checks:
        report.step(STEP, checks=len(cfg.reference_checks))
