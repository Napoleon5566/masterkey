"""Scene-level operations: reset, import, remove, attach, export."""
from __future__ import annotations

import fnmatch
import re
from pathlib import Path

import bpy

from .config import BuildConfig
from .errors import ExportError, InputError, ValidationError
from .fbx_paths import FbxFormatError, publish
from .report import BuildReport

_DUP_SUFFIX = re.compile(r"\.\d{3}$")


def reset_scene() -> None:
    """Start from an empty factory scene so every build is reproducible."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    for coll in (bpy.data.objects, bpy.data.meshes, bpy.data.materials, bpy.data.armatures):
        for block in list(coll):
            coll.remove(block)


def import_inputs(cfg: BuildConfig, report: BuildReport) -> dict[str, list[str]]:
    """Import every input and return the object names each role brought in."""
    roles: dict[str, list[str]] = {}
    for spec in cfg.inputs:
        if not spec.path.is_file():
            raise InputError(f"input model not found: {spec.path} (role={spec.role})")
        before = set(bpy.data.objects)
        try:
            if spec.path.suffix.lower() == ".fbx":
                result = bpy.ops.import_scene.fbx(filepath=str(spec.path))
            else:
                result = bpy.ops.import_scene.gltf(filepath=str(spec.path))
        except RuntimeError as exc:
            raise InputError(f"import failed for {spec.path}: {exc}") from exc
        if "FINISHED" not in result:
            raise InputError(f"import did not finish for {spec.path}: {result}")
        new = [o for o in bpy.data.objects if o not in before]
        if not new:
            raise InputError(f"model contained no objects: {spec.path}")
        renamed = sorted(o.name for o in new if _DUP_SUFFIX.search(o.name))
        if renamed:
            # Blender renames clashing names to 'name.001'; the game looks nodes up
            # by exact name, so this is a real problem, not cosmetic.
            report.warn(f"{spec.role}: objects were renamed due to name clashes: {renamed}")
        roles.setdefault(spec.role, []).extend(o.name for o in new)
        report.step("import", role=spec.role, path=str(spec.path), objects=len(new))
    return roles


def remove_objects(cfg: BuildConfig, report: BuildReport) -> None:
    # Collect first, then check, then delete: a matched parent takes its children
    # with it (otherwise they would survive as floating geometry), so a protected
    # node can be lost indirectly even if no pattern names it.
    doomed = {}
    for pat in cfg.remove_objects:
        matches = [o for o in bpy.data.objects if fnmatch.fnmatchcase(o.name, pat)]
        if not matches:
            report.warn(f"remove pattern '{pat}' matched nothing")
        for obj in matches:
            for o in (obj, *obj.children_recursive):
                doomed[o.name] = o
    lost = sorted(set(cfg.protected_nodes) & doomed.keys())
    if lost:
        raise ValidationError(f"remove_objects would delete protected node(s) via their parent: {lost}",
                              step="remove")
    for name in sorted(doomed, key=lambda n: -len(doomed[n].children_recursive)):
        obj = bpy.data.objects.get(name)
        if obj is not None:
            bpy.data.objects.remove(obj, do_unlink=True)
    report.step("remove", removed=sorted(doomed))


def _get(name: str, step: str):
    obj = bpy.data.objects.get(name)
    if obj is None:
        raise ValidationError(f"object '{name}' not found", step=step)
    return obj


def attach_parts(cfg: BuildConfig, report: BuildReport) -> None:
    for a in cfg.attach:
        child, parent, snap = _get(a.child, "attach"), _get(a.parent, "attach"), _get(a.snap_to, "attach")
        if child == parent or parent in child.children_recursive:
            raise ValidationError(f"attach would create a cycle: {a.child} -> {a.parent}", step="attach")
        target = snap.matrix_world.copy()
        if not a.snap_rotation:
            translation = target.translation.copy()
            target = child.matrix_world.copy()
            target.translation = translation
        child.parent = parent
        child.matrix_world = target
        report.step("attach", child=a.child, parent=a.parent, snap_to=a.snap_to)
    bpy.context.view_layer.update()


def fix_node_frames(cfg: BuildConfig, roles: dict[str, list[str]], report: BuildReport) -> None:
    """give the game's empties back their original orientation.

    The extracted GLB meshes come in rotated against their own nodes (every
    870 node was 90 degrees about its local X from the original prefab), so anything
    the game parents to a node, such as the round in patron_in_weapon, points the wrong
    way. Only empties from extracted inputs are turned; each keeps its position, and its
    children keep their world transform, so geometry and every earlier check are unchanged.
    """
    spec = cfg.node_frames
    if spec is None:
        return
    import math

    from mathutils import Matrix

    turn = Matrix.Rotation(math.radians(spec.angle_deg), 4, spec.axis)
    extracted = {i.role for i in cfg.inputs if i.source == "extracted"}
    names = sorted({n for role, objs in roles.items() if role in extracted for n in objs})
    turned = []
    for name in names:
        obj = bpy.data.objects.get(name)
        if obj is None or obj.type != "EMPTY":
            continue
        children = [(c, c.matrix_world.copy()) for c in obj.children]
        obj.matrix_world = obj.matrix_world @ turn
        bpy.context.view_layer.update()
        for child, world in children:
            child.matrix_world = world
        bpy.context.view_layer.update()
        turned.append(name)
    report.step("node_frames", axis=spec.axis, angle_deg=spec.angle_deg, nodes=turned)


def strip_rig(cfg: BuildConfig, report: BuildReport) -> None:
    """take the donor weapon's rig out of the output (see StripRigSpec)."""
    spec = cfg.strip_rig
    if spec is None:
        return
    keep = set(spec.keep)

    def forbidden(name: str) -> bool:
        return name not in keep and any(fnmatch.fnmatchcase(name, p) for p in spec.forbid)

    deleted: list[str] = []
    dissolved: list[str] = []
    changed = True
    while changed:
        changed = False
        for obj in list(bpy.data.objects):
            if obj.name not in bpy.data.objects or not forbidden(obj.name):
                continue
            survivors = [c for c in obj.children_recursive if not forbidden(c.name)]
            if survivors:
                parent = obj.parent
                for child in list(obj.children):
                    world = child.matrix_world.copy()
                    child.parent = parent
                    child.matrix_world = world
                bpy.context.view_layer.update()
                dissolved.append(obj.name)
                bpy.data.objects.remove(obj, do_unlink=True)
            else:
                for o in sorted((obj, *obj.children_recursive), key=lambda o: -len(o.children_recursive)):
                    deleted.append(o.name)
                    bpy.data.objects.remove(o, do_unlink=True)
            changed = True
            break
    left = sorted(o.name for o in bpy.data.objects if forbidden(o.name))
    missing = sorted(n for n in keep if bpy.data.objects.get(n) is None)
    if left or missing:
        raise ValidationError(f"strip_rig: forbidden nodes left {left}, kept nodes missing {missing}", step="strip_rig")
    report.step("strip_rig", deleted=sorted(deleted), dissolved=sorted(dissolved), kept=sorted(keep))


