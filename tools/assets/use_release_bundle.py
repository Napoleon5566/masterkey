"""從發佈包取出 asset bundle，放到 build/bundles/，讓只改程式的人不必建置模型。

發佈包的 SPT_Runtime/user/mods/Masterkey/ 內含 bundle、bundles/bundle-manifest.json 與 bundles.json，
正好是 install-masterkey.ps1、package_release.py 與 build-all.ps1 -SkipAssets 讀取的三個檔案。
發佈包旁有 SHA256SUMS.txt 時逐檔比對（可用 --sums 指定）。
請使用與程式碼同一版本的發佈包：bundle 的 prefab 路徑與物品設定要和 server 程式一致。

結束碼：0 OK / 2 參數錯誤、找不到 zip、輸出目錄已有 bundle（未加 --force）/
        50 zip 缺少需要的檔案 / 51 SHA256 與 SHA256SUMS.txt 不符（不寫輸出）。

用法（repo 根目錄）：
  & .venv\\Scripts\\python.exe tools/assets/use_release_bundle.py --zip <Masterkey-x.y.z-SPTa.b.c.zip>
"""
from __future__ import annotations

import argparse
import hashlib
import json
import sys
import zipfile
from pathlib import Path, PurePosixPath

EXIT_OK, EXIT_ARGS, EXIT_MISSING, EXIT_HASH = 0, 2, 50, 51
REPO = Path(__file__).resolve().parents[2]
MOD_DIR = PurePosixPath("SPT_Runtime/user/mods/Masterkey")
MANIFEST = MOD_DIR / "bundles" / "bundle-manifest.json"
BUNDLES_JSON = MOD_DIR / "bundles.json"


def read_sums(path: Path) -> dict[str, str]:
    sums = {}
    for line in path.read_text(encoding="utf-8").splitlines():
        digest, _, name = line.partition("  ")
        if name:
            sums[name.strip()] = digest.strip().lower()
    return sums


def extract(zip_path: Path, out_dir: Path, sums: dict[str, str] | None, force: bool) -> list[Path]:
    """取出三個檔案；所有檢查通過後才寫入。回傳寫入的路徑。"""
    with zipfile.ZipFile(zip_path) as z:
        names = set(z.namelist())
        for need in (MANIFEST, BUNDLES_JSON):
            if str(need) not in names:
                raise LookupError(f"{need} not in {zip_path.name}")
        manifest = z.read(str(MANIFEST))
        prefab = json.loads(manifest.decode("utf-8"))["prefabPath"]
        bundle_entry = MOD_DIR / "bundles" / PurePosixPath(prefab)
        if str(bundle_entry) not in names:
            raise LookupError(f"{bundle_entry} not in {zip_path.name}")
        files = {
            bundle_entry: z.read(str(bundle_entry)),
            MANIFEST: manifest,
            BUNDLES_JSON: z.read(str(BUNDLES_JSON)),
        }
    if sums is not None:
        for entry, data in files.items():
            expected = sums.get(str(entry))
            if expected is None or hashlib.sha256(data).hexdigest() != expected:
                raise ValueError(f"sha256 mismatch: {entry}")
    targets = {entry: out_dir / entry.name for entry in files}
    existing = targets[bundle_entry]
    if existing.exists() and not force:
        raise FileExistsError(f"{existing} exists; use --force to replace it")
    out_dir.mkdir(parents=True, exist_ok=True)
    for entry, data in files.items():
        targets[entry].write_bytes(data)
    return list(targets.values())


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--zip", type=Path, required=True, help="release zip")
    parser.add_argument("--sums", type=Path, help="SHA256SUMS.txt (default: next to the zip, if present)")
    parser.add_argument("--out", type=Path, default=REPO / "build" / "bundles")
    parser.add_argument("--force", action="store_true", help="replace an existing bundle in --out")
    args = parser.parse_args(argv)
    if not args.zip.is_file():
        print(f"[release-bundle] zip not found: {args.zip}", file=sys.stderr)
        return EXIT_ARGS
    sums_path = args.sums or args.zip.with_name("SHA256SUMS.txt")
    if args.sums and not sums_path.is_file():
        print(f"[release-bundle] SHA256SUMS.txt not found: {sums_path}", file=sys.stderr)
        return EXIT_ARGS
    sums = read_sums(sums_path) if sums_path.is_file() else None
    try:
        written = extract(args.zip, args.out, sums, args.force)
    except FileExistsError as e:
        print(f"[release-bundle] {e}", file=sys.stderr)
        return EXIT_ARGS
    except (LookupError, KeyError, zipfile.BadZipFile) as e:
        print(f"[release-bundle] {e}", file=sys.stderr)
        return EXIT_MISSING
    except ValueError as e:
        print(f"[release-bundle] {e}", file=sys.stderr)
        return EXIT_HASH
    checked = "checked against SHA256SUMS.txt" if sums is not None else "no SHA256SUMS.txt, not checked"
    print(f"[release-bundle] OK {len(written)} files in {args.out} ({checked})")
    return EXIT_OK


if __name__ == "__main__":
    sys.exit(main())
