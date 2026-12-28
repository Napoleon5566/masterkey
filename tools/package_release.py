"""發佈打包（build-all 第 8 步）：組出 build/release/Masterkey-<version>-SPT4.1.3.zip 與 SHA256SUMS.txt。

  & .venv\\Scripts\\python.exe tools/package_release.py [--server-dir ..] [--client-dir ..] [--bundle-dir ..] [--out-dir ..]

打包前檢查：
- 版本：Directory.Build.props 的 MasterkeyVersion 與 server、client 程式常數相同。
- 文件：README.txt、CHANGELOG.md 第一段是支援版本聲明，緊接升級警告全文；救援三種依序、第 3 種含
  手動備份、五項副作用、改回 false 與不改回的風險，沒有「未驗證」；
  CHANGELOG 有這個版本；README、CHANGELOG 不出現遊戲品牌名稱。
打包後：tools/ci/check_release.py（不得含開發用 trace 外掛）、tools/ci/check_privacy.py（不得含開發電腦的路徑、帳號或 email）。
發佈包不含設定檔：server 第一次啟動時寫入預設值（MK-S013），解壓覆蓋更新時不會蓋掉玩家的設定。
結束碼：0 OK / 1 檢查不符 / 2 參數錯誤或檔案缺失。
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools" / "ci"))

import check_privacy  # noqa: E402
import check_release  # noqa: E402

SUPPORT = "僅支援 SPT 4.1.3（client 40743）。"
UPGRADE_WARNING = ("升級到其他 4.1.x 時，Masterkey 會警告並停用功能，但物品定義保留。升級 SPT 前，一律先在 4.1.3 執行移除模式。")
RESCUE_ORDER = ("還原 SPT 備份", "重新安裝 Masterkey", "removeModItemsFromProfile")
RESCUE_THIRD = ("手動複製整個", "(a)", "(b)", "(c)", "(d)", "(e)", "改回 false", "一定要改回")
BRAND = re.compile(r"tarkov", re.IGNORECASE)
SERVER_DIR = "SPT_Runtime/user/mods/Masterkey"
CLIENT_DIR = "BepInEx/plugins/Masterkey"
SERVER_FILES = ("Masterkey.Server.dll", "Masterkey.Core.dll")
CLIENT_FILES = ("Masterkey.Client.dll", "Masterkey.Logic.dll")
VERSION_CONSTANTS = {
    "server/Masterkey.Server/Metadata.cs": r'ModVersion\s*=\s*"([^"]+)"',
    "client/Masterkey.Client/MasterkeyPlugin.cs": r'\bVersion\s*=\s*"([^"]+)"',
}


class PackageError(Exception):
    pass


def props_version(root: Path) -> str:
    m = re.search(r"<MasterkeyVersion>([^<]+)</MasterkeyVersion>", (root / "Directory.Build.props").read_text(encoding="utf-8"))
    if not m:
        raise PackageError("Directory.Build.props has no MasterkeyVersion")
    return m.group(1).strip()


def version_problems(root: Path, version: str) -> list[str]:
    out = []
    for rel, pattern in VERSION_CONSTANTS.items():
        m = re.search(pattern, (root / rel).read_text(encoding="utf-8-sig"))
        found = m.group(1) if m else None
        if found != version:
            out.append(f"{rel}: version {found} differs from Directory.Build.props {version}")
    return out


def statement_problems(name: str, text: str) -> list[str]:
    """第一段（標題行之後）是支援版本聲明，緊接升級警告全文。"""
    paragraphs = [p.strip() for p in re.split(r"\n\s*\n", text.strip()) if p.strip()]
    first = paragraphs[1] if len(paragraphs) > 1 else ""  # 第 0 段是標題行
    if not first.startswith(SUPPORT):
        return [f"{name}: the first paragraph must start with the supported-version statement"]
    if not first.replace("**", "")[len(SUPPORT):].strip().startswith(UPGRADE_WARNING):
        return [f"{name}: the upgrade warning must follow the supported-version statement verbatim"]
    return []


def doc_problems(readme: str, changelog: str, version: str) -> list[str]:
    out = statement_problems("README.txt", readme) + statement_problems("CHANGELOG.md", changelog)
    positions = [readme.find(k) for k in RESCUE_ORDER]
    if -1 in positions or positions != sorted(positions):
        out.append("README.txt: the three rescue steps must appear in order")
    third = readme[readme.find(RESCUE_ORDER[2]):] if RESCUE_ORDER[2] in readme else ""
    for key in RESCUE_THIRD:
        if key not in third:
            out.append(f"README.txt: rescue step 3 is missing '{key}'")
    if "未驗證" in readme:
        out.append("README.txt: the 'unverified' mark must be gone before release")
    if f"## [{version}]" not in changelog:
        out.append(f"CHANGELOG.md: no section for {version}")
    for name, text in (("README.txt", readme), ("CHANGELOG.md", changelog)):
        if BRAND.search(text):
            out.append(f"{name}: must not use the game's brand name")
    return out


def stage(root: Path, server_dir: Path, client_dir: Path, bundle_dir: Path, version: str) -> dict[str, bytes]:
    """發佈包內容：{zip 內路徑: 內容}。"""
    files: dict[str, bytes] = {}

    def need(path: Path) -> bytes:
        if not path.is_file():
            raise PackageError(f"missing: {path}")
        return path.read_bytes()

    for name in SERVER_FILES:
        files[f"{SERVER_DIR}/{name}"] = need(server_dir / name)
    manifest = need(bundle_dir / "bundle-manifest.json")
    prefab = json.loads(manifest.decode("utf-8-sig"))["prefabPath"]
    files[f"{SERVER_DIR}/bundles/{prefab}"] = need(bundle_dir / Path(prefab).name)
    files[f"{SERVER_DIR}/bundles/bundle-manifest.json"] = manifest
    files[f"{SERVER_DIR}/bundles.json"] = need(bundle_dir / "bundles.json")
    files[f"{SERVER_DIR}/LICENSE"] = need(root / "LICENSE")
    files[f"{SERVER_DIR}/CHANGELOG.md"] = need(root / "CHANGELOG.md")
    files[f"{SERVER_DIR}/README.txt"] = need(root / "release" / "README.txt").decode("utf-8").replace("{version}", version).encode("utf-8")
    for name in CLIENT_FILES:
        files[f"{CLIENT_DIR}/{name}"] = need(client_dir / name)
    return files


def write_zip(files: dict[str, bytes], path: Path) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
        for name in sorted(files):
            info = zipfile.ZipInfo(name, date_time=(2026, 1, 1, 0, 0, 0))  # 固定時間：同樣內容得到同樣的 zip
            info.compress_type = zipfile.ZIP_DEFLATED
            z.writestr(info, files[name])


def sha(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def package(root: Path, server_dir: Path, client_dir: Path, bundle_dir: Path, out_dir: Path) -> Path:
    version = props_version(root)
    problems = version_problems(root, version)
    readme = (root / "release" / "README.txt").read_text(encoding="utf-8")
    changelog = (root / "CHANGELOG.md").read_text(encoding="utf-8")
    problems += doc_problems(readme.replace("{version}", version), changelog, version)
    if problems:
        raise PackageError("\n".join(problems))
    files = stage(root, server_dir, client_dir, bundle_dir, version)
    zip_path = out_dir / f"Masterkey-{version}-SPT4.1.3.zip"
    write_zip(files, zip_path)
    leaks = check_release.check(zip_path)
    privacy = check_privacy.check(root, [zip_path])
    leaks += [f"personal information: {h}" for h in privacy.hits]
    leaks += [f"cannot inspect: {u}" for u in privacy.unreadable]
    if leaks:
        zip_path.unlink()
        raise PackageError("\n".join(leaks))
    lines = [f"{sha(zip_path.read_bytes())}  {zip_path.name}"] + [f"{sha(files[n])}  {n}" for n in sorted(files)]
    (out_dir / "SHA256SUMS.txt").write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
    return zip_path


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="package_release")
    parser.add_argument("--root", type=Path, default=ROOT)
    parser.add_argument("--server-dir", type=Path, default=ROOT / "server" / "Masterkey.Server" / "bin" / "Release" / "net10.0")
    parser.add_argument("--client-dir", type=Path, default=ROOT / "client" / "Masterkey.Client" / "bin" / "Release" / "netstandard2.1")
    parser.add_argument("--bundle-dir", type=Path, default=ROOT / "build" / "bundles")
    parser.add_argument("--out-dir", type=Path, default=ROOT / "build" / "release")
    args = parser.parse_args(argv)
    try:
        path = package(args.root, args.server_dir, args.client_dir, args.bundle_dir, args.out_dir)
    except PackageError as e:
        for line in str(e).splitlines():
            print(f"[package] {'ERROR' if line.startswith('missing') else 'FAIL'} {line}")
        return 2 if str(e).startswith("missing") or "MasterkeyVersion" in str(e) else 1
    except OSError as e:
        print(f"[package] ERROR {e}")
        return 2
    print(f"[package] OK {path} ({path.stat().st_size} bytes), SHA256SUMS.txt written")
    return 0


if __name__ == "__main__":
    sys.exit(main())
