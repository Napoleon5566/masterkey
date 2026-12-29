"""發佈打包（build-all 第 8 步）：組出 build/release/Masterkey-<version>-SPT4.1.x.zip 與 SHA256SUMS.txt。

  & .venv\\Scripts\\python.exe tools/package_release.py [--server-dir ..] [--client-dir ..] [--bundle-dir ..] [--out-dir ..]

打包前檢查：
- 版本：Directory.Build.props 的 MasterkeyVersion 與 server、client 程式常數相同。
- SPT 參考：server DLL 參考的 SPTarkov.* 組件版本不高於支援範圍的下限（SPT 會拒絕參考較新版本的模組）。
- GUID：server 與 client 宣告同一個 GUID（mod 發佈站會比對兩者與登記的 GUID）。
- 文件：README.txt（繁中）與 CHANGELOG.md（英文）第一段是版本確認與測試範圍的聲明；README 的移除段落依序是正常移除、直接刪除，
  不出現沒有測試過的救援方式、不存在的 SPT 版本與「未驗證」；CHANGELOG 有這個版本；README、CHANGELOG 不出現遊戲品牌名稱。
打包後：tools/ci/check_release.py（不得含開發用 trace 外掛）、tools/ci/check_privacy.py（不得含開發電腦的路徑、帳號或 email）。
發佈包不含設定檔：server 第一次啟動時寫入預設值（MK-S013），解壓覆蓋更新時不會蓋掉玩家的設定。
結束碼：0 OK / 1 檢查不符 / 2 參數錯誤或檔案缺失。
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import subprocess
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools" / "ci"))

import check_privacy  # noqa: E402
import check_release  # noqa: E402

SUPPORT = "Masterkey 1.1.1 的版本確認接受 SPT 4.1.3～4.1.7。1.1.0 在 SPT 4.1.7 做過遊戲內測試；1.1.1 還沒有在任何 SPT 版本做過遊戲內測試，不保證能正常運作。"
SUPPORT_EN = ("The version checks of Masterkey 1.1.1 accept SPT 4.1.3 to 4.1.7. 1.1.0 was tested in game on SPT 4.1.7; "
              "1.1.1 has not been tested in game on any SPT version and is not guaranteed to work properly.")
REMOVAL_ORDER = ("正常移除（建議）", "直接刪除時")
OBSOLETE = ("removeModItemsFromProfile", "purgeDisabledModdedContent", "4.2")
BRAND = re.compile(r"tarkov", re.IGNORECASE)
SERVER_DIR = "SPT_Runtime/user/mods/Masterkey"
CLIENT_DIR = "BepInEx/plugins/Masterkey"
SERVER_FILES = ("Masterkey.Server.dll", "Masterkey.Core.dll")
CLIENT_FILES = ("Masterkey.Client.dll", "Masterkey.Logic.dll")
VERSION_CONSTANTS = {
    "server/Masterkey.Server/Metadata.cs": r'ModVersion\s*=\s*"([^"]+)"',
    "client/Masterkey.Client/MasterkeyPlugin.cs": r'\bVersion\s*=\s*"([^"]+)"',
}
GUID_CONSTANTS = {
    "server/Masterkey.Server/Metadata.cs": r'\bGuid\s*=\s*"([^"]+)"',
    "client/Masterkey.Client/MasterkeyPlugin.cs": r'\bGuid\s*=\s*"([^"]+)"',
}
SPT_RANGE_FILE = "server/Masterkey.Core/Versioning/SptVersionCheck.cs"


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


def guid_problems(root: Path) -> list[str]:
    found = {}
    for rel, pattern in GUID_CONSTANTS.items():
        m = re.search(pattern, (root / rel).read_text(encoding="utf-8-sig"))
        found[rel] = m.group(1) if m else None
    if None in found.values():
        return [f"{rel}: no GUID constant" for rel, guid in found.items() if guid is None]
    if len(set(found.values())) != 1:
        return ["server and client GUIDs differ: " + ", ".join(f"{rel} {guid}" for rel, guid in found.items())]
    return []


def spt_references(dll: Path) -> dict[str, tuple[int, ...]]:
    """DLL 參考的 SPTarkov.* 組件與版本。用 Windows PowerShell 讀組件 metadata，不執行 DLL 的程式。"""
    script = ("$ErrorActionPreference='Stop'; [Reflection.Assembly]::ReflectionOnlyLoad([IO.File]::ReadAllBytes($env:MK_DLL)).GetReferencedAssemblies()"
              " | ForEach-Object { $_.Name + ' ' + $_.Version }")
    r = subprocess.run(["powershell", "-NoProfile", "-NonInteractive", "-Command", script],
                       env={**os.environ, "MK_DLL": str(dll.resolve())}, capture_output=True, text=True, errors="replace")
    if r.returncode != 0:
        raise PackageError(f"cannot read the references of {dll.name}: {r.stderr.strip()}")
    pairs = (line.split() for line in r.stdout.splitlines() if line.startswith("SPTarkov."))
    return {name: tuple(int(x) for x in version.split(".")) for name, version in pairs}


def reference_problems(root: Path, references: dict[str, tuple[int, ...]]) -> list[str]:
    m = re.search(r'MinSupported\s*=\s*"([^"]+)"', (root / SPT_RANGE_FILE).read_text(encoding="utf-8-sig"))
    if not m:
        return [f"{SPT_RANGE_FILE}: no MinSupported constant"]
    if "SPTarkov.Server.Core" not in references:
        return ["Masterkey.Server.dll: no reference to SPTarkov.Server.Core found"]
    lowest = tuple(int(x) for x in m.group(1).split("."))
    return [f"Masterkey.Server.dll: built against {name} {'.'.join(map(str, v))}, newer than the lowest supported SPT {m.group(1)}"
            for name, v in sorted(references.items()) if v[:3] > lowest]


def statement_problems(name: str, text: str, support: str = SUPPORT) -> list[str]:
    """第一段（標題行之後）以版本確認與測試範圍的聲明開頭。"""
    paragraphs = [p.strip() for p in re.split(r"\n\s*\n", text.strip()) if p.strip()]
    first = paragraphs[1] if len(paragraphs) > 1 else ""  # 第 0 段是標題行
    if not first.startswith(support):
        return [f"{name}: the first paragraph must start with the supported-version statement"]
    return []


def doc_problems(readme: str, changelog: str, version: str) -> list[str]:
    out = statement_problems("README.txt", readme) + statement_problems("CHANGELOG.md", changelog, SUPPORT_EN)
    positions = [readme.find(k) for k in REMOVAL_ORDER]
    if -1 in positions or positions != sorted(positions):
        out.append("README.txt: normal removal and direct deletion must appear in order")
    for key in OBSOLETE:
        for name, text in (("README.txt", readme), ("CHANGELOG.md", changelog)):
            if key in text:
                out.append(f"{name}: '{key}' must not appear")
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
    problems = version_problems(root, version) + guid_problems(root)
    readme = (root / "release" / "README.txt").read_text(encoding="utf-8")
    changelog = (root / "CHANGELOG.md").read_text(encoding="utf-8")
    problems += doc_problems(readme.replace("{version}", version), changelog, version)
    if problems:
        raise PackageError("\n".join(problems))
    files = stage(root, server_dir, client_dir, bundle_dir, version)
    problems = reference_problems(root, spt_references(server_dir / "Masterkey.Server.dll"))
    if problems:
        raise PackageError("\n".join(problems))
    zip_path = out_dir / f"Masterkey-{version}-SPT4.1.x.zip"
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
