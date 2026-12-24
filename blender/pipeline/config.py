"""Build configuration loading and validation.

This module must NOT import bpy, so it can be unit-tested with plain Python
and so config errors are reported before Blender does any work.
"""
from __future__ import annotations

import fnmatch
import json
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any

from .errors import ConfigError

SCHEMA_VERSION = 2
SUPPORTED_SCHEMA_VERSIONS = {1, SCHEMA_VERSION}
V1_UPGRADE_WARNING = "config schema v1 upgraded"
INPUT_SOURCES = {"extracted", "authored"}
EXTRACT_METHODS = {"objects", "materials", "loose_parts", "planes"}
EXCLUSION_KINDS = {"cylinder", "box"}
RENDER_VIEWS = {"side", "top"}
FIXED_MEASURES = {"overall_length", "overall_height"}
OBJECT_MEASURE_PREFIX = "object_length:"
LOD_GROUP_PREFIX = "lod_group:"
AXES = {"X": 0, "Y": 1, "Z": 2}
CAP_MODES = {"none", "fill", "bridge"}
FBX_AXES = {"X", "Y", "Z", "-X", "-Y", "-Z"}
# Extracted game assets arrive as GLB (AssetRipper); authored parts are exported as FBX.
INPUT_SUFFIXES = (".glb", ".gltf", ".fbx")


@dataclass(frozen=True)
class InputSpec:
    path: Path
    role: str
    source: str = "extracted"


@dataclass(frozen=True)
class Origin:
    node: str | None = None
    value_mm: float | None = None


@dataclass(frozen=True)
class CutSpec:
    name: str
    object: str
    axis: str
    direction: int
    origin: Origin
    keep_length_mm: float
    cap: str
    move_nodes_to_end: tuple[str, ...]
    tolerance_mm: float

    @property
    def axis_index(self) -> int:
        return AXES[self.axis]


@dataclass(frozen=True)
class AttachSpec:
    child: str
    parent: str
    snap_to: str  # node whose world transform the child is snapped onto
    # False keeps the child's own orientation and snaps position only: extracted parts already
    # share the receiver's world axes, while the slot nodes inherit the -90 deg of Weapon_root.
    snap_rotation: bool = True


@dataclass(frozen=True)
class LodSpec:
    suffix: str
    ratio: float
    min_tris: int = 0


@dataclass(frozen=True)
class LodNaming:
    pattern: str = "{name}{suffix}"
    parent: str = "same"


@dataclass(frozen=True)
class UvCapSpec:
    cut: str
    island_rect: tuple[float, float, float, float]
    texel_ref_object: str


@dataclass(frozen=True)
class AlignmentSpec:
    node: str
    target_mm: tuple[float, float, float]
    target_euler_deg: tuple[float, float, float]
    tolerance_mm: float
    tolerance_deg: float


@dataclass(frozen=True)
class ReferenceCheck:
    measure: str
    target_mm: float
    tolerance_mm: float


@dataclass(frozen=True)
class ColliderSpec:
    source_pattern: str
    output_suffix: str
    max_tris: int


@dataclass(frozen=True)
class RenderSpec:
    out_dir: Path
    px_per_mm: float
    views: tuple[str, ...]


@dataclass(frozen=True)
class CutPlane:
    point_mm: tuple[float, float, float]
    normal: tuple[float, float, float]


@dataclass(frozen=True)
class ExclusionZone:
    name: str
    kind: str
    center_mm: tuple[float, float, float]
    axis: str | None = None
    radius_mm: float | None = None
    length_mm: float | None = None
    size_mm: tuple[float, float, float] | None = None


@dataclass(frozen=True)
class InterfaceSpec:
    node: str
    point_mm: tuple[float, float, float]
    normal: tuple[float, float, float]


