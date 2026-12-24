using Masterkey.Logic.Framework;

namespace Masterkey.Client.Framework
{
    /// <summary>patch 主體取得共用物件的入口。握手完成前 <see cref="Config"/> 為 null。</summary>
    public sealed class Runtime
    {
        public Runtime(GroupStateMachine groups, StartupSequence startup, ClientLog log, Notify notify, ClientSettings settings, PatchRegistry registry)
        {
            Groups = groups;
            Startup = startup;
            Log = log;
            Notify = notify;
            Settings = settings;
            Registry = registry;
        }

        public static Runtime? Current { get; set; }

        public GroupStateMachine Groups { get; }
        public StartupSequence Startup { get; }
        public ClientLog Log { get; }
        public Notify Notify { get; }
        public ClientSettings Settings { get; }
        public PatchRegistry Registry { get; }

        public HandshakeConfig? Config => Startup.Config;
    }
}
