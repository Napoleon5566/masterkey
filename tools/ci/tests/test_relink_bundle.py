"""relink_bundle.py 的測試（合成資料，不碰 SPT 安裝）。"""
from __future__ import annotations

import hashlib
import importlib.util
import json
import sys
from pathlib import Path

import pytest

pytest.importorskip("UnityPy")
_SPEC = importlib.util.spec_from_file_location("relink_bundle", Path(__file__).resolve().parents[2] / "unity" / "relink_bundle.py")
rl = importlib.util.module_from_spec(_SPEC)
sys.modules["relink_bundle"] = rl
_SPEC.loader.exec_module(rl)


def test_rewrite_changes_only_mapped_external_references():
    plan = {"ids": {111: 999}}
    tree = {"a": {"m_FileID": 1, "m_PathID": 111}, "b": [{"m_FileID": 0, "m_PathID": 111}], "c": {"m_FileID": 2, "m_PathID": 111}}
    assert rl._rewrite(tree, {1: plan}) == 1
    assert tree["a"]["m_PathID"] == 999 and tree["b"][0]["m_PathID"] == 111 and tree["c"]["m_PathID"] == 111


def test_rewrite_refuses_an_unmapped_placeholder_asset():
    with pytest.raises(rl.RelinkError, match="no mapping"):
        rl._rewrite({"a": {"m_FileID": 1, "m_PathID": 222}}, {1: {"ids": {111: 999}}})


def game_file(root: Path, key: str, data: bytes) -> str:
    path = root / key
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(data)
    return hashlib.sha256(data).hexdigest()


def test_baseline_match_passes(tmp_path):
    sha = game_file(tmp_path, "a/b.bundle", b"x")
    baseline = tmp_path / "baseline.json"
    baseline.write_text(json.dumps({"gameBundles": {"a/b.bundle": {"sha256": sha}}}), encoding="utf-8")
    rl.check_baseline(baseline, tmp_path, ["a/b.bundle"])


def test_changed_game_bundle_fails_with_exit_47(tmp_path):
    sha = game_file(tmp_path, "a/b.bundle", b"x")
    game_file(tmp_path, "a/b.bundle", b"changed")
    baseline = tmp_path / "baseline.json"
    baseline.write_text(json.dumps({"gameBundles": {"a/b.bundle": {"sha256": sha}}}), encoding="utf-8")
    bundle = tmp_path / "in.bundle"
    bundle.write_bytes(b"x")
    mapping = tmp_path / "map.json"
    mapping.write_text(json.dumps({"bundles": [{"gameKey": "a/b.bundle"}]}), encoding="utf-8")
    code = rl.main(["--input", str(bundle), "--map", str(mapping), "--output", str(tmp_path / "o"),
                    "--game-root", str(tmp_path), "--baseline", str(baseline)])
    assert code == 47


def test_bundle_missing_from_baseline_fails(tmp_path):
    baseline = tmp_path / "baseline.json"
    baseline.write_text("{}", encoding="utf-8")
    with pytest.raises(rl.RelinkError, match="not in"):
        rl.check_baseline(baseline, tmp_path, ["a/b.bundle"])


@pytest.fixture()
def cab(monkeypatch):
    monkeypatch.setattr(rl, "bundle_cab", lambda path: "CAB-" + path.name)


def write_baseline(path: Path, section: dict) -> None:
    path.write_text(json.dumps({"gameBundles": section}), encoding="utf-8")


def test_section_has_path_sha_and_cab(tmp_path, cab):
    sha = game_file(tmp_path, "a/b.bundle", b"x")
    assert rl.game_bundle_section(tmp_path, ["a/b.bundle"]) == {"a/b.bundle": {"sha256": sha, "sizeBytes": 1, "cab": "CAB-b.bundle"}}


def test_unregistered_external_is_found():
    assert rl.unregistered(["CAB-a", "CAB-b"], {"x": {"cab": "CAB-a"}}) == ["CAB-b"]
    assert rl.unregistered(["CAB-a"], {"x": {"cab": "CAB-a"}}) == []


def test_hint_names_the_check_command():
    assert "--plan-baseline" in rl.PLAN_HINT and "--apply-plan" in rl.APPLY_HINT


def test_plan_does_not_touch_the_baseline(tmp_path, cab):
    game_file(tmp_path, "a/b.bundle", b"x")
    baseline = tmp_path / "baseline.json"
    write_baseline(baseline, {})
    before = baseline.read_bytes()
    plan = rl.make_plan(baseline, tmp_path, ["a/b.bundle"])
    assert plan["added"] == ["a/b.bundle"] and baseline.read_bytes() == before


def test_apply_writes_what_the_plan_showed(tmp_path, cab, monkeypatch):
    game_file(tmp_path, "a/b.bundle", b"x")
    baseline = tmp_path / "baseline.json"
    write_baseline(baseline, {})
    plan_path = tmp_path / "plan.json"
    plan_path.write_text(json.dumps(rl.make_plan(baseline, tmp_path, ["a/b.bundle"])), encoding="utf-8")
    written = {}
    monkeypatch.setitem(sys.modules, "baseline_io", type("B", (), {"update_sections": staticmethod(lambda p, s: written.update(s))}))
    rl.apply_plan(plan_path, baseline, tmp_path)
    assert written["gameBundles"]["a/b.bundle"]["cab"] == "CAB-b.bundle"


