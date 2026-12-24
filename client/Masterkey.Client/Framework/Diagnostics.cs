using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Masterkey.Logic.Framework;

namespace Masterkey.Client.Framework
{
    /// <summary>
    /// 寫出 <c>diag-&lt;UTC&gt;.json</c>到 <c>BepInEx/plugins/Masterkey/diag/</c>。
    /// 主執行緒只取快照（&lt; 5ms，Debug 記錄耗時），序列化與寫檔在背景執行緒。
    /// </summary>
    public sealed class Diagnostics
    {
        private readonly Runtime _runtime;
        private readonly string _directory;
        private readonly Func<IReadOnlyList<string>> _incompatible;
        private readonly Func<Masterkey.Logic.Feed.FeedState?> _feed;

        public Diagnostics(Runtime runtime, string directory, Func<IReadOnlyList<string>> incompatible, Func<Masterkey.Logic.Feed.FeedState?> feed)
        {
            _runtime = runtime;
            _directory = directory;
            _incompatible = incompatible;
            _feed = feed;
        }

        public void Write()
        {
            var watch = Stopwatch.StartNew();
            var startup = _runtime.Startup;
            var groups = _runtime.Groups;
            var snapshot = new DiagnosticsSnapshot
            {
                Utc = DateTime.UtcNow,
                ClientBuild = startup.ClientBuild?.ToString() ?? "unknown",
                PluginVersion = MasterkeyPlugin.Version,
                ServerModVersion = startup.Config?.ModVersion ?? "",
                HandshakeState = DiagnosticsBuilder.HandshakeStateOf(startup),
                HandshakeCode = startup.HandshakeOutcome is string outcome && outcome != "ready" ? outcome : null,
                Config = startup.Config,
                Groups = GroupStateMachine.Order.ToDictionary(g => g, g => DiagnosticsBuilder.Group(groups, g)),
                IncompatiblePlugins = _incompatible(),
                // 在 raid 中且手上是 Masterkey 時才有（bridge 切出時清除狀態）。
                FeedSnapshot = _feed() is { } feed ? Masterkey.Logic.Feed.FeedSnapshot.ToJson(feed) : null,
                RecentLog = _runtime.Log.Recent(),
            };
            watch.Stop();
            _runtime.Log.Debug($"diagnostics snapshot took {watch.Elapsed.TotalMilliseconds:F2} ms");

            Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(_directory);
                    var path = Path.Combine(_directory, DiagnosticsBuilder.FileName(snapshot.Utc));
                    File.WriteAllText(path, DiagnosticsBuilder.Build(snapshot), new UTF8Encoding(false));
                    _runtime.Log.Info("diagnostics saved: " + path);
                    _runtime.Notify.Now(Texts.DiagnosticsSaved(path));
                }
                catch (Exception e)
                {
                    _runtime.Log.Warn("MK-C020", "diagnostics failed: " + e.Message);
                    _runtime.Notify.Now(Texts.DiagnosticsFailed(e.Message));
                }
            });
        }
    }
}
