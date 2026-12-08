using System;
using System.Threading;
using UnityEngine;

namespace MyVerseXRSDK
{
    public static partial class MVXRSDK
    {
        private static readonly object clientGate = new object();
        private static SdkClient activeClient;
        private static long nextRuntimeId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaleClientOnSubsystemRegistration()
        {
            SdkClient stale;
            lock (clientGate)
            {
                stale = activeClient;
                if (stale == null || (stale.State != SdkClientState.Disposed && !stale.IsHostDead)) return;
            }
            try { stale.Dispose(); }
            catch { /* 宿主已在退出期销毁时忽略残留清理异常 */ }
            finally
            {
                lock (clientGate)
                {
                    if (ReferenceEquals(activeClient, stale) && (stale.State == SdkClientState.Disposed || stale.IsHostDead))
                        activeClient = null;
                }
            }
        }

        /// <summary>在 Unity 主线程创建但不启动客户端；同一进程只允许一个未释放的实例。</summary>
        public static SdkClient Create(SdkOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            var captured = options.Capture();
            ResetStaleClientOnSubsystemRegistration();
            lock (clientGate)
            {
                if (activeClient != null)
                    throw new InvalidOperationException("已有活动 SDK 客户端，请等待其完全释放后再创建");
                var client = new SdkClient(Interlocked.Increment(ref nextRuntimeId), captured, ReleaseClient);
                activeClient = client;
                return client;
            }
        }

        private static void ReleaseClient(SdkClient owner)
        {
            lock (clientGate)
            {
                if (ReferenceEquals(activeClient, owner)) activeClient = null;
            }
        }
    }
}
