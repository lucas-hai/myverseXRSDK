using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace MyVerseXRSDK
{
    internal readonly struct VestTrackSpec
    {
        internal string ActionType { get; }
        internal string IntensityMode { get; }
        internal bool Once { get; }
        internal string StopName { get; }
        internal int Interval { get; }
        internal int StartTime { get; }
        internal int EndTime { get; }
        internal int StartIntensity { get; }
        internal int EndIntensity { get; }
        internal int[] Indices { get; }

        internal VestTrackSpec(string actionType, string intensityMode, bool once, string stopName, int interval,
            int startTime, int endTime, int startIntensity, int endIntensity, int[] indices)
        {
            ActionType = string.IsNullOrEmpty(actionType) ? "Shake" : actionType;
            IntensityMode = string.IsNullOrEmpty(intensityMode) ? "Const" : intensityMode;
            Once = once;
            StopName = stopName ?? string.Empty;
            Interval = Mathf.Max(0, interval);
            StartTime = Mathf.Clamp(startTime, 0, ushort.MaxValue);
            EndTime = Mathf.Clamp(endTime, 0, ushort.MaxValue);
            StartIntensity = Mathf.Clamp(startIntensity, 0, byte.MaxValue);
            EndIntensity = Mathf.Clamp(endIntensity, 0, byte.MaxValue);
            Indices = indices ?? Array.Empty<int>();
        }
    }

    internal readonly struct VestEffectSpec
    {
        internal string Name { get; }
        internal string Uuid { get; }
        internal bool Keep { get; }
        internal VestTrackSpec[] Tracks { get; }

        internal VestEffectSpec(string name, string uuid, bool keep, VestTrackSpec[] tracks)
        {
            Name = string.IsNullOrEmpty(name) ? "Vibration" : name;
            Uuid = string.IsNullOrEmpty(uuid) ? Name : uuid;
            Keep = keep;
            Tracks = tracks ?? Array.Empty<VestTrackSpec>();
        }
    }

    /// <summary>内部人体躯干区域到 TrueGear 硬件点阵映射与协议载荷序列化器（不对业务暴露硬件马达编号）。</summary>
    internal static class VestTopology
    {
        // TrueGear 硬件物理点阵：前胸 5行x4列 (0–19)，后背 5行x4列 (100–119)。
        private static readonly int[] WholeBodyMotors =
        {
            0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19,
            100, 101, 102, 103, 104, 105, 106, 107, 108, 109,
            110, 111, 112, 113, 114, 115, 116, 117, 118, 119
        };

        // 与 VestRegion 枚举序号一一对应的人体躯干分区映射。
        private static readonly int[][] MotorsByRegion =
        {
            WholeBodyMotors,                                                        // WholeBody
            new[] { 1, 2, 5, 6, 9, 10, 13, 14, 17, 18 },                            // Front
            new[] { 3, 7, 11, 15, 19 },                                             // FrontRight
            new[] { 103, 107, 111, 115, 119 },                                      // BackRight
            new[] { 101, 102, 105, 106, 109, 110, 113, 114, 117, 118 },             // Back
            new[] { 100, 104, 108, 112, 116 },                                      // BackLeft
            new[] { 0, 4, 8, 12, 16 },                                              // FrontLeft
            new[] { 0, 1, 4, 5 },                                                   // LeftChest
            new[] { 2, 3, 6, 7 },                                                   // RightChest
            new[] { 0, 1, 2, 3, 4, 5, 6, 7 },                                       // UpperChest
            new[] { 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19 },                 // Abdomen
            new[] { 100, 101, 102, 103, 104, 105, 106, 107 },                       // UpperBack
            new[] { 108, 109, 110, 111, 112, 113, 114, 115, 116, 117, 118, 119 }    // LowerBack
        };

        internal static bool IsValidRegion(VestRegion region) =>
            (int)region >= 0 && (int)region < MotorsByRegion.Length;

        internal static int[] GetRegionMotors(VestRegion region)
        {
            int slot = (int)region;
            if (slot < 0 || slot >= MotorsByRegion.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(region), "未知的人体躯干区域");
            }
            return MotorsByRegion[slot];
        }

        /// <summary>由穿戴者朝向、穿戴者世界位置与攻击源世界位置解算水平 60° 受击方位；重叠或垂直攻击回退 WholeBody。</summary>
        internal static VestRegion ResolveHitRegion(Vector3 wearerForward, Vector3 wearerPosition, Vector3 hitSourcePosition)
        {
            Vector3 directionToSource = hitSourcePosition - wearerPosition;
            wearerForward.y = 0f;
            directionToSource.y = 0f;
            if (wearerForward.sqrMagnitude < 1e-8f || directionToSource.sqrMagnitude < 1e-8f)
            {
                return VestRegion.WholeBody;
            }
            // 正前为 0°、顺时针向右为正角；偏移 +30° 使正前覆盖 [-30°, 30°)。
            float crossY = wearerForward.z * directionToSource.x - wearerForward.x * directionToSource.z;
            float dot = Vector3.Dot(wearerForward, directionToSource);
            float clockwiseDegrees = Mathf.Atan2(crossY, dot) * Mathf.Rad2Deg;
            int slot = Mathf.FloorToInt(Mathf.Repeat(clockwiseDegrees + 30f, 360f) / 60f) % 6;
            return (VestRegion)((int)VestRegion.Front + slot);
        }

        /// <summary>将归一化的业务步骤（秒 + 0~1 强度）编译为底层硬件驱动载荷。</summary>
        internal static VestEffectSpec BuildStepEffect(int[] motors, VestHapticStep sanitizedStep)
        {
            int durationMilliseconds = ToHardwareMilliseconds(sanitizedStep.durationSeconds);
            int hardwareIntensity = ToHardwareIntensity(sanitizedStep.amplitude);
            string intensityMode = ResolveEnvelope(sanitizedStep.envelope, hardwareIntensity, out int startIntensity, out int endIntensity);
            var track = new VestTrackSpec(
                actionType: "Shake",
                intensityMode: intensityMode,
                once: false,
                stopName: string.Empty,
                interval: 0,
                startTime: 0,
                endTime: durationMilliseconds,
                startIntensity: startIntensity,
                endIntensity: endIntensity,
                indices: motors);
            return new VestEffectSpec("Vibration", "Vibration", false, new[] { track });
        }

        internal static int ToHardwareMilliseconds(float durationSeconds) =>
            Mathf.Clamp(Mathf.RoundToInt(durationSeconds * 1000f), 1, ushort.MaxValue);

        internal static int ToHardwareIntensity(float amplitude) =>
            Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(amplitude) * byte.MaxValue), 1, byte.MaxValue);

        internal static string SerializeEffectJson(VestEffectSpec effect)
        {
            var tracksArray = new JArray();
            for (int i = 0; i < effect.Tracks.Length; i++)
            {
                var track = effect.Tracks[i];
                tracksArray.Add(new JObject
                {
                    ["start_time"] = track.StartTime,
                    ["end_time"] = track.EndTime,
                    ["stop_name"] = track.StopName,
                    ["start_intensity"] = track.StartIntensity,
                    ["end_intensity"] = track.EndIntensity,
                    ["intensity_mode"] = track.IntensityMode,
                    ["action_type"] = track.ActionType,
                    ["once"] = track.Once ? "True" : "False",
                    ["interval"] = track.Interval,
                    ["index"] = new JArray(track.Indices)
                });
            }
            var root = new JObject
            {
                ["name"] = effect.Name,
                ["uuid"] = effect.Uuid,
                ["keep"] = effect.Keep ? "True" : "False",
                ["tracks"] = tracksArray
            };
            return root.ToString(Formatting.None);
        }

        private static string ResolveEnvelope(VestEnvelope envelope, int intensity, out int startIntensity, out int endIntensity)
        {
            startIntensity = intensity;
            endIntensity = intensity;
            switch (envelope)
            {
                case VestEnvelope.FadeIn:
                    startIntensity = 0;
                    return "Fade";
                case VestEnvelope.FadeOut:
                    endIntensity = 0;
                    return "Fade";
                case VestEnvelope.Pulse:
                    startIntensity = 0;
                    return "FadeInAndOut";
                case VestEnvelope.Dip:
                    endIntensity = 0;
                    return "FadeInAndOut";
                default:
                    return "Const";
            }
        }
    }
}
