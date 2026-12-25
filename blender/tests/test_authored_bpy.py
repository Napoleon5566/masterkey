"""tools/export_authored.py logic on synthetic .blend files."""
import hashlib
import json
from pathlib import Path

import pytest

bpy = pytest.importorskip("bpy")

from pipeline.authored import INSPECTION_FILE, export_part  # noqa: E402
from pipeline.errors import ExportError, ValidationError  # noqa: E402
from tests.fixtures import _box_mesh  # noqa: E402


def scene(tmp_path: Path, name="mk_part", uv=True, collection="EXPORT", packed=False) -> Path:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    coll = bpy.data.collections.new(collection)
    bpy.context.scene.collection.children.link(coll)
    mesh = _box_mesh(name, (1, 1, 1))
    if not uv:
        mesh.uv_layers.remove(mesh.uv_layers[0])
    coll.objects.link(bpy.data.objects.new(name, mesh))
    if packed:
        source = bpy.data.images.new("source", 4, 4)
        source.filepath_raw = str(tmp_path / "game_texture.png")
        source.file_format = "PNG"
        source.save()
        image = bpy.data.images.load(str(tmp_path / "game_texture.png"))
        image.use_fake_user = True
        image.pack()
    blend = tmp_path / "part.blend"
    bpy.ops.wm.save_as_mainfile(filepath=str(blend))
    return blend


def test_export_writes_fbx_and_inspection_record(tmp_path):
    blend = scene(tmp_path)
    out = tmp_path / "export" / "part.fbx"
    export_part(out)
    assert out.is_file()
    record = json.loads((tmp_path / INSPECTION_FILE).read_text(encoding="utf-8"))
    assert record["part.blend"]["sha256"] == hashlib.sha256(blend.read_bytes()).hexdigest()


@pytest.mark.parametrize("kw, message", [
    ({"collection": "OTHER"}, "EXPORT"),
    ({"name": "part"}, "mk_"),
    ({"uv": False}, "no UV map"),
    ({"packed": True}, "game_texture"),
])
def test_invalid_parts_are_refused(tmp_path, kw, message):
    scene(tmp_path, **kw)
    with pytest.raises(ValidationError, match=message) as exc:
        export_part(tmp_path / "part.fbx")
    assert exc.value.exit_code == 4
    assert not (tmp_path / INSPECTION_FILE).exists() and not (tmp_path / "part.fbx").exists()


def test_unsaved_file_is_refused(tmp_path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    with pytest.raises(ValidationError, match="save the .blend"):
        export_part(tmp_path / "part.fbx")


def test_export_failure_uses_the_export_code(tmp_path):
    scene(tmp_path)
    (tmp_path / "blocked").write_text("a file, not a folder", encoding="utf-8")
    with pytest.raises(ExportError) as exc:
        export_part(tmp_path / "blocked" / "part.fbx")
    assert exc.value.exit_code == 6


def test_export_keeps_machine_paths_out_of_both_files(tmp_path):
    from pipeline.blend_paths import machine_strings, private_strings_left
    from pipeline.fbx_paths import absolute_paths_left

    blend = scene(tmp_path)
    out = tmp_path / "export" / "part.fbx"
    export_part(out)
    private = machine_strings() + [str(tmp_path), tmp_path.as_posix()]
    assert private_strings_left(blend.read_bytes(), private) == []
    assert absolute_paths_left(out.read_bytes()) == []
    assert private_strings_left(out.read_bytes(), private) == []
    bpy.ops.wm.open_mainfile(filepath=str(blend))  # still opens
    assert bpy.data.objects.get("mk_part") is not None
