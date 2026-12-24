using System;
using System.Collections.Concurrent;

namespace Masterkey.Client.Framework
{
    /// <summary>背景執行緒的結果排入主執行緒，在 plugin 的 Update 執行。</summary>
    public static class MainThread
    {
        private static readonly ConcurrentQueue<Action> Queue = new ConcurrentQueue<Action>();

        public static void Post(Action action) => Queue.Enqueue(action);

        public static void Drain(Action<Exception> onError)
        {
            while (Queue.TryDequeue(out var action))
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    onError(e);
                }
            }
        }
    }
}
