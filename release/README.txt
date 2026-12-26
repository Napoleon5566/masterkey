Masterkey 下掛霰彈槍 {version}

僅支援 SPT 5.0.0（client 48982）。升級到其他 5.0.x 時，Masterkey 會警告並停用功能，但物品定義保留；升級到 5.1 以後，SPT 會因版本範圍不載入任何 server 模組（不只 Masterkey），含 Masterkey 的整組物品（例如掛著它的主槍）會被 SPT 暫時收起，裝上支援新版本的 Masterkey 後放回。想在升級前拿掉 Masterkey，先在 5.0.0 執行移除模式。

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
   server log 應出現 `SPT 5.0.0 OK`。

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
client 端在 BepInEx\config\com.napoleon5566.masterkey.cfg，也可以在遊戲中按 F12（SPT 內建的設定視窗）修改：
- Aim / Mode：M203（預設，和原版 M203 一樣的瞄準方式）或 MainSight（用主槍目前的瞄具）。改完後切回主槍、再切到 Masterkey 生效。
- Hud / Style：Native（預設，和遊戲原本一樣：不常駐顯示，檢查彈藥只顯示彈倉，依彈匣技能估算）或
  Masterkey（檢查彈藥顯示膛與彈倉的精確數量）。
- Hud / Enabled（預設關閉）、Anchor、Scale：Style 為 Masterkey 時，右下角常駐顯示膛與彈倉的開關、位置與大小。
F12 只顯示上面兩組。除錯、相容性提示、診斷這三組給開發與回報問題用，預設不顯示；
要顯示時在 cfg 檔的 [Visibility] 把 HideDebug、HideCompat、HideDiagnostics 改成 false，重開遊戲生效。

================================================================
回報問題
================================================================
Masterkey 會自動維護 BepInEx\plugins\Masterkey\diag\report.json（版本、連線狀態、功能狀態與最近的紀錄），
在連上 server 時與每次出現警告或錯誤時更新。回報問題時請附上這個檔案和 BepInEx\LogOutput.log。

================================================================
移除
================================================================
正常移除（建議）：先執行移除模式，會備份存檔，只拿掉 Masterkey 和裡面的子彈，主槍留著。
1. 關閉 server，把 SPT_Runtime\user\mods\Masterkey\config\config.jsonc 的
   "uninstall": { "enabled": false } 改成 true。
2. 啟動 server 一次，等 log 出現 [Masterkey] UNINSTALL complete。
   修改前的存檔備份在 SPT_Runtime\user\mods\Masterkey\backups\，移除清單在 UNINSTALL_REPORT.txt。
3. 關閉 server，刪除 SPT_Runtime\user\mods\Masterkey\ 與 BepInEx\plugins\Masterkey\。

直接刪除（沒有先執行移除模式）：存檔不會損壞。SPT 會把含 Masterkey 的整組物品暫時收起來，
例如掛著 Masterkey 的整把主槍，連同槍上的其他配件與子彈；登入後會收到一封說明的系統信。
之後裝回 Masterkey，這些物品會自動放回原處。

直接刪除後，想拿回主槍並永久拿掉 Masterkey：重新安裝 Masterkey，啟動 server 一次讓物品放回，
再依上面的「正常移除」執行移除模式後刪除。

================================================================
已知的無害紀錄
================================================================
- 遊戲的 errors.log 每次載入 Masterkey 時會出現 3 行
    bone patron_in_weapon_001 not found in GameObject masterkey_underbarrel
  （_002、_003 同樣）。遊戲會替彈倉的每一格找模型節點，彈倉內的子彈本來就被管子擋住、不顯示，
  所以模型沒有這些節點；遊戲記下這行後略過，不影響任何功能。
- BepInEx\LogOutput.log 會出現
    Cant find Weapon_root on: masterkey_underbarrel
  原版 M203 等下掛武器也會出現同樣的紀錄，不影響任何功能。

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
SPT 5.0.0 (client 48982) only. On other 5.0.x versions Masterkey warns and disables its features but keeps its item definitions. From 5.1 on, SPT loads no server mods at all (not only Masterkey) because of the version range, and puts away every item group that contains Masterkey (for example the rifle it is mounted on) until a Masterkey for the new version is installed. To take Masterkey out before upgrading, run the uninstall mode on 5.0.0 first.

Install: extract the zip into the SPT root (the folder with SPT_Runtime and BepInEx). Install both parts.
Uninstall (recommended): set "uninstall": { "enabled": true } in SPT_Runtime\user\mods\Masterkey\config\config.jsonc,
start the server once, wait for "[Masterkey] UNINSTALL complete", then delete SPT_Runtime\user\mods\Masterkey\
and BepInEx\plugins\Masterkey\. This removes only Masterkey and the shells in it; the rifle stays.
If you delete the mod without the uninstall mode, SPT keeps the profile playable and puts away every item group that
contains Masterkey (for example the whole rifle it is mounted on) until Masterkey is installed again. To get the rifle
back and remove Masterkey for good, reinstall Masterkey, start the server once, then run the uninstall mode.
Settings (F12) show Aim and Hud only; set HideDebug, HideCompat or HideDiagnostics to false under [Visibility] in
BepInEx\config\com.napoleon5566.masterkey.cfg to show the others. When reporting a problem, attach
BepInEx\plugins\Masterkey\diag\report.json (kept up to date automatically) and BepInEx\LogOutput.log.
The three "bone patron_in_weapon_00N not found" lines in errors.log and "Cant find Weapon_root" in LogOutput.log
are expected and harmless.
Single player only (no Fika). Code: MIT License.
