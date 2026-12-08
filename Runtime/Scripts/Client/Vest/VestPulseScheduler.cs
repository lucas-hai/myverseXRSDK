using System;
using System.Collections.Generic;

namespace MyVerseXRSDK
{
    /// <summary>
    /// 基于真实时间（不受 Time.timeScale 慢动作影响）的触觉时间轴调度器。
    /// 内部消化底层蓝牙 80ms 发送节流与序列静默停顿等待。
    /// </summary>
    internal sealed class VestPulseScheduler
    {
        private readonly struct ScheduledItem
        {
            internal bool HasPayload { get; }
            internal double DurationSeconds { get; }
            internal VestEffectSpec Effect { get; }
            internal string EffectJson { get; }
            internal bool WaitDurationBeforeNext { get; }

            internal ScheduledItem(bool hasPayload, double durationSeconds, VestEffectSpec effect, string effectJson, bool waitDurationBeforeNext)
            {
                HasPayload = hasPayload;
                DurationSeconds = durationSeconds;
                Effect = effect;
                EffectJson = effectJson;
                WaitDurationBeforeNext = waitDurationBeforeNext;
            }
        }

        private readonly Func<double> nowSeconds;
        private readonly double minimumWriteIntervalSeconds;
        private readonly int maximumQueuedSteps;
        // 独立即时冲量通道（PlayHit / SendImpulse）：无需等待长序列的静默 Pause 停顿，仅受 80ms 硬件写间隔保护。
        private readonly Queue<ScheduledItem> immediateQueue = new Queue<ScheduledItem>();
        private readonly Queue<ScheduledItem> sequenceQueue = new Queue<ScheduledItem>();
        private double nextStepAvailableAt;
        private double nextHardwareWriteAt;

        internal int PendingCount => immediateQueue.Count + sequenceQueue.Count;

        internal VestPulseScheduler(Func<double> nowSeconds, float minimumWriteIntervalSeconds, int maximumQueuedSteps)
        {
            this.nowSeconds = nowSeconds ?? throw new ArgumentNullException(nameof(nowSeconds));
            this.minimumWriteIntervalSeconds = minimumWriteIntervalSeconds;
            this.maximumQueuedSteps = maximumQueuedSteps;
        }

        /// <summary>加入单次即时冲量（受 80ms 硬件写间隔保护，不阻塞后续独立单次冲量的排队步进时间）。</summary>
        internal SdkResult EnqueueImpulse(int[] motors, VestHapticStep rawStep)
        {
            var step = rawStep.Sanitized();
            if (step.isPause || step.durationSeconds <= 0f || step.amplitude <= 0f)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "触觉冲量的持续时间与强度均须大于 0");
            }
            if (PendingCount >= maximumQueuedSteps)
            {
                return SdkResult.Fail(SdkErrorCode.CapacityExceeded, "待发送的触觉段数超出队列容量上限");
            }
            var effect = VestTopology.BuildStepEffect(motors, step);
            string json = VestTopology.SerializeEffectJson(effect);
            immediateQueue.Enqueue(new ScheduledItem(true, step.durationSeconds, effect, json, false));
            return SdkResult.Ok;
        }

        /// <summary>加入多段触觉时间轴序列（支持 Vibrate 与显式 Pause 停顿段）。</summary>
        internal SdkResult EnqueueSequence(int[] motors, IReadOnlyList<VestHapticStep> steps)
        {
            if (steps == null || steps.Count == 0)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "触觉片段序列不能为空");
            }
            int validCount = 0;
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].Sanitized().durationSeconds > 0f) validCount++;
            }
            if (validCount == 0)
            {
                return SdkResult.Fail(SdkErrorCode.InvalidArgument, "触觉片段中没有持续时间大于 0 的有效步骤");
            }
            if (PendingCount + validCount > maximumQueuedSteps)
            {
                return SdkResult.Fail(SdkErrorCode.CapacityExceeded, "触觉片段总段数超出队列剩余容量");
            }

            for (int i = 0; i < steps.Count; i++)
            {
                var step = steps[i].Sanitized();
                if (step.durationSeconds <= 0f) continue;
                if (step.isPause || step.amplitude <= 0f)
                {
                    sequenceQueue.Enqueue(new ScheduledItem(false, step.durationSeconds, default, string.Empty, true));
                    continue;
                }
                var effect = VestTopology.BuildStepEffect(motors, step);
                string json = VestTopology.SerializeEffectJson(effect);
                sequenceQueue.Enqueue(new ScheduledItem(true, step.durationSeconds, effect, json, true));
            }
            return SdkResult.Ok;
        }

        internal void Tick(Func<VestEffectSpec, string, bool> dispatch)
        {
            if (PendingCount == 0) return;
            double now = nowSeconds();
            if (immediateQueue.Count > 0)
            {
                if (now < nextHardwareWriteAt) return;
                var immediate = immediateQueue.Dequeue();
                nextHardwareWriteAt = now + minimumWriteIntervalSeconds;
                dispatch(immediate.Effect, immediate.EffectJson);
                return;
            }
            while (sequenceQueue.Count > 0)
            {
                if (now < nextStepAvailableAt) return;
                var next = sequenceQueue.Peek();
                if (next.HasPayload && now < nextHardwareWriteAt) return;

                sequenceQueue.Dequeue();
                if (next.WaitDurationBeforeNext && next.DurationSeconds > 0d)
                {
                    nextStepAvailableAt = now + next.DurationSeconds;
                }
                if (!next.HasPayload) continue;

                nextHardwareWriteAt = now + minimumWriteIntervalSeconds;
                dispatch(next.Effect, next.EffectJson);
                return;
            }
        }

        internal void Clear()
        {
            immediateQueue.Clear();
            sequenceQueue.Clear();
            nextStepAvailableAt = 0d;
        }
    }
}
