"""tools/package_release.py 的測試（合成資料）。"""
from __future__ import annotations

import importlib.util
import json
import shutil
import zipfile
from pathlib import Path

import pytest

REPO = Path(__file__).resolve().parents[3]
_SPEC = importlib.util.spec_from_file_location("package_release", REPO / "tools" / "package_release.py")
pr = importlib.util.module_from_spec(_SPEC)
_SPEC.loader.exec_module(pr)

README = (REPO / "release" / "README.txt").read_text(encoding="utf-8").replace("{version}", "1.1.0")
CHANGELOG = (REPO / "CHANGELOG.md").read_text(encoding="utf-8")
READ_REFERENCES = pr.spt_references


@pytest.fixture(autouse=True)
def references(monkeypatch):
    """合成的 DLL 不是真的組件；預設當成參考 4.1.0。"""
    refs = {"SPTarkov.Server.Core": (4, 1, 0, 0), "SPTarkov.DI": (4, 1, 0, 0)}
    monkeypatch.setattr(pr, "spt_references", lambda dll: refs)
    return refs


def fake_repo(tmp_path: Path, version: str = "1.1.0", plugin: str = "1.1.0", client_guid: str = "com.example.mod") -> Path:
    root = tmp_path / "repo"
    (root / "release").mkdir(parents=True)
    (root / "server" / "Masterkey.Server").mkdir(parents=True)
    (root / "client" / "Masterkey.Client").mkdir(parents=True)
    (root / "Directory.Build.props").write_text(f"<Project><PropertyGroup><MasterkeyVersion>{version}</MasterkeyVersion></PropertyGroup></Project>", encoding="utf-8")
    (root / "server" / "Masterkey.Server" / "Metadata.cs").write_text(f'public const string ModVersion = "{version}";\npublic const string Guid = "com.example.mod";', encoding="utf-8")
    (root / "client" / "Masterkey.Client" / "MasterkeyPlugin.cs").write_text(f'public const string Guid = "{client_guid}";\npublic const string SptCoreGuid = "com.example.core";\npublic const string Version = "{plugin}";', encoding="utf-8")
    (root / pr.SPT_RANGE_FILE).parent.mkdir(parents=True)
    shutil.copy(REPO / pr.SPT_RANGE_FILE, root / pr.SPT_RANGE_FILE)
    shutil.copy(REPO / "release" / "README.txt", root / "release" / "README.txt")
    shutil.copy(REPO / "CHANGELOG.md", root / "CHANGELOG.md")
    shutil.copy(REPO / "LICENSE", root / "LICENSE")
    return root


def fake_builds(tmp_path: Path, client_extra: dict[str, bytes] | None = None) -> tuple[Path, Path, Path]:
    server, client, bundles = tmp_path / "s", tmp_path / "c", tmp_path / "b"
    for d in (server, client, bundles):
        d.mkdir()
    for n in pr.SERVER_FILES:
        (server / n).write_bytes(b"server " + n.encode())
    for n in pr.CLIENT_FILES:
        (client / n).write_bytes(b"client " + n.encode())
    for n, data in (client_extra or {}).items():
        (client / n).write_bytes(data)
    (bundles / "bundle-manifest.json").write_text(json.dumps({"prefabPath": "assets/content/weapons/masterkey/masterkey_underbarrel.bundle"}), encoding="utf-8")
    (bundles / "masterkey_underbarrel.bundle").write_bytes(b"bundle")
    (bundles / "bundles.json").write_text("{}", encoding="utf-8")
    return server, client, bundles


def test_repo_docs_pass_the_release_checks():
    assert pr.doc_problems(README, CHANGELOG, pr.props_version(REPO)) == []
    assert pr.version_problems(REPO, pr.props_version(REPO)) == []
    assert pr.guid_problems(REPO) == []


def test_server_and_client_must_share_the_guid(tmp_path):
    root = fake_repo(tmp_path, client_guid="com.example.other")
    try:
        pr.package(root, *fake_builds(tmp_path), tmp_path / "out")
    except pr.PackageError as e:
        assert "GUIDs differ" in str(e) and "com.example.other" in str(e)
    else:
        raise AssertionError("expected PackageError")
    assert not (tmp_path / "out").exists() or not any((tmp_path / "out").iterdir())


