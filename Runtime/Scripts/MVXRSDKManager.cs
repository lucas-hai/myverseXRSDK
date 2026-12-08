using UnityEngine;

namespace MyVerseXRSDK
{



    /// <summary>
    /// 框架根节点
    /// </summary>
    //[DefaultExecutionOrder(-1000)]
    internal class MVXRSDKManager : MonoBehaviour
    {
        private bool m_Started;

        private void Awake()
        {
            EnsureManagersStarted();
        }

        internal void EnsureManagersStarted()
        {
            if (m_Started) return;
            m_Started = true;
            RoomManager.Start();
            BusinessManager.Start();
            NetworkTransformManager.Start();
            SpaceManager.Start();
            if (Application.isPlaying)
            {
                DontDestroyOnLoad(gameObject);
            }
        }
        private void OnApplicationQuit()
        {
            // 尽力而为：SendAsync 异步排队，进程退出瞬间可能丢；已 UnInit 时内部守卫直接跳过
            RoomManager.ReportDeviceOffline();
            SocketSystem.Clear();
        }

        private void OnDestroy()
        {
            // 宿主对象被意外销毁或退出 PlayMode 时兜底回收会话与原生资源，防止静态单例悬挂锁死
            MVXRSDK.NotifyHostDestroyed(transform);
        }


    }


}