def export_fbx(cfg: BuildConfig, report: BuildReport) -> None:
    out: Path = cfg.export.path
    out.parent.mkdir(parents=True, exist_ok=True)
    tmp = out.with_name(out.stem + ".partial.fbx")
    try:
        result = bpy.ops.export_scene.fbx(
            filepath=str(tmp),
            use_selection=False,
            object_types={"MESH", "EMPTY", "ARMATURE"},
            axis_forward=cfg.export.axis_forward,
            axis_up=cfg.export.axis_up,
            global_scale=cfg.export.global_scale,
            apply_unit_scale=True,
            # FBX_SCALE_UNITS writes metres as the file unit, so Unity imports the roots at scale 1.
            # The default (FBX_SCALE_NONE) leaves a x100 on every root and a x0.01 on every mesh,
            # which scales anything the game parents to a node (rounds in patron_in_weapon).
            apply_scale_options="FBX_SCALE_UNITS",
            use_mesh_modifiers=True,
            add_leaf_bones=False,
            bake_anim=False,
        )
    except RuntimeError as exc:
        raise ExportError(f"FBX export failed: {exc}") from exc
    if "FINISHED" not in result or not tmp.is_file() or tmp.stat().st_size == 0:
        raise ExportError(f"FBX export produced no file: {tmp}")
    try:
        # atomic: a failed run never overwrites a good output; absolute paths are made relative first
        rewritten = publish(tmp, out)
    except (FbxFormatError, OSError) as exc:
        tmp.unlink(missing_ok=True)
        raise ExportError(f"FBX path cleanup failed: {exc}") from exc
    report.step("export", path=str(out), bytes=out.stat().st_size, paths_made_relative=rewritten)


def save_blend(path: Path, report: BuildReport) -> None:
    """Keep the built scene for human review (opened in Blender)."""
    path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(path), check_existing=False, copy=True)
    report.step("save_blend", path=str(path))
