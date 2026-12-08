using System;

namespace MyVerseXRSDK
{
    /// <summary>内部触觉马甲连接、中控轮询与底层驱动节流参数（不向业务暴露硬件与协议细节）。</summary>
    internal sealed class VestOptions
    {
        internal const string DefaultLocalPlayerWebSocketUrl = "ws://127.0.0.1:18233/v1/tact/";

        internal float PollIntervalSeconds { get; set; } = 1f;
        internal float ErrorRetryIntervalSeconds { get; set; } = 3f;
        internal float ConnectRetryIntervalSeconds { get; set; } = 4f;
        internal float MinimumWriteIntervalSeconds { get; set; } = 0.08f;
        internal int MaximumQueuedSteps { get; set; } = 128;
        internal string LocalPlayerWebSocketUrl { get; set; } = DefaultLocalPlayerWebSocketUrl;

        internal VestOptions Capture()
        {
            if (!IsPositiveFinite(PollIntervalSeconds) ||
                !IsPositiveFinite(ErrorRetryIntervalSeconds) ||
                !IsPositiveFinite(ConnectRetryIntervalSeconds))
            {
                throw new ArgumentException("马甲轮询与重连间隔必须为有限正数");
            }
            if (!IsPositiveFinite(MinimumWriteIntervalSeconds) || MinimumWriteIntervalSeconds < 0.02f)
            {
                throw new ArgumentException("马甲最小写入间隔必须为不小于 0.02 秒的有限正数", nameof(MinimumWriteIntervalSeconds));
            }
            if (MaximumQueuedSteps <= 0 || MaximumQueuedSteps > 4096)
            {
                throw new ArgumentException("马甲脉冲队列容量必须在 1 到 4096 之间", nameof(MaximumQueuedSteps));
            }
            if (!string.IsNullOrEmpty(LocalPlayerWebSocketUrl))
            {
                ValidateWebSocketUrl(LocalPlayerWebSocketUrl, nameof(LocalPlayerWebSocketUrl));
            }
            return new VestOptions
            {
                PollIntervalSeconds = PollIntervalSeconds,
                ErrorRetryIntervalSeconds = ErrorRetryIntervalSeconds,
                ConnectRetryIntervalSeconds = ConnectRetryIntervalSeconds,
                MinimumWriteIntervalSeconds = MinimumWriteIntervalSeconds,
                MaximumQueuedSteps = MaximumQueuedSteps,
                LocalPlayerWebSocketUrl = LocalPlayerWebSocketUrl
            };
        }

        internal static void ValidateWebSocketUrl(string value, string parameterName)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var address) ||
                (address.Scheme != "ws" && address.Scheme != "wss"))
            {
                throw new ArgumentException("本机调试播放器地址必须为完整的 ws:// 或 wss:// 地址", parameterName);
            }
        }

        private static bool IsPositiveFinite(float value) => value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
