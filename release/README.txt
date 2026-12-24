Masterkey 下掛霰彈槍 {version}

僅支援 SPT 4.1.3（client 40743）。升級到其他 4.1.x 時，Masterkey 會警告並停用功能，但物品定義保留；升級到 4.2 以後，SPT 會因版本範圍拒絕載入所有 server 模組（不只 Masterkey），存檔中的 Masterkey 物品也會導致存檔無法載入。因此升級 SPT 前，一律先在 4.1.3 執行移除模式。

（English summary at the end.）

================================================================
簡介
================================================================
KAC Masterkey 風格的 M4 下掛泵動霰彈槍，掛在原版 AR 槍管的下掛位置。
- 12ga，膛 1 發＋彈倉 3 發。
- 用遊戲原本的下掛切換鍵切換；擊發後自動泵動，按裝填鍵逐發裝填。
- 比照原版 M203：沒有耐久、不會故障，不影響主槍。
- 由 Peacekeeper 販售（設定檔可改）。
- 單機使用，不支援 Fika。

================================================================
安裝
================================================================
1. 關閉遊戲、server 與 launcher。
2. 把 zip 解壓到 SPT 根目錄（有 SPT_Runtime 與 BepInEx 的那一層）。完成後應該有：
     SPT_Runtime\user\mods\Masterkey\
     BepInEx\plugins\Masterkey\
3. 啟動 server。第一次啟動會建立設定檔
     SPT_Runtime\user\mods\Masterkey\config\config.jsonc
   server log 應出現 `SPT 4.1.3 OK`。

server 與 client 兩部分都要安裝：
- 只裝 server：遊戲照常運作，但 Masterkey 只會照原版 M203 的方式運作：只能使用膛內的 1 發、
  只能往膛裝填，彈倉不作用，而且沒有任何提示。
- 只裝 client：遊戲會通知 MK-C004（握手失敗），Masterkey 功能停用。

更新版本：關閉 server 後解壓覆蓋即可。發佈包不含設定檔，原本的設定會保留。

================================================================
設定
================================================================
SPT_Runtime\user\mods\Masterkey\config\config.jsonc：重量、人機、後座、初速、散布、商人與價格、
跳蚤市場、移除模式等。數值超出範圍時會改用預設值並在 server log 警告（MK-S010）。
client 端在 BepInEx\config\com.masterkey.underbarrel.cfg，也可以在遊戲中按 F12（SPT 內建的設定視窗）修改：
- Aim / Mode：M203（預設，和原版 M203 一樣的瞄準方式）或 MainSight（用主槍目前的瞄具）。改完後切回主槍、再切到 Masterkey 生效。
- Hud / Style：Native（預設，和遊戲原本一樣：不常駐顯示，檢查彈藥只顯示彈倉，依彈匣技能估算）或
  Masterkey（檢查彈藥顯示膛與彈倉的精確數量）。
- Hud / Enabled（預設關閉）、Anchor、Scale：Style 為 Masterkey 時，右下角常駐顯示膛與彈倉的開關、位置與大小。

================================================================
移除與救援
================================================================
直接刪除模組前，必須先執行移除模式。存檔中若還有 Masterkey 物品，模組不在時 SPT 會把整個存檔標為無效（launcher 顯示 INVALID）。

正常移除：
1. 關閉 server，把 SPT_Runtime\user\mods\Masterkey\config\config.jsonc 的
   "uninstall": { "enabled": false } 改成 true。
2. 啟動 server 一次，等 log 出現 [Masterkey] UNINSTALL complete。
   修改前的存檔備份在 SPT_Runtime\user\mods\Masterkey\backups\，移除清單在 UNINSTALL_REPORT.txt。
3. 關閉 server，刪除 SPT_Runtime\user\mods\Masterkey\ 與 BepInEx\plugins\Masterkey\。

已經直接刪除、存檔變成 INVALID 時，依序嘗試，前一種不可行才用下一種：
1. 還原 SPT 備份：從 SPT_Runtime\user\profiles\backups\ 取回刪除模組前的那一份。
2. 在 SPT 4.1.3 重新安裝 Masterkey，執行上面的移除模式後再刪除。
3. 最後手段 removeModItemsFromProfile：只在前兩種都不可行時使用，例如已升級到 4.2 以後，Masterkey 無法再載入。
   1. 關閉 server，先手動複製整個 SPT_Runtime\user\profiles\ 作為備份。
   2. 使用前先了解五項副作用：
      (a) 刪除所有已移除模組的物品，不只 Masterkey。
      (b) 物品內的子物品（膛內與彈倉的 12ga）一起刪除，不退還。
      (c) 含該物品的武器 build 被刪除，信件中的該物品被移除。
      (d) 刪除後無法復原，只能用第 1 小步的備份還原。
      (e) 只處理 PMC 的物品，不含 scav。
   3. 把 SPT_Runtime\SPT_Data\configs\core.json 的 fixes.removeModItemsFromProfile 改成 true。
   4. 啟動 server 一次，確認 log 有 Deleting item id: … from inventory and insurance，且沒有 Failed to load profile；登入確認存檔可用。
   5. 關閉 server，把設定改回 false。
   6. 一定要改回。不改回的話，之後任何模組沒有載入時（暫時移除、資料夾改名，或版本範圍不符導致所有 server 模組都不載入），下次啟動會直接刪除所有 PMC 存檔中該模組的物品，不再出現 INVALID 讓你先備份。

================================================================
已知的無害紀錄
================================================================
- 遊戲的 errors.log 每次載入 Masterkey 時會出現 3 行
    bone patron_in_weapon_001 not found in GameObject masterkey_underbarrel
  （_002、_003 同樣）。遊戲會替彈倉的每一格找模型節點，彈倉內的子彈本來就被管子擋住、不顯示，
  所以模型沒有這些節點；遊戲記下這行後略過，不影響任何功能。

================================================================
已知限制
================================================================
- 沒有安裝 client 時，Masterkey 物品視窗的 4 列都顯示 CHAMBER（由左到右是膛、彈倉底、彈倉中、彈倉頂）。

================================================================
授權
================================================================
程式碼以 MIT 授權發佈（見 LICENSE）。模型的部分零件由遊戲內的模型改造。護木、轉接座、後蓋、槍口環的貼圖由本專案以程式產生；其他零件的貼圖在執行時引用你自己遊戲中的檔案，不包含在本發佈包內。

================================================================
English summary
================================================================
SPT 4.1.3 (client 40743) only. Before upgrading SPT, always run the uninstall mode on 4.1.3 first:
upgrading to 4.2 or later makes SPT refuse every server mod, and Masterkey items left in a profile stop it from loading.

Install: extract the zip into the SPT root (the folder with SPT_Runtime and BepInEx). Install both parts.
Uninstall: set "uninstall": { "enabled": true } in SPT_Runtime\user\mods\Masterkey\config\config.jsonc,
start the server once, wait for "[Masterkey] UNINSTALL complete", then delete SPT_Runtime\user\mods\Masterkey\
and BepInEx\plugins\Masterkey\. If you already deleted it and the profile shows INVALID, restore a backup from
SPT_Runtime\user\profiles\backups\ or reinstall Masterkey on 4.1.3 and run the uninstall mode.
The three "bone patron_in_weapon_00N not found" lines in errors.log are expected and harmless.
Single player only (no Fika). Code: MIT License.
