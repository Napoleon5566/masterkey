"""blend_paths on the committed authored .blend files (pure Python).

Test paths are joined at run time so that this file itself never looks like a home folder path.
"""
from pathlib import Path

import pytest

from pipeline import blend_paths as bp

REPO = Path(__file__).resolve().parents[2]
BLEND = REPO / "art" / "authored" / "forend.blend"
HOME = "".join(("Q:", "\\Us", "ers\\zed"))
DOCS = HOME + "\\Documents"


def _with_folder(data: bytes, folder: str) -> bytes:
    """Writes `folder` into every FileSelectParams.dir, as Blender does when it saves the UI state."""
    blocks = list(bp._blocks(data))
    dna = next(data[s:s + n] for code, _i, s, n, _c in blocks if code == b"DNA1")
    names, layouts = bp._layouts(dna)
    out = bytearray(data)
    for code, sdna, start, length, count in blocks:
        if code == b"DATA" and 0 <= sdna < len(names):
            for off, _n in bp._cleared_ranges(names[sdna], layouts)[:1]:
                out[start + off:start + off + len(folder)] = folder.encode()
    return bytes(out)


def test_file_browser_folder_is_cleared_and_nothing_else_changes():
    data = BLEND.read_bytes()
    baseline, _ = bp.scrub_blend_bytes(data)
    dirty = _with_folder(data, DOCS)
    assert dirty != data
    clean, cleared = bp.scrub_blend_bytes(dirty)
    assert cleared >= 1
    assert clean == baseline


def test_scrub_blend_checks_for_private_strings(tmp_path):
    path = tmp_path / "part.blend"
    path.write_bytes(_with_folder(BLEND.read_bytes(), DOCS))
    assert bp.scrub_blend(path, [HOME]) >= 1
    assert bp.private_strings_left(path.read_bytes(), [HOME]) == []
    # a private string outside the file-browser state is reported and the file is left as it is
    data = path.read_bytes()
    data = data.replace(b"mk_forend", b"zed_forend"[:9], 1)
    path.write_bytes(data)
    with pytest.raises(bp.BlendFormatError, match="zed_fore"):
        bp.scrub_blend(path, ["zed_fore"])
    assert path.read_bytes() == data


def test_compressed_blend_is_read_and_left_alone_when_clean(tmp_path):
    pytest.importorskip("zstandard")
    path = tmp_path / "c.blend"
    data = (REPO / "art" / "authored" / "anim" / "masterkey_actions.blend").read_bytes()
    path.write_bytes(data)
    bp.scrub_blend(path, [HOME])
    assert path.read_bytes() == data  # nothing to clear: the compressed file is not rewritten


def test_compressed_dirty_blend_is_written_back_uncompressed(tmp_path):
    zstandard = pytest.importorskip("zstandard")
    path = tmp_path / "c.blend"
    path.write_bytes(zstandard.ZstdCompressor().compress(_with_folder(BLEND.read_bytes(), DOCS)))
    assert bp.scrub_blend(path, [HOME]) >= 1
    assert path.read_bytes().startswith(b"BLENDER17-01")
    assert bp.private_strings_left(path.read_bytes(), [HOME]) == []
