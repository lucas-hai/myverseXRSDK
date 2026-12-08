using System;
using System.Collections;
using Unity.WebRTC;
using UnityEngine;

namespace MyVerseXRSDK
{
    internal sealed partial class WebRtcMediaPeer
    {
        private RTCStatsReportAsyncOperation pendingStats;
        private ulong lastVideoBytes;
        private ulong lastAudioBytes;
        private double lastStatsTime;
        private double videoStallSince = -1;
        private bool hasSentVideoBytes;

        private IEnumerator CollectStatistics()
        {
            while (!closing)
            {
                float reportInterval = Math.Max(0.1f, options.StatisticsIntervalSeconds);
                // 首包发出前高频探测，确保在服务端单轨收集超时（通常2.0s）前及时捕获硬编首帧卡死
                float pollInterval = !hasSentVideoBytes && options.FirstVideoPacketTimeoutSeconds > 0
                    ? Math.Min(0.25f, reportInterval)
                    : reportInterval;
                yield return new WaitForSecondsRealtime(pollInterval);
                if (closing) yield break;
                pendingStats = peer.GetStats();
                yield return pendingStats;
                if (closing) yield break;
                var completed = pendingStats;
                pendingStats = null;
                if (completed.IsError)
                { host.Log.Write(SdkLogLevel.Warning, "Streaming", "[MVXRSDK] 获取媒体统计失败：" + completed.Error.message); continue; }
                using var report = completed.Value;
                if (report == null) continue;
                if (TryBuildStatistics(report, reportInterval, out var snapshot))
                {
                    if (closing) yield break;
                    Statistics?.Invoke(snapshot);
                }
            }
        }

        private bool TryBuildStatistics(RTCStatsReport report, float reportInterval, out StreamingStatistics snapshot)
        {
            ulong videoBytes = 0;
            ulong audioBytes = 0;
            long lost = 0;
            double rtt = 0;
            foreach (var entry in report.Stats)
            {
                if (entry.Value is RTCOutboundRTPStreamStats outbound)
                {
                    if (outbound.kind == "video") videoBytes += outbound.bytesSent;
                    else if (outbound.kind == "audio") audioBytes += outbound.bytesSent;
                }
                else if (entry.Value is RTCRemoteInboundRtpStreamStats inbound) lost += (long)inbound.packetsLost;
                else if (entry.Value is RTCIceCandidatePairStats pair && pair.nominated) rtt = pair.currentRoundTripTime * 1000;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (videoBytes > 0)
            {
                hasSentVideoBytes = true;
            }
            else if (!hasSentVideoBytes && connectedAt > 0 && options.FirstVideoPacketTimeoutSeconds > 0 &&
                     now - connectedAt >= options.FirstVideoPacketTimeoutSeconds)
            {
                host.Log.Write(SdkLogLevel.Warning, "Streaming",
                    $"[MVXRSDK] 建连后{options.FirstVideoPacketTimeoutSeconds:F1}秒内视频轨0字节发送（可能硬编首帧阻塞），触发快速重连");
                Fail($"建连后{options.FirstVideoPacketTimeoutSeconds:F1}秒内视频轨无首包发送（可能硬编异常）", true);
                snapshot = default;
                return false;
            }

            if (lastStatsTime > 0 && now - lastStatsTime < reportInterval - 0.02)
            {
                snapshot = default;
                return false;
            }

            double elapsed = lastStatsTime > 0 ? now - lastStatsTime : 0;
            double videoRate = elapsed > 0 && videoBytes >= lastVideoBytes ? (videoBytes - lastVideoBytes) * 0.008 / elapsed : 0;
            double audioRate = elapsed > 0 && audioBytes >= lastAudioBytes ? (audioBytes - lastAudioBytes) * 0.008 / elapsed : 0;
            if (videoBytes > lastVideoBytes)
            {
                videoStallSince = -1;
            }
            else if (lastStatsTime > 0)
            {
                if (videoStallSince < 0) videoStallSince = now;
                else if (options.VideoStallTimeoutSeconds > 0 && now - videoStallSince >= options.VideoStallTimeoutSeconds)
                {
                    host.Log.Write(SdkLogLevel.Warning, "Streaming", $"[MVXRSDK] 检测到视频轨持续{options.VideoStallTimeoutSeconds:F0}秒无发送字节，触发自动重连恢复");
                    Fail($"视频轨持续{options.VideoStallTimeoutSeconds:F0}秒无数据发送（可能硬编异常）", true);
                    snapshot = default;
                    return false;
                }
            }
            lastVideoBytes = videoBytes; lastAudioBytes = audioBytes; lastStatsTime = now;
            snapshot = new StreamingStatistics(epoch, now, videoRate, audioRate, rtt, lost);
            return true;
        }
    }
}