def test_apply_refuses_if_the_game_changed(tmp_path, cab):
    game_file(tmp_path, "a/b.bundle", b"x")
    baseline = tmp_path / "baseline.json"
    write_baseline(baseline, {})
    plan_path = tmp_path / "plan.json"
    plan_path.write_text(json.dumps(rl.make_plan(baseline, tmp_path, ["a/b.bundle"])), encoding="utf-8")
    game_file(tmp_path, "a/b.bundle", b"changed")
    with pytest.raises(rl.RelinkError, match="changed since"):
        rl.apply_plan(plan_path, baseline, tmp_path)


def test_keys_are_found_through_the_game_catalog(tmp_path, cab):
    game_file(tmp_path, "a/main.bundle", b"x")
    game_file(tmp_path, "a/dep.bundle", b"y")
    (tmp_path / rl.CATALOG).write_text(json.dumps({"a/main.bundle": {"Dependencies": ["a/dep.bundle"]}}), encoding="utf-8")
    assert rl.find_keys_for_cabs(["CAB-dep.bundle"], tmp_path, ["a/main.bundle"]) == {"CAB-dep.bundle": "a/dep.bundle"}
    with pytest.raises(rl.RelinkError, match="no game bundle"):
        rl.find_keys_for_cabs(["CAB-other"], tmp_path, ["a/main.bundle"])


# WeaponSoundPlayer 改取自 870 的 container，其他 script 仍取自 M203。
OVERRIDE_MAP = {
    "bundles": [{"gameKey": "a.bundle"}],
    "copyComponents": {"gameKey": "m203.bundle", "sourceObject": "m203", "keep": [],
                       "overrides": [{"script": "WeaponSoundPlayer", "gameKey": "m870.bundle", "sourceObject": "m870"}]},
}


def test_override_bundle_is_a_mapped_key():
    assert rl.mapped_keys(OVERRIDE_MAP) == ["a.bundle", "m203.bundle", "m870.bundle"]


def test_donor_sources_name_the_override_prefab():
    assert rl.donor_sources(OVERRIDE_MAP["copyComponents"]) == {"WeaponSoundPlayer": ("m870.bundle", "m870")}
    assert rl.donor_sources({"gameKey": "m203.bundle"}) == {}


def test_drop_preload_removes_entries_and_shifts_container_ranges():
    p = lambda pid, fid=0: {"m_FileID": fid, "m_PathID": pid}  # noqa: E731
    tree = {"m_PreloadTable": [p(1), p(9), p(2), p(3), p(9, 2), p(9), p(4)],
            "m_Container": [["a.prefab", {"preloadIndex": 0, "preloadSize": 7}], ["b.prefab", {"preloadIndex": 3, "preloadSize": 4}]]}
    assert rl.drop_preload(tree, {9}) == 2  # 外部檔（FileID 2）的同號物件不動
    assert [x["m_PathID"] for x in tree["m_PreloadTable"]] == [1, 2, 3, 9, 4]
    assert [(e["preloadIndex"], e["preloadSize"]) for _, e in tree["m_Container"]] == [(0, 5), (2, 3)]
    assert rl.drop_preload(tree, {42}) == 0


def _envs(**slots):
    return [[name, {"m_Texture": {"m_FileID": f, "m_PathID": p}, "m_Scale": {"x": 1.0, "y": 1.0}}] for name, (f, p) in slots.items()]


class _Ext:
    def __init__(self, path):
        self.path = path


class _File:
    def __init__(self, name, externals):
        self.name, self.externals = name, [_Ext(p) for p in externals]


def test_authored_materials_keep_their_own_textures_and_the_game_cubemap(monkeypatch):
    """外部引用必須登記在 baseline。"""
    template = _envs(_BumpMap=(2, 11), _Cube=(1, 33), _MainTex=(2, 12), _SpecMap=(2, 13), _TintMask=(0, 0))
    own = _envs(_MainTex=(0, 101), _BumpMap=(0, 102), _SpecMap=(0, 103))
    source = _File("CAB-game", ["archive:/CAB-cube/CAB-cube", "archive:/CAB-tex/CAB-tex"])
    monkeypatch.setattr(rl, "ensure_external", lambda target, cab: {"CAB-cube": 7}[cab])
    added: list = []
    out = dict((n, v["m_Texture"]) for n, v in rl.authored_tex_envs(template, own, source, None, added))
    assert out["_MainTex"] == {"m_FileID": 0, "m_PathID": 101} and out["_SpecMap"]["m_PathID"] == 103
    assert out["_Cube"] == {"m_FileID": 7, "m_PathID": 33} and added == [out["_Cube"]]
    assert out["_TintMask"] == {"m_FileID": 0, "m_PathID": 0}


def test_authored_material_without_its_texture_fails():
    template = _envs(_MainTex=(2, 12), _BumpMap=(2, 11), _SpecMap=(2, 13))
    for own in (_envs(_MainTex=(0, 101), _BumpMap=(0, 102)), _envs(_MainTex=(0, 101), _BumpMap=(0, 102), _SpecMap=(2, 5))):
        try:
            rl.authored_tex_envs(template, own, _File("CAB-game", []), None, [])
            raise AssertionError("expected RelinkError")
        except rl.RelinkError as e:
            assert "_SpecMap" in str(e)
