"""Remove machine paths from an uncompressed .blend file, in place.

Saving a .blend also saves the UI state, including the folder and file name last shown by a
file browser (FileSelectParams.dir / .file). On a fresh install that is the user's Documents
folder, so the build machine's user name would be published with the file.
`scrub_blend` parses the file's own struct catalogue (SDNA), clears those char arrays in every
FileSelectParams (also when embedded in FileAssetSelectParams), and then checks the whole file
for the given private strings. Only the cleared bytes change. A zstd-compressed .blend (the
default when saving from the Blender UI) is decompressed first and, if anything had to be
cleared, written back uncompressed, which Blender reads as well. Pure Python; no bpy needed
(zstandard for compressed files).
"""
from __future__ import annotations

import getpass
import re
import struct
from dataclasses import dataclass
from pathlib import Path

CLEARED_FIELDS = ("dir", "file")
PARAMS_STRUCT = "FileSelectParams"
_BLOCK_HEADER = 32  # "BLENDER17-01": code, sdna index, old pointer, length, count
_POINTER = 8


class BlendFormatError(ValueError):
    pass


@dataclass(frozen=True)
class _Field:
    type: str
    name: str
    offset: int
    size: int


def decompress(data: bytes) -> bytes:
    """The uncompressed .blend bytes (zstd is what Blender writes when compression is on)."""
    if data[:4] == b"\x28\xb5\x2f\xfd":
        try:
            import zstandard
        except ImportError as exc:
            raise BlendFormatError("compressed .blend and no zstandard module; save it with compression turned off") from exc
        return zstandard.ZstdDecompressor().stream_reader(data).read()
    if data[:2] == b"\x1f\x8b":
        import gzip
        return gzip.decompress(data)
    return data


def _blocks(b: bytes):
    if not b.startswith(b"BLENDER17-01"):
        raise BlendFormatError(f"unsupported .blend header {b[:17]!r}")
    p = 17
    while p + _BLOCK_HEADER <= len(b):
        code = b[p:p + 4]
        sdna, = struct.unpack_from("<i", b, p + 4)
        _old, length, count = struct.unpack_from("<qqq", b, p + 8)
        yield code, sdna, p + _BLOCK_HEADER, length, count
        if code == b"ENDB":
            return
        p += _BLOCK_HEADER + length
    raise BlendFormatError("no ENDB block")


def _catalogue(dna: bytes) -> tuple[list[str], list[int], list[tuple[int, list[tuple[int, int]]]]]:
    q = 4
    if dna[:4] != b"SDNA":
        raise BlendFormatError("DNA1 block without SDNA")

    def strings(tag: bytes) -> list[str]:
        nonlocal q
        if dna[q:q + 4] != tag:
            raise BlendFormatError(f"SDNA: expected {tag!r}")
        (n,) = struct.unpack_from("<i", dna, q + 4)
        q += 8
        out = []
        for _ in range(n):
            e = dna.index(b"\x00", q)
            out.append(dna[q:e].decode("ascii"))
            q = e + 1
        q = (q + 3) & ~3
        return out

    names = strings(b"NAME")
    types = strings(b"TYPE")
    if dna[q:q + 4] != b"TLEN":
        raise BlendFormatError("SDNA: expected TLEN")
    sizes = list(struct.unpack_from(f"<{len(types)}h", dna, q + 4))
    q = (q + 4 + 2 * len(types) + 3) & ~3
    if dna[q:q + 4] != b"STRC":
        raise BlendFormatError("SDNA: expected STRC")
    (count,) = struct.unpack_from("<i", dna, q + 4)
    q += 8
    structs = []
    for _ in range(count):
        t, nf = struct.unpack_from("<hh", dna, q)
        fields = [struct.unpack_from("<hh", dna, q + 4 + 4 * i) for i in range(nf)]
        q += 4 + 4 * nf
        structs.append((t, fields))
    return names, types, sizes, structs


def _layouts(dna: bytes) -> tuple[list[str], dict[str, list[_Field]]]:
    """Returns (struct name per SDNA index, field layout per struct name)."""
    names, types, sizes, structs = _catalogue(dna)
    by_name: dict[str, list[_Field]] = {}
    struct_names = []
    for t, fields in structs:
        off = 0
        layout = []
        for ft, fn in fields:
            name = names[fn]
            size = _POINTER if name.startswith(("*", "(*")) else sizes[ft]
            for dim in re.findall(r"\[(\d+)\]", name):
                size *= int(dim)
            layout.append(_Field(types[ft], name, off, size))
            off += size
        if off != sizes[t]:
            raise BlendFormatError(f"SDNA layout of {types[t]} is {off} bytes, expected {sizes[t]}")
        by_name[types[t]] = layout
        struct_names.append(types[t])
    return struct_names, by_name


def _cleared_ranges(struct: str, layouts: dict[str, list[_Field]], base: int = 0) -> list[tuple[int, int]]:
    """Byte ranges (relative to the struct start) of the cleared fields, also in nested structs."""
    out = []
    for f in layouts.get(struct, []):
        bare = re.sub(r"\[.*", "", f.name)
        if struct == PARAMS_STRUCT and f.type == "char" and bare in CLEARED_FIELDS:
            out.append((base + f.offset, f.size))
        elif f.type in layouts and not f.name.startswith(("*", "(*")) and "[" not in f.name:
            out += _cleared_ranges(f.type, layouts, base + f.offset)
    return out


def scrub_blend_bytes(data: bytes) -> tuple[bytes, int]:
    """Returns (data with the file-browser folders and file names cleared, number of fields that held text)."""
    blocks = list(_blocks(data))
    dna = next((data[s:s + n] for code, _i, s, n, _c in blocks if code == b"DNA1"), None)
    if dna is None:
        raise BlendFormatError("no DNA1 block")
    struct_names, layouts = _layouts(dna)
    out = bytearray(data)
    cleared = 0
    for code, sdna, start, length, count in blocks:
        if code in (b"DNA1", b"ENDB") or not 0 <= sdna < len(struct_names):
            continue
        name = struct_names[sdna]
        ranges = _cleared_ranges(name, layouts)
        if not ranges:
            continue
        size = length // max(count, 1)
        for k in range(count):
            for off, n in ranges:
                a = start + k * size + off
                if any(out[a:a + n]):
                    cleared += out[a] != 0
                    out[a:a + n] = b"\x00" * n
    return bytes(out), cleared


def private_strings_left(data: bytes, private: list[str]) -> list[str]:
    low = data.lower()
    return sorted({p for p in private if p and (p.lower().encode("utf-8") in low or p.lower().encode("utf-16-le") in low)})


def scrub_blend(path: Path, private: list[str]) -> int:
    """Clears the file-browser state in the .blend at `path` and checks it for `private` strings.

    Raises BlendFormatError (file unchanged) if the format is not supported or a private string
    is still present after clearing. Returns the number of fields that held text.
    """
    data = decompress(path.read_bytes())
    clean, cleared = scrub_blend_bytes(data)
    left = private_strings_left(clean, private)
    if left:
        raise BlendFormatError(f"{path.name} still contains {left} after clearing the file-browser state")
    if clean != data:
        path.write_bytes(clean)
    return cleared


def machine_strings() -> list[str]:
    """Strings of this machine that must not be published: home folder, repository path, user name."""
    repo = Path(__file__).resolve().parents[2]
    out = []
    for p in (Path.home().resolve(), repo):
        out += [str(p), p.as_posix()]
    user = getpass.getuser()
    if len(user) >= 4:  # very short names would match random binary data
        out.append(user)
    return out