@dataclass(frozen=True)
class M203ExtractSpec:
    source_role: str
    method: str
    keep: tuple[str, ...]
    planes: tuple[CutPlane, ...]
    exclusion_zones: tuple[ExclusionZone, ...]
    expected_bbox_mm: tuple[float, float, float]
    bbox_tolerance_mm: float
    interface: InterfaceSpec
    cap_islands: dict[str, tuple[tuple[float, float, float, float], ...]] = field(default_factory=dict)


@dataclass(frozen=True)
class NodeFrameSpec:
    """Rotate every empty from an extracted input about its own axis before export."""
    axis: str
    angle_deg: float


@dataclass(frozen=True)
class StripRigSpec:
    """Remove the donor weapon's rig before export.

    The game looks up these names anywhere in the whole weapon (aim_camera for aiming without
    sights, IK markers, Weapon_root, mod_* slots), so an underbarrel must not carry them (
    the 870's aim_camera inside the Masterkey became the M4's aim point). Every node matching a
    `forbid` pattern and not listed in `keep` goes: a node with something to keep below it is
    dissolved (children move up, world transforms unchanged), any other is deleted with its subtree.
    """
    forbid: tuple[str, ...]
    keep: tuple[str, ...]


@dataclass(frozen=True)
class ExportSpec:
    path: Path
    axis_forward: str
    axis_up: str
    global_scale: float


@dataclass(frozen=True)
class BuildConfig:
    source_file: Path
    protected_nodes: tuple[str, ...]
    scene_unit_to_mm: float
    inputs: tuple[InputSpec, ...]
    remove_objects: tuple[str, ...]
    attach: tuple[AttachSpec, ...]
    cuts: tuple[CutSpec, ...]
    required_nodes: tuple[str, ...]
    lod_objects: tuple[str, ...]
    lods: tuple[LodSpec, ...]
    export: ExportSpec
    report_path: Path
    alignment: AlignmentSpec | None = None
    uv_caps: tuple[UvCapSpec, ...] = ()
    reference_checks: dict[str, ReferenceCheck] = field(default_factory=dict)
    colliders: ColliderSpec | None = None
    lod_naming: LodNaming = LodNaming()
    renders: RenderSpec | None = None
    m203_extract: M203ExtractSpec | None = None
    node_frames: NodeFrameSpec | None = None
    strip_rig: StripRigSpec | None = None
    warnings: tuple[str, ...] = ()
    extra: dict[str, Any] = field(default_factory=dict)

    def mm_to_scene(self, mm: float) -> float:
        return mm / self.scene_unit_to_mm

    def scene_to_mm(self, value: float) -> float:
        return value * self.scene_unit_to_mm


# --------------------------------------------------------------------------- helpers

def _req(d: dict, key: str, ctx: str) -> Any:
    if key not in d:
        raise ConfigError(f"{ctx}: missing required key '{key}'")
    return d[key]


def _type(value: Any, types: type | tuple[type, ...], ctx: str) -> Any:
    # bool is a subclass of int; reject it where numbers are expected.
    if isinstance(value, bool) and bool not in (types if isinstance(types, tuple) else (types,)):
        raise ConfigError(f"{ctx}: expected {types}, got bool")
    if not isinstance(value, types):
        raise ConfigError(f"{ctx}: expected {types}, got {type(value).__name__}")
    return value


def _positive(value: float, ctx: str) -> float:
    _type(value, (int, float), ctx)
    if value <= 0:
        raise ConfigError(f"{ctx}: must be > 0, got {value}")
    return float(value)


def _resolve(base: Path, p: str) -> Path:
    path = Path(p)
    return path if path.is_absolute() else (base / path).resolve()


def _str_list(value: Any, ctx: str) -> tuple[str, ...]:
    _type(value, list, ctx)
    for i, v in enumerate(value):
        _type(v, str, f"{ctx}[{i}]")
        if not v:
            raise ConfigError(f"{ctx}[{i}]: empty string")
    return tuple(value)


# --------------------------------------------------------------------------- parsing

