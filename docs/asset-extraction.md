# 提取遊戲資產（建置模型與 bundle 前）

模型與 bundle 建置需要從開發用 SPT 安裝提取 870、M203、手臂等遊戲資產，放在 `assets_src/extracted/`。這些檔案只放在本機，已列入 `.gitignore`，**不提交、不散布**。只改 server 或 client 程式時不需要這一步。

## 1. 準備 AssetRipper 2.0.0

- 下載免費版：<https://github.com/AssetRipper/AssetRipper/releases/download/2.0.0/AssetRipper_win_x64.zip>（官方 GitHub release，GPL-3.0）。
- 核對 SHA256：
  ```powershell
  (Get-FileHash "<下載位置>\AssetRipper_win_x64.zip" -Algorithm SHA256).Hash
  # 9A7EF0E7C5C3EA5B90B4E6D855E2D98D5F7EC8C3F9E26FCCBC194C6A7B01BAF7
  ```
- 解壓到 repo 與 SPT 安裝以外的位置，把路徑填進 `local.settings.json` 的 `assetRipperDir`。

## 2. 建立暫存區

`tools/assets/extract_targets.json` 列出需要的 bundle；工具會用遊戲自己的 `Windows.json` 展開依賴，並把 bundle 與 `Managed\*.dll` 複製到暫存區（只讀 SPT 安裝）：

```powershell
& .venv\Scripts\python.exe tools/assets/bundle_closure.py --stage assets_src/ar_input
```

預期 exit 0，並輸出 `[closure]` 開頭的兩行（SPT 4.1.3：37 個 bundle、170 個 dll，約 840 MB）。暫存區必須是空的，否則 exit 2。

## 3. 設定 AssetRipper

執行 `AssetRipper.GUI.Free.exe`，它會在瀏覽器開一個本機頁面。介面切成 English，開 Settings 頁，**只改第一列**，其餘確認是預設值：

| 區塊 | 選項 | 值 |
|---|---|---|
| Import | **Script Content Level** | **Level 1**（預設是 Level 2） |
| Import | Skip StreamingAssets Folder | 不勾 |
| Import | Bundled Assets Export Mode | Direct Export |
| Import | Remove Nullable Attributes、Publicize Assemblies | 不勾 |
| Import | Default Version、Target Version | `0.0.0a0`（不要填遊戲版本） |
| Import（Experimental） | Enable Prefab Outlining | 不勾 |
| Export | Image Export Format | Png |
| Export | Shader Export Format | Dummy Shader |
| Export | Script Export Format | Hybrid |

設定只能在載入前改。

## 4. 載入與匯出

> ⚠️ AssetRipper 匯出時會**刪除目標資料夾原有的所有內容**。只能填下面兩個路徑，絕對不能填 `assets_src\extracted` 本身或 repo 根目錄。

1. Commands 頁的 Load 填 `<repo>\assets_src\ar_input`，按 Load 等到完成（`shaders` 很大，要等一段時間）。
2. Export 路徑填 `<repo>\assets_src\extracted\primary`，**Create Subfolder 不勾**，按 **Export Primary Content**。這份提供 GLB 模型，給 Blender 用。
3. 同一次載入（不要按 Reset），路徑改成 `<repo>\assets_src\extracted\unity`，按 **Export Unity Project**。這份提供 prefab、材質、animator controller、動畫，給 Unity 建置與動畫工具用。

硬碟空間：暫存區約 840 MB，匯出後貼圖轉成 PNG 會變大，先留 10 GB 以上。

## 5. 確認

- AssetRipper 的 log 中 `Asset bundle '` 的行數應等於暫存的 bundle 數（有幾個同名的 `client_assets`，少了就代表有檔案被略過）。
- `assets_src\extracted\primary` 有 `*.glb`；`assets_src\extracted\unity` 有 `*.prefab`、`*.controller`、`*.anim`。
- 檔案中看得到 870、M203、手臂（`hands_skin`）。

完成後可以刪除 `assets_src\ar_input`。接著依 README 的「模型與 bundle」建置。遊戲更新後，重新做一次這份流程。
