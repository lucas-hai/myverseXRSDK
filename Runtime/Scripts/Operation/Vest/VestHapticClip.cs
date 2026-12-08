using System;
using UnityEngine;

namespace MyVerseXRSDK
{
    /// <summary>
    /// 可复用触觉震动片段资产（类似 AudioClip）：由策划在 Inspector 中可视化配置作用部位、
    /// 分段时长（秒）、归一化强度（0~1）、包络曲线与停顿间隔，并支持编辑器本机一键试听；
    /// 业务代码直接引用该资产调用 client.Vest.Play(clip) 或 PlayHit(wearer, hitPos, clip)，无需在 C# 中硬编码参数。
    /// </summary>
    [CreateAssetMenu(menuName = "MyVerse XR SDK/Vest Haptic Clip", fileName = "VestHapticClip")]
    public sealed class VestHapticClip : ScriptableObject
    {
        [Tooltip("默认作用的人体躯干区域（通过 PlayHit 或带部位参数的 Play 重载调用时可被动态覆盖）。")]
        public VestRegion region = VestRegion.WholeBody;

        [Tooltip("按时间顺序依次执行的震动段或静默停顿段。")]
        public VestHapticStep[] steps =
        {
            VestHapticStep.Vibrate(0.2f, VestStrength.Medium, VestEnvelope.Constant)
        };

        /// <summary>捕获经范围清洗后的独立步骤快照，防止播放期间修改资产污染在途队列。</summary>
        internal VestHapticStep[] CaptureSteps()
        {
            if (steps == null || steps.Length == 0) return Array.Empty<VestHapticStep>();
            var copy = new VestHapticStep[steps.Length];
            for (int i = 0; i < steps.Length; i++)
            {
                copy[i] = steps[i].Sanitized();
            }
            return copy;
        }
    }
}
