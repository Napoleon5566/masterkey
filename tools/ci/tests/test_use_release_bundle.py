import hashlib
import json
import sys
import zipfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "assets"))
import use_release_bundle as urb  # noqa: E402

MOD = "SPT_Runtime/user/mods/Masterkey"
PREFAB = "assets/content/weapons/masterkey/masterkey_underbarrel.bundle"


def make_release(tmp: Path, drop: str | None = None, bad_hash: bool = False) -> Path:
    files = {
        f"{MOD}/bundles/{PREFAB}": b"bundle-bytes",
        f"{MOD}/bundles/bundle-manifest.json": json.dumps({"prefabPath": PREFAB}).encode(),
        f"{MOD}/bundles.json": b'{"manifest": []}',
        f"{MOD}/Masterkey.Server.dll": b"dll",
    }
    zip_path = tmp / "Masterkey-9.9.9-SPT5.0.0.zip"
    with zipfile.ZipFile(zip_path, "w") as z:
        for name, data in files.items():
            if name != drop:
                z.writestr(name, data)
    lines = [f"{hashlib.sha256(b'zip').hexdigest()}  {zip_path.name}"]
    for name, data in files.items():
        digest = hashlib.sha256(b"other" if bad_hash and name.endswith(".bundle") else data).hexdigest()
        lines.append(f"{digest}  {name}")
    (tmp / "SHA256SUMS.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
    return zip_path


def test_extracts_the_three_files_flat(tmp_path):
    zip_path = make_release(tmp_path)
    out = tmp_path / "bundles"
    assert urb.main(["--zip", str(zip_path), "--out", str(out)]) == urb.EXIT_OK
    assert sorted(p.name for p in out.iterdir()) == ["bundle-manifest.json", "bundles.json", "masterkey_underbarrel.bundle"]
    assert (out / "masterkey_underbarrel.bundle").read_bytes() == b"bundle-bytes"


def test_hash_mismatch_writes_nothing(tmp_path):
    zip_path = make_release(tmp_path, bad_hash=True)
    out = tmp_path / "bundles"
    assert urb.main(["--zip", str(zip_path), "--out", str(out)]) == urb.EXIT_HASH
    assert not out.exists()


def test_missing_bundle_in_zip(tmp_path):
    zip_path = make_release(tmp_path, drop=f"{MOD}/bundles/{PREFAB}")
    assert urb.main(["--zip", str(zip_path), "--out", str(tmp_path / "bundles")]) == urb.EXIT_MISSING


def test_existing_bundle_needs_force(tmp_path):
    zip_path = make_release(tmp_path)
    out = tmp_path / "bundles"
    out.mkdir()
    (out / "masterkey_underbarrel.bundle").write_bytes(b"old")
    assert urb.main(["--zip", str(zip_path), "--out", str(out)]) == urb.EXIT_ARGS
    assert (out / "masterkey_underbarrel.bundle").read_bytes() == b"old"
    assert urb.main(["--zip", str(zip_path), "--out", str(out), "--force"]) == urb.EXIT_OK
    assert (out / "masterkey_underbarrel.bundle").read_bytes() == b"bundle-bytes"


def test_works_without_sums_file(tmp_path):
    zip_path = make_release(tmp_path)
    (tmp_path / "SHA256SUMS.txt").unlink()
    assert urb.main(["--zip", str(zip_path), "--out", str(tmp_path / "bundles")]) == urb.EXIT_OK


def test_missing_zip(tmp_path):
    assert urb.main(["--zip", str(tmp_path / "none.zip")]) == urb.EXIT_ARGS
