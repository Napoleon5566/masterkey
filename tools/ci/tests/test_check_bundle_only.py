"""check_bundle_only.py 的測試，只用 tmp_path。"""
from __future__ import annotations

import importlib.util
import sys
from pathlib import Path

import pytest

_SPEC = importlib.util.spec_from_file_location("check_bundle_only", Path(__file__).resolve().parents[1] / "check_bundle_only.py")
chk = importlib.util.module_from_spec(_SPEC)
sys.modules["check_bundle_only"] = chk
_SPEC.loader.exec_module(chk)


def write(root: Path, rel: str, text: str = "x") -> None:
    path = root / rel
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")


def run(root: Path, *extra) -> int:
    return chk.main(["--root", str(root), *[str(e) for e in extra]])


def test_repo_passes():
    assert chk.scan_sources(Path(__file__).resolve().parents[3]) == []


@pytest.mark.parametrize("rel, text", [
    ("unity/Assets/Editor/CI.cs", "BuildPipeline.BuildPlayer(options);"),
    ("unity/Assets/Editor/CI.cs", "var o = new BuildPlayerOptions();"),
    ("tools/unity/build.ps1", "& $unity -batchmode -buildWindows64Player out.exe"),
])
def test_player_build_call_fails(tmp_path, rel, text, capsys):
    write(tmp_path, rel, text)
    assert run(tmp_path) == 1
    assert "player build call" in capsys.readouterr().out


def test_bundle_build_is_allowed(tmp_path):
    write(tmp_path, "unity/Assets/Editor/CI.cs", "BuildPipeline.BuildAssetBundles(path, options, target);")
    assert run(tmp_path) == 0


def test_generated_unity_folders_are_skipped(tmp_path):
    write(tmp_path, "unity/Library/PackageCache/x.cs", "BuildPlayer")
    assert run(tmp_path) == 0


@pytest.mark.parametrize("rel", ["out/Masterkey.exe", "out/UnityPlayer.dll", "out/Game_Data/level0"])
def test_player_output_fails(tmp_path, rel):
    write(tmp_path, rel)
    assert run(tmp_path, "--output", tmp_path / "out") == 1


def test_bundle_output_passes(tmp_path):
    write(tmp_path, "out/masterkey_underbarrel.bundle")
    write(tmp_path, "out/bundle-manifest.json", "{}")
    assert run(tmp_path, "--output", tmp_path / "out") == 0


def test_missing_output_folder(tmp_path):
    assert run(tmp_path, "--output", tmp_path / "nope") == 2
