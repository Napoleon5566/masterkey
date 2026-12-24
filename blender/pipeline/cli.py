"""Entry point: config -> import -> validate -> edit -> LOD -> validate -> export.

Run inside Blender:
    blender -b -P blender/build_masterkey.py -- --config blender/config/masterkey_build.json
Or with the bpy wheel:
    python -m pipeline.cli --config ...
"""
from __future__ import annotations

import argparse
import sys
import traceback
from pathlib import Path

from .config import load_config
from .errors import ConfigError, PipelineError
from .report import BuildReport


def _parse_args(argv: list[str]) -> argparse.Namespace:
    p = argparse.ArgumentParser(prog="build_masterkey")
    p.add_argument("--config", required=True, help="path to build config JSON")
    p.add_argument("--validate-only", action="store_true",
                   help="import and run the source-stage checks, no edits or export")
    p.add_argument("--save-blend", help="also save the built scene as .blend for review")
    p.add_argument("--no-render", action="store_true", help="skip the reference renders (CI only)")
    return p.parse_args(argv)


def run(argv: list[str]) -> int:
    args = _parse_args(argv)
    report = BuildReport()
    report_path = Path("build_report.json").resolve()
    stage = "config"
    try:
        cfg = load_config(args.config)
        report_path = cfg.report_path
        for warning in cfg.warnings:
            report.warn(warning)
        report.step("config", file=str(cfg.source_file), inputs=len(cfg.inputs), cuts=len(cfg.cuts))

        # Imported lazily so config errors surface even without Blender.
        from . import align, collider, extract, geometry, lod, reference, render, scene, validate

        stage = "import"
        scene.reset_scene()
        roles = scene.import_inputs(cfg, report)

        stage = "validate:source"
        validate.validate_hierarchy(cfg, report, "source")
        validate.validate_authored(cfg, roles, report)
        if args.validate_only:
            report.succeed()
            return 0

        fixed: set[str] = set()
        if cfg.m203_extract:
            stage = "m203_extract"
            extract.extract_bracket(cfg, roles[cfg.m203_extract.source_role], report)
            fixed = {cfg.m203_extract.interface.node, *(n for n in roles[cfg.m203_extract.source_role] if n in bpy_names())}
        stage = "remove"
        scene.remove_objects(cfg, report)
        stage = "attach"
        scene.attach_parts(cfg, report)
        stage = "geometry"
        geometry.apply_cuts(cfg, report)
        stage = "align"
        align.align_assembly(cfg, fixed, report)
        stage = "reference"
        reference.check_references(cfg, report)
        stage = "collider"
        collider.build_colliders(cfg, report)
        stage = "lod"
        lod.build_lods(cfg, report)
        stage = "validate:output"
        validate.validate_hierarchy(cfg, report, "output")
        stage = "node_frames"
        scene.fix_node_frames(cfg, roles, report)
        stage = "strip_rig"
        scene.strip_rig(cfg, report)
        stage = "export"
        scene.export_fbx(cfg, report)
        stage = "render"
        if args.no_render:
            report.warn("--no-render: reference renders skipped")
        else:
            render.render_views(cfg, report)
        if args.save_blend:
            scene.save_blend(Path(args.save_blend).resolve(), report)

        report.succeed()
        return 0
    except PipelineError as exc:
        step = exc.step if exc.step != "unknown" else stage
        report.fail(step, exc, exc.exit_code)
        print(f"[masterkey-build] FAILED at {step}: {exc}", file=sys.stderr)
        return exc.exit_code
    except Exception as exc:  # unexpected: keep the traceback in the report
        report.fail(stage, exc, 99)
        report.error["traceback"] = traceback.format_exc()
        print(f"[masterkey-build] UNEXPECTED ERROR at {stage}:\n{traceback.format_exc()}", file=sys.stderr)
        return 99
    finally:
        try:
            report.write(report_path)
            print(f"[masterkey-build] status={report.status} report={report_path}")
        except OSError as exc:
            print(f"[masterkey-build] could not write report: {exc}", file=sys.stderr)


def bpy_names() -> set[str]:
    import bpy

    return {o.name for o in bpy.data.objects}


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    sys.exit(run(argv))


if __name__ == "__main__":
    main()
