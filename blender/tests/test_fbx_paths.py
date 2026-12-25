"""fbx_paths on the committed authored FBX files (pure Python)."""
from pathlib import Path

import pytest

from pipeline import fbx_paths as fp

REPO = Path(__file__).resolve().parents[2]
FBX = REPO / "art" / "authored" / "export" / "forend.fbx"


def test_reserialise_is_byte_identical():
    data = FBX.read_bytes()
    assert fp.reserialise(data) == data


def test_paths_inside_the_root_become_relative_and_the_file_stays_valid():
    data = FBX.read_bytes()
    root = "Q:/work/some/checkout"
    dirty = fp._copy(data, lambda s: root + "/" + s if s.endswith(".blend") else s)  # longer strings, new offsets
    assert any(v.startswith(root) for v in fp.string_values(dirty))
    clean = fp.scrub_fbx_paths(dirty, [root.replace("/", "\\")])
    assert fp.absolute_paths_left(clean) == []
    assert fp.reserialise(clean) == clean
    original = next(v for v in fp.string_values(data) if v.endswith(".blend"))
    assert original.replace("\\", "/") in fp.string_values(clean)


def test_paths_outside_the_roots_keep_only_the_file_name():
    data = fp._copy(FBX.read_bytes(), lambda s: "Q:\\elsewhere\\dir\\x.blend" if s.endswith(".blend") else s)
    clean = fp.scrub_fbx_paths(data, ["Q:\\work"])
    assert "x.blend" in fp.string_values(clean) and fp.absolute_paths_left(clean) == []


def test_publish_refuses_a_broken_file(tmp_path):
    tmp, out = tmp_path / "a.partial.fbx", tmp_path / "a.fbx"
    tmp.write_bytes(FBX.read_bytes()[:500])
    with pytest.raises(fp.FbxFormatError):
        fp.publish(tmp, out)
    assert not out.exists()


def test_publish_writes_a_clean_file(tmp_path):
    tmp, out = tmp_path / "a.partial.fbx", tmp_path / "a.fbx"
    tmp.write_bytes(fp._copy(FBX.read_bytes(), lambda s: str(fp.REPO_ROOT / s) if s.endswith(".blend") else s))
    changed = fp.publish(tmp, out)
    assert any(c.endswith("forend.blend") and not fp.ABSOLUTE.match(c) for c in changed)
    assert fp.absolute_paths_left(out.read_bytes()) == [] and not tmp.exists()
