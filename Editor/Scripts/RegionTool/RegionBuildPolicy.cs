using System;
using System.Collections.Generic;
using UnityEngine;

namespace MyVerseXRSDK.Editor
{
    internal enum BuildIssueSeverity { None, Warning, Error }

    internal readonly struct RegionBuildIssue
    {
        internal BuildIssueSeverity Severity { get; }
        internal string Message { get; }
        internal RegionBuildIssue(BuildIssueSeverity severity, string message) { Severity = severity; Message = message; }
    }

    /// <summary>地块条目与环境组的统一几何/唯一性校验，供编辑器保存、重新封签与出包检查共同执行。</summary>
    internal static class RegionEntryValidation
    {
        internal static bool TryValidateEntry(LocalRegionData entry, out string error)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.id))
            {
                error = "地块条目或 id 不能为空";
                return false;
            }
            if (!IsFinitePositive(entry.len) || !IsFinitePositive(entry.width))
            {
                error = $"地块 [{entry.id}] 的长宽必须为有限正数";
                return false;
            }
            if (!IsFiniteVector(entry.position) || !IsFiniteVector(entry.rotation))
            {
                error = $"地块 [{entry.id}] 的坐标或旋转角度包含非法数值（NaN/Infinity）";
                return false;
            }
            error = null;
            return true;
        }

        internal static bool TryValidateSet(EnvironmentTileSet set, out string error)
        {
            if (set == null || set.entries == null)
            {
                error = "地块组不存在";
                return false;
            }
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < set.entries.Count; i++)
            {
                var entry = set.entries[i];
                if (!TryValidateEntry(entry, out error)) return false;
                if (!seenIds.Add(entry.id))
                {
                    error = $"地块组包含重复 id：{entry.id}";
                    return false;
                }
            }
            error = null;
            return true;
        }

        private static bool IsFinitePositive(float value) => value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool IsFiniteVector(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);
    }

    /// <summary>同一份显式配置同时服务CI和交互构建，不因运行模式自动放行错误。</summary>
    internal static class RegionBuildPolicy
    {
        internal static RegionBuildIssue Evaluate(MVXRSDKSettingsAsset settings, LocalRegionDataList data)
        {
            if (settings != null && !settings.requireSpatialDataForBuild) return default;
            if (data == null) return Error("空间构建需要LocalRegionData资产；不使用空间时请显式关闭设置中的空间构建要求");
            var environment = data.activeEnvironment;
            if (settings != null && settings.activeEnvironment != environment)
                return Error("SDK设置与地块资产的激活环境不一致，请先同步环境");
            var set = data.GetSet(environment);
            if (set == null || set.entries == null || set.entries.Count == 0)
                return Error("空间构建的激活地块组不存在或为空");
            if (!RegionEntryValidation.TryValidateSet(set, out string entryError))
                return Error("激活地块组数据无效：" + entryError);
            if (!RegionDataSeal.Verify(set)) return Error("激活地块组封签无效，请通过编辑工具重新上传并封签");
            if (environment == SdkEnvironment.Production) return default;
            string message = "本次构建使用非正式地块环境：" + SdkAuthStore.EnvDisplayName(environment);
            return new RegionBuildIssue(settings != null && settings.failOnNonProductionBuild
                ? BuildIssueSeverity.Error : BuildIssueSeverity.Warning, message);
        }

        private static RegionBuildIssue Error(string message) => new RegionBuildIssue(BuildIssueSeverity.Error, message);
    }
}
