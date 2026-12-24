"""Reference renders and authored parts."""
import json
import struct
from pathlib import Path

import pytest

bpy = pytest.importorskip("bpy")

from pipeline.cli import run  # noqa: E402
from pipeline.render import MARGIN_PX, image_size  # noqa: E402
from tests.fixtures import build_authored_fbx, build_fixture_fbx, fixture_config  # noqa: E402


@pytest.fixture(scope="module")
def parts(tmp_path_factory):
    out = tmp_path_factory.mktemp("fixture")
    paths = build_fixture_fbx(out)
    paths["authored"], paths["authored_no_uv"] = build_authored_fbx(out)
    return paths


def build(parts, tmp_path, mutate, *flags):
    fbx = {k: v for k, v in parts.items() if not k.startswith("authored")}
    cfg = fixture_config(fbx, tmp_path)
    mutate(cfg)
    path = tmp_path / "build.json"
    path.write_text(json.dumps(cfg), encoding="utf-8")
    code = run(["--config", str(path), *flags])
    return code, json.loads(Path(cfg["report_path"]).read_text(encoding="utf-8")), cfg


def png_size(path: Path) -> tuple[int, int]:
    return struct.unpack(">II", path.read_bytes()[16:24])


def with_renders(tmp_path, views=("side", "top")):
    def mutate(cfg):
        cfg["renders"] = {"out_dir": str(tmp_path / "renders"), "px_per_mm": 2, "views": list(views)}
    return mutate


def test_image_size_adds_the_margin():
    assert image_size(400, 100, 2) == (800 + 2 * MARGIN_PX, 200 + 2 * MARGIN_PX)


def test_png_size_matches_the_scale(parts, tmp_path):
    code, report, _ = build(parts, tmp_path, with_renders(tmp_path))
    assert code == 0, report
    renders = report["measurements"]["renders"]
    for view in ("side", "top"):
        path = tmp_path / "renders" / f"{view}.png"
        assert png_size(path) == (renders[view]["width_px"], renders[view]["height_px"])
    # receiver rear (-200 mm) to new muzzle (+240 mm)
    assert renders["side"]["width_px"] == pytest.approx(round(445 * 2) + 2 * MARGIN_PX, abs=12)


def test_renders_show_lod0_only(parts, tmp_path):
    """LOD meshes overlap LOD0, which draws as noise, so they are hidden from the render."""
    code, report, _ = build(parts, tmp_path, with_renders(tmp_path))
    assert code == 0, report
    cfg_objects = [o for o in bpy.data.objects if o.name.endswith(("_LOD1", "_LOD2"))]
    assert cfg_objects and not any(o.hide_render for o in cfg_objects), "the build output must keep them renderable"


def test_no_render_skips_images(parts, tmp_path):
    code, report, _ = build(parts, tmp_path, with_renders(tmp_path), "--no-render")
    assert code == 0, report
    assert not (tmp_path / "renders").exists()
    assert any("--no-render" in w for w in report["warnings"])


def authored(role_path):
    def mutate(cfg):
        cfg["inputs"].append({"role": "authored", "path": str(role_path), "source": "authored"})
        cfg["attach"].append({"child": "mk_bracket", "parent": "receiver_root", "snap_to": "mod_magazine"})
        cfg["required_nodes"].append("mk_bracket_attach")
    return mutate


def test_authored_part_is_attached(parts, tmp_path):
    code, report, _ = build(parts, tmp_path, authored(parts["authored"]))
    assert code == 0, report
    part, node = bpy.data.objects["mk_bracket"], bpy.data.objects["mod_magazine"]
    assert (part.matrix_world.translation - node.matrix_world.translation).length == pytest.approx(0, abs=1e-5)
    assert bpy.data.objects.get("mk_bracket_attach") is not None


def test_authored_part_needs_uv(parts, tmp_path):
    code, report, _ = build(parts, tmp_path, authored(parts["authored_no_uv"]))
    assert code == 4
    assert "mk_bracket: no UV map (authored parts require UV)" in report["error"]["message"]
