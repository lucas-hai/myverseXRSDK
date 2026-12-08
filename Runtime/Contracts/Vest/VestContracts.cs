using System;
using UnityEngine;

namespace MyVerseXRSDK
{
    /// <summary>触觉马甲连接状态。</summary>
    public enum VestConnectionState
    {
        /// <summary>马甲功能未启用或已关闭。</summary>
        Disabled = 0,
        /// <summary>已启用，正在等待中控后台为当前头显绑定马甲。</summary>
        WaitingForAssignment = 1,
        /// <summary>已收到目标马甲分配，正在等待授予系统蓝牙权限。</summary>
        RequestingPermission = 2,
        /// <summary>正在搜索目标马甲蓝牙信号。</summary>
        Scanning = 3,
        /// <summary>已发现目标马甲或本机调试通道，正在建立连接。</summary>
        Connecting = 4,
        /// <summary>马甲已就绪，可输出触觉反馈。</summary>
        Connected = 5,
        /// <summary>系统蓝牙未开启、设备不支持或权限被拒绝。</summary>
        Unavailable = 6
    }

    /// <summary>触觉马甲当前连接状态快照。</summary>
    public readonly struct VestSnapshot : IEquatable<VestSnapshot>
    {
        /// <summary>当前连接阶段。</summary>
        public VestConnectionState State { get; }

        /// <summary>中控当前分配给本机的目标马甲名称（未分配时为空字符串）。</summary>
        public string TargetVestName { get; }

        /// <summary>当前是否已就绪可输出触觉震动。</summary>
        public bool IsConnected => State == VestConnectionState.Connected;

        internal string ConnectedAddress { get; }
        internal int ReportedControlStatus { get; }

        internal VestSnapshot(VestConnectionState state, string targetVestName, string connectedAddress, int reportedControlStatus)
        {
            State = state;
            TargetVestName = targetVestName ?? string.Empty;
            ConnectedAddress = connectedAddress ?? string.Empty;
            ReportedControlStatus = reportedControlStatus;
        }

        public bool Equals(VestSnapshot other) =>
            State == other.State &&
            ReportedControlStatus == other.ReportedControlStatus &&
            string.Equals(TargetVestName, other.TargetVestName, StringComparison.Ordinal) &&
            string.Equals(ConnectedAddress, other.ConnectedAddress, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is VestSnapshot other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)State;
                hash = (hash * 397) ^ ReportedControlStatus;
                hash = (hash * 397) ^ (TargetVestName != null ? TargetVestName.GetHashCode() : 0);
                hash = (hash * 397) ^ (ConnectedAddress != null ? ConnectedAddress.GetHashCode() : 0);
                return hash;
            }
        }
    }

    /// <summary>
    /// 与具体硬件马达数量解耦的人体躯干空间区域（同时涵盖 6 个水平受击方位与常用解剖部位）。
    /// </summary>
    public enum VestRegion : byte
    {
        /// <summary>全身躯干。</summary>
        WholeBody = 0,
        /// <summary>正前胸（水平方向 [-30°, 30°)）。</summary>
        Front = 1,
        /// <summary>右前侧（水平方向 [30°, 90°)）。</summary>
        FrontRight = 2,
        /// <summary>右后侧（水平方向 [90°, 150°)）。</summary>
        BackRight = 3,
        /// <summary>正后背（水平方向 [150°, 210°)）。</summary>
        Back = 4,
        /// <summary>左后侧（水平方向 [210°, 270°)）。</summary>
        BackLeft = 5,
        /// <summary>左前侧（水平方向 [270°, 330°)）。</summary>
        FrontLeft = 6,
        /// <summary>左胸上部（适合心跳、左胸受击等局部反馈）。</summary>
        LeftChest = 7,
        /// <summary>右胸上部。</summary>
        RightChest = 8,
        /// <summary>上胸横区。</summary>
        UpperChest = 9,
        /// <summary>腹部区域。</summary>
        Abdomen = 10,
        /// <summary>上背与肩胛区域。</summary>
        UpperBack = 11,
        /// <summary>下背与腰部区域。</summary>
        LowerBack = 12
    }

    /// <summary>语义化触觉震动强度档位。</summary>
    public enum VestStrength : byte
    {
        /// <summary>轻度触感（如擦伤、轻微心跳、环境微震）。</summary>
        Light = 0,
        /// <summary>标准中等震感（常规受击默认档位）。</summary>
        Medium = 1,
        /// <summary>重度震感（重击、近距碰撞）。</summary>
        Heavy = 2,
        /// <summary>满强冲击（暴击、贴身爆炸）。</summary>
        Max = 3
    }

    /// <summary>单段触觉震动的强度变化包络。</summary>
    public enum VestEnvelope : byte
    {
        /// <summary>恒定强度。</summary>
        Constant = 0,
        /// <summary>渐强（从 0 上升到目标强度）。</summary>
        FadeIn = 1,
        /// <summary>渐弱（从目标强度衰减到 0）。</summary>
        FadeOut = 2,
        /// <summary>脉冲起伏（0 → 目标强度 → 0）。</summary>
        Pulse = 3,
        /// <summary>衰减回升（目标强度 → 0 → 目标强度）。</summary>
        Dip = 4
    }

    /// <summary>
    /// 触觉时间轴单段描述：以秒（durationSeconds）和归一化强度（amplitude 0~1）表达，
    /// 通过 Vibrate / Pause 显式区分震动段与静默停顿段。
    /// </summary>
    [Serializable]
    public struct VestHapticStep : IEquatable<VestHapticStep>
    {
        private const float MaxDurationSeconds = 65f;

        /// <summary>是否为静默停顿段（true 时不驱动马达，仅等待 durationSeconds 秒）。</summary>
        [Tooltip("勾选表示本段为两段震动之间的静默停顿间隔。")]
        public bool isPause;

        /// <summary>本段持续时长（秒）。</summary>
        [Range(0.02f, 10f), Tooltip("持续时长（秒）。")]
        public float durationSeconds;

        /// <summary>归一化震动强度（0~1）。</summary>
        [Range(0f, 1f), Tooltip("归一化震动强度（0~1）。")]
        public float amplitude;

        /// <summary>强度包络曲线。</summary>
        [Tooltip("震动强度随时间的变化曲线。")]
        public VestEnvelope envelope;

        /// <summary>创建一段震动步骤（时长单位：秒，强度范围：0~1）。</summary>
        public static VestHapticStep Vibrate(float durationSeconds, float amplitude = 0.565f, VestEnvelope envelope = VestEnvelope.Constant)
        {
            return new VestHapticStep
            {
                isPause = false,
                durationSeconds = SanitizeDuration(durationSeconds),
                amplitude = SanitizeAmplitude(amplitude),
                envelope = SanitizeEnvelope(envelope)
            };
        }

        /// <summary>按语义强度档位创建一段震动步骤。</summary>
        public static VestHapticStep Vibrate(float durationSeconds, VestStrength strength, VestEnvelope envelope = VestEnvelope.Constant) =>
            Vibrate(durationSeconds, ResolveAmplitude(strength), envelope);

        /// <summary>创建一段静默停顿步骤（时长单位：秒）。</summary>
        public static VestHapticStep Pause(float durationSeconds)
        {
            return new VestHapticStep
            {
                isPause = true,
                durationSeconds = SanitizeDuration(durationSeconds),
                amplitude = 0f,
                envelope = VestEnvelope.Constant
            };
        }

        /// <summary>将语义强度档位转换为 0~1 归一化强度。</summary>
        public static float ResolveAmplitude(VestStrength strength)
        {
            switch (strength)
            {
                case VestStrength.Light: return 0.35f;
                case VestStrength.Medium: return 0.565f;
                case VestStrength.Heavy: return 0.80f;
                case VestStrength.Max: return 1.0f;
                default: return 0.565f;
            }
        }

        internal VestHapticStep Sanitized() => isPause
            ? Pause(durationSeconds)
            : Vibrate(durationSeconds, amplitude, envelope);

        private static float SanitizeDuration(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f) return 0f;
            return Mathf.Clamp(value, 0f, MaxDurationSeconds);
        }

        private static float SanitizeAmplitude(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f) return 0f;
            return Mathf.Clamp01(value);
        }

        private static VestEnvelope SanitizeEnvelope(VestEnvelope value)
        {
            int clamped = Mathf.Clamp((int)value, (int)VestEnvelope.Constant, (int)VestEnvelope.Dip);
            return (VestEnvelope)clamped;
        }

        private static int QuantizeValue(float value)
        {
            if (float.IsNaN(value)) return int.MinValue;
            if (float.IsPositiveInfinity(value)) return int.MaxValue;
            if (float.IsNegativeInfinity(value)) return int.MinValue + 1;
            return Mathf.RoundToInt(value * 10000f);
        }

        public bool Equals(VestHapticStep other) =>
            isPause == other.isPause &&
            QuantizeValue(durationSeconds) == QuantizeValue(other.durationSeconds) &&
            QuantizeValue(amplitude) == QuantizeValue(other.amplitude) &&
            envelope == other.envelope;

        public override bool Equals(object obj) => obj is VestHapticStep other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = isPause ? 1 : 0;
                hash = (hash * 397) ^ QuantizeValue(durationSeconds);
                hash = (hash * 397) ^ QuantizeValue(amplitude);
                hash = (hash * 397) ^ (int)envelope;
                return hash;
            }
        }
    }
}
