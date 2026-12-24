using System;
using System.Diagnostics;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using Masterkey.Logic.Framework;

namespace Masterkey.Client.Framework
{
    /// <summary>
    /// 版本守門的版本來源。client build 取自 EscapeFromTarkov.exe 檔案版本的第 4 段（與 check-env 相同，
    /// `0.16.9.40743`），讀二進位欄位 FilePrivatePart，不讀字串（遊戲內 Mono 讀字串少一個字元）。SPT 版本取自 `com.SPT.core` 的 BepInEx metadata，取不到時改讀 spt-common 的
    /// AssemblyInformationalVersion。
    /// </summary>
    public sealed class VersionGate : IVersionSource
    {
        private readonly ClientSettings _settings;
        private readonly ClientLog _log;

        public VersionGate(ClientSettings settings, ClientLog log)
        {
            _settings = settings;
            _log = log;
        }

        public int? ClientBuild()
        {
            var forced = _settings.ForceClientBuild;
            if (forced > 0) return forced;
            try
            {
                // Assembly-CSharp 在全域命名空間也有 Paths，必須寫完整名稱。
                var info = FileVersionInfo.GetVersionInfo(BepInEx.Paths.ExecutablePath);
                // 兩種來源都記錄，版本守門判斷錯誤時可以直接從 log 核對。
                _log.Info($"exe file version: fields {info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}, string '{info.FileVersion}'");
                return VersionGateLogic.ClientBuildFrom(info.FilePrivatePart, info.FileVersion);
            }
            catch (Exception e)
            {
                _log.Warn("MK-C001", "cannot read the exe file version: " + e.Message);
                return null;
            }
        }

        public string? SptVersion()
        {
            try
            {
                if (Chainloader.PluginInfos.TryGetValue("com.SPT.core", out var info) && info?.Metadata?.Version != null)
                    return info.Metadata.Version.ToString();
            }
            catch (Exception)
            {
                // 改用備援。
            }
            try
            {
                var asm = typeof(SPT.Common.Http.RequestHandler).Assembly;
                return asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
