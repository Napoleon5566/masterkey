using System;
using System.Collections.Generic;
using EFT.Communications;
using EFT.UI;
using Masterkey.Logic.Framework;
using UnityEngine;

namespace Masterkey.Client.Framework
{
    /// <summary>
    /// 遊戲內通知（`EFT.Communications.NotificationManager.DisplayWarningNotification`）。
    /// 主選單通知排隊，等主選單畫面（<c>CommonUI.MenuScreen</c>，<c>CommonUI.cs:14</c>）目前可見且已穩定 1.5 秒才顯示
    /// （<c>MenuVisibleGate</c>）；每個錯誤碼只顯示一次。<c>MenuUI</c> 在載入畫面時就已建立，不能當依據。
    /// 不依賴任何 patch：版本守門停用所有群組時也要能通知。
    /// </summary>
    public sealed class Notify : INotify
    {
        private readonly ClientLog _log;
        private readonly Queue<(string Code, string Message)> _pending = new Queue<(string, string)>();
        private readonly MenuVisibleGate _menu = new MenuVisibleGate();
        private readonly HashSet<string> _shownCodes = new HashSet<string>();
        private readonly object _lock = new object();

        public Notify(ClientLog log)
        {
            _log = log;
        }

        public void OnMainMenu(string code, string message)
        {
            lock (_lock)
            {
                if (!_shownCodes.Add(code)) return;
                _pending.Enqueue((code, message));
            }
        }

        /// <summary>raid 中的即時通知（守門、MK-C020），每個錯誤碼只顯示一次。</summary>
        public void Once(string code, string message)
        {
            lock (_lock)
            {
                if (!_shownCodes.Add(code)) return;
            }
            MainThread.Post(() => Show(message));
        }

        /// <summary>每次都顯示（例如診斷完成）。</summary>
        public void Now(string message) => MainThread.Post(() => Show(message));

        /// <summary>主執行緒每幀呼叫。</summary>
        public void Tick()
        {
            lock (_lock)
            {
                if (_pending.Count == 0) return;
            }
            if (!_menu.Update(MenuVisible(), Time.realtimeSinceStartup)) return;
            while (true)
            {
                (string Code, string Message) item;
                lock (_lock)
                {
                    if (_pending.Count == 0) return;
                    item = _pending.Dequeue();
                }
                // log 記下實際顯示的時間。
                _log.Info("main menu notice shown: " + item.Code);
                Show(item.Message);
            }
        }

        private static bool MenuVisible()
        {
            try
            {
                if (!MonoBehaviourSingleton<CommonUI>.Instantiated) return false;
                var screen = MonoBehaviourSingleton<CommonUI>.Instance.MenuScreen;
                return screen != null && screen.gameObject.activeInHierarchy;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void Show(string message)
        {
            try
            {
                NotificationManager.DisplayWarningNotification(message, ENotificationDurationType.Long);
            }
            catch (Exception e)
            {
                // 通知失敗時只記錄。
                _log.Warn("MK-C020", "notification failed: " + e.Message + " | " + message);
            }
        }
    }
}
