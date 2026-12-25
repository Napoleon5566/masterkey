"""Remove absolute paths from a binary FBX written by Blender.

Blender's FBX exporter stores the absolute path of the open .blend (and the export target)
as string properties, which would publish the build machine's folder layout.
`scrub_fbx_paths` rewrites every string property that holds an absolute path: a path inside
one of the given roots becomes relative to it (forward slashes); anything else keeps only its
file name. Node offsets and the footer padding are recomputed, so the result is a valid FBX.
Pure Python; no bpy needed.
"""
from __future__ import annotations

import os
import re
import struct
from collections.abc import Callable
from pathlib import Path, PurePosixPath, PureWindowsPath

HEADER = b"Kaydara FBX Binary  \x00\x1a\x00"
ABSOLUTE = re.compile(r"^(?:[A-Za-z]:[\\/]|\\\\|/)")
_NULL_LEN = 13  # null record for version < 7500 (32-bit offsets)
_FOOTER_HEAD = 16 + 4  # footer id and 4 zero bytes, then padding
_FOOTER_TAIL = 4 + 120 + 16  # version, zeros, magic
REPO_ROOT = Path(__file__).resolve().parents[2]

Rewrite = Callable[[str], str]


class FbxFormatError(ValueError):
    pass


def relative_to_roots(roots: list[str]) -> Rewrite:
    """A path inside one of the roots -> relative to it; any other absolute path -> file name."""
    prefixes = [r.replace("\\", "/").rstrip("/") + "/" for r in roots]

    def rewrite(path: str) -> str:
        if not ABSOLUTE.match(path):
            return path
        norm = path.replace("\\", "/")
        for prefix in prefixes:
            if norm.lower().startswith(prefix.lower()):
                return norm[len(prefix):]
        return PureWindowsPath(path).name if "\\" in path or path[1:2] == ":" else PurePosixPath(path).name

    return rewrite


def _props(b: bytes, p: int, count: int, rewrite: Rewrite | None, seen: list[str] | None) -> tuple[bytes, int]:
    """Copies `count` properties starting at b[p]; returns (bytes, end offset)."""
    out = bytearray()
    for _ in range(count):
        t = b[p:p + 1]
        p += 1
        if t in (b"S", b"R"):
            (n,) = struct.unpack_from("<I", b, p)
            raw = b[p + 4:p + 4 + n]
            p += 4 + n
            # strings like "name\x00\x01class" are object names, not file paths
            if t == b"S" and b"\x00" not in raw:
                try:
                    text = raw.decode("utf-8")
                except UnicodeDecodeError:
                    text = None
                if text is not None:
                    if seen is not None:
                        seen.append(text)
                    if rewrite is not None:
                        raw = rewrite(text).encode("utf-8")
            out += t + struct.pack("<I", len(raw)) + raw
            continue
        size = {b"Y": 2, b"C": 1, b"I": 4, b"F": 4, b"D": 8, b"L": 8}.get(t)
        if size is None:
            if t not in (b"f", b"d", b"l", b"i", b"b"):
                raise FbxFormatError(f"unknown property type {t!r} at {p - 1}")
            (n,) = struct.unpack_from("<I", b, p + 8)
            size = 12 + n
        out += t + b[p:p + size]
        p += size
    return bytes(out), p


def _node(b: bytes, off: int, base: int, rewrite: Rewrite | None, seen: list[str] | None) -> tuple[bytes | None, int]:
    """Copies the node at b[off] so that it starts at `base` in the output; None for the null record."""
    if off + _NULL_LEN > len(b):
        raise FbxFormatError(f"truncated node at {off}")
    end, nprops, plen, nlen = struct.unpack_from("<IIIB", b, off)
    if end == 0:
        return None, off + _NULL_LEN
    if end > len(b):
        raise FbxFormatError(f"node at {off} ends past the file")
    name = b[off + 13:off + 13 + nlen]
    props, p = _props(b, off + 13 + nlen, nprops, rewrite, seen)
    if p != off + 13 + nlen + plen:
        raise FbxFormatError(f"property list length mismatch in node {name!r} at {off}")
    head_len = 13 + nlen + len(props)
    children = bytearray()
    while p < end:
        child, p = _node(b, p, base + head_len + len(children), rewrite, seen)
        if child is None:
            children += b"\x00" * _NULL_LEN
            break
        children += child
    if p != end:
        raise FbxFormatError(f"node {name!r} at {off} ends at {p}, expected {end}")
    head = struct.pack("<IIIB", base + head_len + len(children), nprops, len(props), nlen) + name + props
    return head + bytes(children), end


def _copy(data: bytes, rewrite: Rewrite | None, seen: list[str] | None = None) -> bytes:
    if not data.startswith(HEADER):
        raise FbxFormatError("not a binary FBX")
    (version,) = struct.unpack_from("<I", data, 23)
    if version >= 7500:
        raise FbxFormatError(f"FBX version {version} (64-bit offsets) is not supported")
    out = bytearray(data[:27])
    p = 27
    while True:
        node, p = _node(data, p, len(out), rewrite, seen)
        if node is None:
            out += b"\x00" * _NULL_LEN
            break
        out += node
    tail = data[p:]
    if len(tail) < _FOOTER_HEAD + 1 + _FOOTER_TAIL:
        raise FbxFormatError("FBX footer is missing")
    out += tail[:_FOOTER_HEAD]
    out += b"\x00" * (((len(out) + 15) & ~15) - len(out) or 16)  # pad to 16 bytes (16 when aligned)
    out += tail[-_FOOTER_TAIL:]
    return bytes(out)


def scrub_fbx_paths(data: bytes, roots: list[str]) -> bytes:
    """The FBX with every absolute path made relative to `roots` (or reduced to its file name)."""
    return _copy(data, relative_to_roots(roots))


def string_values(data: bytes) -> list[str]:
    """Every plain string property (parsed, so binary arrays are never mistaken for text)."""
    seen: list[str] = []
    _copy(data, None, seen)
    return seen


def absolute_paths_left(data: bytes) -> list[str]:
    return sorted({v for v in string_values(data) if ABSOLUTE.match(v)})


def reserialise(data: bytes) -> bytes:
    """Parses and writes the file back unchanged; equals the input for a valid FBX."""
    return _copy(data, None)


def publish(tmp: Path, out: Path, roots: list[str] | None = None) -> list[str]:
    """Scrubs the exported file `tmp` and moves it to `out` atomically.

    Paths are made relative to the repository (and any extra roots). Raises FbxFormatError and
    leaves `out` untouched if the file cannot be parsed or still holds an absolute path.
    Returns the string properties that were rewritten (for the build report).
    """
    data = tmp.read_bytes()
    rewrite_roots = [str(REPO_ROOT), *(roots or [])]
    clean = scrub_fbx_paths(data, rewrite_roots)
    left = absolute_paths_left(clean)
    if left:
        raise FbxFormatError(f"absolute paths left in {out.name}: {left}")
    before, after = string_values(data), string_values(clean)
    changed = [a for a, b in zip(before, after) if a != b]
    tmp.write_bytes(clean)
    os.replace(tmp, out)
    return [relative_to_roots(rewrite_roots)(c) for c in changed]
