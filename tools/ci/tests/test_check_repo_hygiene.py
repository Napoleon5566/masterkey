"""check_repo_hygiene.py 的測試。

每個測試在 tmp_path 建立獨立的 git repo，不動到本 repo。
執行：& .venv\\Scripts\\python.exe -m pytest tools/ci/tests
"""
from __future__ import annotations

import hashlib
import importlib.util
import json
import subprocess
import sys
from pathlib import Path

import pytest

_SPEC = importlib.util.spec_from_file_location(
    "check_repo_hygiene", Path(__file__).resolve().parents[1] / "check_repo_hygiene.py")
hyg = importlib.util.module_from_spec(_SPEC)
sys.modules["check_repo_hygiene"] = hyg
_SPEC.loader.exec_module(hyg)


def git(repo: Path, *args: str) -> None:
    subprocess.run(["git", "-C", str(repo), *args], check=True, capture_output=True)


@pytest.fixture()
def repo(tmp_path: Path) -> Path:
    git(tmp_path, "init", "-q")
    git(tmp_path, "config", "user.email", "test@example.invalid")
    git(tmp_path, "config", "user.name", "test")
    (tmp_path / ".gitignore").write_text("research/decompiled/\nresearch/templates/\n", encoding="utf-8")
    (tmp_path / "README.md").write_text("ok\n", encoding="utf-8")
    git(tmp_path, "add", ".")
    git(tmp_path, "commit", "-q", "-m", "init")
    return tmp_path


def run(repo: Path) -> int:
    return hyg.main(["--root", str(repo)])


def add_force(repo: Path, rel: str, content: str = "x") -> None:
    p = repo / rel
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(content, encoding="utf-8")
    git(repo, "add", "-f", rel)


def test_clean_repo_passes(repo):
    assert run(repo) == 0


def test_staged_decompiled_file_fails_then_reset_passes(repo, capsys):
    add_force(repo, "research/decompiled/dummy.cs", "class A {}")
    assert run(repo) == 1
    assert "research/decompiled/dummy.cs" in capsys.readouterr().out
    git(repo, "reset", "-q")
    assert run(repo) == 0


def test_staged_template_fails(repo, capsys):
    add_force(repo, "research/templates/6357c98711fb55120211f7e1.json", "{}")
    assert run(repo) == 1
    assert "research/templates/" in capsys.readouterr().out


@pytest.mark.parametrize("rel", ["assets_src/extracted/m203.fbx", "build/release/x.zip", "local.settings.json",
                                 ".nuget/packages/x.nupkg", "art/model.fbx", "blender/x.blend",
                                 "unity/out/masterkey.bundle"])
def test_forbidden_paths_and_types(repo, rel):
    add_force(repo, rel)
    assert run(repo) == 1


def test_fbx_allowed_in_authored_export(repo):
    add_force(repo, "art/authored/export/part.fbx")
    assert run(repo) == 0


def test_tracked_blend_needs_an_inspection_record(repo, capsys):
    add_force(repo, "art/authored/part.blend")
    assert run(repo) == 1
    assert "not inspected" in capsys.readouterr().out


def record(repo, name, sha):
    path = repo / "art" / "authored" / "inspection.json"
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps({name: {"sha256": sha}}), encoding="utf-8")


def test_inspected_blend_passes_and_a_later_edit_fails(repo):
    add_force(repo, "art/authored/part.blend")
    blend = repo / "art" / "authored" / "part.blend"
    record(repo, "part.blend", hashlib.sha256(blend.read_bytes()).hexdigest())
    assert run(repo) == 0
    blend.write_bytes(b"changed")
    assert run(repo) == 1


def test_lfs_pointer_is_compared_by_its_oid(repo):
    add_force(repo, "art/authored/part.blend")
    blend = repo / "art" / "authored" / "part.blend"
    oid = "a" * 64
    blend.write_text(f"version https://git-lfs.github.com/spec/v1\noid sha256:{oid}\nsize 10\n", encoding="utf-8")
    record(repo, "part.blend", oid)
    assert run(repo) == 0



def test_decompiler_fingerprint_in_tracked_text_fails(repo, capsys):
    add_force(repo, "server/Foo.cs", "var x = new <>c__DisplayClass12_0();\n")
    assert run(repo) == 1
    assert "server/Foo.cs:1" in capsys.readouterr().out


def test_path_line_reference_is_allowed(repo):
    add_force(repo, "docs/notes.md", "See research/decompiled/server/_types/DatabaseImporter.cs:82\n")
    assert run(repo) == 0


def test_not_a_git_repo_exits_2(tmp_path):
    assert run(tmp_path / "nowhere") == 2


def test_production_code_must_not_reference_devtrace(repo, capsys):
    f = repo / "server" / "Plan.cs"
    f.parent.mkdir()
    f.write_text("// uses MasterkeyDevTrace", encoding="utf-8")
    subprocess.run(["git", "add", "server/Plan.cs"], cwd=repo, check=True)
    assert run(repo) == 1
    assert "trace plugin" in capsys.readouterr().out


def test_player_build_in_tracked_unity_code_fails(repo, capsys):
    add_force(repo, "unity/Assets/Editor/CI.cs", "BuildPipeline.BuildPlayer(o);\n")
    assert run(repo) == 1
    assert "asset bundles" in capsys.readouterr().out


def test_blender_backup_files_are_refused_everywhere(repo):
    add_force(repo, "art/authored/part.blend1")
    assert run(repo) == 1


def test_stub_files_are_refused(repo, capsys):
    add_force(repo, "unity/MasterkeyAssets/Assets/SDK/WeaponPrefab.cs", "public class WeaponPrefab {}\n")
    assert run(repo) == 1
    assert "generated Unity stub" in capsys.readouterr().out


def test_stub_content_is_refused_anywhere(repo, capsys):
    add_force(repo, "tools/copied.cs", "// MK-STUB generated locally; do not commit\n")
    assert run(repo) == 1
    assert "stub code" in capsys.readouterr().out
