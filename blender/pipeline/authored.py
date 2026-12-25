"""Export one authored part from its .blend and record that it was inspected.

Only objects in the EXPORT collection are written. The .blend must not embed or link
anything: game textures may not enter the repo through a packed image.
The hygiene check reads the inspection record, so a .blend edited after its last export
fails until it is exported again.
Machine paths are kept out of both files: the .blend's saved file-browser state is cleared
(blend_paths) and the FBX's absolute paths are made relative (fbx_paths).
"""
from __future__ import annotations

import hashlib
import json
from pathlib import Path

import bpy

from .errors import ExportError, ValidationError
from .blend_paths import BlendFormatError, machine_strings, scrub_blend
from .fbx_paths import FbxFormatError, publish

EXPORT_COLLECTION = "EXPORT"
INSPECTION_FILE = "inspection.json"
STEP = "export_authored"


def _embedded_data() -> list[str]:
    found = [f"image {i.name}" for i in bpy.data.images if i.packed_file is not None]
    found += [f"font {f.name}" for f in bpy.data.fonts if f.packed_file is not None]
    found += [f"sound {s.name}" for s in bpy.data.sounds if s.packed_file is not None]
    found += [f"library {lib.name}" for lib in bpy.data.libraries]
    return found


def check_part() -> list:
    collection = bpy.data.collections.get(EXPORT_COLLECTION)
    if collection is None:
        raise ValidationError(f"collection '{EXPORT_COLLECTION}' not found", step=STEP)
    objects = list(collection.all_objects)
    if not any(o.name.startswith("mk_") for o in objects):
        raise ValidationError(f"no mk_ node in '{EXPORT_COLLECTION}'", step=STEP)
    missing_uv = sorted(o.name for o in objects if o.type == "MESH" and not o.data.uv_layers)
    if missing_uv:
        raise ValidationError(f"no UV map: {missing_uv}", step=STEP)
    embedded = _embedded_data()
    if embedded:
        raise ValidationError(f"embedded or linked data is not allowed: {embedded}", step=STEP)
    return objects


def write_fbx(objects: list, out: Path) -> None:
    for obj in bpy.context.view_layer.objects:
        obj.select_set(False)
    for obj in objects:
        obj.select_set(True)
    tmp = out.with_name(out.stem + ".partial.fbx")
    try:
        out.parent.mkdir(parents=True, exist_ok=True)
        result = bpy.ops.export_scene.fbx(filepath=str(tmp), use_selection=True, object_types={"MESH", "EMPTY"},
                                          add_leaf_bones=False, bake_anim=False)
        if "FINISHED" not in result:
            raise ExportError(f"FBX export did not finish: {result}", step=STEP)
        publish(tmp, out)  # the exporter writes the absolute .blend path; keep it out of the repo
    except FbxFormatError as exc:
        raise ExportError(f"FBX path cleanup failed: {exc}", step=STEP) from exc
    except (RuntimeError, OSError) as exc:
        raise ExportError(f"FBX export failed: {exc}", step=STEP) from exc
    finally:
        tmp.unlink(missing_ok=True)


def record_inspection(blend: Path) -> Path:
    record = blend.parent / INSPECTION_FILE
    data = json.loads(record.read_text(encoding="utf-8")) if record.is_file() else {}
    data[blend.name] = {"sha256": hashlib.sha256(blend.read_bytes()).hexdigest(), "embedded": []}
    record.write_text(json.dumps(data, indent=2, sort_keys=True) + "\n", encoding="utf-8", newline="\n")
    return record


def export_part(out: Path) -> None:
    """Export the open .blend. The record covers the file on disk, so it must be a saved file."""
    if not bpy.data.filepath:
        raise ValidationError("save the .blend before exporting", step=STEP)
    write_fbx(check_part(), out)
    blend = Path(bpy.data.filepath)
    try:
        scrub_blend(blend, machine_strings())
    except BlendFormatError as exc:
        raise ValidationError(str(exc), step=STEP) from exc
    record_inspection(blend)
