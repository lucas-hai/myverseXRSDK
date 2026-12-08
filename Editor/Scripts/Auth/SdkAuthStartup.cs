using UnityEditor;
using UnityEngine;

namespace MyVerseXRSDK.Editor
{
    using SessionState = UnityEditor.SessionState;
    /// <summary>
    /// 导入 SDK / 打开工程时自动弹验证面板（未验证时）。
    /// 每个编辑器会话最多自动弹一次（SessionState）——域重载（每次编译脚本）不重复骚扰；
    /// 批处理/CI 无人值守不弹窗。验证通过后永不自动弹，可从菜单手动打开。
    /// </summary>
    [InitializeOnLoad]
    internal static class SdkAuthStartup
    {
        private const string SessionKey = "MVXRSDK_AuthPromptShown";

        static SdkAuthStartup()
        {
            // 延迟到首帧 update：批处理 CI 也需执行旧版地块迁移，但绝不打开交互窗口
            EditorApplication.update += ShowOnce;
        }

        private static void ShowOnce()
        {
            EditorApplication.update -= ShowOnce;
            // 旧版地块数据迁移挂启动钩子（幂等）：覆盖批处理 CI 与"只出包不开面板"的工程
            RegionDataMigration.MigrateIfNeeded(RegionDataMigration.FindDataList());
            if (Application.isBatchMode) return;
            if (SessionState.GetBool(SessionKey, false)) return;
            SessionState.SetBool(SessionKey, true);
            // 离线环境无验证概念，不自动弹窗骚扰
            if (SdkAuthStore.ActiveEnvironment == SdkEnvironment.Offline) return;
            if (SdkAuthStore.IsVerified) return;
            SdkAuthWindow.Open();
        }
    }
}
