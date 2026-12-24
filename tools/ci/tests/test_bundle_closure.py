"""bundle_closure.py 的單元測試。全部在 tmp_path 的合成安裝上執行，不碰任何真實 SPT 安裝。

執行：& .venv\\Scripts\\python.exe -m pytest tools/ci/tests
"""
from __future__ import annotations

import importlib.util
import json
import sys
from pathlib import Path

import pytest

_SPEC = importlib.util.spec_from_file_location(
    "bundle_closure", Path(__file__).resolve().parents[2] / "assets" / "bundle_closure.py")
bc = importlib.util.module_from_spec(_SPEC)
sys.modules["bundle_closure"] = bc
_SPEC.loader.exec_module(bc)


@pytest.fixture()
def env(tmp_path: Path):
    root = tmp_path / "spt"
    base = root / bc.BUNDLE_ROOT
    manifest = {
        "a/x.bundle": {"Crc": 1, "Dependencies": ["a/dep.bundle", "shaders"]},
        "b/x.bundle": {"Crc": 2, "Dependencies": ["a/dep.bundle"]},
        "a/dep.bundle": {"Crc": 3, "Dependencies": ["shaders", "a/x.bundle"]},   # 循環也要能結束
        "shaders": {"Crc": 4, "Dependencies": []},
        "unused.bundle": {"Crc": 5, "Dependencies": []},
    }
    for k in manifest:
        (base / k).parent.mkdir(parents=True, exist_ok=True)
        (base / k).write_bytes(k.encode())
    (base / "Windows.json").write_text(json.dumps(manifest), encoding="utf-8-sig")
    (root / bc.MANAGED).mkdir(parents=True)
    (root / bc.MANAGED / "Assembly-CSharp.dll").write_bytes(b"dll")
    targets = tmp_path / "targets.json"
    targets.write_text(json.dumps({"targets": {"one": ["a/x.bundle"], "two": ["b/x.bundle"]}}), encoding="utf-8")
    out = tmp_path / "out/closure.json"
    return {"root": root, "base": base, "manifest": manifest, "targets": targets, "out": out,
            "args": ["--spt-root", str(root), "--targets", str(targets), "--out", str(out)]}


def _snapshot(root: Path) -> dict:
    return {p: (p.read_bytes(), p.stat().st_mtime_ns) for p in root.rglob("*") if p.is_file()}


def test_closure_is_transitive_and_marks_groups(env):
    before = _snapshot(env["root"])
    assert bc.main(env["args"]) == bc.EXIT_OK
    r = json.loads(env["out"].read_text(encoding="utf-8"))
    by = {b["path"]: b for b in r["bundles"]}
    assert sorted(by) == ["a/dep.bundle", "a/x.bundle", "b/x.bundle", "shaders"]          # 不含 unused
    assert by["a/x.bundle"]["role"] == "target" and by["shaders"]["role"] == "dependency"
    assert by["shaders"]["usedBy"] == ["one", "two"]
    assert r["bundleCount"] == 4 and r["totalBytes"] == sum(len(k) for k in by)
    assert _snapshot(env["root"]) == before


def test_stage_copies_verified_files_and_keeps_paths(env, tmp_path):
    dest = tmp_path / "ar_input"
    before = _snapshot(env["root"])
    assert bc.main([*env["args"], "--stage", str(dest)]) == bc.EXIT_OK
    assert (dest / "bundles/a/dep.bundle").read_bytes() == b"a/dep.bundle"
    assert (dest / "bundles/shaders").is_file() and not (dest / "bundles/unused.bundle").exists()
    assert (dest / "Managed/Assembly-CSharp.dll").read_bytes() == b"dll"
    assert _snapshot(env["root"]) == before
    assert bc.main([*env["args"], "--stage", str(dest)]) == bc.EXIT_ARGS                 # 非空目錄不覆寫


def test_missing_dependency_exits_50_and_writes_nothing(env):
    m = dict(env["manifest"])
    m["b/x.bundle"] = {"Crc": 2, "Dependencies": ["gone.bundle"]}
    (env["base"] / "Windows.json").write_text(json.dumps(m), encoding="utf-8-sig")
    assert bc.main(env["args"]) == bc.EXIT_MISSING
    assert not env["out"].exists()


def test_file_missing_on_disk_exits_50(env):
    (env["base"] / "shaders").unlink()
    assert bc.main(env["args"]) == bc.EXIT_MISSING


def test_copy_mismatch_exits_51(env, tmp_path, monkeypatch):
    real = bc.sha256
    monkeypatch.setattr(bc, "sha256", lambda p: "x" if "ar_input" in str(p) else real(p))
    assert bc.main([*env["args"], "--stage", str(tmp_path / "ar_input")]) == bc.EXIT_COPY


def test_refuses_to_write_inside_spt_install(env):
    root = env["root"]
    args = ["--spt-root", str(root), "--targets", str(env["targets"])]
    assert bc.main([*args, "--out", str(root / "closure.json")]) == bc.EXIT_ARGS
    assert bc.main([*args, "--out", str(env["out"]), "--stage", str(root / "stage")]) == bc.EXIT_ARGS
    assert not (root / "closure.json").exists() and not (root / "stage").exists()


def test_bad_arguments(env, tmp_path):
    assert bc.main(["--spt-root", str(tmp_path / "nowhere")]) == bc.EXIT_ARGS
    bad = tmp_path / "bad.json"
    bad.write_text("{", encoding="utf-8")
    assert bc.main(["--spt-root", str(env["root"]), "--targets", str(bad), "--out", str(env["out"])]) == bc.EXIT_ARGS
