"""Collision meshes. Sources follow the convention found in the game assets."""
from __future__ import annotations

import fnmatch

import bpy

from .config import BuildConfig
from .lod import decimated_copy, tris
from .report import BuildReport

NO_CONVENTION = "no collider convention found; handled in the Unity build"


def build_colliders(cfg: BuildConfig, report: BuildReport) -> None:
    spec = cfg.colliders
    if spec is None:
        return
    sources = [o for o in bpy.data.objects if o.type == "MESH" and fnmatch.fnmatchcase(o.name, spec.source_pattern)]
    if not sources:
        report.warn(NO_CONVENTION)
        return
    results = {}
    for src in sources:
        base = tris(src.data)
        obj = decimated_copy(src, min(1.0, spec.max_tris / base), src.name + spec.output_suffix)
        results[obj.name] = tris(obj.data)
    report.measurements["colliders"] = results
    report.step("colliders", count=len(results))
