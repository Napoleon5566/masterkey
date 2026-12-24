"""Hierarchy and mesh sanity checks the game relies on."""
from __future__ import annotations

import re

import bpy

from .config import BuildConfig
from .errors import ValidationError
from .report import BuildReport

_DUP_SUFFIX = re.compile(r"\.\d{3}$")
CHAMBER_NODE = "patron_in_weapon"


def validate_authored(cfg: BuildConfig, roles: dict[str, list[str]], report: BuildReport) -> None:
    """Authored parts are ours to fix, so a missing UV map stops the build."""
    for spec in cfg.inputs:
        if spec.source != "authored":
            continue
        for name in roles[spec.role]:
            obj = bpy.data.objects[name]
            if obj.type == "MESH" and not obj.data.uv_layers:
                raise ValidationError(f"[validate:source] {name}: no UV map (authored parts require UV)", step="validate:source")


def validate_hierarchy(cfg: BuildConfig, report: BuildReport, stage: str) -> None:
    # The interface node is created by the extraction step, after the source check.
    created = {cfg.m203_extract.interface.node} if cfg.m203_extract and stage == "source" else set()
    missing = [n for n in cfg.required_nodes if bpy.data.objects.get(n) is None and n not in created]
    if missing:
        near = {
            n: sorted(o.name for o in bpy.data.objects if _DUP_SUFFIX.sub("", o.name) == n)
            for n in missing
        }
        hint = {k: v for k, v in near.items() if v}
        raise ValidationError(
            f"[{stage}] required node(s) missing: {missing}" + (f"; renamed copies found: {hint}" if hint else ""),
            step=f"validate:{stage}",
        )

    problems = []
    # The game counts these nodes by substring and treats more than one as a multi-barrel
    # weapon, so one node serves all four chambers.
    chambers = sorted(o.name for o in bpy.data.objects if CHAMBER_NODE in o.name)
    if stage == "output" and len(chambers) != 1:
        problems.append(f"expected exactly one {CHAMBER_NODE} node, found {chambers}")
    for obj in bpy.data.objects:
        if any(s < 0 for s in obj.scale):
            problems.append(f"{obj.name}: negative scale {tuple(obj.scale)} (flips normals in Unity)")
        if obj.type == "MESH":
            if not obj.data.polygons:
                problems.append(f"{obj.name}: mesh has no faces")
            if not obj.data.uv_layers:
                report.warn(f"[{stage}] {obj.name}: no UV map")
    if problems:
        raise ValidationError(f"[{stage}] " + "; ".join(problems), step=f"validate:{stage}")
    report.step("validate", stage=stage, objects=len(bpy.data.objects))
