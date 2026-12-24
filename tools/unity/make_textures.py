"""產生自製零件的貼圖。全部由程式計算，不讀取任何遊戲或照片的像素。

  & .venv\\Scripts\\python.exe tools/unity/make_textures.py [--out <資料夾>] [--preview <png>]

每種表面輸出三張，欄位與 870 材質相同：
  <材質>_diff.png   _MainTex：RGB 顏色（sRGB），A 是反光強度
  <材質>_nrm.png    _BumpMap：DXT5nm 排列，R=255、G=B=Y、A=X（線性）
  <材質>_gloss.png  _SpecMap：灰階光澤度（sRGB）

外觀依 assets_src/reference 的照片（「就依這些圖片設計」）：
- mk_polymer（護木）：黑色聚合物，表面是細密的皺紋顆粒（forend_close.jpg）。
- mk_anodized（轉接座）：屬於 KAC 固定架，黑色陽極鋁，比機匣平滑、略偏冷（top.jpg、mount_close.jpg）。
- mk_metal（後蓋、槍口環）：磷化鋼，細顆粒、霧面（side_left.jpg、receiver_rear_close.jpg）。
色調與數值範圍比照遊戲 870 機匣、M203 固定架、870 原廠護木貼圖的平均值（只量平均值）。

零件的 UV 是每 400 mm 一個單位（blender/authored/common.py UV_SCALE），所以 1024 px 約 0.39 mm 一格；
貼圖可無縫重複（以 FFT 濾波週期雜訊產生）。同樣的程式與 numpy 版本會產生相同的檔案。
結束碼：0 OK / 2 參數錯誤。
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1].parent
DEFAULT_OUT = ROOT / "unity" / "MasterkeyAssets" / "Assets" / "Masterkey" / "Textures"
SIZE = 1024
TILE_MM = 400.0  # UV 0～1 對應的長度
SLOTS = {"_MainTex": "_diff", "_BumpMap": "_nrm", "_SpecMap": "_gloss"}

# 每種表面：
#   albedo：平均 sRGB 顏色；spec：diff 的 A（反光強度）；gloss：光澤度平均
#   grain：細顆粒 (最小 mm, 最大 mm, 顏色起伏, 光澤起伏, 高低起伏 mm)
#   mottle：大塊色斑 (最小 mm, 最大 mm, 顏色起伏, 光澤起伏)
#   ridged：顆粒改成皺紋（1 - |雜訊|），聚合物用
FINISHES: dict[str, dict] = {
    # 870 原廠護木：diff 52 × _Color 0.56 ≈ 29，A 30，gloss 155。照片中護木比機匣更黑、反光更弱。
    "mk_polymer": {"albedo": (31, 31, 32), "spec": 16, "gloss": 138, "seed": 11,
                   "grain": (0.6, 2.0, 4.0, 14.0, 0.1), "mottle": (25.0, 120.0, 1.5, 6.0), "ridged": True},
    # M203 固定架：diff 48 × _Color 0.65 ≈ 31，A 34，gloss 158；本材質 _Color 0.84，換算 diff ≈ 37。
    "mk_anodized": {"albedo": (35, 36, 39), "spec": 30, "gloss": 166, "seed": 23,
                    "grain": (0.4, 1.0, 1.5, 5.0, 0.004), "mottle": (30.0, 150.0, 2.0, 6.0), "ridged": False},
    # 870 機匣：diff (36,35,35)，A 22，gloss 184，_Color 0.84；照片的磷化面略偏暖。
    "mk_metal": {"albedo": (37, 36, 34), "spec": 22, "gloss": 182, "seed": 37,
                 "grain": (0.4, 1.4, 2.0, 5.0, 0.007), "mottle": (20.0, 100.0, 1.5, 5.0), "ridged": False},
}


def band_noise(rng: np.random.Generator, min_mm: float, max_mm: float, size: int = SIZE) -> np.ndarray:
    """可無縫重複的帶通雜訊：只保留波長在 min_mm～max_mm 之間的成分。平均 0、標準差 1。"""
    white = rng.standard_normal((size, size))
    f = np.fft.fftfreq(size) * size / TILE_MM  # 每 mm 的週期數
    radius = np.hypot(*np.meshgrid(f, f, indexing="ij"))
    lo, hi = 1.0 / max_mm, 1.0 / min_mm
    soft = np.clip((radius - lo * 0.7) / (lo * 0.3), 0, 1) * np.clip((hi * 1.3 - radius) / (hi * 0.3), 0, 1)
    out = np.real(np.fft.ifft2(np.fft.fft2(white) * soft))
    out -= out.mean()
    std = out.std()
    return out / std if std > 1e-9 else np.zeros_like(out)  # 貼圖太小、放不下這個波長時沒有起伏


def normal_from_height(height_mm: np.ndarray, size: int = SIZE) -> np.ndarray:
    """高度（mm）→ 切線空間法線 (x, y, z)，x 沿 U、y 沿 V。影像第 0 列是 V=1。"""
    texel = TILE_MM / size
    du = (np.roll(height_mm, -1, axis=1) - np.roll(height_mm, 1, axis=1)) / (2 * texel)
    dv = -(np.roll(height_mm, -1, axis=0) - np.roll(height_mm, 1, axis=0)) / (2 * texel)
    n = np.stack([-du, -dv, np.ones_like(du)], axis=-1)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)


def make_finish(name: str, size: int = SIZE) -> dict[str, Image.Image]:
    spec = FINISHES[name]
    rng = np.random.default_rng(spec["seed"])
    g_min, g_max, g_col, g_gloss, g_height = spec["grain"]
    m_min, m_max, m_col, m_gloss = spec["mottle"]
    grain = band_noise(rng, g_min, g_max, size)
    if spec["ridged"]:
        grain = 1.0 - np.abs(grain)  # 皺紋：雜訊過零處是脊
        grain = (grain - grain.mean()) / max(grain.std(), 1e-9)
    mottle = band_noise(rng, m_min, m_max, size)
    tint = rng.standard_normal(3) * 0.15  # 各色版的色斑略有差異，避免完全灰階

    shade = grain * g_col + mottle * m_col
    rgb = np.stack([spec["albedo"][c] + shade * (1 + tint[c]) for c in range(3)], axis=-1)
    alpha = spec["spec"] + grain * g_col * 0.5 + mottle * m_col * 0.5
    gloss = spec["gloss"] + grain * g_gloss + mottle * m_gloss
    n = normal_from_height(grain * g_height, size)

    diff = np.dstack([rgb, alpha])
    nrm = np.dstack([np.full(n.shape[:2], 1.0), (n[..., 1] + 1) / 2, (n[..., 1] + 1) / 2, (n[..., 0] + 1) / 2])
    to8 = lambda a: np.clip(np.rint(a), 0, 255).astype(np.uint8)  # noqa: E731
    return {
        "_diff": Image.fromarray(to8(diff), "RGBA"),
        "_nrm": Image.fromarray(to8(nrm * 255), "RGBA"),
        "_gloss": Image.fromarray(to8(np.repeat(gloss[..., None], 3, axis=-1)), "RGB"),
    }


def stats(images: dict[str, Image.Image]) -> dict:
    out = {}
    for suffix, image in images.items():
        a = np.asarray(image).astype(float)
        out[suffix] = {"mean": [round(float(a[..., c].mean()), 1) for c in range(a.shape[-1])],
                       "std": [round(float(a[..., c].std()), 1) for c in range(a.shape[-1])]}
    return out


def write_all(out: Path, size: int = SIZE) -> dict:
    out.mkdir(parents=True, exist_ok=True)
    report = {}
    for name in FINISHES:
        images = make_finish(name, size)
        for suffix, image in images.items():
            image.save(out / f"{name}{suffix}.png", optimize=False, compress_level=6)
        report[name] = stats(images)
    (out / "textures.json").write_text(json.dumps(report, indent=2), encoding="utf-8", newline="\n")
    return report


def preview(out_png: Path, size: int = 256) -> None:
    """各表面 diff（套上 _Color 0.84）與光澤度的縮圖，方便目視比對。"""
    tiles = []
    for name in FINISHES:
        images = make_finish(name)
        diff = np.asarray(images["_diff"].convert("RGB")).astype(float) * 0.84
        crop = lambda a: Image.fromarray(np.clip(a[:size, :size], 0, 255).astype(np.uint8))  # noqa: E731
        tiles.append([crop(diff * 3.0), crop(np.asarray(images["_gloss"]).astype(float)),
                      crop(np.asarray(images["_nrm"])[..., [3, 1, 0]].astype(float))])
    sheet = Image.new("RGB", (size * 3, size * len(tiles)))
    for row, line in enumerate(tiles):
        for col, tile in enumerate(line):
            sheet.paste(tile, (col * size, row * size))
    sheet.save(out_png)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="make_textures")
    parser.add_argument("--out", type=Path, default=DEFAULT_OUT)
    parser.add_argument("--preview", type=Path, help="寫一張比對用縮圖（diff 亮度放大 3 倍、光澤度、法線）")
    args = parser.parse_args(argv)
    report = write_all(args.out)
    if args.preview:
        preview(args.preview)
    for name, maps in report.items():
        print(f"[textures] {name}: diff {maps['_diff']['mean']}, gloss {maps['_gloss']['mean'][0]}")
    print(f"[textures] OK {len(report) * len(SLOTS)} files in {args.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
