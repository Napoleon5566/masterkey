# Masterkey

SPT 用的下掛泵動霰彈槍，外型參考 KAC Masterkey。掛在原版 AR 槍管的下掛位置，沿用遊戲原本的下掛操作方式。

[English](README.md)

## 功能

- 12ga，膛 1 發＋彈倉 3 發。
- 用遊戲原本的下掛切換鍵切換；每發擊發後泵動，逐發裝填。
- 切換、擊發、泵動、裝填、檢查彈膛、檢視武器、物品欄都有自製的第一人稱動作。
- 比照原版 M203：沒有耐久、不會故障，不影響主槍。
- 遊戲內設定（F12）提供兩種瞄準方式和兩種剩餘子彈顯示：
  - 瞄準：M203 式，或用主槍目前的瞄具。
  - 剩餘子彈：和遊戲原本一樣的估算，或精確數量，可選擇開啟 HUD。
- server 設定檔可以調整重量、人機、後座、初速、散布、商人與價格。
- 移除模式：移除模組前先備份並清理存檔。
- 單機使用，不支援 Fika。

## 版本狀態

| 版本 | SPT | 狀態 |
|---|---|---|
| 2.0.1（tag `v2.0.1`） | 5.0.0 | 已發佈。server 模組與 client 外掛改用同一個 GUID；client 設定檔改名。 |
| 2.0.0（tag `v2.0.0`） | 5.0.0 | 已發佈。client 外掛已改寫為 IL2CPP 遊戲與 BepInEx 6 版本。 |
| 1.0.0（tag `v1.0.0`） | 4.1.3 | 已發佈 |

> **移除模組或升級 SPT：** 先執行移除模式，只會拿掉 Masterkey，主槍留著。沒有執行時，SPT 5.0 的存檔仍可使用，但含 Masterkey 的整組物品（例如掛著它的整把主槍）會被暫時收起，直到再裝回 Masterkey。詳見玩家說明 [`release/README.txt`](release/README.txt)。

## 安裝（玩家）

1. 關閉遊戲、server 與 launcher。
2. 把發佈的 zip 解壓到 SPT 根目錄（有 `SPT_Runtime` 與 `BepInEx` 的那一層）。完成後應該有：
   - `SPT_Runtime/user/mods/Masterkey/`
   - `BepInEx/plugins/Masterkey/`
3. 啟動 server。第一次啟動會建立 `SPT_Runtime/user/mods/Masterkey/config/config.jsonc`。

server 與 client 兩部分都要安裝。設定、移除與存檔救援方式寫在每個發佈包都附的 [`release/README.txt`](release/README.txt)。

## 從原始碼建置

需要：Windows、Windows PowerShell 5.1、Git、.NET SDK 10、[uv](https://docs.astral.sh/uv/)，以及一份只給開發用的 SPT 安裝。建置模型需要 Blender 5.2，建置 asset bundle 另外需要和遊戲 client 同版本的 Unity Editor；只改程式時，可以直接從發佈包取出 bundle（見 [CONTRIBUTING.md](CONTRIBUTING.md#model-and-asset-bundle)）。

```powershell
git clone https://github.com/Napoleon5566/masterkey.git
cd masterkey
copy local.settings.example.json local.settings.json   # 填入路徑
.\dev.cmd setup                                          # repo 內的 Python 環境與 .NET 工具
.\dev.cmd shell                                          # 開啟設定好環境的 PowerShell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-env.ps1 -WriteBaseline
dotnet test server/Masterkey.sln
dotnet test client/Masterkey.Logic.Tests
```

工具安裝的所有東西都留在 repo 資料夾內，不修改 `PATH`，也不寫入使用者或系統設定。

完整的開發環境、測試、asset bundle 與發佈包建置方式，請見 [CONTRIBUTING.md](CONTRIBUTING.md)（英文）。

## 專案結構

| 路徑 | 內容 |
|---|---|
| `server/` | server 模組（C#，.NET 10）。`Masterkey.Core` 是不依賴 SPT 的邏輯，`Masterkey.Server` 是 SPT 轉接層。 |
| `client/` | client 外掛。`Masterkey.Logic` 是不依賴遊戲的邏輯（供彈狀態機、瞄準、版本守門、握手），`Masterkey.Client` 是 Harmony patch。 |
| `blender/` | 以 headless Blender 從提取的遊戲模型與自製零件組出武器模型。 |
| `art/authored/` | 自製零件（護木、轉接座、後蓋、槍口環）與自製動作。 |
| `unity/` | 只用來建置 asset bundle 的 Unity 專案（prefab、animator controller、驗證器）。 |
| `tools/` | 環境檢查、建置、安裝、打包與驗證腳本。 |
| `release/` | 發佈包內附的玩家說明。 |
| `docs/` | 開發文件（英文）：[架構](docs/architecture.md)、[資產提取](docs/asset-extraction.md)、[移植到新版遊戲或 SPT](docs/porting.md)。 |

## 法律聲明

- 程式碼以 [MIT 授權](LICENSE) 發佈。
- 模型沿用遊戲本身模型的網格。自製零件的貼圖由本專案產生；其他貼圖在執行時引用玩家自己的遊戲檔案，不會重新散布。
- 提取的遊戲資產與反編譯的遊戲程式碼一律不提交到本 repo（由 `tools/ci/check_repo_hygiene.py` 檢查）。
- 本專案與遊戲開發商及 SPT 團隊無關。