def _parse_cut(raw: dict, i: int) -> CutSpec:
    ctx = f"cuts[{i}]"
    _type(raw, dict, ctx)
    axis = _type(_req(raw, "axis", ctx), str, f"{ctx}.axis").upper()
    if axis not in AXES:
        raise ConfigError(f"{ctx}.axis: must be one of {sorted(AXES)}, got '{axis}'")
    direction = _type(_req(raw, "direction", ctx), int, f"{ctx}.direction")
    if direction not in (1, -1):
        raise ConfigError(f"{ctx}.direction: must be 1 or -1")
    o = _type(_req(raw, "origin", ctx), dict, f"{ctx}.origin")
    has_node, has_val = "node" in o, "value_mm" in o
    if has_node == has_val:
        raise ConfigError(f"{ctx}.origin: specify exactly one of 'node' or 'value_mm'")
    origin = (
        Origin(node=_type(o["node"], str, f"{ctx}.origin.node"))
        if has_node
        else Origin(value_mm=float(_type(o["value_mm"], (int, float), f"{ctx}.origin.value_mm")))
    )
    cap = _type(raw.get("cap", "fill"), str, f"{ctx}.cap")
    if cap not in CAP_MODES:
        raise ConfigError(f"{ctx}.cap: must be one of {sorted(CAP_MODES)}")
    return CutSpec(
        name=_type(_req(raw, "name", ctx), str, f"{ctx}.name"),
        object=_type(_req(raw, "object", ctx), str, f"{ctx}.object"),
        axis=axis,
        direction=direction,
        origin=origin,
        keep_length_mm=_positive(_req(raw, "keep_length_mm", ctx), f"{ctx}.keep_length_mm"),
        cap=cap,
        move_nodes_to_end=_str_list(raw.get("move_nodes_to_end", []), f"{ctx}.move_nodes_to_end"),
        tolerance_mm=_positive(raw.get("tolerance_mm", 0.5), f"{ctx}.tolerance_mm"),
    )


def _vec3(value: Any, ctx: str) -> tuple[float, float, float]:
    _type(value, list, ctx)
    if len(value) != 3:
        raise ConfigError(f"{ctx}: expected 3 numbers")
    return tuple(float(_type(v, (int, float), f"{ctx}[{i}]")) for i, v in enumerate(value))


def _nonzero_vec3(value: Any, ctx: str) -> tuple[float, float, float]:
    vec = _vec3(value, ctx)
    if not any(vec):
        raise ConfigError(f"{ctx}: normal must not be a zero vector")
    return vec


def _parse_alignment(raw: dict) -> AlignmentSpec:
    _type(raw, dict, "alignment")
    return AlignmentSpec(
        node=_type(_req(raw, "node", "alignment"), str, "alignment.node"),
        target_mm=_vec3(_req(raw, "target_mm", "alignment"), "alignment.target_mm"),
        target_euler_deg=_vec3(_req(raw, "target_euler_deg", "alignment"), "alignment.target_euler_deg"),
        tolerance_mm=_positive(_req(raw, "tolerance_mm", "alignment"), "alignment.tolerance_mm"),
        tolerance_deg=_positive(_req(raw, "tolerance_deg", "alignment"), "alignment.tolerance_deg"),
    )


def _island(rect: Any, ctx: str) -> tuple[float, float, float, float]:
    valid = (isinstance(rect, list) and len(rect) == 4
             and all(isinstance(v, (int, float)) and not isinstance(v, bool) and 0 <= v <= 1 for v in rect))
    if not valid or rect[0] >= rect[2] or rect[1] >= rect[3]:
        raise ConfigError(f"{ctx} invalid")
    return tuple(float(v) for v in rect)


def _parse_uv_caps(raw: Any, cut_names: set[str]) -> tuple[UvCapSpec, ...]:
    caps = []
    for i, c in enumerate(_type(raw, list, "config.uv_caps")):
        ctx = f"uv_caps[{i}]"
        _type(c, dict, ctx)
        if _req(c, "cut", ctx) not in cut_names:
            raise ConfigError(f"{ctx}.cut unknown")
        caps.append(UvCapSpec(cut=c["cut"], island_rect=_island(_req(c, "island_rect", ctx), f"{ctx}.island_rect"),
                              texel_ref_object=_type(_req(c, "texel_ref_object", ctx), str, f"{ctx}.texel_ref_object")))
    return tuple(caps)


