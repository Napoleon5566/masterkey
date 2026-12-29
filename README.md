# Masterkey 下掛霰彈槍（SPT 模組）

KAC Masterkey 風格的 M4 下掛泵動霰彈槍。模型以遊戲內 Remington 870 零件改造，只吃 12ga，膛 1 發＋彈倉 3 發，單機使用（不支援 Fika）。

- Masterkey 1.1.1 的版本確認接受 SPT 4.1.3～4.1.7。1.1.0 在 SPT 4.1.7 做過遊戲內測試；1.1.1 還沒有在任何 SPT 版本做過遊戲內測試，不保證能正常運作。版本確認也要求遊戲 client build 是 40743。沒有通過時，client 的功能會停用並顯示通知。SPT 5.0.0 請用 2.x。
- 這是 SPT 4.1.x 版（1.x）的分支 `spt-4.1`。SPT 5.0 版（2.x）在 [`main`](https://github.com/Napoleon5566/masterkey/tree/main) 分支。
- 玩家用的安裝、設定、移除說明在 [`release/README.txt`](release/README.txt)，版本紀錄在 [`CHANGELOG.md`](CHANGELOG.md)。

> 建議在升級 SPT 或刪除模組前，先執行移除模式（見 `release/README.txt`）。

## 專案結構

| 路徑 | 內容 |
|---|---|
| `server/` | server 模組（C#，net10.0）。`Masterkey.Core` 是不依賴 SPT 的純邏輯，`Masterkey.Server` 是 SPT 轉接層，各有測試專案 |
| `client/` | client 外掛（BepInEx 5＋Harmony，netstandard2.1）。`Masterkey.Logic` 是不依賴遊戲的純邏輯，`Masterkey.Client` 是 patch 層 |
| `blender/` | Blender 建置管線：從提取的遊戲模型組出 Masterkey 模型、LOD、碰撞體 |
| `art/authored/` | 自製零件（護木、轉接座、後蓋、槍口環）的 `.blend` 與匯出的 `.fbx`、自製動作 |
| `unity/` | Unity 專案（只建 AssetBundle）：prefab、動畫 controller、驗證器 |
| `tools/` | 開發環境、環境檢查、建置、安裝、打包與各項檢查工具 |
| `release/` | 發佈包內附的玩家說明 |
| `docs/` | 開發文件 |

本機產生、不提交的資料夾：`assets_src/`（提取的遊戲資產）、`build/`（建置輸出、baseline）、`.venv/`、`.uv/`、`.nuget/`、`local.settings.json`。

## 開發環境

所有工具環境都放在 repo 資料夾內，不修改系統設定：不加 PATH，也不設永久環境變數。刪掉資料夾就全部移除。

### 需要的軟體

| 軟體 | 版本 | 用途 |
|---|---|---|
| Windows PowerShell | 5.1（Windows 內建） | 所有腳本 |
| Git | — | |
| .NET SDK | 10 | server、client、測試 |
| [uv](https://docs.astral.sh/uv/) | — | 在 repo 內建立 Python 3.13 環境 |
| Blender | 5.2 | 模型建置（必要） |
| Unity Editor | **2022.3.43f1**（必須與遊戲 client 相同） | bundle 建置（只改程式時不需要） |
| AssetRipper | 2.0.0（免費版） | 提取遊戲資產（只改程式時不需要） |
| SPT 4.1.x | 4.1.3～4.1.7，開發專用的一份安裝（目前用 4.1.7） | client 編譯參考、測試 |

建議另外準備一份**只給開發用**的 SPT 安裝，不要用平常在玩的那一份。

### 第一次設定

1. 複製 `local.settings.example.json` 為 `local.settings.json`，填入：
   - `sptRoot`：開發用 SPT 安裝的根目錄（有 `SPT_Runtime` 與 `BepInEx` 的那一層）。
   - `blenderExe`：Blender 執行檔。
   - 選填：`unityExe`、`assetRipperDir`；`sptRootDaily` 填第二份含其他模組的安裝，用來測相容性。
2. 在 repo 根目錄執行：
   ```powershell
   .\dev.cmd check    # 驗證設定
   .\dev.cmd setup    # 建立 .venv（Python 3.13、bpy、pytest）並還原 .NET 本機工具（ilspycmd）
   .\dev.cmd shell    # 開一個已設定好環境變數（MK_*）的 PowerShell，之後的指令都在這裡執行
   ```
3. 在 `dev.cmd shell` 中建立環境基線：
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-env.ps1 -WriteBaseline
   ```
   寫到 `build/baseline.json`（記錄 SPT、client、Unity 與工具版本）。之後不加參數執行，就是比對目前的環境和基線。

只改 server 或 client 程式時，做到這裡就可以編譯、測試、安裝。要建置模型與 bundle，另外依 [`docs/asset-extraction.md`](docs/asset-extraction.md) 提取遊戲資產。

### `dev.cmd`

| 指令 | 作用 |
|---|---|
| `dev.cmd` / `dev.cmd shell` | 開一個已設定好環境的 PowerShell |
| `dev.cmd setup` | 建立或更新 `.venv`，還原 .NET 本機工具 |
| `dev.cmd test [pytest 參數]` | 執行 Blender 管線測試 |
| `dev.cmd check` | 只驗證設定 |
| `dev.cmd run <命令>` | 在設定好的環境中執行一個命令 |

## 測試

在 `dev.cmd shell` 中：

| 範圍 | 指令 |
|---|---|
| server | `dotnet test server/Masterkey.sln` |
| client 純邏輯 | `dotnet test client/Masterkey.Logic.Tests` |
| Blender 管線 | `.\dev.cmd test` |
| 工具 | `& .venv\Scripts\python.exe -m pytest tools/ci/tests tools/anim` |
| 環境檢查（fixture） | `powershell -NoProfile -ExecutionPolicy Bypass -File tools/tests/Test-CheckEnv.ps1` |
| 安裝腳本（fixture） | `powershell -NoProfile -ExecutionPolicy Bypass -File tools/tests/Test-InstallMasterkey.ps1` |
| 提交前檢查 | `& .venv\Scripts\python.exe tools/ci/check_repo_hygiene.py` |
| 個人資訊檢查（推送前） | `& .venv\Scripts\python.exe tools/ci/check_privacy.py` |

部分測試會讀取 `sptRoot` 的遊戲與 SPT 檔案（只讀）；沒有設定時這些測試會略過。

## 建置與安裝

```powershell
# 編譯並安裝到開發用 SPT（sptRoot）；-Target daily 安裝到 sptRootDaily
powershell -NoProfile -ExecutionPolicy Bypass -File tools/install-masterkey.ps1 -Target test

# 移除（移到 build\removed\，不刪除）
powershell -NoProfile -ExecutionPolicy Bypass -File tools/install-masterkey.ps1 -Target test -Remove
```

遊戲或 server 執行中時，安裝腳本會拒絕寫入。換了 bundle 時，安裝腳本會把該安裝的圖示快取移到 `build\icon_cache_backups\`。

### 模型與 bundle

```powershell
# Blender：組出模型（輸出 assets_src/built/）
& $env:MK_BLENDER_EXE -b -P blender/build_masterkey.py -- --config blender/config/masterkey_build.json --save-blend assets_src/built/masterkey.blend

# Unity：第一次先由遊戲組件產生 stub（不提交）
powershell -NoProfile -ExecutionPolicy Bypass -File tools/unity/fetch-sdk.ps1

# Unity：建置 bundle（輸出 build/bundles/）
powershell -NoProfile -ExecutionPolicy Bypass -File tools/unity/build-bundle.ps1
```

- Blender 建置一定會寫 `assets_src/built/build_report.json`，`status` 必須為 `ok`。
- bundle 建置會把佔位資產的引用改寫成遊戲 bundle 內的資產，並比對 `build/baseline.json` 記錄的遊戲 bundle 雜湊。第一次建置或遊戲更新後，依錯誤訊息執行 `relink_bundle.py --plan-baseline`，確認差異後再 `--apply-plan`。
- 自製零件改過 `.blend` 後，要用 `tools/export_authored.py` 重新匯出；提交前檢查會比對 `art/authored/inspection.json`。

### 一鍵建置與發佈

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build-all.ps1            # 全部
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build-all.ps1 -SkipAssets # 沿用 build\bundles 現有的 bundle
```

依序執行測試、Blender、Unity、.NET 建置、檢查、打包，產生 `build/release/Masterkey-<version>-SPT4.1.x.zip` 與 `SHA256SUMS.txt`。版本號統一在 `Directory.Build.props`。

## 遊戲或 SPT 更新時

1. `tools/check-env.ps1` 列出和基線的差異。
2. `dotnet test client/Masterkey.Logic.Tests` 會用 Mono.Cecil 對新的 `Assembly-CSharp.dll` 檢查每個 patch 目標（`AnchorTable`）是否仍然剛好對到一個方法。
3. 要看遊戲程式碼時，用 repo 內的 ilspycmd（`dotnet tool run ilspycmd`）反編譯到 `research/`（已列入 `.gitignore`，不提交）。
4. 版本守門：server 的 metadata 範圍在 `server/Masterkey.Server/Metadata.cs`；支援的 SPT 版本範圍有三份，要一起改：`server/Masterkey.Core/Versioning/SptVersionCheck.cs`、`client/Masterkey.Logic/Framework/Texts.cs`（`MinSptVersion`、`MaxSptVersion`；client build 是 `RequiredClientBuild`）、`tools/check-env.ps1`（`$MinSptVersion`、`$MaxSptVersion`）。
5. server 的編譯參考：SPT 會拒絕「編譯時參考的 `SPTarkov.Server.Core` 比執行中的 SPT 新」的模組，所以 `server/Masterkey.Server/Masterkey.Server.csproj` 的 `SptReferenceVersion`（官方 NuGet 套件）不能高於支援範圍的下限；打包時會檢查。

## 規則

- 遊戲提取的資產與反編譯碼只放在本機（`assets_src/`、`research/`），不提交、不散布。程式中引用反編譯結果時只寫「檔案:行號」。
- `tools/ci/check_repo_hygiene.py` 會擋下不該提交的檔案（提取資產、bundle、反編譯碼的特徵、未檢查的 `.blend`）。
- 模組名稱與發佈頁面不使用遊戲品牌名稱。
- 發佈包的 bundle 含由遊戲 870、M203 模型改造的網格；貼圖在執行時引用玩家自己的遊戲檔案。

## 授權

程式碼以 MIT 授權（[`LICENSE`](LICENSE)）。
