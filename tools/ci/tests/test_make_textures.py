"""tools/unity/make_textures.py 與 list_bundle 的貼圖規則。"""
from __future__ import annotations

import importlib.util
import json
import re
from pathlib import Path

import numpy as np

REPO = Path(__file__).resolve().parents[3]


def load(name: str, rel: str):
    spec = importlib.util.spec_from_file_location(name, REPO / rel)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


mt = load("make_textures", "tools/unity/make_textures.py")
lb = load("list_bundle", "tools/unity/list_bundle.py")
SIZE = mt.SIZE  # 細顆粒小於 1 mm，縮小的貼圖放不下


def test_every_authored_material_has_a_finish():
    """PrefabSpec.json、relink_map.json、零件腳本用到的材質都有貼圖，沒有多的。"""
    prefab = json.loads((REPO / "unity/MasterkeyAssets/Assets/Masterkey/Editor/PrefabSpec.json").read_text(encoding="utf-8"))
    relink = json.loads((REPO / "tools/unity/relink_map.json").read_text(encoding="utf-8"))
    common = (REPO / "blender/authored/common.py").read_text(encoding="utf-8")
    used = set(re.findall(r'= "(mk_[a-z]+)"', common))
    assert set(prefab["authoredMaterials"]) == set(relink["authoredShader"]["materials"]) == used == set(mt.FINISHES)


def test_layout_matches_the_870_maps():
    for name in mt.FINISHES:
        maps = mt.make_finish(name, SIZE)
        assert maps["_diff"].mode == "RGBA" and maps["_nrm"].mode == "RGBA" and maps["_gloss"].mode == "RGB"
        nrm = np.asarray(maps["_nrm"]).astype(int)
        assert (nrm[..., 0] == 255).all() and (nrm[..., 1] == nrm[..., 2]).all()  # DXT5nm：R=1，G=B=Y，A=X
        gloss = np.asarray(maps["_gloss"])
        assert (gloss[..., 0] == gloss[..., 1]).all() and (gloss[..., 1] == gloss[..., 2]).all()


def test_tones_stay_near_the_targets():
    for name, spec in mt.FINISHES.items():
        maps = mt.make_finish(name, SIZE)
        diff = np.asarray(maps["_diff"]).astype(float)
        for c in range(3):
            assert abs(diff[..., c].mean() - spec["albedo"][c]) < 1.5
        assert abs(diff[..., 3].mean() - spec["spec"]) < 1.5
        assert abs(np.asarray(maps["_gloss"])[..., 0].mean() - spec["gloss"]) < 1.5


def test_polymer_is_rougher_than_the_metals():
    def tilt(name):
        a = np.asarray(mt.make_finish(name, SIZE)["_nrm"]).astype(float) / 255 * 2 - 1
        z = np.sqrt(np.clip(1 - a[..., 3] ** 2 - a[..., 1] ** 2, 0, 1))
        return float(np.degrees(np.arccos(z)).mean())
    assert tilt("mk_polymer") > 3 * tilt("mk_metal") > 3 * tilt("mk_anodized") * 0.5


def test_textures_tile_without_a_seam():
    noise = mt.band_noise(np.random.default_rng(1), 0.5, 20.0, SIZE)
    inner = np.abs(np.diff(noise, axis=1)).mean()
    seam = np.abs(noise[:, 0] - noise[:, -1]).mean()
    assert seam < 1.5 * inner


def test_same_input_same_files(tmp_path):
    mt.write_all(tmp_path / "a", SIZE)
    mt.write_all(tmp_path / "b", SIZE)
    for f in sorted((tmp_path / "a").iterdir()):
        assert f.read_bytes() == (tmp_path / "b" / f.name).read_bytes()
    assert len(list((tmp_path / "a").glob("*.png"))) == 3 * len(mt.FINISHES)


def test_only_own_textures_may_be_in_the_bundle():
    names = ["mk_metal_diff", "weapon_remington_model_870_12g_LOD0_diff"]
    assert lb.foreign_textures(names, "mk_") == ["weapon_remington_model_870_12g_LOD0_diff"]
    assert lb.foreign_textures(names, None) == sorted(names)
    assert lb.foreign_textures(["mk_polymer_nrm"], "mk_") == []