def _parse_reference(raw: Any) -> dict[str, ReferenceCheck]:
    checks = {}
    for name, c in _type(raw, dict, "config.reference_checks").items():
        ctx = f"reference_checks.{name}"
        _type(c, dict, ctx)
        measure = _type(_req(c, "measure", ctx), str, f"{ctx}.measure")
        is_object = measure.startswith(OBJECT_MEASURE_PREFIX) and len(measure) > len(OBJECT_MEASURE_PREFIX)
        if measure not in FIXED_MEASURES and not is_object:
            raise ConfigError(f"{ctx}: unknown measure '{measure}'")
        checks[name] = ReferenceCheck(measure, _positive(_req(c, "target_mm", ctx), f"{ctx}.target_mm"),
                                      _positive(_req(c, "tolerance_mm", ctx), f"{ctx}.tolerance_mm"))
    return checks


def _parse_colliders(raw: dict) -> ColliderSpec:
    _type(raw, dict, "colliders")
    max_tris = _type(_req(raw, "max_tris", "colliders"), int, "colliders.max_tris")
    if max_tris < 12:
        raise ConfigError("colliders.max_tris: must be >= 12")
    return ColliderSpec(_type(_req(raw, "source_pattern", "colliders"), str, "colliders.source_pattern"),
                        _type(_req(raw, "output_suffix", "colliders"), str, "colliders.output_suffix"), max_tris)


def _parse_lod_naming(raw: dict) -> LodNaming:
    _type(raw, dict, "lod_naming")
    pattern = _type(raw.get("pattern", "{name}{suffix}"), str, "lod_naming.pattern")
    if "{name}" not in pattern or "{suffix}" not in pattern:
        raise ConfigError("lod_naming.pattern: must contain {name} and {suffix}")
    parent = _type(raw.get("parent", "same"), str, "lod_naming.parent")
    if parent != "same" and not (parent.startswith(LOD_GROUP_PREFIX) and len(parent) > len(LOD_GROUP_PREFIX)):
        raise ConfigError("lod_naming.parent: must be 'same' or 'lod_group:<name>'")
    return LodNaming(pattern, parent)


def _parse_renders(raw: dict, base: Path) -> RenderSpec:
    _type(raw, dict, "renders")
    views = _str_list(raw.get("views", ["side", "top"]), "renders.views")
    if not views or set(views) - RENDER_VIEWS:
        raise ConfigError(f"renders.views: must be a non-empty subset of {sorted(RENDER_VIEWS)}")
    return RenderSpec(_resolve(base, _type(_req(raw, "out_dir", "renders"), str, "renders.out_dir")),
                      _positive(_req(raw, "px_per_mm", "renders"), "renders.px_per_mm"), views)


def _parse_zone(raw: dict, i: int) -> ExclusionZone:
    ctx = f"m203_extract.exclusion_zones[{i}]"
    _type(raw, dict, ctx)
    kind = _type(_req(raw, "kind", ctx), str, f"{ctx}.kind")
    if kind not in EXCLUSION_KINDS:
        raise ConfigError(f"{ctx}.kind: must be one of {sorted(EXCLUSION_KINDS)}")
    name = _type(_req(raw, "name", ctx), str, f"{ctx}.name")
    center = _vec3(_req(raw, "center_mm", ctx), f"{ctx}.center_mm")
    if kind == "box":
        return ExclusionZone(name, kind, center, size_mm=_vec3(_req(raw, "size_mm", ctx), f"{ctx}.size_mm"))
    axis = _type(_req(raw, "axis", ctx), str, f"{ctx}.axis").upper()
    if axis not in AXES:
        raise ConfigError(f"{ctx}.axis: must be one of {sorted(AXES)}")
    return ExclusionZone(name, kind, center, axis=axis, radius_mm=_positive(_req(raw, "radius_mm", ctx), f"{ctx}.radius_mm"),
                         length_mm=_positive(_req(raw, "length_mm", ctx), f"{ctx}.length_mm"))


