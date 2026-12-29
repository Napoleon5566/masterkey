Masterkey 下掛霰彈槍 {version}

Masterkey 1.1.1 的版本確認接受 SPT 4.1.3～4.1.7。1.1.0 在 SPT 4.1.7 做過遊戲內測試；1.1.1 還沒有在任何 SPT 版本做過遊戲內測試，不保證能正常運作。
SPT 4.1.3～4.1.6 請不要用 1.1.0：它是用 SPT 4.1.7 編譯的，SPT server 會拒絕用較新版本編譯的模組。
版本確認也要求遊戲 client build 是 40743。沒有通過時，client 的功能會停用並顯示通知。SPT 5.0.0 請用 2.x。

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
   server log 應出現 `SPT 4.1.7 OK`（數字是你的 SPT 版本）。

server 與 client 兩部分都要安裝：
- 只裝 server：遊戲照常運作，但 Masterkey 只會照原版 M203 的方式運作：只能使用膛內的 1 發、
  只能往膛裝填，彈倉不作用，而且沒有任何提示。
- 只裝 client：遊戲會通知 MK-C004（握手失敗），Masterkey 功能停用。

更新版本：關閉 server 後解壓覆蓋即可。發佈包不含設定檔，原本的設定會保留。
從 1.0.0 更新：client 設定檔改名為 com.napoleon5566.masterkey.cfg，舊的 com.masterkey.underbarrel.cfg 不會再被讀取，
F12 的設定要重新設定。從 1.0.0 直接更新沒有測試過，更新前請先備份 SPT_Runtime\user\profiles\。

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

================================================================
移除
================================================================
正常移除（建議）：先執行移除模式，會備份存檔，只拿掉 Masterkey 和裡面的子彈，主槍留著。
1. 關閉 server，把 SPT_Runtime\user\mods\Masterkey\config\config.jsonc 的
   "uninstall": { "enabled": false } 改成 true。
2. 啟動 server 一次，等 log 出現 [Masterkey] UNINSTALL complete。
   修改前的存檔備份在 SPT_Runtime\user\mods\Masterkey\backups\，移除清單在 UNINSTALL_REPORT.txt。
3. 關閉 server，刪除 SPT_Runtime\user\mods\Masterkey\ 與 BepInEx\plugins\Masterkey\。

沒有先執行移除模式就直接刪除時：
- SPT 4.1.7（測試過）：存檔可以登入。SPT 會把裝著 Masterkey 的整把槍連同配件與子彈收起來，並寄一封系統信。
  裝回 Masterkey 並啟動 server 後，物品全部回到原位，之後可以執行移除模式。
- SPT 4.1.3（用測試物品測試過）：存檔中有已移除模組的物品時，launcher 顯示 INVALID，無法登入。
  還原備份或重新安裝能不能救回，沒有測試過。
- SPT 4.1.4～4.1.6：沒有測試過。

================================================================
已知的紀錄
================================================================
- 在 SPT 4.1.3 測試 1.0.0 時，遊戲的 errors.log 每次載入 Masterkey 會出現 3 行
    bone patron_in_weapon_001 not found in GameObject masterkey_underbarrel
  （_002、_003 同樣）。原因是模型沒有替彈倉的每一格做節點。當時的測試中沒有看到它影響功能。

================================================================
已知限制
================================================================
- 在 SPT 4.1.3 測試時，沒有安裝 client 的話，Masterkey 物品視窗的 4 列都顯示 CHAMBER。

================================================================
授權
================================================================
程式碼以 MIT 授權發佈（見 LICENSE）。模型的部分零件由遊戲內的模型改造。護木、轉接座、後蓋、槍口環的貼圖由本專案以程式產生；其他零件的貼圖在執行時引用你自己遊戲中的檔案，不包含在本發佈包內。

================================================================
English summary
================================================================
The version checks of Masterkey 1.1.1 accept SPT 4.1.3 to 4.1.7. 1.1.0 was tested in game on SPT 4.1.7; 1.1.1 has not been tested in game on any SPT version and is not guaranteed to work properly.
Do not use 1.1.0 on SPT 4.1.3 to 4.1.6: it was built against SPT 4.1.7, and the SPT server rejects mods built against a newer version.
The version check also requires game client build 40743. When it fails, the client features are disabled and a notice is shown. For SPT 5.0.0, use 2.x.

Install: extract the zip into the SPT root (the folder with SPT_Runtime and BepInEx). Install both parts.
Updating from 1.0.0: the client settings file is now BepInEx\config\com.napoleon5566.masterkey.cfg. The old
com.masterkey.underbarrel.cfg is no longer read, so set the F12 settings again. Updating directly from 1.0.0 has not been
tested; back up SPT_Runtime\user\profiles\ first.
Uninstall (recommended): set "uninstall": { "enabled": true } in SPT_Runtime\user\mods\Masterkey\config\config.jsonc,
start the server once, wait for "[Masterkey] UNINSTALL complete", then delete SPT_Runtime\user\mods\Masterkey\
and BepInEx\plugins\Masterkey\. This removes only Masterkey and the shells in it; the rifle stays.
If you delete the mod without the uninstall mode: on SPT 4.1.7 (tested) the profile still loads, SPT puts away the whole
rifle Masterkey is mounted on with its attachments and ammunition, and everything returns to its place after Masterkey is
installed again and the server is started. On SPT 4.1.3 (tested with a test item) a profile with items from a removed mod
is shown as INVALID and cannot be used; recovering it with a backup or by reinstalling has not been tested. 4.1.4 to 4.1.6
have not been tested.
In 1.0.0 tests on SPT 4.1.3, errors.log showed three "bone patron_in_weapon_00N not found" lines each time Masterkey was
loaded; no effect on its features was seen in those tests.
Single player only (no Fika). Code: MIT License.
