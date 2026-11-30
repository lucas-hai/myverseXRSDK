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

        private IEnumerator CollectStatistics()
        {
            while (!closing)
            {
                yield return new WaitForSecondsRealtime(Math.Max(0.1f, options.StatisticsIntervalSeconds));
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
                var snapshot = BuildStatistics(report);
                if (closing) yield break;
                Statistics?.Invoke(snapshot);
            }
        }

        private StreamingStatistics BuildStatistics(RTCStatsReport report)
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
                }
            }
            lastVideoBytes = videoBytes; lastAudioBytes = audioBytes; lastStatsTime = now;
            return new StreamingStatistics(epoch, now, videoRate, audioRate, rtt, lost);
        }
    }
}