def _parse_cap_islands(raw: Any, keep: list[str], plane_count: int) -> dict:
    """One UV rectangle per plane for each kept object: LODs have different UV layouts."""
    if not isinstance(raw, dict) or set(raw) != set(keep):
        raise ConfigError("m203_extract.cap_islands invalid: needs one entry per kept object")
    islands = {}
    for name, rects in raw.items():
        if not isinstance(rects, list) or len(rects) != plane_count:
            raise ConfigError(f"m203_extract.cap_islands invalid: {name} needs one rectangle per plane")
        islands[name] = tuple(_island(r, f"m203_extract.cap_islands.{name}[{i}]") for i, r in enumerate(rects))
    return islands


def _parse_extract(raw: dict, roles: set[str]) -> M203ExtractSpec:
    ctx = "m203_extract"
    _type(raw, dict, ctx)
    if _req(raw, "source_role", ctx) not in roles:
        raise ConfigError("m203_extract.source_role unknown")
    method = _type(_req(raw, "method", ctx), str, f"{ctx}.method")
    if method not in EXTRACT_METHODS:
        raise ConfigError(f"{ctx}.method: must be one of {sorted(EXTRACT_METHODS)}")
    keep = raw.get("keep", [])
    if not keep:
        raise ConfigError("m203_extract.keep must not be empty")
    planes = ()
    cap_islands = {}
    if method == "planes":
        raw_planes = raw.get("planes", [])
        if not isinstance(raw_planes, list) or not raw_planes:
            raise ConfigError("m203_extract.planes invalid")
        try:
            planes = tuple(CutPlane(_vec3(p["point_mm"], f"{ctx}.planes[{i}].point_mm"), _nonzero_vec3(p["normal"], f"{ctx}.planes[{i}].normal"))
                           for i, p in enumerate(raw_planes))
        except (ConfigError, KeyError, TypeError) as exc:
            raise ConfigError("m203_extract.planes invalid") from exc
        cap_islands = _parse_cap_islands(raw.get("cap_islands"), keep, len(planes))
    bbox = _vec3(_req(raw, "expected_bbox_mm", ctx), f"{ctx}.expected_bbox_mm")
    if min(bbox) <= 0:
        raise ConfigError(f"{ctx}.expected_bbox_mm: must be > 0")
    i = _type(_req(raw, "interface", ctx), dict, f"{ctx}.interface")
    return M203ExtractSpec(
        source_role=raw["source_role"], method=method, keep=_str_list(keep, f"{ctx}.keep"), planes=planes,
        exclusion_zones=tuple(_parse_zone(z, n) for n, z in enumerate(_type(raw.get("exclusion_zones", []), list, f"{ctx}.exclusion_zones"))),
        expected_bbox_mm=bbox, bbox_tolerance_mm=_positive(_req(raw, "bbox_tolerance_mm", ctx), f"{ctx}.bbox_tolerance_mm"),
        interface=InterfaceSpec(_type(_req(i, "node", f"{ctx}.interface"), str, f"{ctx}.interface.node"),
                                _vec3(_req(i, "point_mm", f"{ctx}.interface"), f"{ctx}.interface.point_mm"),
                                _nonzero_vec3(_req(i, "normal", f"{ctx}.interface"), f"{ctx}.interface.normal")),
        cap_islands=cap_islands,
    )


def _parse_node_frames(raw: Any) -> NodeFrameSpec | None:
    if raw is None:
        return None
    _type(raw, dict, "node_frames")
    axis = _type(_req(raw, "axis", "node_frames"), str, "node_frames.axis")
    if axis not in ("X", "Y", "Z"):
        raise ConfigError("node_frames.axis: must be X, Y or Z")
    angle = float(_type(_req(raw, "angle_deg", "node_frames"), (int, float), "node_frames.angle_deg"))
    if angle == 0 or abs(angle) > 180:
        raise ConfigError("node_frames.angle_deg: must be non-zero and within ±180")
    return NodeFrameSpec(axis=axis, angle_deg=angle)