def test_package_layout_and_sums(tmp_path):
    root = fake_repo(tmp_path)
    out = tmp_path / "out"
    path = pr.package(root, *fake_builds(tmp_path), out)
    assert path.name == "Masterkey-1.1.0-SPT4.1.x.zip"
    names = set(zipfile.ZipFile(path).namelist())
    assert names == {
        "SPT_Runtime/user/mods/Masterkey/Masterkey.Server.dll", "SPT_Runtime/user/mods/Masterkey/Masterkey.Core.dll",
        "SPT_Runtime/user/mods/Masterkey/bundles/assets/content/weapons/masterkey/masterkey_underbarrel.bundle",
        "SPT_Runtime/user/mods/Masterkey/bundles/bundle-manifest.json", "SPT_Runtime/user/mods/Masterkey/bundles.json",
        "SPT_Runtime/user/mods/Masterkey/LICENSE", "SPT_Runtime/user/mods/Masterkey/CHANGELOG.md", "SPT_Runtime/user/mods/Masterkey/README.txt",
        "BepInEx/plugins/Masterkey/Masterkey.Client.dll", "BepInEx/plugins/Masterkey/Masterkey.Logic.dll",
    }
    assert not any("config" in n for n in names)  # 設定檔由 server 第一次啟動寫入
    readme = zipfile.ZipFile(path).read("SPT_Runtime/user/mods/Masterkey/README.txt").decode("utf-8")
    assert "{version}" not in readme and "1.1.0" in readme
    sums = (out / "SHA256SUMS.txt").read_text(encoding="utf-8").splitlines()
    assert sums[0].endswith(path.name) and len(sums) == 1 + len(names)
    (tmp_path / "x").mkdir()
    again = pr.package(root, *fake_builds(tmp_path / "x"), tmp_path / "out2")
    assert again.read_bytes() == path.read_bytes()  # 同樣內容得到同樣的 zip


def test_version_mismatch_fails(tmp_path):
    root = fake_repo(tmp_path, plugin="0.9.0")
    try:
        pr.package(root, *fake_builds(tmp_path), tmp_path / "out")
        raise AssertionError("expected PackageError")
    except pr.PackageError as e:
        assert "MasterkeyPlugin.cs" in str(e)


def test_readme_needs_the_statement_first():
    moved = README.replace(pr.SUPPORT, "", 1)
    assert any(p.startswith("README.txt") and "supported-version" in p for p in pr.doc_problems(moved, CHANGELOG, "1.1.0"))


def test_removal_order_obsolete_rescue_unverified_mark_and_brand():
    swapped = README.replace("正常移除（建議）", "TMP").replace("直接刪除時", "正常移除（建議）").replace("TMP", "直接刪除時")
    assert any("in order" in p for p in pr.doc_problems(swapped, CHANGELOG, "1.1.0"))
    assert any("purgeDisabledModdedContent" in p for p in pr.doc_problems(README + "\npurgeDisabledModdedContent\n", CHANGELOG, "1.1.0"))
    assert any(p.startswith("CHANGELOG.md") and "4.2" in p for p in pr.doc_problems(README, CHANGELOG + "\nFrom 4.2 on\n", "1.1.0"))
    assert any("removeModItemsFromProfile" in p for p in pr.doc_problems(README + "\nremoveModItemsFromProfile\n", CHANGELOG, "1.1.0"))
    assert any("unverified" in p for p in pr.doc_problems(README + "\n未驗證\n", CHANGELOG, "1.1.0"))
    assert any("brand" in p for p in pr.doc_problems(README + "\nEscape from TARKOV\n", CHANGELOG, "1.1.0"))
    assert any("CHANGELOG" in p for p in pr.doc_problems(README, CHANGELOG, "2.0.0"))


def test_trace_plugin_in_the_package_fails(tmp_path):
    root = fake_repo(tmp_path)
    server, client, bundles = fake_builds(tmp_path)
    (client / "Masterkey.Client.dll").write_bytes(b"... local.masterkey.devtrace ...")
    out = tmp_path / "out"
    try:
        pr.package(root, server, client, bundles, out)
        raise AssertionError("expected PackageError")
    except pr.PackageError as e:
        assert "devtrace" in str(e)
    assert not any(out.glob("*.zip"))  # 不合格的 zip 不留下


def test_changelog_needs_the_statement_first():
    moved = CHANGELOG.replace(pr.SUPPORT_EN, "", 1)
    assert any(p.startswith("CHANGELOG.md") and "supported-version" in p for p in pr.doc_problems(README, moved, "1.1.0"))


def test_server_built_against_a_newer_spt_fails(tmp_path, references):
    references["SPTarkov.Server.Core"] = (4, 1, 7, 0)
    with pytest.raises(pr.PackageError, match="SPTarkov.Server.Core 4.1.7.0, newer than the lowest supported SPT 4.1.3"):
        pr.package(fake_repo(tmp_path), *fake_builds(tmp_path), tmp_path / "out")
    assert not (tmp_path / "out").exists()


def test_reference_limits():
    core = "SPTarkov.Server.Core"
    assert pr.reference_problems(REPO, {core: (4, 1, 3, 0)}) == []
    assert len(pr.reference_problems(REPO, {core: (4, 1, 0, 0), "SPTarkov.DI": (4, 1, 4, 0)})) == 1
    assert pr.reference_problems(REPO, {}) == ["Masterkey.Server.dll: no reference to SPTarkov.Server.Core found"]


def test_unreadable_dll_fails(tmp_path):
    bad = tmp_path / "bad.dll"
    bad.write_bytes(b"not an assembly")
    with pytest.raises(pr.PackageError, match="cannot read the references"):
        READ_REFERENCES(bad)