def _parse_strip_rig(raw: Any) -> StripRigSpec | None:
    if raw is None:
        return None
    _type(raw, dict, "strip_rig")
    forbid = _str_list(_req(raw, "forbid", "strip_rig"), "strip_rig.forbid")
    if not forbid:
        raise ConfigError("strip_rig.forbid: must list at least one pattern")
    keep = _str_list(raw.get("keep", []), "strip_rig.keep")
    return StripRigSpec(forbid=forbid, keep=keep)


def parse_config(raw: dict, source_file: Path) -> BuildConfig:
    _type(raw, dict, "config")
    version = _req(raw, "schema_version", "config")
    if version not in SUPPORTED_SCHEMA_VERSIONS:
        raise ConfigError(f"config.schema_version: unsupported {version}, expected {SUPPORTED_SCHEMA_VERSIONS}")
    warnings = (V1_UPGRADE_WARNING,) if version == 1 else ()
    base = source_file.parent

    inputs_raw = _type(_req(raw, "inputs", "config"), list, "config.inputs")
    if not inputs_raw:
        raise ConfigError("config.inputs: at least one input model is required")
    inputs = []
    for i, item in enumerate(inputs_raw):
        ctx = f"inputs[{i}]"
        _type(item, dict, ctx)
        p = _resolve(base, _type(_req(item, "path", ctx), str, f"{ctx}.path"))
        if p.suffix.lower() not in INPUT_SUFFIXES:
            raise ConfigError(f"{ctx}.path: only {', '.join(INPUT_SUFFIXES)} are supported, got '{p.suffix}'")
        source = _type(item.get("source", "extracted"), str, f"{ctx}.source")
        if source not in INPUT_SOURCES:
            raise ConfigError(f"{ctx}.source: must be one of {sorted(INPUT_SOURCES)}")
        inputs.append(InputSpec(path=p, role=_type(_req(item, "role", ctx), str, f"{ctx}.role"), source=source))

    attach = []
    for i, a in enumerate(_type(raw.get("attach", []), list, "config.attach")):
        ctx = f"attach[{i}]"
        _type(a, dict, ctx)
        attach.append(AttachSpec(
            child=_type(_req(a, "child", ctx), str, f"{ctx}.child"),
            parent=_type(_req(a, "parent", ctx), str, f"{ctx}.parent"),
            snap_to=_type(a.get("snap_to", a.get("parent")), str, f"{ctx}.snap_to"),
            snap_rotation=_type(a.get("snap_rotation", True), bool, f"{ctx}.snap_rotation"),
        ))

    cuts = tuple(_parse_cut(c, i) for i, c in enumerate(_type(raw.get("cuts", []), list, "config.cuts")))
    names = [c.name for c in cuts]
    if len(names) != len(set(names)):
        raise ConfigError("config.cuts: cut names must be unique")

    lods = []
    for i, l in enumerate(_type(raw.get("lods", []), list, "config.lods")):
        ctx = f"lods[{i}]"
        _type(l, dict, ctx)
        ratio = _positive(_req(l, "ratio", ctx), f"{ctx}.ratio")
        if ratio >= 1:
            raise ConfigError(f"{ctx}.ratio: must be < 1 (LOD0 is the source mesh)")
        min_tris = _type(l.get("min_tris", 0), int, f"{ctx}.min_tris")
        if min_tris < 0:
            raise ConfigError(f"{ctx}.min_tris: must be >= 0")
        lods.append(LodSpec(suffix=_type(_req(l, "suffix", ctx), str, f"{ctx}.suffix"), ratio=ratio, min_tris=min_tris))
    ratios = [l.ratio for l in lods]
    if ratios != sorted(ratios, reverse=True):
        raise ConfigError("config.lods: ratios must be strictly decreasing (LOD1 > LOD2 > ...)")
    if len(set(ratios)) != len(ratios) or len({l.suffix for l in lods}) != len(lods):
        raise ConfigError("config.lods: ratios and suffixes must be unique")

    e = _type(_req(raw, "export", "config"), dict, "config.export")
    export = ExportSpec(
        path=_resolve(base, _type(_req(e, "path", "export"), str, "export.path")),
        axis_forward=_type(e.get("axis_forward", "-Z"), str, "export.axis_forward"),
        axis_up=_type(e.get("axis_up", "Y"), str, "export.axis_up"),
        global_scale=_positive(e.get("global_scale", 1.0), "export.global_scale"),
    )
    for k in ("axis_forward", "axis_up"):
        if getattr(export, k) not in FBX_AXES:
            raise ConfigError(f"export.{k}: must be one of {sorted(FBX_AXES)}")
    if export.axis_forward.lstrip("-") == export.axis_up.lstrip("-"):
        raise ConfigError("export: axis_forward and axis_up must be different axes")

    alignment = _parse_alignment(_req(raw, "alignment", "config"))
    m203_extract = None
    if raw.get("m203_extract") is not None:
        m203_extract = _parse_extract(raw["m203_extract"], {i.role for i in inputs})

    required = _str_list(raw.get("required_nodes", []), "config.required_nodes")
    if m203_extract and m203_extract.interface.node not in required:
        required = (*required, m203_extract.interface.node)
    remove = _str_list(raw.get("remove_objects", []), "config.remove_objects")

    # A removal pattern must never delete something the game needs.
    protected = set(required)
    protected |= {c.object for c in cuts}
    protected |= {n for c in cuts for n in c.move_nodes_to_end}
    protected |= {c.origin.node for c in cuts if c.origin.node}
    protected |= {a.child for a in attach} | {a.parent for a in attach} | {a.snap_to for a in attach}
    protected.add(alignment.node)
    for pat in remove:
        hit = sorted(n for n in protected if fnmatch.fnmatchcase(n, pat))
        if hit:
            raise ConfigError(f"remove_objects pattern '{pat}' would delete protected node(s): {hit}")

    return BuildConfig(
        source_file=source_file,
        protected_nodes=tuple(sorted(protected)),
        scene_unit_to_mm=_positive(raw.get("units", {}).get("scene_unit_to_mm", 1000.0), "units.scene_unit_to_mm"),
        inputs=tuple(inputs),
        remove_objects=remove,
        attach=tuple(attach),
        cuts=cuts,
        required_nodes=required,
        lod_objects=_str_list(raw.get("lod_objects", []), "config.lod_objects"),
        lods=tuple(lods),
        export=export,
        report_path=_resolve(base, _type(raw.get("report_path", "out/build_report.json"), str, "report_path")),
        alignment=alignment,
        uv_caps=_parse_uv_caps(raw.get("uv_caps", []), set(names)),
        reference_checks=_parse_reference(raw.get("reference_checks", {})),
        colliders=None if raw.get("colliders") is None else _parse_colliders(raw["colliders"]),
        lod_naming=_parse_lod_naming(raw.get("lod_naming", {})),
        renders=None if raw.get("renders") is None else _parse_renders(raw["renders"], base),
        m203_extract=m203_extract,
        node_frames=_parse_node_frames(raw.get("node_frames")),
        strip_rig=_parse_strip_rig(raw.get("strip_rig")),
        warnings=warnings,
        extra={k: v for k, v in raw.items() if k.startswith("_")},
    )


def load_config(path: str | Path) -> BuildConfig:
    p = Path(path).resolve()
    if not p.is_file():
        raise ConfigError(f"config file not found: {p}")
    try:
        raw = json.loads(p.read_text(encoding="utf-8"))
    except json.JSONDecodeError as exc:
        raise ConfigError(f"config is not valid JSON ({p}): {exc}") from exc
    return parse_config(raw, p)
